# -*- coding: utf-8 -*-
"""SChat 宣传片 · 第三版（针对反馈重做）
1) 入场动画拉长到 650ms，看得见在动（不再 180ms 一闪）
2) 页与页之间不留空档：每 2.6~3.6 秒必有新事件，词间隔 350ms
3) 真 2.5D：手机做透视变形 + 缓慢推进，不是贴个平面框
4) UI 演示只留 4.5 秒：进群 → 打字 → 发送，没有多余的滑动
"""
import os, subprocess, math, glob
from PIL import Image, ImageDraw, ImageFont
import qrcode, numpy as np

W, H = 1920, 1080
BG=(9,127,219); FG=(255,255,255); DIM=(176,210,240)
FONT="/System/Library/Fonts/Hiragino Sans GB.ttc"
def f(sz): return ImageFont.truetype(FONT, sz, index=2)
def ease_out(t): return 1-(1-t)**3
def ease_inout(t): return 3*t*t-2*t*t*t

REC=sorted(glob.glob("rec/*.png"))
SCR_H=820; SCR_W=int(SCR_H*720/1560)
BEZEL,RAD=14,46
BODY_W,BODY_H=SCR_W+BEZEL*2, SCR_H+BEZEL*2

def mask(w,h,r):
    m=Image.new("L",(w,h),0); ImageDraw.Draw(m).rounded_rectangle([0,0,w-1,h-1],radius=r,fill=255); return m
SMASK=mask(SCR_W,SCR_H,RAD-BEZEL)

