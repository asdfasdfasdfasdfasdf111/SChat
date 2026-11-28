# -*- coding: utf-8 -*-
"""SChat 宣传片 —— 微软那片 1:1 复刻（第二版）
要点（对着参考片逐帧改的）：
  · 入场很克制：180ms，scale 0.97→1.0，纯 easeOut，**没有回弹**（弹跳是 banned）
  · 节奏紧：同一个镜头里词间隔 140ms，不再留大片空白
  · 不重叠：每页自动竖排，新词接在上一行下方，按实测字高累加
  · 页与页之间硬切；一页留 4~5 秒
"""
import os, subprocess
from PIL import Image, ImageDraw, ImageFont

W, H = 1280, 720
BG = (9, 127, 219); FG = (255,255,255); DIM = (176, 210, 240)
FONT = "/System/Library/Fonts/Hiragino Sans GB.ttc"
def f(sz): return ImageFont.truetype(FONT, sz, index=2)

def ease_out(t): return 1 - (1 - t) ** 3      # 只用减速，不倒冲

# ---------------- 场景定义 ----------------
# 每个场景：起点 x,y，逐行竖排；行 = (文字, 字号, 颜色, 相对上一行的额外间距)
SCENES = []
def scene(dur, x, y, lines, img=None, img_at=None):
    SCENES.append(dict(dur=dur, x=x, y=y, lines=lines, img=img, img_at=img_at))

GAP = 10
scene(5.6, 68, 60, [
    ("最轻的聊天软件", 42, FG, 0),
    ("轻到", 44, FG, 6),
    ("不像话。", 260, FG, 10),
])
scene(4.8, 60, 96, [
    ("2 MB", 300, FG, 0),
    ("本来就长这么大。", 44, FG, 14),
    ("别人装 2000 MB。", 26, DIM, 8),
])
scene(5.6, 68, 56, [
    ("Windows Phone", 44, FG, 0),
    ("那套界面，", 44, FG, 6),
    ("一直是这个样子。", 44, FG, 6),
    ("WP7 · WP8 · WP10 观感一致", 24, DIM, 12),
], img="shots/02-android-list.png", img_at=(848, 36, 380))
scene(5.0, 68, 74, [
    ("没有广告。", 58, FG, 0),
    ("没有推荐。", 58, FG, 6),
    ("没有小程序。", 58, FG, 6),
    ("只有聊天。", 150, FG, 12),
])
scene(5.2, 68, 62, [
    ("群，该有的都有。", 52, FG, 0),
    ("改名 · 公告 · 加人 · 踢人", 24, DIM, 12),
    ("管理员 · 转让 · 解散 · 全员禁言", 24, DIM, 6),
], img="shots/03-group.png", img_at=(848, 36, 380))
scene(4.8, 68, 84, [
    ("文件就还是文件。", 52, FG, 0),
    ("不压图，不转码。", 34, FG, 10),
    ("同一个 WiFi，点对点直传，", 26, DIM, 14),
    ("连服务器都不经过。", 26, DIM, 6),
])
scene(4.6, 68, 62, [
    ("论坛就在里面。", 52, FG, 0),
    ("不用跳浏览器。", 28, DIM, 10),
], img="shots/04-forum.png", img_at=(848, 36, 380))
scene(4.4, 68, 62, [
    ("发出去，就知道读了。", 46, FG, 0),
    ("已读回执，一条一条亮。", 26, DIM, 10),
], img="shots/05-read.png", img_at=(848, 36, 380))
scene(5.2, 68, 84, [
    ("缺什么，", 56, FG, 0),
    ("它自己补。", 56, FG, 6),
    ("运行库缺了，装的时候一起下好。", 28, DIM, 14),
    ("不让你先去装框架。", 28, DIM, 6),
    ("也不经过商店。", 104, FG, 12),
])
scene(5.0, 72, 250, [
    ("SChat", 200, FG, 0),
    ("swim111 出品", 32, DIM, 16),
    ("Windows Phone · 安卓 · Windows 7", 24, DIM, 8),
])

STAGGER = 0.14        # 同页词间隔
DUR_IN  = 0.18        # 入场时长
cache = {}

def text_sprite(text, sz, col):
    key = ("t", text, sz, col)
    if key in cache: return cache[key]
    font = f(sz)
    bb = font.getbbox(text)
    im = Image.new("RGBA", (bb[2] + 10, bb[3] + 10), (0,0,0,0))
    ImageDraw.Draw(im).text((5 - bb[0], 5 - bb[1]), text, font=font, fill=col)
    cache[key] = im
    return im

def img_sprite(path, w):
    key = ("i", path, w)
    if key in cache: return cache[key]
    im = Image.open(path).convert("RGBA")
    im = im.resize((w, int(im.height * w / im.width)), Image.LANCZOS)
    cache[key] = im
    return im

# 预排版：算好每行的 y，避免重叠
LAYOUT = []
for sc in SCENES:
    rows, y = [], sc["y"]
    for text, sz, col, gap in sc["lines"]:
        sp = text_sprite(text, sz, col)
        rows.append((sp, sc["x"], y))
        y += sp.height + gap
    LAYOUT.append(rows)

def render(t):
    canvas = Image.new("RGB", (W, H), BG)
    acc = 0.0
    for i, sc in enumerate(SCENES):
        t0, t1 = acc, acc + sc["dur"]
        acc = t1
        if not (t0 <= t < t1): continue
        lt = t - t0
        for j, (sp, x, y) in enumerate(LAYOUT[i]):
            start = 0.10 + j * STAGGER
            if lt < start: continue
            p = min(1.0, (lt - start) / DUR_IN)
            s = 0.97 + 0.03 * ease_out(p)          # 极轻的放大，没有回弹
            spr = sp
            if s < 0.999:
                spr = sp.resize((max(1,int(sp.width*s)), max(1,int(sp.height*s))), Image.LANCZOS)
            canvas.paste(spr, (x, y), spr)
        if sc["img"] and lt >= 0.25:
            sp = img_sprite(sc["img"], sc["img_at"][2])
            p = min(1.0, (lt - 0.25) / 0.26)
            s = 0.985 + 0.015 * ease_out(p)
            spr = sp.resize((max(1,int(sp.width*s)), max(1,int(sp.height*s))), Image.LANCZOS)
            canvas.paste(spr, (sc["img_at"][0], sc["img_at"][1]), spr)
        return canvas
    return canvas

FPS = 30
TOTAL = round(sum(s["dur"] for s in SCENES), 2)
if __name__ == "__main__":
    out = "/tmp/vid/SChat-宣传片.mp4"
    cmd = ["ffmpeg","-y","-f","rawvideo","-pix_fmt","rgb24","-s",f"{W}x{H}","-r",str(FPS),"-i","-",
           "-c:v","libx264","-pix_fmt","yuv420p","-crf","18","-preset","medium", out]
    p = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    n = int(TOTAL * FPS)
    for i in range(n):
        p.stdin.write(render(i / FPS).tobytes())
        if i % 300 == 0: print(f"  {i}/{n}", flush=True)
    p.stdin.close(); p.wait()
    print("done", out, os.path.getsize(out), "字节, 总 %s 秒" % TOTAL)
