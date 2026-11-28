# -*- coding: utf-8 -*-
"""SChat 宣传片 1:1 复刻（参照 Windows 10 那片）：
蓝底 #097FDB、词逐个累积、每个词「放大 + 微下落」入场、前面的词留着、配图位移缩放。
纯 Python 逐帧渲染 + ffmpeg 编码，1280x720 @30fps。"""
import os, math, subprocess, sys
from PIL import Image, ImageDraw, ImageFont

W, H = 1280, 720
BG = (9, 127, 219)
FG = (255, 255, 255)
DIM = (168, 205, 238)
FONT = "/System/Library/Fonts/Hiragino Sans GB.ttc"
def f(sz, w6=True): return ImageFont.truetype(FONT, sz, index=2 if w6 else 0)

def ease_out(t):            # 减速
    return 1 - (1 - t) ** 3
def ease_back(t):           # 轻微过冲，像放大到位
    c = 1.70158
    return 1 + (c + 1) * (t - 1) ** 3 + c * (t - 1) ** 2

# ---------------- 时间轴 ----------------
# 每个元素：kind=text/img, 出现时刻 t0, 显示到 t1(可 None=直到页结束), 目标 x,y, 字号/宽度
# 入场：400ms 内 scale 0.72->1.0 + y 偏移 -26px -> 0
SCENES = []          # [(起, 止, [元素])]

def add(t0, t1, items): SCENES.append((t0, t1, items))

# 1 开场：小字标题 + 巨字
add(0.0, 6.4, [
    dict(kind="t", t=0.15, x=70, y=52,  sz=44, s="最轻的聊天软件", col=FG),
    dict(kind="t", t=0.75, x=64, y=104, sz=52, s="轻到", col=FG),
    dict(kind="t", t=1.35, x=52, y=150, sz=300, s="不像话。", col=FG),
])
# 2 数字
add(6.4, 12.2, [
    dict(kind="t", t=6.55, x=56, y=90, sz=340, s="2 MB", col=FG),
    dict(kind="t", t=7.35, x=70, y=470, sz=52, s="本来就长这么大。", col=FG),
    dict(kind="t", t=8.15, x=70, y=534, sz=30, s="别人装 2000 MB。", col=DIM),
])
# 3 Windows Phone + 手机截图
add(12.2, 19.4, [
    dict(kind="t", t=12.35, x=64, y=64,  sz=52, s="Windows Phone", col=FG),
    dict(kind="t", t=12.85, x=64, y=118, sz=52, s="那套界面，", col=FG),
    dict(kind="t", t=13.35, x=64, y=172, sz=52, s="一直是这个样子。", col=FG),
    dict(kind="t", t=14.0,  x=64, y=300, sz=34, s="WP7 · WP8 · WP10 观感一致", col=DIM),
    dict(kind="i", t=13.6,  x=830, y=46, w=390, s="shots/02-android-list.png"),
])
# 4 三否 + 大字
add(19.4, 26.2, [
    dict(kind="t", t=19.55, x=64, y=76,  sz=72, s="没有广告。", col=FG),
    dict(kind="t", t=19.95, x=64, y=146, sz=72, s="没有推荐。", col=FG),
    dict(kind="t", t=20.35, x=64, y=216, sz=72, s="没有小程序。", col=FG),
    dict(kind="t", t=20.95, x=54, y=300, sz=210, s="只有聊天。", col=FG),
])
# 5 群 + 群聊截图
add(26.2, 33.0, [
    dict(kind="t", t=26.35, x=64, y=70, sz=64, s="群，该有的都有。", col=FG),
    dict(kind="t", t=26.95, x=64, y=150, sz=34, s="改名 · 公告 · 加人 · 踢人", col=DIM),
    dict(kind="t", t=27.15, x=64, y=186, sz=34, s="管理员 · 转让 · 解散 · 全员禁言", col=DIM),
    dict(kind="i", t=27.1,  x=830, y=46, w=390, s="shots/03-group.png"),
])
# 6 文件
add(33.0, 39.6, [
    dict(kind="t", t=33.15, x=64, y=96,  sz=66, s="文件就还是文件。", col=FG),
    dict(kind="t", t=33.75, x=64, y=168, sz=44, s="不压图，不转码。", col=FG),
    dict(kind="t", t=34.55, x=64, y=270, sz=32, s="同一个 WiFi，点对点直传，", col=DIM),
    dict(kind="t", t=34.85, x=64, y=308, sz=32, s="连服务器都不经过。", col=DIM),
])
# 7 论坛
add(39.6, 46.0, [
    dict(kind="t", t=39.75, x=64, y=72, sz=64, s="论坛就在里面。", col=FG),
    dict(kind="t", t=40.35, x=64, y=144, sz=32, s="不用跳浏览器。", col=DIM),
    dict(kind="i", t=40.1,  x=830, y=46, w=390, s="shots/04-forum.png"),
])
# 8 已读
add(46.0, 51.6, [
    dict(kind="t", t=46.15, x=64, y=72, sz=56, s="发出去，就知道读了。", col=FG),
    dict(kind="t", t=46.75, x=64, y=136, sz=30, s="已读回执，一条一条亮。", col=DIM),
    dict(kind="i", t=46.5,  x=830, y=46, w=390, s="shots/05-read.png"),
])
# 9 自动补框架（安装器自己搞定运行环境）
add(51.6, 58.4, [
    dict(kind="t", t=51.75, x=64, y=84,  sz=56, s="缺什么，", col=FG),
    dict(kind="t", t=52.15, x=64, y=158, sz=56, s="它自己补。", col=FG),
    dict(kind="t", t=52.95, x=64, y=270, sz=30, s="运行库缺了，装的时候一起下好。", col=DIM),
    dict(kind="t", t=53.35, x=64, y=312, sz=30, s="不让你先去装框架。", col=DIM),
    dict(kind="t", t=53.95, x=60, y=400, sz=110, s="也不经过商店。", col=FG),
])

