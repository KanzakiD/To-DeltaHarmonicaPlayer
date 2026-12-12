"""把审定过的带轨道谱面写入内置曲谱目录。

清单是人工审过的，不依赖自动配对：自动配对会把"Undertale 主题曲"和
"Undertale Battle Against A True Hero"当成同一首，直接替换会丢掉后者。

用法：python gti_apply.py <report.csv> <目标scores目录>
"""
import csv
import json
import os
import shutil
import sys

ROOT = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, ROOT)
from gti_convert import convert  # noqa: E402
from gti_import import SRC, load_library, match, safe_name  # noqa: E402

# 新谱音数明显更多 / 原谱是片段，用新谱替换原文件
FORCE_REPLACE = {
    "Scarborough Fair", "call of silence", "see you again", "爱错", "稻香",
    "花海", "起风了", "青花瓷", "黑人抬棺",
}
# 同名但不是同一首曲，按新增处理，不能删原文件
FORCE_NEW = {"Undertale"}
# 新谱音数不占优，保留原版
FORCE_KEEP = {
    "Faded", "bad apple", "兰亭序", "千本樱", "圣诞快乐，劳伦斯先生", "奇迹再现",
    "巴拉巴拉小魔仙", "恋爱循环", "戒烟", "朋友的酒", "未闻花名",
    "杀死那个石家庄人", "梦中的婚礼", "水手", "野蜂飞舞", "魔女之旅OP", "鸟之诗",
}


def main():
    report, dest = sys.argv[1], sys.argv[2]
    rows = list(csv.DictReader(open(report, encoding="utf-8-sig")))
    lib = load_library(dest, os.path.join(ROOT, "work", "manifest.json"))

    # 标题 → json 路径
    by_title = {}
    for f in os.listdir(SRC):
        if f.endswith(".json"):
            d = json.load(open(os.path.join(SRC, f), encoding="utf-8-sig"))
            by_title[d.get("title") or os.path.splitext(f)[0]] = os.path.join(SRC, f)

    replaced, added, kept, skipped = [], [], [], []
    for r in rows:
        title = r["title"]
        if int(r["notes"]) < 100:
            skipped.append(title)
            continue
        if title in FORCE_KEEP:
            kept.append(title)
            continue
        src = by_title.get(title)
        if not src:
            skipped.append(title + "（找不到源文件）")
            continue
        text, st = convert(src)

        if title in FORCE_REPLACE:
            hit = match(title, lib)
            if hit:
                old = os.path.join(dest, hit["file"])
                if os.path.exists(old):
                    os.remove(old)
                    replaced.append(f"{hit['file']} → {title}.txt")
        name = safe_name(title, set())
        path = os.path.join(dest, f"{name}.txt")
        open(path, "w", encoding="utf-8", newline="\r\n").write(text)
        added.append(f"{name}.txt  {st['notes']}音 {st['seconds']:.0f}s")

    print(f"替换 {len(replaced)} 首：")
    for x in replaced: print("   ", x)
    print(f"写入 {len(added)} 首，保留原版 {len(kept)} 首，跳过 {len(skipped)} 首")
    print("曲库总数:", len([f for f in os.listdir(dest) if f.endswith(".txt")]))


if __name__ == "__main__":
    main()
