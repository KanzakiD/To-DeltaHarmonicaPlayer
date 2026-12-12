# -*- coding: utf-8 -*-
"""生成程序图标。

输入：tools/logo/source.svg（矢量源）+ tools/logo/master-512.png（按源文件 1:1 渲染的 512 母版）。
输出：
  src/DeltaHarmonica/Resources/app.ico   多帧图标（16/20/24 简化版，32 起完整版）
  src/DeltaHarmonica/Resources/app.png   256 像素，界面标题用
  docs/images/logo.png                   256 像素，README 顶图

为什么分两套图形：
  完整版含音孔缝、底部横线、细符尾，缩到 16/24 像素后互相挤压，糊成一块深色。
  简化版去掉这些细节、加粗环与 T，小尺寸下仍能看出"环里有音符"。
  32 像素起细节能分辨，用完整版。

重跑方式（改了 source.svg 之后必须先重新渲染母版）：
  python tools/_gen_icon.py
渲染母版用无头 Chromium：
  msedge --headless --screenshot=master-512.png --window-size=512,512 <把 svg 内联进 html>
"""
from io import BytesIO
from pathlib import Path
import struct

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
MASTER = ROOT / "tools" / "logo" / "master-512.png"

BG = (232, 230, 223, 255)   # #E8E6DF
FG = (37, 45, 49, 255)      # #252D31

SIMPLE_SIZES = [16, 20, 24]                 # 用简化版
FULL_SIZES = [32, 48, 64, 128, 256]         # 用完整版
PNG_FRAME_MIN = 128                         # 128 起帧体用 PNG，其余用 BMP，兼容老壳


def _supersampled(draw_fn, out_size, ss=16):
    """在一块 ss 倍画布上画完再降采样，等价于矢量渲染的抗锯齿。"""
    big = Image.new("RGBA", (out_size * ss, out_size * ss), (0, 0, 0, 0))
    draw_fn(ImageDraw.Draw(big), out_size * ss)
    return big.resize((out_size, out_size), Image.LANCZOS)


def _draw_simple(d, S):
    """简化版：圆角底 + 粗环 + T 和符干，去音孔缝、去底线。"""
    def sc(v):
        return v / 512.0 * S

    d.rounded_rectangle([0, 0, S - 1, S - 1], radius=sc(112), fill=BG)
    cx = cy = S / 2
    d.ellipse([cx - sc(138), cy - sc(138), cx + sc(138), cy + sc(138)], fill=FG)
    d.ellipse([cx - sc(80), cy - sc(80), cx + sc(80), cy + sc(80)], fill=BG)
    d.rounded_rectangle([sc(196), sc(186), sc(316), sc(220)], radius=sc(9), fill=FG)
    d.rounded_rectangle([sc(239), sc(206), sc(273), sc(302)], radius=sc(9), fill=FG)


def build_frames():
    master = Image.open(MASTER).convert("RGBA")
    if master.size != (512, 512):
        master = master.resize((512, 512), Image.LANCZOS)
    frames = []
    for size in SIMPLE_SIZES:
        frames.append((size, _supersampled(_draw_simple, size)))
    for size in FULL_SIZES:
        frames.append((size, master.resize((size, size), Image.LANCZOS)))
    return frames


def _bmp_frame(img):
    """32 位 BMP 帧：信息头 + 自下而上的 BGRA + 1 位透明掩码。"""
    w, h = img.size
    px = img.load()
    body = bytearray()
    for y in range(h - 1, -1, -1):
        for x in range(w):
            r, g, b, a = px[x, y]
            body += bytes((b, g, r, a))
    stride = ((w + 31) // 32) * 4
    mask = bytearray(stride * h)
    for y in range(h):
        row = (h - 1 - y) * stride
        for x in range(w):
            if px[x, y][3] < 128:
                mask[row + x // 8] |= 0x80 >> (x % 8)
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(body), 0, 0, 0, 0)
    return header + bytes(body) + bytes(mask)


def write_ico(path, frames):
    payloads = []
    for size, img in frames:
        if size >= PNG_FRAME_MIN:
            buf = BytesIO()
            img.save(buf, "PNG", optimize=True)
            payloads.append((size, buf.getvalue()))
        else:
            payloads.append((size, _bmp_frame(img)))
    out = bytearray(struct.pack("<HHH", 0, 1, len(payloads)))
    offset = 6 + 16 * len(payloads)
    for size, data in payloads:
        dim = 0 if size >= 256 else size
        out += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    for _, data in payloads:
        out += data
    Path(path).write_bytes(bytes(out))


def main():
    frames = build_frames()
    ico = ROOT / "src" / "DeltaHarmonica" / "Resources" / "app.ico"
    write_ico(ico, frames)

    big = dict(frames)[256]
    big.save(ROOT / "src" / "DeltaHarmonica" / "Resources" / "app.png", "PNG", optimize=True)
    (ROOT / "docs" / "images").mkdir(parents=True, exist_ok=True)
    big.save(ROOT / "docs" / "images" / "logo.png", "PNG", optimize=True)

    print("app.ico   ", ico.stat().st_size, "bytes,", len(frames), "frames",
          [s for s, _ in frames])
    print("app.png   ", (ROOT / "src/DeltaHarmonica/Resources/app.png").stat().st_size, "bytes")
    print("logo.png  ", (ROOT / "docs/images/logo.png").stat().st_size, "bytes")


if __name__ == "__main__":
    main()
