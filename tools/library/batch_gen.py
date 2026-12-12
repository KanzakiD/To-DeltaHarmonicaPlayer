"""把二进制谱面转成本程序可读的文本曲谱。

规则：
- 起点量化到 1/4 拍（独立量化，误差不累积；总长误差 ≤ 1/4 拍）
- 同一起点有多个音时取最高音（与程序内 MIDI 导入的多声部策略一致）
- 单音时值 = min(原始时值, 到下一音的距离)，下限 1/4 拍
- 超过 8 拍的空档压缩到 2 拍（乐句间长静默），并在 @note 里注明压缩了多少拍
- 音高默认用谱面原始值；原始值可吹率不足时改用谱面的 transpose 字段
"""
import json
import os
import re
import statistics
import sys
import zlib

ROOT = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, ROOT)
from scan import decode, load_score, coverage, LOW, HIGH  # noqa: E402

DEG = {0: "1", 2: "2", 4: "3", 5: "4", 7: "5", 9: "6", 11: "7"}
ACC = {1: "#1", 3: "#2", 6: "#4", 8: "#5", 10: "#6"}


def pitch_token(pitch):
    semi = pitch - 60
    octave = semi // 12
    pc = semi - octave * 12
    body = DEG.get(pc) or ACC.get(pc)
    if body is None:
        raise ValueError(f"pitch {pitch} 无法命名")
    if octave > 0:
        return body + "'" * octave
    if octave < 0:
        return body + "," * (-octave)
    return body


def dur_suffix(beats):
    """1/4 拍为单位的时值 → 文本后缀。"""
    q = round(beats * 4)
    if q <= 0:
        q = 1
    # 无后缀本身是 1 拍，`-` 每加一个多 1 拍。
    # 所以整拍音（frac=0）要少写一个 `-`，否则会多出 1 拍——这里踩过一次。
    whole, frac = divmod(q, 4)      # 整拍数 + 余下 1/4 拍数
    base = {0: ("", 1.0), 1: ("__", 0.25), 2: ("_", 0.5), 3: ("_.", 0.75)}[frac]
    dots = whole - int(base[1])
    if dots < 0:
        raise ValueError(beats)
    return base[0] + "-" * dots


def rest_tokens(beats, compress_over=8.0, keep=2.0):
    """休止拆成可表达的 token；超长空档压缩。返回 (tokens, 压缩掉的拍数)。"""
    cut = 0.0
    if beats > compress_over:
        cut = beats - keep
        beats = keep
    out = []
    q = round(beats * 4)
    for step, tok in ((16, "0---"), (8, "0--"), (6, "0."), (4, "0"), (3, "0_."), (2, "0_"), (1, "0__")):
        while q >= step:
            q -= step
            out.append(tok)
    if q:
        out.append("0__")
    return out, cut


def clean_title(name):
    """去掉社区标题里的下载序号与 FF14 标签，只留曲名。

    原始曲库里大量标题形如 `00991-亡灵序曲`、`【FF14】喀秋莎`、
    `【单轨】FF14可用 天气之子`，这些是上传者标的技术信息，进了曲库列表只是噪音。
    规则只动开头，不碰标题中后段（作者、版本说明保留）；没匹配到前缀时原样返回，
    避免把 `-1大鱼` 这类本身带符号的标题改坏。
    """
    n, changed = name, False

    def sub(pattern, repl, text):
        nonlocal changed
        out = re.sub(pattern, repl, text)
        if out != text:
            changed = True
        return out

    n = sub(r"^\d{2,6}\s*[-\u2014\u2013_]\s*", "", n)
    n = sub(r"^\d{2,6}\s+", "", n)
    while True:
        m = re.match(r"^【[^】]*】\s*", n)
        if m and re.search(r"ff14", m.group(0), re.I):
            n = n[m.end():]
            changed = True
            continue
        break
    n = sub(r"(?i)^ff14（[^）]*）\s*", "", n)
    n = sub(r"(?i)^ff14(单人|演奏|大合奏用|可用)\s*", "", n)
    n = sub(r"(?i)^【[^】]*】\s*ff14可用\s*", "", n)
    n = sub(r"(?i)^ff14可用\s*", "", n)
    if changed:
        n = n.strip(" -\u2014\u2013_")
    return n or name


