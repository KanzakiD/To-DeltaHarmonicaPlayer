"""生成 docs/images/ui.png —— 界面截图 + 区域标注。

坐标不靠人数像素：脚本调用程序自带的 `--dump-layout`，直接拿六个面板在客户区里的矩形，内缩 8px 画框。
面板尺寸一改，重跑就自动对齐。

用法（仓库根目录）：
    # 1) 先用 DWM 合成结果截图（不需要窗口在前台，也不会把标题栏叠进客户区）
    src/DeltaHarmonica/bin/Debug/net10.0-windows/DeltaHarmonica.exe --shot-dwm docs/images/ui_raw.png
    # 2) 生成标注图
    python tools/_gen_ui.py

为什么用 --shot-dwm：
    --shot（DrawToBitmap）会把非客户区那层再画进客户区，顶部出现灰底和半截图标；
    --shot-real（CopyFromScreen）要求窗口真在前台，这个环境浏览器/微信经常抢焦点，抓到的就是别人。
    PrintWindow + PW_RENDERFULLCONTENT 两个问题都没有。
"""
import os
import subprocess
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "docs" / "images" / "ui_raw.png"
OUT = ROOT / "docs" / "images" / "ui.png"
EXE = Path(os.environ.get(
    "TDHP_EXE", ROOT / "src/DeltaHarmonica/bin/Debug/net10.0-windows/DeltaHarmonica.exe"))

MSYHB = "C:/Windows/Fonts/msyhbd.ttc"

# 拿不到 --dump-layout 时的兜底值（1260×800、无系统标题栏）
FALLBACK = {
    "library": (0, 58, 306, 742),
    "header": (306, 58, 610, 84),
    "roll": (306, 142, 610, 458),
    "transport": (306, 600, 610, 104),
    "right": (916, 58, 344, 742),
    "log": (306, 704, 593, 96),
}

ORDER = ["library", "header", "roll", "transport", "right", "log"]
INSET = 8
ACCENT = (255, 122, 61)
RADIUS = 13

def f(size):
    return ImageFont.truetype(MSYHB, size)

def layout_regions():
    try:
        result = subprocess.run([str(EXE), "--dump-layout"], capture_output=True,
                                text=True, timeout=60)
    except (OSError, subprocess.SubprocessError):
        return None

    rects = {}
    for line in result.stdout.splitlines():
        parts = line.split()
        if len(parts) == 5 and parts[0] in FALLBACK:
            rects[parts[0]] = tuple(int(v) for v in parts[1:])
    return rects if len(rects) == len(FALLBACK) else None

rects = layout_regions()
if rects is None:
    print("!! 取不到 --dump-layout（exe 不存在或运行失败），使用脚本里的兜底坐标")
    rects = FALLBACK

base = Image.open(SRC).convert("RGBA")
W, H = base.size

overlay = Image.new("RGBA", (W, H), (0, 0, 0, 0))
d = ImageDraw.Draw(overlay)
font = f(17)

def inset_box(rect):
    x, y, w, h = rect
    return x + INSET, y + INSET, x + w - INSET, y + h - INSET

def badge_point(name, box):
    """每块面板挑一个不压字的位置：左上角多半是标题或按钮，只有谱面那块是空的。"""
    left, top, right, bottom = box
    return {
        "library": (right - 24, bottom - 24),
        "header": (right - 28, top + 22),
        "roll": (left + 22, top + 22),
        "transport": (right - 28, bottom - 24),
        "right": (right - 26, top + 16),
        "log": (right - 26, bottom - 20),
    }[name]

for index, name in enumerate(ORDER, start=1):
    box = inset_box(rects[name])
    d.rounded_rectangle(box, radius=10, outline=ACCENT + (225,), width=3)

    cx, cy = badge_point(name, box)
    d.ellipse([cx - RADIUS, cy - RADIUS, cx + RADIUS, cy + RADIUS], fill=ACCENT + (255,),
              outline=(255, 255, 255, 240), width=2)
    label = str(index)
    tw, th = d.textbbox((0, 0), label, font=font)[2:]
    d.text((cx - tw / 2, cy - th / 2 - 3), label, font=font, fill=(255, 255, 255, 255))

out = Image.alpha_composite(base, overlay).convert("RGB")
out.save(OUT, "PNG", optimize=True)
print(f"{OUT.relative_to(ROOT)}  {out.width}×{out.height}")
for index, name in enumerate(ORDER, start=1):
    print(f"  {index} {name}: {rects[name]}")
