# -*- coding: utf-8 -*-
"""SChat 宣传片 —— 卡点快剪版，实机交互套进手机样机。
版式：大字卡（词逐个落）+ 手机样机里播放真实操作录屏（像是真的在点）+ 结尾二维码。
1920x1080 30fps。"""
import os, subprocess, math, glob
from PIL import Image, ImageDraw, ImageFont, ImageFilter
import qrcode

W, H = 1920, 1080
BG = (9, 127, 219); FG = (255,255,255); DIM = (176,210,240)
FONT = "/System/Library/Fonts/Hiragino Sans GB.ttc"
def f(sz): return ImageFont.truetype(FONT, sz, index=2)
def ease_out(t): return 1-(1-t)**3

REC = sorted(glob.glob("rec/*.png"))
SCR_H = 880
SCR_W = int(SCR_H * 720 / 1560)
BEZEL, RAD = 16, 52
BODY_W, BODY_H = SCR_W + BEZEL*2, SCR_H + BEZEL*2

def rounded_mask(w, h, r):
    m = Image.new("L", (w, h), 0)
    ImageDraw.Draw(m).rounded_rectangle([0,0,w-1,h-1], radius=r, fill=255)
    return m

SCREEN_MASK = rounded_mask(SCR_W, SCR_H, RAD-BEZEL)
BODY_MASK = rounded_mask(BODY_W, BODY_H, RAD)

