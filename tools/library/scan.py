"""扫描在线曲库全部曲目：解码谱面，统计音域、可吹性、时长。

输出 .tmp/scan.json，供后续生成程序曲谱文本使用。
原始压缩字节缓存在 .tmp/scores/{id}.bin，重跑不重复下载。
"""
import base64
import json
import os
import re
import urllib.error
import urllib.request
import zlib

# 曲库根地址不写进仓库：运行前设置 TDHP_LIBRARY_BASE
BASE = os.environ.get("TDHP_LIBRARY_BASE", "").rstrip("/")
if not BASE:
    raise SystemExit("请先设置环境变量 TDHP_LIBRARY_BASE（在线曲库根地址）")
ROOT = os.path.dirname(os.path.abspath(__file__))
WORK = os.path.join(ROOT, "work")
CACHE = os.path.join(WORK, "scores")
os.makedirs(CACHE, exist_ok=True)

proxy = os.environ.get("HTTPS_PROXY") or ""
opener = urllib.request.build_opener(
    urllib.request.ProxyHandler({"http": proxy, "https": proxy} if proxy else {}))

LOW, HIGH = 48, 85   # 游戏口琴音域 C3–C#6


def fetch(url, timeout=25):
    req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
    return opener.open(req, timeout=timeout).read()


def unzigzag(v):
    return v // 2 if v % 2 == 0 else -(v + 1) // 2


def decode(raw):
    pos = 0

    def u8():
        nonlocal pos
        b = raw[pos]
        pos += 1
        return b

    def varint():
        nonlocal pos
        result, shift = 0, 1
        while True:
            b = raw[pos]
            pos += 1
            result += (b & 0x7F) * shift
            if not b & 0x80:
                return result
            shift *= 128

    if raw[:4] != b"DFHS":
        raise ValueError("not DFHS")
    pos = 4
    version = u8()
    ppq = varint()
    transpose = unzigzag(varint())

    tempo_count = varint()
    tempos, tick = [], 0
    for _ in range(tempo_count):
        tick += varint()
        tempos.append((tick / ppq, varint() / 100.0))
    if not tempos:
        tempos = [(0.0, 120.0)]

    sig_count = varint()
    tick = 0
    for _ in range(sig_count):
        tick += varint()
        varint()
        varint()

    measure_count = varint()
    tick = 0
    for _ in range(measure_count):
        tick += varint()

    note_count = varint()
    notes, tick = [], 0
    for _ in range(note_count):
        tick += varint()
        dur_tick = varint()
        pitch = u8()
        notes.append((tick / ppq, max(1.0 / ppq, dur_tick / ppq), pitch))

    return {"ppq": ppq, "transpose": transpose, "tempos": tempos, "notes": notes}


def load_score(song_id):
    path = os.path.join(CACHE, f"{song_id}.bin")
    if os.path.exists(path):
        return open(path, "rb").read()
    text = fetch(f"{BASE}/score/{song_id}.js").decode("utf-8", "replace")
    m = re.match(r'^\s*__dfh\(\s*"[^"]*"\s*,\s*(.*?)\s*\)\s*;?\s*$', text, re.S)
    if not m:
        raise ValueError("bad js wrapper")
    payload = json.loads(m.group(1))["p"]
    s = payload.replace("-", "+").replace("_", "/")
    s += "=" * ((4 - len(s) % 4) % 4)
    raw = zlib.decompress(base64.b64decode(s), -15)
    open(path, "wb").write(raw)
    return raw


def coverage(pitches, shift=0):
    if not pitches:
        return 0.0
    inside = sum(1 for p in pitches if LOW <= p + shift <= HIGH)
    return inside / len(pitches)


def fold_after_fold(pitches):
    """按八度折叠后仍有办法吹出来的比例（只算可折的）。"""
    ok = 0
    for p in pitches:
        best = None
        for k in (-2, -1, 0, 1, 2):
            q = p + 12 * k
            if LOW <= q <= HIGH:
                best = q
                break
        if best is not None:
            ok += 1
    return ok / len(pitches) if pitches else 0.0


def main():
    songs = json.load(open(os.path.join(WORK, "catalog.json"), encoding="utf-8"))
    results, failed = [], []
    for i, s in enumerate(songs, 1):
        try:
            raw = load_score(s["id"])
            d = decode(raw)
            pitches = [p for _, _, p in d["notes"]]
            if not pitches:
                failed.append((s["id"], s["title"], "no notes"))
                continue
            beats = max(b + dur for b, dur, _ in d["notes"])
            results.append({
                "id": s["id"], "title": s["title"], "author": s["author"],
                "bpm": s["bpm"], "notes": len(pitches),
                "pitch_min": min(pitches), "pitch_max": max(pitches),
                "transpose": d["transpose"],
                "cover_raw": round(coverage(pitches), 3),
                "cover_shift": round(coverage(pitches, d["transpose"]), 3),
                "cover_fold": round(fold_after_fold(pitches), 3),
                "beats": round(beats, 2),
                "seconds": round(beats * 60 / (s["bpm"] or 120), 1),
                "tempo_events": len(d["tempos"]),
            })
        except Exception as e:
            failed.append((s["id"], s.get("title", ""), f"{type(e).__name__}: {e}"))
        if i % 50 == 0:
            print(f"  {i}/{len(songs)} …", flush=True)

    json.dump(results, open(os.path.join(WORK, "scan.json"), "w", encoding="utf-8"),
              ensure_ascii=False, indent=1)

    print(f"\n成功 {len(results)}，失败 {len(failed)}")
    for f in failed[:10]:
        print("  失败:", f)

    def bucket(r):
        if r["cover_raw"] >= 0.98:
            return "A 原调可吹"
        if r["cover_shift"] >= 0.98:
            return "B 移调后可吹"
        if r["cover_fold"] >= 0.98:
            return "C 需八度折叠"
        return "D 音域不足"

    from collections import Counter
    c = Counter(bucket(r) for r in results)
    print("\n可吹性分布：")
    for k in sorted(c):
        print(f"  {k}: {c[k]}")

    print("\nA 类中 音数 100–900、时长 30–180s 的（适合做内置曲库）：")
    cand = [r for r in results if bucket(r).startswith("A")
            and 100 <= r["notes"] <= 900 and 30 <= r["seconds"] <= 180]
    cand.sort(key=lambda r: -r["notes"])
    print("  数量:", len(cand))
    for r in cand[:25]:
        print(f'  {r["notes"]:4d}音 {r["bpm"]:5.1f}BPM {r["seconds"]:5.1f}s tr={r["transpose"]:+d}  {r["title"][:44]}  / {r["author"][:18]}')


if __name__ == "__main__":
    main()
