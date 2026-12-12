"""带轨道的谱面转本程序文本曲谱。

与混轨谱面的差别：
- 谱面按秒记录，没有 BPM 字段。BPM 用"1/4 拍网格量化误差最小"反推，
  反推出的 BPM 只影响文本可读性，播放时长与原始文件一致。
- 有明确轨道，先按"同起点多音比例最低 + 音数最多"选主旋律轨，
  不再对所有轨取最高音（早期导入的混轨谱就是这么坏掉的）。

用法：
    python gti_convert.py 输入.json 输出.txt
    python gti_convert.py --scan 目录
"""
import json
import os
import sys

ROOT = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, ROOT)
from batch_gen import dur_suffix, pitch_token, rest_tokens, LOW, HIGH  # noqa: E402


def pick_track(notes):
    """旋律轨通常单音、音数多；伴奏轨同起点多音多。"""
    by_track = {}
    for n in notes:
        by_track.setdefault(n.get("track", 0), []).append(n)
    best, key = None, None
    for tr, ns in by_track.items():
        starts = {round(n["start"] * 1000) for n in ns}
        poly = 1.0 - len(starts) / len(ns)
        k = (poly, -len(ns))
        if key is None or k < key:
            best, key = tr, k
    return best, by_track[best]


def estimate_bpm(onsets, lo=60.0, hi=180.0):
    """找让 1/4 拍网格量化误差最小的 BPM。粗搜 1，再在邻域细搜 0.05。"""
    def err(bpm):
        e = 0.0
        for t in onsets:
            b = t * bpm / 60.0 * 4.0
            e += abs(b - round(b))
        return e

    best = min((err(b), b) for b in range(int(lo), int(hi) + 1))
    b0 = best[1]
    fine = min((err(b / 20.0), b / 20.0) for b in range(int((b0 - 1) * 20), int((b0 + 1) * 20) + 1))
    return round(fine[1], 2), fine[0] / max(1, len(onsets))