def phone(rec_idx):
    src=Image.open(REC[min(rec_idx,len(REC)-1)]).convert("RGB").resize((SCR_W,SCR_H),Image.LANCZOS)
    scr=Image.new("RGBA",(SCR_W,SCR_H),(0,0,0,0)); scr.paste(src,(0,0)); scr.putalpha(SMASK)
    body=Image.new("RGBA",(BODY_W,BODY_H),(0,0,0,0)); d=ImageDraw.Draw(body)
    d.rounded_rectangle([0,0,BODY_W-1,BODY_H-1],radius=RAD,fill=(14,14,16,255))
    d.rounded_rectangle([0,0,BODY_W-1,BODY_H-1],radius=RAD,outline=(88,88,96,255),width=3)
    body.paste(scr,(BEZEL,BEZEL),scr)
    nw,nh=int(SCR_W*0.28),14
    d.rounded_rectangle([(BODY_W-nw)//2,BEZEL+6,(BODY_W+nw)//2,BEZEL+6+nh],radius=nh//2,fill=(10,10,12,255))
    return body

def perspective(img, deg, scale, f_mult=3.2):
    """真 2.5D：把手机当成一块平面绕 Y 轴转 deg 度，再按透视投影。
    deg>0 表示右边离镜头更近（左小右大），deg<0 反之。"""
    w, h = img.size
    th = math.radians(deg)
    f = w * f_mult
    src = [(0,0),(w,0),(w,h),(0,h)]
    dst = []
    for (x, y) in src:
        cx = x - w/2                      # 以中线为转轴
        X3 = cx * math.cos(th)
        Z3 = cx * math.sin(th)
        k = f / (f + Z3)                  # 透视缩短
        dst.append((w/2 + X3*k, h/2 + (y - h/2)*k))
    # 解 4 点透视系数
    A=[]; B=[]
    for (x,y),(X,Y) in zip(src,dst):
        A.append([x,y,1,0,0,0,-X*x,-X*y]); B.append(X)
        A.append([0,0,0,x,y,1,-Y*x,-Y*y]); B.append(Y)
    c=np.linalg.solve(np.array(A,dtype=float), np.array(B,dtype=float))
    pad = int(w*0.35)
    out = img.transform((w+pad*2, h+pad), Image.PERSPECTIVE, c.reshape(8), Image.BICUBIC)
    nw, nh = int(out.width*scale), int(out.height*scale)
    return out.resize((max(1,nw), max(1,nh)), Image.LANCZOS)

cache={}
def sprite(t,sz,col=FG):
    k=("t",t,sz,col)
    if k in cache: return cache[k]
    font=f(sz); bb=font.getbbox(t)
    im=Image.new("RGBA",(bb[2]+12,bb[3]+12),(0,0,0,0))
    ImageDraw.Draw(im).text((6-bb[0],6-bb[1]),t,font=font,fill=col)
    cache[k]=im; return im

DUR_IN=0.65     # 入场拉长，看得见
STAG=0.35       # 词间隔

PAGES=[
 (0.0, 3.4, 96, 92, [("最轻的聊天软件",44),("轻到",46),("不像话。",250)]),
 (3.4, 6.8, 92, 150,[("2 MB",270),("别人装 2000 MB。",40),("它本来就长这么大。",26)]),
 (6.8, 10.2,96, 96, [("Windows Phone",46),("那套界面，",46),("一直是这个样子。",46)]),
 (10.2,13.6,96, 120,[("没有广告。",62),("没有推荐。",62),("没有小程序。",62),("只有聊天。",150)]),
 (13.6,18.2,None,None,None),                      # 2.5D 手机
 (18.2,21.4,96, 96, [("群，该有的都有。",54),("改名·公告·踢人·转让·解散",26)]),
 (21.4,24.4,96, 140,[("文件点对点直传，",50),("连服务器都不经过。",50)]),
 (24.4,27.6,96, 96, [("缺什么，它自己补。",52),("运行库 · 不经过商店",26)]),
 (27.6,32.0,None,None,None),                      # 结尾
]
PHONE_SEG=(13.6,18.2)
END=(27.6,32.0)

QR_URL="https://h-plus.gt.tc/backend/uploads/attachments/SChat-bate3.7.apk.bin"
def make_qr(px=260):
    q=qrcode.QRCode(box_size=10,border=1); q.add_data(QR_URL); q.make(fit=True)
    return q.make_image(fill_color=(10,10,12),back_color=(255,255,255)).convert("RGB").resize((px,px),Image.LANCZOS)
QR=make_qr()

def block(c,t,t0,t1,x,y,lines,off=0.0):
    lt=t-t0
    if not(t0<=t<t1): return
    cy=y
    for j,(txt,sz) in enumerate(lines):
        st=off+0.06+j*STAG
        if lt>=st:
            p=min(1.0,(lt-st)/DUR_IN); s=0.68+0.32*ease_out(p); dy=int(-14*(1-ease_out(p)))
            sp=sprite(txt,sz)
            sp=sp.resize((max(1,int(sp.width*s)),max(1,int(sp.height*s))),Image.LANCZOS)
            c.paste(sp,(x,cy+dy),sp)
        cy+=sprite(txt,sz).height+10

# 录屏里真正要用的片段：从"进群"到"发送完成"
USE_FROM=3.0   # 秒
def render(t):
    c=Image.new("RGB",(W,H),BG)
    for t0,t1,x,y,lines in PAGES:
        if lines and t0<=t<t1: block(c,t,t0,t1,x,y,lines)
    p0,p1=PHONE_SEG
    if p0<=t<p1:
        lt=t-p0
        idx=int((USE_FROM+lt)*30)
        push=ease_inout(min(1.0,lt/ (p1-p0)))          # 缓慢推进
        scale=0.84+0.22*push
        deg=13.0-9.0*push                               # 2.5D：一开始侧转 13°，推进过程中转正到 4°
        ph=perspective(phone(idx), deg, scale)
        px=(W-ph.width)//2+240-int(40*push)
        py=(H-ph.height)//2+int(math.sin(lt*1.2)*4)
        c.paste(ph,(px,py),ph)
        for txt,bt in [("真的在用。",0.0),("进群、打字、发送",2.2),("全在里面。",4.0)]:
            if lt>=bt:
                sp=sprite(txt,64); p=min(1.0,(lt-bt)/DUR_IN); s=0.68+0.32*ease_out(p)
                sp=sp.resize((max(1,int(sp.width*s)),max(1,int(sp.height*s))),Image.LANCZOS)
                c.paste(sp,(96,470),sp); break
    e0,e1=END
    if e0<=t<e1:
        lt=t-e0
        p=min(1.0,(lt-0.0)/0.7); s=0.62+0.38*ease_out(p)
        sp=sprite("SChat",220); sp=sp.resize((max(1,int(sp.width*s)),max(1,int(sp.height*s))),Image.LANCZOS)
        c.paste(sp,(96,280),sp)
        block(c,t,e0,e1,104,540,[("swim111 出品",34),("扫码下载",26)],off=0.5)
        qp=min(1.0,max(0.0,(lt-0.55)/0.55)); qs=0.7+0.3*ease_out(qp)
        q=QR.resize((max(1,int(260*qs)),)*2,Image.LANCZOS)
        c.paste(q,(W-96-260,H//2-140))
    return c

FPS=30; TOTAL=END[1]
if __name__=="__main__":
    out="/tmp/vid/SChat-宣传片-3.mp4"
    cmd=["ffmpeg","-y","-f","rawvideo","-pix_fmt","rgb24","-s",f"{W}x{H}","-r",str(FPS),"-i","-",
         "-c:v","libx264","-pix_fmt","yuv420p","-crf","18","-preset","medium",out]
    pr=subprocess.Popen(cmd,stdin=subprocess.PIPE,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    n=int(TOTAL*FPS)
    for i in range(n):
        pr.stdin.write(render(i/FPS).tobytes())
        if i%300==0: print(f"  {i}/{n}",flush=True)
    pr.stdin.close(); pr.wait()
    print("done",out,os.path.getsize(out),"| 总",TOTAL,"秒")