def convert(songs_by_id, song, prefer_shift=None):
    raw = load_score(song["id"])
    d = decode(raw)
    notes = d["notes"]
    if not notes:
        raise ValueError("no notes")
    pitches = [p for _, _, p in notes]
    raw_cov = coverage(pitches)
    shift_cov = coverage(pitches, d["transpose"])
    if prefer_shift is None:
        shift = d["transpose"] if raw_cov < 0.98 and shift_cov >= 0.98 else 0
    else:
        shift = d["transpose"] if prefer_shift else 0

    kept, dropped = [], 0
    for beat, dur, pitch in notes:
        p = pitch + shift
        if not (LOW <= p <= HIGH):
            dropped += 1
            continue
        kept.append((round(beat * 4) / 4, round(dur * 4) / 4, p))
    if not kept:
        raise ValueError("no playable notes")

    # 同起点取最高音（保留其原始时值）
    best = {}
    for start, dur, p in kept:
        cur = best.get(start)
        if cur is None or p > cur[1]:
            best[start] = (dur, p)
    starts = sorted(best)

    # out_beats 是**写出文本的实际长度**（空档压缩后），不能用原始起点推算，
    # 否则含长休止的曲目会算出偏长的时长。
    # legato 判定：原始时值中位 ≤0.30 拍（打点谱）或 发声占比 <18%（稀疏谱）时，
    # 把每个音补到下一音前的 88%，否则保持原样（正常曲目不改变听感）。
    raw_durs = [best[s][0] for s in starts]
    med_dur = statistics.median(raw_durs)
    span = max(1e-9, starts[-1] - starts[0])
    voiced = sum(min(best[starts[k]][0], starts[k + 1] - starts[k])
                 for k in range(len(starts) - 1)) / span
    legato = med_dur <= 0.30 or voiced < 0.18

    tokens, cut_total, max_dur = [], 0.0, 0.0
    out_beats = 0.0
    prev_end_in, prev_dur_out = 0.0, 0.0
    for i, start in enumerate(starts):
        gap = start - prev_end_in
        if gap > 0:
            toks, cut = rest_tokens(gap)
            tokens += toks
            cut_total += cut
            out_beats += gap - cut
        dur, pitch = best[start]
        if i + 1 < len(starts):
            slot = starts[i + 1] - start
            if legato:
                # 连奏：吹满到下一音前，最多补到 2 拍（更长的间隔留给乐句呼吸）
                dur = min(slot * 0.88, max(dur, 2.0))
            else:
                dur = min(dur, slot)
            dur = min(dur, 8.0)
        dur = max(0.25, min(4.0 if not legato else 8.0, dur))
        tokens.append(pitch_token(pitch) + dur_suffix(dur))
        out_beats += dur
        prev_end_in = start + dur
        prev_dur_out = dur
        max_dur = max(max_dur, dur)

    bpm = song["bpm"] or 120
    body = " ".join(tokens)
    header = (
        "@format=DHScore/1\n"
        f"@title={song['title']}\n"
        f"@bpm={bpm:g}\n"
        "@gap=25\n"
        f"@source=原曲 {song['id']} · 原谱 {song['notes']} 音 / {song['bpm']:g} BPM\n"
        f"@note=起点量化到 1/4 拍；单声部化取最高音；"
        + ("连奏补时；" if legato else "")
        + (f"按谱面移调 {shift:+d} 半音；" if shift else "")
        + (f"压缩空档 {cut_total:g} 拍；" if cut_total else "")
        + f"舍弃超音域 {dropped} 音\n"
        "\n"
    )
    return header + body + "\n", {
        "shift": shift, "dropped": dropped, "cut": cut_total,
        "beats": out_beats, "seconds": out_beats * 60 / bpm,
        "tokens": len(tokens), "notes": len(starts), "legato": legato,
    }


if __name__ == "__main__":
    catalog = {s["id"]: s for s in json.load(open(os.path.join(ROOT, "work", "catalog.json"), encoding="utf-8"))}
    scan = json.load(open(os.path.join(ROOT, "work", "scan.json"), encoding="utf-8"))
    preview = [r for r in scan if r["cover_raw"] >= 0.98][:5]
    for r in preview:
        text, stats = convert(catalog, catalog[r["id"]])
        name = re.sub(r'[\\/:*?"<>|]', "_", r["title"])[:40]
        open(os.path.join(ROOT, f"test_{r['id']}.txt"), "w", encoding="utf-8", newline="\r\n").write(text)
        print(f"{r['title'][:32]:34s} 音{r['notes']:4d} → 文本{stats['tokens']:5d} "
              f"{stats['seconds']:6.1f}s shift={stats['shift']:+d} 丢{stats['dropped']} 压缩{stats['cut']:g}拍")
        print("   头部预览:", text.split("\n")[3], "|", text.split("\n\n")[1][:60])