def phone_frame(rec_idx, dy=0, scale=1.0):
    """把录屏的一帧套进手机样机里，返回 RGBA 图。"""
    src = Image.open(REC[min(rec_idx, len(REC)-1)]).convert("RGB").resize((SCR_W, SCR_H), Image.LANCZOS)
    screen = Image.new("RGBA", (SCR_W, SCR_H), (0,0,0,0))
    screen.paste(src, (0,0))
    screen.putalpha(SCREEN_MASK)
    body = Image.new("RGBA", (BODY_W, BODY_H), (0,0,0,0))
    d = ImageDraw.Draw(body)
    d.rounded_rectangle([0,0,BODY_W-1,BODY_H-1], radius=RAD, fill=(14,14,16,255))
    d.rounded_rectangle([0,0,BODY_W-1,BODY_H-1], radius=RAD, outline=(70,70,76,255), width=3)
    body.paste(screen, (BEZEL, BEZEL), screen)
    # 刘海
    nw, nh = int(SCR_W*0.30), 16
    d.rounded_rectangle([(BODY_W-nw)//2, BEZEL+6, (BODY_W+nw)//2, BEZEL+6+nh], radius=nh//2, fill=(10,10,12,255))
    if scale != 1.0:
        body = body.resize((int(BODY_W*scale), int(BODY_H*scale)), Image.LANCZOS)
    return body

def shadow(img):
    a = img.split()[3].point(lambda v: int(v*0.45))
    sh = Image.new("RGBA", img.size, (0,0,0,0)); sh.putalpha(a)
    sh = sh.filter(ImageFilter.GaussianBlur(26))
    return sh

# ---------------- 时间轴 ----------------
STAGGER, DUR_IN = 0.14, 0.18
cache = {}
def sprite(text, sz, col=FG):
    k=("t",text,sz,col)
    if k in cache: return cache[k]
    font=f(sz); bb=font.getbbox(text)
    im=Image.new("RGBA",(bb[2]+12,bb[3]+12),(0,0,0,0))
    ImageDraw.Draw(im).text((6-bb[0],6-bb[1]),text,font=font,fill=col)
    cache[k]=im; return im

TEXTPAGES = [
 (0.0, 5.4, 96, 110, [("最轻的聊天软件",44),("轻到",46),("不像话。",250)]),
 (5.4, 10.2, 92, 150, [("2 MB",280),("别人装 2000 MB。",40),("它本来就长这么大。",26)]),
 (10.2, 15.3, 96, 100, [("Windows Phone",46),("那套界面，",46),("一直是这个样子。",46)]),
 (15.3, 20.2, 96, 120, [("没有广告。",62),("没有推荐。",62),("没有小程序。",62),("只有聊天。",150)]),
]
REC_SEG = (20.2, 40.4)   # 机器样机段落
TEXTPAGES2 = [
 (40.4, 45.2, 96, 100, [("群，该有的都有。",54),("改名·公告·踢人·转让·解散",26)]),
 (45.2, 49.6, 96, 140, [("文件点对点直传，",52),("连服务器都不经过。",52)]),
 (49.6, 55.0, 96, 100, [("缺什么，它自己补。",54),("运行库、不经过商店",26)]),
]
END = (55.0, 61.0)

QR_URL = "https://h-plus.gt.tc/backend/uploads/attachments/SChat-bate3.7.apk.bin"
def qr_img(px=300):
    q = qrcode.QRCode(box_size=10, border=1)
    q.add_data(QR_URL); q.make(fit=True)
    im = q.make_image(fill_color=(10,10,12), back_color=(255,255,255)).convert("RGB")
    return im.resize((px,px), Image.LANCZOS)
QR = qr_img()

def draw_text_block(canvas, t, t0, t1, x, y, lines, lt_off=0.0):
    lt = t - t0
    if not (t0 <= t < t1): return
    cy = y
    for j,(txt,sz) in enumerate(lines):
        start = lt_off + 0.10 + j*STAGGER
        if lt >= start:
            p=min(1.0,(lt-start)/DUR_IN); s=0.97+0.03*ease_out(p)
            sp=sprite(txt,sz)
            if s<0.999: sp=sp.resize((max(1,int(sp.width*s)),max(1,int(sp.height*s))),Image.LANCZOS)
            canvas.paste(sp,(x,cy),sp)
        cy += sprite(txt,sz).height + 12

def render(t):
    c = Image.new("RGB",(W,H),BG)
    for t0,t1,x,y,lines in TEXTPAGES+TEXTPAGES2:
        if t0<=t<t1:
            draw_text_block(c,t,t0,t1,x,y,lines)
    # 手机样机段
    r0,r1 = REC_SEG
    if r0<=t<r1:
        lt=t-r0
        idx = int(lt*30) % len(REC)
        scale = 0.92 + 0.08*ease_out(min(1.0, lt/0.5))     # 一开始推进来
        float_dy = math.sin(lt*1.6)*5
        ph = phone_frame(idx, scale=scale)
        px = (W - ph.width)//2 + 250
        py = (H - ph.height)//2 + int(float_dy)
        c.paste(ph, (px, py), ph)   # 扁平：不要投影，避免出现方块残影
        # 左侧文案，卡点换
        beats = [("真的在用。",0.0),("群、文件、动态",3.2),("全都在里面。",6.4),("没有广告。",9.6),("没有推荐。",12.6),("只有聊天。",15.4)]
        for txt,bt in beats:
            if lt>=bt:
                sp = sprite(txt, 62)
                p=min(1.0,(lt-bt)/DUR_IN); s=0.97+0.03*ease_out(p)
                if s<0.999: sp=sp.resize((max(1,int(sp.width*s)),max(1,int(sp.height*s))),Image.LANCZOS)
                c.paste(sp,(96, 430),sp); break
    # 结尾
    e0,e1 = END
    if e0<=t<e1:
        lt=t-e0
        sp=sprite("SChat",230); c.paste(sp,(96,300),sp)
        draw_text_block(c,t,e0,e1,104,560,[("swim111 出品",34),("扫码下载",26)],lt_off=0.35)
        p=min(1.0,lt/0.4)
        q=QR.resize((int(300*(0.9+0.1*ease_out(p))),)*2, Image.LANCZOS)
        c.paste(q,(W-96-300, H//2-150))
    return c

FPS=30; TOTAL=END[1]
if __name__=="__main__":
    out="/tmp/vid/SChat-宣传片-卡点.mp4"
    cmd=["ffmpeg","-y","-f","rawvideo","-pix_fmt","rgb24","-s",f"{W}x{H}","-r",str(FPS),"-i","-",
         "-c:v","libx264","-pix_fmt","yuv420p","-crf","18","-preset","medium",out]
    pr=subprocess.Popen(cmd,stdin=subprocess.PIPE,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    n=int(TOTAL*FPS)
    for i in range(n):
        pr.stdin.write(render(i/FPS).tobytes())
        if i%300==0: print(f"  {i}/{n}",flush=True)
    pr.stdin.close(); pr.wait()
    print("done",out,os.path.getsize(out))
