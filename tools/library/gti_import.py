"""把带轨道的谱源目录整体转成文本曲谱，并给出与现有曲库的比对结论。

产出：
    <outdir>/*.txt        转换后的曲谱（文件名用标题，冲突自动加序号）
    <outdir>/report.csv   每首的指标与入库建议

比对只按标题归一化匹配，配对结果需要人工复核——不同曲目撞标题是存在的。
"""
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, ROOT)
from batch_gen import clean_title  # noqa: E402
from gti_convert import convert  # noqa: E402

# 谱源目录不写进仓库：运行前设置 TDHP_GTI_SONGS
SRC = os.environ.get("TDHP_GTI_SONGS", "")
if not SRC:
    raise SystemExit("请先设置环境变量 TDHP_GTI_SONGS（带轨道谱面的本地目录）")
MIN_NOTES = 100
MIN_COVER = 0.95
MAX_QERR = 0.30
SEC_LO, SEC_HI = 15, 300


def key(s):
    return re.sub(r"[\s\-_（）()《》【】\[\]·,，.。!！?？:：'’\"“”~～+＋]", "", s).lower()


def load_library(scores_dir, manifest_path):
    """现有曲库：文件名 → (音数, 秒) 仅供参考。"""
    lib = {}
    for f in os.listdir(scores_dir):
        if f.endswith(".txt"):
            lib[key(os.path.splitext(f)[0])] = {"file": f, "notes": None, "secs": None}
    if os.path.exists(manifest_path):
        for m in json.load(open(manifest_path, encoding="utf-8")):
            k = key(os.path.splitext(m["file"])[0])
            if k in lib:
                lib[k]["notes"] = m["out_notes"]
                lib[k]["secs"] = m["seconds"]
    return lib


def match(title, lib):
    k = key(title)
    if not k:
        return None
    if k in lib:
        return lib[k]
    for hk, v in lib.items():
        if len(k) >= 5 and (k in hk or hk in k):
            return v
    return None


def safe_name(title, used):
    base = re.sub(r'[\\/:*?"<>|\r\n\t]', " ", clean_title(title)).strip()
    base = re.sub(r"\s+", " ", base)[:60].rstrip()
    name, i = base, 2
    while name.lower() in used:
        name = f"{base} ({i})"
        i += 1
    used.add(name.lower())
    return name


def main():
    outdir = sys.argv[1]
    os.makedirs(outdir, exist_ok=True)
    scores_dir = os.path.join(ROOT, "..", "..", "src", "DeltaHarmonica", "scores")
    scores_dir = os.path.abspath(scores_dir)
    lib = load_library(scores_dir, os.path.join(ROOT, "work", "manifest.json"))

    used, rows = set(), []
    for f in sorted(os.listdir(SRC)):
        if not f.endswith(".json"):
            continue
        title_default = os.path.splitext(f)[0]
        try:
            text, st = convert(os.path.join(SRC, f))
        except Exception as e:
            rows.append((title_default, 0, 0, 0, 0, 0, f"失败 {type(e).__name__}"))
            continue
        title = json.load(open(os.path.join(SRC, f), encoding="utf-8-sig")).get("title") or title_default
        cover = 1.0 - st["dropped"] / max(1, st["src"])
        ok = (st["notes"] >= MIN_NOTES and cover >= MIN_COVER
              and st["qerr"] <= MAX_QERR and SEC_LO <= st["seconds"] <= SEC_HI)
        hit = match(title, lib)
        verdict = "入库(新)" if ok and not hit else ("不入库" if not ok else "待核对")
        if ok and hit:
            hn, hs = hit["notes"], hit["secs"]
            if hn and hs:
                ratio_n = st["notes"] / hn
                ratio_s = st["seconds"] / hs
                if ratio_n >= 0.7 and 0.6 <= ratio_s <= 1.6:
                    verdict = f"替换 {hit['file'][:28]}"
                elif ratio_n < 0.55:
                    verdict = f"保留原版(GTI 只有 {ratio_n*100:.0f}% 音数)"
                else:
                    verdict = f"待核对 {hit['file'][:28]}"
            else:
                verdict = f"待核对 {hit['file'][:28]}"
        if ok:
            name = safe_name(title, used)
            open(os.path.join(outdir, f"{name}.txt"), "w", encoding="utf-8", newline="\r\n").write(text)
        rows.append((title, st["notes"], st["bpm"], st["qerr"], st["seconds"], cover, verdict))

    with open(os.path.join(outdir, "report.csv"), "w", encoding="utf-8-sig") as fh:
        fh.write("title,notes,bpm,qerr,seconds,cover,verdict\n")
        for r in rows:
            fh.write(",".join(str(x) if not isinstance(x, float) else f"{x:.3f}" for x in r) + "\n")

    ok_rows = [r for r in rows if r[6].startswith(("入库", "替换", "保留"))]
    print(f"共 {len(rows)} 首；合格 {len(ok_rows)} 首")
    from collections import Counter
    c = Counter(r[6].split()[0] for r in rows)
    print("结论分布:", dict(c))
    print(f"\n{'标题':34s} {'音':>4s} {'BPM':>7s} {'误差':>6s} {'秒':>5s} {'可吹':>5s}  结论")
    for r in sorted(rows, key=lambda x: (not x[6].startswith("入库"), -x[1])):
        print(f"{r[0][:32]:34s} {r[1]:4d} {r[2]:7.2f} {r[3]:6.3f} {r[4]:5.0f} {r[5]*100:4.0f}%  {r[6]}")


if __name__ == "__main__":
    main()
