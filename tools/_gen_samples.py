# -*- coding: utf-8 -*-
"""把口琴单音采样处理成程序内嵌的紧凑采样库。

输入：39 个 ogg 单音（文件名 Harmonica_<音名><八度>.ogg，音名范围 B3–C#7），
      目录由环境变量 TDHP_HARMONICA_SRC 指定（不把源文件放进仓库）。
输出：src/DeltaHarmonica/Resources/harmonica_samples.bin

规模说明（0.8.1 校准，重要）：
  源文件的音名标注比实际发声高一个八度（例如 Harmonica_C4.ogg 实际发 C3），
  所以 39 个文件实际覆盖 B2–C#6；目标音高 m（MIDI 48–85，C3–C#6）取
  文件名标注为 m+12 的那个采样，全部音高都有真实录音，不再降调补音。

处理步骤：
  1) 解码为 48 kHz 单声道；在 1.5–7.0 秒内逐窗用自相关估基频，取中位数，
     与目标 12 平均律频率比较得到音分偏差（逐音约 -8 至 +13 音分）；
  2) 按 目标频率/实测基频 的比率做 FFT 重采样（同时完成到 32 kHz 的转换），
     重采样后再测一次基频，残差超过 0.2 音分就按累计比率重做，最多 3 轮；
  3) 保留原录音从 0 秒起的完整起音段（含气息逐渐增强的自然渐强，4.4 秒处截止），
     循环体取自 4.4 秒后的稳定段，长度约为 1.35 秒且为整数个周期；按基频解析信号
     的相位在半周期内逐样本微调循环长度，使循环末尾与 0.24 秒前的延续同相，
     再把循环体最后 0.24 秒平滑交叉淡化到紧挨循环起点之前的一段，循环点同相、无缝；
  4) 起音段与循环体用同一个系数（按循环体 RMS 归一到 0.14）缩放，保留原录音的强弱包络，
     播放时再乘统一增益（见 HarmonicaSamples.cs）；
  5) 打包成单个二进制资源：THS2 / 32000 / count / [midi, frames, loopStart, int16...]，
     frames 为总帧数，loopStart 为循环体起点帧（起音段长度），播完循环体后回到 loopStart。

重跑方式：
  set TDHP_HARMONICA_SRC=<39 个 ogg 所在目录>
  python tools/_gen_samples.py
需要 ffmpeg：优先环境变量 FFMPEG，否则尝试 imageio_ffmpeg 自带的二进制。
"""
import math
import os
import shutil
import struct
import subprocess
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "src" / "DeltaHarmonica" / "Resources" / "harmonica_samples.bin"
LETTER = ["C", "Cs", "D", "Ds", "E", "F", "Fs", "G", "Gs", "A", "As", "B"]

TARGET_FIRST, TARGET_LAST = 48, 85     # 目标音域 C3–C#6（与 HarmonicaMap 一致）
SRC_OCTAVE_OFFSET = 12                  # 源文件名标注 = 目标 MIDI + 12（标注高一个八度）
SRC_RATE = 48000
DST_RATE = 32000
TARGET_RMS = 0.14
LOOP_START_SRC = 4.4                     # 原录音里的起点（秒），取渐强之后的稳定段
LOOP_SECONDS = 1.35
CROSSFADE_SECONDS = 0.24


def find_ffmpeg():
    p = os.environ.get("FFMPEG")
    if p and Path(p).exists():
        return p
    try:
        import imageio_ffmpeg
        return imageio_ffmpeg.get_ffmpeg_exe()
    except Exception:
        pass
    return shutil.which("ffmpeg")


def note_label(midi):
    return f"{LETTER[midi % 12]}{midi // 12 - 1}"


def src_name(target_midi):
    return f"Harmonica_{note_label(target_midi + SRC_OCTAVE_OFFSET)}"


def target_freq(midi):
    return 440.0 * 2 ** ((midi - 69) / 12)


def decode(ffmpeg, src):
    """解码为 48 kHz 单声道 float32。"""
    raw = subprocess.run(
        [ffmpeg, "-loglevel", "error", "-i", str(src),
         "-ac", "1", "-ar", str(SRC_RATE), "-f", "f32le", "-"],
        check=True, capture_output=True).stdout
    return np.frombuffer(raw, dtype="<f4").astype(np.float64)


