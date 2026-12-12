"""生成 docs/images/ui.png —— 界面截图 + 区域标注。

坐标基于 1260x800 的界面截图（无系统标题栏，窗口外框即客户区）。
改了 MainForm 布局后：先用 --shot-real 重新截图并覆盖 docs/images/ui_raw.png，
再跑本脚本，然后人工核对框位与徽章位置。

为什么不用 --shot：窗口没有系统标题栏后，DrawToBitmap 会把标题栏那层也画进客户区，
顶部会出现一层灰底和半截图标。真实抓屏（--shot-real）才和用户看到的一致。

用法（在仓库根目录）：
    python tools/_gen_ui.py
"""
from PIL import Image, ImageDraw, ImageFont

SRC = "docs/images/ui_raw.png"
OUT = "docs/images/ui.png"

MSYHB = "C:/Windows/Fonts/msyhbd.ttc"

def f(size):
    return ImageFont.truetype(MSYHB, size)

base = Image.open(SRC).convert("RGBA")
W, H = base.size

overlay = Image.new("RGBA", (W, H), (0, 0, 0, 0))
d = ImageDraw.Draw(overlay)

ACCENT = (255, 122, 61)
R = 13

# (编号, 区域框, 徽章中心) —— 徽章位置是人工对准的，避开文字与按钮
regions = [
    (1, (16, 69, 288, 703), (142, 81)),
    (2, (298, 55, 938, 109), (892, 69)),
    (3, (260, 141, 938, 541), (276, 161)),
    (4, (260, 587, 938, 689), (276, 601)),
    (5, (944, 99, 1254, 669), (1232, 655)),
    (6, (260, 693, 938, 769), (912, 709)),
]

for num, (x0, y0, x1, y1), (cx, cy) in regions:
    d.rounded_rectangle([x0, y0, x1, y1], radius=10, outline=ACCENT + (225,), width=3)
    d.ellipse([cx - R, cy - R, cx + R, cy + R], fill=(230, 78, 40, 255),
              outline=(255, 255, 255, 240), width=2)
    b = d.textbbox((0, 0), str(num), font=f(15))
    d.text((cx - (b[2] - b[0]) / 2, cy - (b[3] - b[1]) / 2 - 4), str(num),
           font=f(15), fill=(255, 255, 255, 255))

out = Image.alpha_composite(base, overlay).convert("RGB")
out.save(OUT, quality=95)
print("ui.png", out.size)
