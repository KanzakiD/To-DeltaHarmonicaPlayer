# -*- coding: utf-8 -*-
"""把口琴单音采样处理成程序内嵌的紧凑采样库。

输入：39 个 ogg 单音（B3–C#7，文件名 Harmonica_<音名><八度>.ogg），目录由环境变量
      TDHP_HARMONICA_SRC 指定（不把源文件放进仓库）。
输出：src/DeltaHarmonica/Resources/harmonica_samples.bin

处理步骤（只保留播放器实际用到的 B3–C#6，共 27 个音）：
  1) 估计每个采样的实际基频与标准音高的偏差（这些采样逐音偏 ±5–19 音分）；
  2) 用 ffmpeg asetrate + aresample 把音高校准到 12 平均律、降到 32 kHz 单声道；
  3) 取 4.25 秒后的稳定段，按基频整数个周期取约 1.35 秒作为循环体，
     首 0.24 秒与后续信号等增益交叉淡化，循环点相位对齐、可无缝循环；
  4) 每个音统一归一化到 RMS 0.14，播放时再乘统一增益（见 HarmonicaSamples.cs）；
  5) 打包成单个二进制资源：THS1 / 32000 / count / [midi, frames, int16...]。

低八度 C3–B3（MIDI 48–58）没有单独采样，播放时用 B3 采样降调重采样补齐。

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

MIDI_FIRST, MIDI_LAST = 59, 85          # B3..C#6 实际用到的高区；更低音用 B3 降调
SRC_RATE = 48000
DST_RATE = 32000
TARGET_RMS = 0.14
LOOP_START = 4.25                        # 采样开头是渐强，取稳定段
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


def sample_name(midi):
    return f"Harmonica_{LETTER[midi % 12]}{midi // 12 - 1}"


def decode(ffmpeg, src, rate):
    """解码为 48 kHz 单声道 float32。"""
    raw = subprocess.run(
        [ffmpeg, "-loglevel", "error", "-i", str(src),
         "-ac", "1", "-ar", str(rate), "-f", "f32le", "-"],
        check=True, capture_output=True).stdout
    return np.frombuffer(raw, dtype="<f4").astype(np.float64)


def estimate_cents(x, midi, sr=SRC_RATE):
    """在稳定段逐窗估基频，取中位数偏差（相对 440 Hz、12 平均律）。"""
    expected = 440.0 * 2 ** ((midi - 69) / 12)
    vals = []
    for t in np.arange(3.8, 6.6, 0.4):
        seg = x[int(t * sr):int((t + 0.8) * sr)]
        if len(seg) < sr // 2:
            continue
        spec = np.abs(np.fft.rfft(seg * np.hanning(len(seg))))
        freqs = np.fft.rfftfreq(len(seg), 1 / sr)
        lo, hi = expected * 2 ** (-0.8 / 12), expected * 2 ** (0.8 / 12)
        idx = np.where((freqs >= lo) & (freqs <= hi))[0]
        if len(idx) < 3:
            continue
        i = idx[int(np.argmax(spec[idx]))]
        y0, y1, y2 = (math.log(float(spec[k]) + 1e-12) for k in (i - 1, i, i + 1))
        p = 0.5 * (y0 - y2) / (y0 - 2 * y1 + y2)
        f = freqs[i] + p * (freqs[1] - freqs[0])
        vals.append(1200 * math.log2(f / expected))
    return float(np.median(vals)) if vals else 0.0


def resample_retuned(ffmpeg, src, cents):
    """按 -cents 修正音高后重采样到 32 kHz。"""
    rate = SRC_RATE * 2 ** (-cents / 1200.0)
    raw = subprocess.run(
        [ffmpeg, "-loglevel", "error", "-i", str(src), "-af",
         f"asetrate={rate:.4f},aresample={DST_RATE}",
         "-ac", "1", "-f", "f32le", "-"],
        check=True, capture_output=True).stdout
    return np.frombuffer(raw, dtype="<f4").astype(np.float64)


def build_loop(x, midi):
    sr = DST_RATE
    f = 440.0 * 2 ** ((midi - 69) / 12)
    # 循环长度取整数个周期：循环点相位对齐，交叉淡化时不会产生拍频
    cycles = max(1, round(LOOP_SECONDS * f))
    n = int(round(cycles * sr / f))
    xf = int(round(CROSSFADE_SECONDS * sr))
    start = int(round(LOOP_START * sr))
    if start + n + xf >= len(x):
        raise ValueError(f"采样太短：需要 {start + n + xf}，只有 {len(x)}")

    loop = x[start:start + n].copy()
    tail = x[start + n:start + n + xf]      # 接在循环末尾之后的真实延续
    head = x[start:start + xf]              # 循环开头
    t = (np.arange(xf) + 0.5) / xf
    w = t * t * (3 - 2 * t)
    loop[:xf] = tail * (1 - w) + head * w   # j=0 → tail[0]，衔接 loop[n-1]；j=xf → head

    rms = float(np.sqrt(np.mean(loop ** 2)))
    loop *= TARGET_RMS / max(rms, 1e-9)
    return loop, n


def main():
    src_dir = os.environ.get("TDHP_HARMONICA_SRC")
    if not src_dir:
        sys.exit("请设置 TDHP_HARMONICA_SRC 为 39 个 ogg 采样所在目录")
    src_dir = Path(src_dir)
    ffmpeg = find_ffmpeg()
    if not ffmpeg:
        sys.exit("未找到 ffmpeg（可设置环境变量 FFMPEG）")

    entries = []
    print(f"{'MIDI':>4} {'音名':<5} {'修正音分':>8} {'循环帧':>7} {'归一前RMS':>10} {'归一后峰值':>10}")
    for midi in range(MIDI_FIRST, MIDI_LAST + 1):
        src = src_dir / (sample_name(midi) + ".ogg")
        if not src.exists():
            sys.exit(f"缺少采样：{src}")
        raw = decode(ffmpeg, src, SRC_RATE)
        cents = estimate_cents(raw, midi)
        tuned = resample_retuned(ffmpeg, src, cents)
        loop, n = build_loop(tuned, midi)
        raw_rms = float(np.sqrt(np.mean(tuned[int(LOOP_START * DST_RATE):int((LOOP_START + LOOP_SECONDS) * DST_RATE)] ** 2)))
        peak = float(np.max(np.abs(loop)))
        pcm = np.clip(np.round(loop * 32767), -32768, 32767).astype("<i2")
        entries.append((midi, n, pcm))
        print(f"{midi:>4} {sample_name(midi)[10:]:<5} {cents:>+8.1f} {n:>7} {raw_rms:>10.3f} {peak:>10.3f}")

    with OUT.open("wb") as f:
        f.write(b"THS1")
        f.write(struct.pack("<II", DST_RATE, len(entries)))
        for midi, n, pcm in entries:
            f.write(struct.pack("<II", midi, n))
            f.write(pcm.tobytes())
    print(f"输出：{OUT}  {OUT.stat().st_size:,} 字节（{OUT.stat().st_size / 1048576:.2f} MB）")


if __name__ == "__main__":
    main()
