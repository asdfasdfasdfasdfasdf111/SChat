#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
生成传统（legacy）启动图标 PNG。

背景：res/mipmap-anydpi-v26/ic_launcher.xml 是自适应图标，
`-v26` 限定符意味着 API 24/25（Android 7.0 / 7.1）根本解析不到
@mipmap/ic_launcher，启动器只能显示系统默认图标（或空白）。
所以必须额外提供 mipmap-<dpi>/ic_launcher.png 传统位图。

图案和 drawable/ic_launcher_foreground.xml 完全一致（9x9 方块阵列），
底色与 @color/ic_launcher_background (#FFFFFFFF) 一致。

用法： python3 tools/gen-launcher-icons.py
"""
import os
import re
import pathlib
from PIL import Image, ImageDraw

ROOT = pathlib.Path(__file__).resolve().parent.parent
RES = ROOT / "app/src/main/res"
VECTOR = RES / "drawable/ic_launcher_foreground.xml"
COLORS = RES / "values/colors.xml"

# 传统图标的标准尺寸（dp -> px）
DENSITIES = {
    "mdpi": 48,
    "hdpi": 72,
    "xhdpi": 96,
    "xxhdpi": 144,
    "xxxhdpi": 192,
}

SUPERSAMPLE = 4          # 先放大 4 倍画，再缩回去，边缘才干净
ART_FILL = 0.86          # 自适应图标里图案占边长的比例（留出遮罩安全区）
TILE_ART = 0.52          # 传统图标里 S 占边长的比例（外面要留出蓝色外框）
CORNER_RATIO = 0.14      # 圆角半径 / 图标边长

# Adobe 全家桶那种配色：深藏蓝底 + 亮蓝外框 + 亮蓝字母
FRAME_RATIO = 0.055      # 外框线宽 / 图标边长
FRAME_INSET = 0.055      # 外框距边缘 / 图标边长
FRAME_COLOR = (0x31, 0xA8, 0xFF, 0xFF)   # Adobe 蓝


def parse_android_color(h: str) -> tuple:
    """AOSP 的颜色是 #AARRGGBB（alpha 在最前），不是 CSS 的 #RRGGBBAA。
    返回 PIL 要的 (R, G, B, A)。这个顺序搞反会让图案变成 alpha=0x11 的透明色。"""
    h = h.lstrip("#")
    if len(h) == 6:
        h = "FF" + h          # 省略 alpha 时默认不透明
    a, r, g, b = (int(h[i:i + 2], 16) for i in (0, 2, 4, 6))
    return (r, g, b, a)


def read_background_color() -> tuple:
    text = COLORS.read_text(encoding="utf-8")
    m = re.search(r'ic_launcher_background">\s*#([0-9A-Fa-f]{6,8})', text)
    if not m:
        return (255, 255, 255, 255)
    return parse_android_color(m.group(1))


def read_blocks() -> list:
    """从 vector drawable 里读出所有 9x9 方块，返回 (x, y, w, h, fill)。"""
    text = VECTOR.read_text(encoding="utf-8")
    viewport = re.search(r'viewportWidth="([\d.]+)"', text)
    vw = float(viewport.group(1)) if viewport else 108.0

    blocks = []
    for m in re.finditer(r"<path\b[^>]*?/>", text, re.S):
        tag = m.group(0)
        fill_m = re.search(r'android:fillColor="#([0-9A-Fa-f]{6,8})"', tag)
        data_m = re.search(r'android:pathData="([^"]+)"', tag)
        if not (fill_m and data_m):
            continue
        color = parse_android_color(fill_m.group(1))
        # pathData 形如 "M40,22h9v9h-9z M49,22h9v9h-9z ..."
        for sub in data_m.group(1).split("M"):
            sub = sub.strip()
            if not sub:
                continue
            nums = re.findall(r"-?\d+(?:\.\d+)?", sub)
            if len(nums) < 1:
                continue
            x, y = float(nums[0]), float(nums[1])
            # 解析 h / v 相对位移
            pairs = re.findall(r"([hv])(-?\d+(?:\.\d+)?)", sub)
            w = hh = 0.0
            for cmd, val in pairs:
                if cmd == "h" and w == 0:
                    w = float(val)
                elif cmd == "v" and hh == 0:
                    hh = float(val)
            if w and hh:
                blocks.append((x, y, w, hh, color))
    return blocks, vw


def render(size: int, blocks, vw: float, bg: tuple, art_fill: float = ART_FILL,
           frame: bool = False) -> Image.Image:
    S = size * SUPERSAMPLE
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)

    radius = int(round(S * CORNER_RATIO))
    d.rounded_rectangle([0, 0, S - 1, S - 1], radius=radius, fill=bg)

    if frame:
        fw = max(1, int(round(S * FRAME_RATIO)))
        inset = int(round(S * FRAME_INSET))
        d.rounded_rectangle(
            [inset, inset, S - 1 - inset, S - 1 - inset],
            radius=max(1, radius - inset),
            outline=FRAME_COLOR,
            width=fw,
        )

    if not blocks:
        return img.resize((size, size), Image.LANCZOS)

    x0 = min(b[0] for b in blocks)
    y0 = min(b[1] for b in blocks)
    x1 = max(b[0] + b[2] for b in blocks)
    y1 = max(b[1] + b[3] for b in blocks)

    # 图案包围盒按 art_fill 缩放并居中
    scale = (S * art_fill) / max(x1 - x0, y1 - y0)
    art_w = (x1 - x0) * scale
    art_h = (y1 - y0) * scale
    off_x = (S - art_w) / 2 - x0 * scale
    off_y = (S - art_h) / 2 - y0 * scale

    for bx, by, bw, bh, color in blocks:
        d.rectangle(
            [
                off_x + bx * scale,
                off_y + by * scale,
                off_x + (bx + bw) * scale - 1,
                off_y + (by + bh) * scale - 1,
            ],
            fill=color,
        )

    return img.resize((size, size), Image.LANCZOS)


def main() -> int:
    bg = read_background_color()
    blocks, vw = read_blocks()
    if not blocks:
        print("!! 没能从 vector 里解析出方块，图标会是纯底色")
    else:
        print(f"解析到 {len(blocks)} 个方块，viewport={vw}，底色={bg}")

    for dpi, size in DENSITIES.items():
        out_dir = RES / f"mipmap-{dpi}"
        out_dir.mkdir(parents=True, exist_ok=True)
        img = render(size, blocks, vw, bg, art_fill=TILE_ART, frame=True)
        out = out_dir / "ic_launcher.png"
        img.save(out, "PNG", optimize=True)
        print(f"  {out.relative_to(ROOT)}  {size}x{size}  {out.stat().st_size} B")

    # round 图标：系统在 API 25+ 会优先用 android:roundIcon
    for dpi, size in DENSITIES.items():
        out_dir = RES / f"mipmap-{dpi}"
        img = render(size, blocks, vw, bg, art_fill=TILE_ART, frame=True)
        out = out_dir / "ic_launcher_round.png"
        img.save(out, "PNG", optimize=True)
    print("  + ic_launcher_round.png（同尺寸一套）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