def drop_stray_leading_note(notes):
    """剔除开头那个孤立的低音。

    个别曲目的第一个音是转谱残留：起点 0 秒、音高比整曲中位低一个八度以上、
    而且这个音高整曲只出现这一次。真人演奏的低音（伴奏、过门）会反复出现，
    只有“一次 + 0 秒 + 低一大截”才是残留。三个条件同时成立才删，避免误删前奏的低音起手。
    """
    if len(notes) < 8:
        return notes, 0
    first = min(notes, key=lambda n: (n["start"], n["pitch"]))
    if first["start"] > 0.05:
        return notes, 0
    pitches = sorted(n["pitch"] for n in notes)
    if first["pitch"] > pitches[len(pitches) // 2] - 12:
        return notes, 0
    if sum(1 for n in notes if n["pitch"] == first["pitch"]) != 1:
        return notes, 0
    return [n for n in notes if n is not first], 1


def fix_mojibake(text):
    """曲库里有几个文件的轨道名是双重编码的（UTF-8 字节被按 Latin-1 存过一遍），
    这里试着重解码一次；结果里出现中日韩字符才采用，否则原样返回。"""
    if not isinstance(text, str) or not text:
        return text
    try:
        fixed = text.encode("latin-1").decode("utf-8")
    except (UnicodeEncodeError, UnicodeDecodeError):
        return text
    return fixed if any("\u4e00" <= ch <= "\u9fff" or "\u3040" <= ch <= "\u30ff" for ch in fixed) else text


def convert(path):
    d = json.load(open(path, encoding="utf-8-sig"))
    notes = d.get("notes") or []
    if not notes:
        raise ValueError("no notes")
    tr, ns = pick_track(notes)
    ns, stray = drop_stray_leading_note(ns)
    bpm, qerr = estimate_bpm([n["start"] for n in ns])

    # 同起点取最高音，与原程序的多声部策略一致
    best = {}
    dropped = folded = 0
    for n in ns:
        p = n["pitch"]
        if not (LOW <= p <= HIGH):
            f = 0
            for k in (-2, -1, 1, 2):
                if LOW <= p + 12 * k <= HIGH:
                    f = p + 12 * k
                    break
            if f == 0:
                dropped += 1
                continue
            p = f
            folded += 1
        start = round(n["start"] * bpm / 60.0 * 4) / 4
        dur = max(0.25, round(n["duration"] * bpm / 60.0 * 4) / 4)
        cur = best.get(start)
        if cur is None or p > cur[1]:
            best[start] = (dur, p)

    starts = sorted(best)
    tokens, out_beats, cut_total = [], 0.0, 0.0
    prev_end = 0.0
    for i, s in enumerate(starts):
        gap = s - prev_end
        if gap > 0:
            toks, cut = rest_tokens(gap)
            tokens += toks
            cut_total += cut
            out_beats += gap - cut
        dur, p = best[s]
        if i + 1 < len(starts):
            slot = starts[i + 1] - s
            dur = min(dur, slot)
        dur = max(0.25, min(8.0, dur))
        tokens.append(pitch_token(p) + dur_suffix(dur))
        out_beats += dur
        prev_end = s + dur

    title = d.get("title") or os.path.splitext(os.path.basename(path))[0]
    src_tracks = d.get("tracks") or {}
    header = (
        "@format=DHScore/1\n"
        f"@title={title}\n"
        f"@bpm={bpm:g}\n"
        "@gap=25\n"
        f"@source=原谱 {os.path.basename(path)} · 音轨 {fix_mojibake(src_tracks.get(str(tr), str(tr)))} · "
        f"原谱 {len(notes)} 音 / 推定 {bpm:g} BPM\n"
        f"@note=按时秒反推 BPM 并量化到 1/4 拍；选取单音率最高的音轨；"
        + (f"八度折叠 {folded} 音；" if folded else "")
        + (f"压缩空档 {cut_total:g} 拍；" if cut_total else "")
        + (f"剔除开头孤立低音 {stray} 个；" if stray else "")
        + f"舍弃 {dropped} 音\n"
        "\n"
    )
    stats = dict(bpm=bpm, qerr=qerr, track=tr, notes=len(starts), src=len(notes), stray=stray,
                 dropped=dropped, folded=folded, seconds=out_beats * 60 / bpm,
                 cut=cut_total, poly=1.0 - len({round(n["start"] * 1000) for n in ns}) / len(ns))
    return header + " ".join(tokens) + "\n", stats


def main():
    if len(sys.argv) >= 3 and sys.argv[1] == "--scan":
        folder = sys.argv[2]
        rows = []
        for f in sorted(os.listdir(folder)):
            if not f.endswith(".json"):
                continue
            try:
                _, st = convert(os.path.join(folder, f))
                rows.append((f, st))
            except Exception as e:
                print("跳过", f, type(e).__name__, e)
        print(f"{'文件':40s} {'音数':>5s} {'BPM':>7s} {'时长':>6s} {'量化误差':>7s} {'多音%':>6s}")
        for f, st in rows:
            print(f"{f[:38]:40s} {st['notes']:5d} {st['bpm']:7.2f} {st['seconds']:6.0f} "
                  f"{st['qerr']:7.3f} {st['poly']*100:5.1f}%")
        print(f"\n共 {len(rows)} 首")
        return

    if len(sys.argv) < 3:
        print(__doc__)
        return
    text, st = convert(sys.argv[1])
    open(sys.argv[2], "w", encoding="utf-8", newline="\r\n").write(text)
    print(f"{st['track']} 轨 · {st['notes']} 音 · BPM {st['bpm']:g}（量化误差 {st['qerr']:.3f}）"
          f" · {st['seconds']:.0f}s · 折叠 {st['folded']} · 丢弃 {st['dropped']}")


if __name__ == "__main__":
    main()
