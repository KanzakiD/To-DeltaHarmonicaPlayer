"""生成 docs/images/flow.png —— 曲谱到试听/演奏的链路图。"""
from PIL import Image, ImageDraw, ImageFont

W, H = 1240, 620
BG = (247, 249, 251)
INK = (26, 32, 40)
DIM = (108, 120, 132)
CARD = (255, 255, 255)
LINE = (216, 224, 232)
BLUE = (44, 106, 168)
GREEN = (62, 143, 108)
ORANGE = (206, 118, 44)

MSYH = "C:/Windows/Fonts/msyh.ttc"
MSYHB = "C:/Windows/Fonts/msyhbd.ttc"

def f(size, bold=False):
    return ImageFont.truetype(MSYHB if bold else MSYH, size)

img = Image.new("RGB", (W, H), BG)
d = ImageDraw.Draw(img)

def center(text, cx, y, font, fill=INK):
    b = d.textbbox((0, 0), text, font=font)
    d.text((cx - (b[2] - b[0]) / 2, y), text, font=font, fill=fill)

def arrow(x0, y0, x1, y1, col=(150, 162, 174), w=2):
    d.line([x0, y0, x1, y1], fill=col, width=w)
    # 箭头头部
    import math
    ang = math.atan2(y1 - y0, x1 - x0)
    L, S = 11, 6
    p1 = (x1 - L * math.cos(ang) + S * math.sin(ang), y1 - L * math.sin(ang) - S * math.cos(ang))
    p2 = (x1 - L * math.cos(ang) - S * math.sin(ang), y1 - L * math.sin(ang) + S * math.cos(ang))
    d.polygon([(x1, y1), p1, p2], fill=col)

d.text((48, 32), "从曲谱到声音：一份时间轴，两种输出", font=f(30, True), fill=INK)
d.text((48, 78), "试听和游戏演奏走的是同一份「按键时刻表」，所以你在软件里听到的节奏，就是游戏里会吹出来的节奏。",
       font=f(14), fill=DIM)

# ── 第一行：三个处理阶段 ──────────────────────────────
boxes = [
    (70, "曲谱输入", ["MIDI 文件（Format 0/1）", "文本谱：简谱 / 按键谱"], BLUE),
    (430, "音阶与指法", ["每个音 → 哪个键 + 哪些修饰键", "超音域先折叠八度"], BLUE),
    (790, "时间轴", ["按下时刻 / 保持时长 / 松开时刻", "含音间隔与最短按住时长"], BLUE),
]
BW, BH, BY = 300, 132, 150
for x, title, lines, col in boxes:
    d.rounded_rectangle([x, BY, x + BW, BY + BH], radius=14, fill=CARD, outline=LINE, width=1)
    d.rectangle([x, BY, x + 5, BY + BH], fill=col)
    d.text((x + 22, BY + 16), title, font=f(19, True), fill=INK)
    for i, ln in enumerate(lines):
        d.text((x + 22, BY + 54 + i * 26), ln, font=f(13), fill=DIM)

arrow(370, BY + BH / 2, 428, BY + BH / 2)
arrow(730, BY + BH / 2, 788, BY + BH / 2)

# ── 分叉 ───────────────────────────────────────────────
forkY = BY + BH
splitX = 940
d.line([splitX, forkY, splitX, forkY + 40], fill=(150, 162, 174), width=2)
d.line([330, forkY + 40, 940, forkY + 40], fill=(150, 162, 174), width=2)
d.line([330, forkY + 40, 330, forkY + 78], fill=(150, 162, 174), width=2)
arrow(330, forkY + 40, 330, forkY + 80)
arrow(940, forkY + 40, 940, forkY + 80)

d.text((splitX + 14, forkY + 20), "同一份", font=f(12), fill=DIM)

# ── 第二行：两个出口 ──────────────────────────────────
outs = [
    (180, "试听", GREEN, ["按时间轴播放内嵌口琴采样", "真实口琴单音，逐音校准循环", "直接送到声卡，边听边调"]),
    (790, "游戏演奏", ORANGE, ["按同一时刻发送键盘/鼠标事件", "先松键 → 换修饰键 → 按新键", "结束/停止时松开所有按下的键"]),
]
OW, OH, OY = 300, 140, forkY + 80
for x, title, col, lines in outs:
    d.rounded_rectangle([x, OY, x + OW, OY + OH], radius=14, fill=CARD, outline=LINE, width=1)
    d.rectangle([x, OY, x + 5, OY + OH], fill=col)
    d.text((x + 22, OY + 14), title, font=f(19, True), fill=col)
    for i, ln in enumerate(lines):
        d.text((x + 22, OY + 50 + i * 25), ln, font=f(12.5), fill=DIM)

# ── 底部结论 ──────────────────────────────────────────
d.rounded_rectangle([70, 520, 1170, 578], radius=12, fill=(238, 244, 250), outline=(206, 222, 236), width=1)
d.text((94, 538), "试听与游戏演奏共用同一份时刻表；试听音色为真实口琴单音循环采样。",
       font=f(15, True), fill=(38, 84, 140))

img.save("docs/images/flow.png", quality=95)
print("flow.png", img.size)