# 10 收尾
add(58.4, 64.0, [
    dict(kind="t", t=58.55, x=68, y=250, sz=220, s="SChat", col=FG),
    dict(kind="t", t=59.3,  x=76, y=430, sz=34, s="swim111 出品", col=DIM),
    dict(kind="t", t=59.75, x=76, y=474, sz=26, s="Windows Phone · 安卓 · Windows 7", col=DIM),
])

DUR_IN, DUR_END = 0.42, 0.28
frame_cache = {}

def word_img(text, sz, col):
    key = (text, sz, col)
    if key in frame_cache: return frame_cache[key]
    font = f(sz)
    bbox = font.getbbox(text)
    w = bbox[2] + 8; h = bbox[3] + 8
    im = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.text((4 - bbox[0], 4 - bbox[1]), text, font=font, fill=col)
    frame_cache[key] = im
    return im

def img_cache(path, target_w):
    key = (path, target_w)
    if key in frame_cache: return frame_cache[key]
    im = Image.open(path).convert("RGBA")
    r = target_w / im.width
    im = im.resize((target_w, int(im.height * r)), Image.LANCZOS)
    frame_cache[key] = im
    return im

def render_frame(t):
    canvas = Image.new("RGB", (W, H), BG)
    for t0, t1, items in SCENES:
        if not (t0 <= t < t1): continue
        for it in items:
            if t < it["t"]: continue
            p = min(1.0, (t - it["t"]) / (DUR_IN if it["t"] + DUR_IN <= t1 else DUR_END))
            s = 0.72 + 0.28 * ease_back(p)
            dy = -26 * (1 - ease_out(p))
            if it["kind"] == "t":
                sprite = word_img(it["s"], it["sz"], it["col"])
            else:
                sprite = img_cache(it["s"], it["w"])
            if abs(s - 1) > 0.002:
                sprite = sprite.resize((max(1, int(sprite.width * s)), max(1, int(sprite.height * s))), Image.LANCZOS)
            canvas.paste(sprite, (int(it["x"]), int(it["y"] + dy)), sprite)
    return canvas

FPS = 30
TOTAL = 64.0
if __name__ == "__main__":
    out = "/tmp/vid/SChat-宣传片.mp4"
    cmd = ["ffmpeg","-y","-f","rawvideo","-pix_fmt","rgb24","-s",f"{W}x{H}","-r",str(FPS),
           "-i","-","-c:v","libx264","-pix_fmt","yuv420p","-crf","18","-preset","medium", out]
    proc = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    n = int(TOTAL * FPS)
    for i in range(n):
        proc.stdin.write(render_frame(i / FPS).tobytes())
        if i % 150 == 0: print(f"  {i}/{n}", flush=True)
    proc.stdin.close(); proc.wait()
    print("done:", out, os.path.getsize(out), "字节")