def estimate_f0(x, sr, expected, t0=None, t1=None, win_sec=0.5):
    """估基频（Hz）：逐窗无偏自相关 + 4 倍上采样细化峰值，取中位数。

    在 expected 的 ±60 音分内搜索周期，不会锁到泛音；测试信号上误差 < 0.1 音分。
    t0/t1 缺省取信号时长的 40%–68%；调用方按原录音的稳定段显式传入。
    """
    dur = len(x) / sr
    if t0 is None:
        t0 = 0.40 * dur
        t1 = 0.68 * dur
    up = 4
    vals = []
    win = int(win_sec * sr)
    lo, hi = expected * 2 ** (-0.6 / 12), expected * 2 ** (0.6 / 12)
    for t in np.arange(t0, max(t0 + 0.01, t1 - win_sec) + 1e-9, 0.3):
        start = int(t * sr)
        if start + win > len(x):
            break
        seg = x[start:start + win]
        seg = seg - seg.mean()
        spec_in = np.fft.rfft(seg)
        m = win * up
        padded = np.zeros(m // 2 + 1, dtype=complex)
        padded[:len(spec_in)] = spec_in
        y = np.fft.irfft(padded, m) * up
        spec = np.fft.rfft(y, 2 * m)
        raw = np.fft.irfft(spec * np.conj(spec))[:m]
        ac = raw / (m - np.arange(m))
        fs = sr * up
        a, b = int(fs / hi), int(fs / lo)
        k = a + int(np.argmax(ac[a:b + 1]))
        y0, y1, y2 = ac[k - 1], ac[k], ac[k + 1]
        d = 0.5 * (y0 - y2) / (y0 - 2 * y1 + y2)
        vals.append(fs / (k + d))
    if not vals:
        raise ValueError("录音太短，无法估基频")
    return float(np.median(vals))


def resample_fft(x, out_len):
    """带限 FFT 重采样（输入输出长度任意），同时按比例改变音高与时长。"""
    n = len(x)
    spec = np.fft.rfft(x)
    bins = out_len // 2 + 1
    keep = min(len(spec), bins)
    out = np.zeros(bins, dtype=complex)
    out[:keep] = spec[:keep]
    return np.fft.irfft(out, out_len) * (out_len / n)


LOOP_REGION = (4.0, 7.6)                # 原录音里循环体所在的稳定段（秒）


def retune(x, target):
    """把 x 的音高校准到 target（Hz），返回 (32 kHz 重采样结果, 最终比率 r, 残差音分)。

    偏差与残差都在循环体所在的原录音稳定段内测量，保证实际循环播放时音高准确。
    """
    r0, r1 = LOOP_REGION
    ratio = target / estimate_f0(x, SRC_RATE, target, r0, r1)
    res = None
    residual = 0.0
    for _ in range(4):
        out_len = int(round(len(x) * DST_RATE / (SRC_RATE * ratio)))
        res = resample_fft(x, out_len)
        f1 = estimate_f0(res, DST_RATE, target, r0 / ratio, r1 / ratio)
        residual = 1200 * math.log2(f1 / target)
        if abs(residual) < 0.2:
            break
        ratio *= f1 / target
    return res, ratio, residual


def analytic_band(x, sr, freq):
    """只保留 freq 附近 ±30% 的频带并构造解析信号，用于读基频相位。"""
    n = len(x)
    spec = np.fft.rfft(x)
    fr = np.fft.rfftfreq(n, 1.0 / sr)
    keep = np.where((fr >= freq * 0.70) & (fr <= freq * 1.30))[0]
    z = np.zeros(n, dtype=complex)
    z[keep] = spec[keep] * 2
    return np.fft.ifft(z)


def build_sample(x, target, ratio):
    """返回 (起音段 + 循环体, 总帧数, 循环起点帧, 相位差)。

    起音段 = 重采样后原录音的 0 秒到循环起点（约 4.4 秒 / 比率），保留自然渐强；
    循环体 = 循环起点之后整数个周期（约 1.35 秒），末尾 0.24 秒与循环起点之前的一段
    平滑交叉淡化，wrap 时与起音段末尾相接。
    """
    sr = DST_RATE
    start = int(round(LOOP_START_SRC / ratio * sr))
    cycles = max(1, round(LOOP_SECONDS * target))
    xf = int(round(CROSSFADE_SECONDS * sr))

    # 第一轮：按循环起点附近的基频取初始长度
    f_loc = estimate_f0(x, sr, target, t0=start / sr, t1=start / sr + 1.0, win_sec=0.7)
    n = int(round(cycles * sr / f_loc))

    # 录音在循环体这一秒多里音高会漂移几个音分：用整段循环的平均基频定长度，
    # 再用基频解析信号的相位把循环末尾对齐到起点的相位（逐样本微调 n）。
    win = int(0.5 * sr)
    for _ in range(2):
        est = []
        for s0 in range(start, start + n - win + 1, int(0.25 * sr)):
            est.append(estimate_f0(x, sr, target, t0=s0 / sr, t1=(s0 + win) / sr, win_sec=0.5))
        f_avg = float(np.mean(est)) if est else f_loc
        n = int(round(round(n * f_avg / sr) * sr / f_avg))

    z = analytic_band(x, sr, target)
    best = (math.pi, n)
    half = int(round(0.5 * sr / target))
    for cand in range(n - half, n + half + 1):
        if start + cand + xf >= len(x):
            continue
        dphi = abs(float(np.angle(z[start + cand] * np.conj(z[start]))))
        if dphi < best[0]:
            best = (dphi, cand)
    phase_err, n = best
    if start + n + xf >= len(x) or start < xf:
        raise ValueError(f"采样太短：start={start} n={n} xf={xf} len={len(x)}")

    # 循环体：原录音 [start, start+n)，末尾 0.24 秒渐变为紧挨 start 之前的 0.24 秒，
    # 这样接在起音段末尾（x[start-1]）之后，wrap 时 loop[0]=x[start] 与原录音相邻。
    loop = x[start:start + n].copy()
    endseg = x[start + n - xf:start + n]      # 循环末尾之后本来会接的延续
    prev = x[start - xf:start]               # 循环起点之前的 0.24 秒
    t = (np.arange(xf) + 0.5) / xf
    w = t * t * (3 - 2 * t)
    loop[n - xf:] = endseg * (1 - w) + prev * w

    rms = float(np.sqrt(np.mean(loop ** 2)))
    scale = TARGET_RMS / max(rms, 1e-9)
    loop *= scale
    attack = x[:start] * scale
    combined = np.concatenate([attack, loop])
    return combined, len(combined), start, phase_err


def main():
    src_dir = os.environ.get("TDHP_HARMONICA_SRC")
    if not src_dir:
        sys.exit("请设置 TDHP_HARMONICA_SRC 为 39 个 ogg 采样所在目录")
    src_dir = Path(src_dir)
    ffmpeg = find_ffmpeg()
    if not ffmpeg:
        sys.exit("未找到 ffmpeg（可设置环境变量 FFMPEG）")

    entries = []
    print(f"{'MIDI':>4} {'目标':<5} {'源文件':<16} {'原始音分':>8} {'残差音分':>8} {'起音帧':>7} {'循环帧':>7} {'相位差':>6} {'峰值':>6}")
    for midi in range(TARGET_FIRST, TARGET_LAST + 1):
        src = src_dir / (src_name(midi) + ".ogg")
        if not src.exists():
            sys.exit(f"缺少采样：{src}")
        raw = decode(ffmpeg, src)
        target = target_freq(midi)
        raw_cents = 1200 * math.log2(estimate_f0(raw, SRC_RATE, target, 4.0, 7.6) / target)
        tuned, ratio, residual = retune(raw, target)
        combined, frames, loop_start, phase_err = build_sample(tuned, target, ratio)
        peak = float(np.max(np.abs(combined)))
        pcm = np.clip(np.round(combined * 32767), -32768, 32767).astype("<i2")
        entries.append((midi, frames, loop_start, pcm))
        print(f"{midi:>4} {note_label(midi):<5} {src_name(midi)[10:]:<16} {raw_cents:>+8.1f} {residual:>+8.2f} {loop_start:>7} {frames - loop_start:>7} {math.degrees(phase_err):>5.1f}° {peak:>6.2f}")

    with OUT.open("wb") as f:
        f.write(b"THS2")
        f.write(struct.pack("<II", DST_RATE, len(entries)))
        for midi, frames, loop_start, pcm in entries:
            f.write(struct.pack("<III", midi, frames, loop_start))
            f.write(pcm.tobytes())
    print(f"输出：{OUT}  {OUT.stat().st_size:,} 字节（{OUT.stat().st_size / 1048576:.2f} MB）")

    # 回读校验：① 循环段实测基频与目标音高相差不超过 3.5 音分（录音自身有 ±3 音分气息摆动）；
    #           ② 起音段开头 50ms 明显轻于循环段（自然渐强还在）、不削顶，两处循环接缝不超过正常波形斜率。
    bad = 0
    with OUT.open("rb") as f:
        if f.read(4) != b"THS2":
            sys.exit("回读校验：表头不是 THS2")
        rate, count = struct.unpack("<II", f.read(8))
        for _ in range(count):
            midi, frames, loop_start = struct.unpack("<III", f.read(12))
            x = np.frombuffer(f.read(2 * frames), dtype="<i2").astype(np.float64) / 32768
            body = x[loop_start:]
            f0 = estimate_f0(body, rate, target_freq(midi), t0=0.0, t1=min(1.2, len(body) / rate - 0.65), win_sec=0.5)
            c = 1200 * math.log2(f0 / target_freq(midi))
            early = float(np.sqrt(np.mean(x[:int(0.05 * rate)] ** 2)))
            loop_rms = float(np.sqrt(np.mean(body ** 2)))
            p99 = float(np.percentile(np.abs(np.diff(x)), 99))
            seam_attack = abs(x[loop_start] - x[loop_start - 1])     # 起音段末尾 → 循环体起点
            seam_wrap = abs(x[loop_start] - x[-1])                   # 循环体末尾 → 循环体起点
            if (abs(c) > 3.5 or early > 0.7 * loop_rms or np.max(np.abs(x)) > 0.98
                    or seam_attack > 1.5 * p99 or seam_wrap > 1.5 * p99):
                bad += 1
                print(f"  校验失败 MIDI {midi}: {f0:.2f} Hz（{c:+.1f} 音分） 起音/循环 RMS={early / loop_rms:.2f} "
                      f"峰值 {np.max(np.abs(x)):.2f} 接缝 {seam_attack / p99:.2f}/{seam_wrap / p99:.2f}")
    print(f"回读校验：{count} 个音，超差 {bad} 个")
    if bad:
        sys.exit(1)


if __name__ == "__main__":
    main()
