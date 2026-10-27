#!/usr/bin/env python3
"""
Mac ←→ Windows 的传输桥。

为什么需要它：Mac 到 h-plus.gt.tc 的 HTTP 是不通的（TLS 被主机重置），
但那台机器的 FTP 一直好用；而 Windows 走 HTTP 没问题。
所以两边各走各的通道，共用服务器上的同一个信箱目录：

    htdocs/backend/uploads/box/
        req.txt    Windows 写，Mac 读
        resp.txt   Mac 写，Windows 读
        *.zip      实际传输的文件

用法：
    python3 tools/winbridge.py watch          # 常驻，盯着 req.txt 并自动回应
    python3 tools/winbridge.py say "文本"      # 手动往 resp.txt 写一句
    python3 tools/winbridge.py put 文件路径    # 手动把文件丢进信箱
    python3 tools/winbridge.py ls             # 看看信箱里有什么
"""
import ftplib
import hashlib
import io
import os
import sys
import time
import zipfile

HOST = "ftpupload.net"
BOX = "/h-plus.gt.tc/htdocs/backend/uploads/box"
WP_DIR = os.path.expanduser("~/Downloads/SChat-WP")
ZIP_NAME = "SChat-WP.zip"


def conn():
    user, pwd = open(os.path.expanduser("~/.schat_ftp")).read().split()
    f = ftplib.FTP(timeout=60)
    f.connect(HOST, 21)
    f.login(user, pwd)
    f.cwd(BOX)
    return f


def read(ftp, name):
    buf = io.BytesIO()
    try:
        ftp.retrbinary("RETR " + name, buf.write)
        return buf.getvalue().decode("utf-8", "replace")
    except Exception:
        return ""


def write(ftp, name, data):
    if isinstance(data, str):
        data = data.encode("utf-8")
    ftp.storbinary("STOR " + name, io.BytesIO(data))


def pack_wp():
    """把 Windows 项目打成 zip（和桌面上那份同源）。"""
    out = os.path.join(os.path.dirname(WP_DIR), ZIP_NAME)
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
        for root, dirs, files in os.walk(WP_DIR):
            dirs[:] = [d for d in dirs if d not in ("bin", "obj", "publish", ".vs")]
            for n in files:
                if n == ".DS_Store":
                    continue
                p = os.path.join(root, n)
                z.write(p, os.path.join("SChat-WP", os.path.relpath(p, WP_DIR)))
    return out


def handle(ftp, req):
    """把 Windows 的请求变成一次回应。"""
    text = req.strip().lower()
    if not text:
        return

    if text.startswith("deploy") or text.startswith("source") or text == "zip":
        path = pack_wp()
        size = os.path.getsize(path)
        with open(path, "rb") as fh:
            ftp.storbinary("STOR " + ZIP_NAME, fh)
        digest = hashlib.sha256(open(path, "rb").read()).hexdigest()[:16]
        write(ftp, "resp.txt",
              f"收到请求：{req.strip()}\n"
              f"Файл готов：{ZIP_NAME}（{size} 字节，sha256 {digest}…）\n"
              f"FILE: {ZIP_NAME}\n".replace("Файл", "文件"))
        print(f"[deploy] {ZIP_NAME} {size}B → 信箱")

    elif text.startswith("status"):
        files = []
        try:
            ftp.retrlines("LIST", files.append)
        except Exception:
            pass
        names = [l.split()[-1] for l in files if l and not l.endswith(".")]
        write(ftp, "resp.txt",
              f"Mac 在线。信箱里有：{', '.join(names) if names else '（空）'}\n")
        print("[status] 已回应")

    elif text.startswith("get "):
        name = req.strip()[4:].strip()
        local = os.path.expanduser("~/" + name)
        if os.path.isfile(local):
            with open(local, "rb") as fh:
                ftp.storbinary("STOR " + os.path.basename(name), fh)
            write(ftp, "resp.txt",
                  f"已上传：{os.path.basename(name)}\nFILE: {os.path.basename(name)}\n")
            print(f"[get] {name} → 信箱")
        else:
            write(ftp, "resp.txt", f"Mac 上找不到 {name}\n")
            print(f"[get] 没有 {name}")

    else:
        write(ftp, "resp.txt",
              "Mac 收到：" + req.strip() + "\n"
              "可用命令：\n"
              "  deploy   取最新源码并自动编译\n"
              "  status   看信箱\n"
              "  get 路径  取 Mac 上的某个文件\n")


def watch():
    print("bridge watching", BOX)
    last = ""
    while True:
        ftp = None
        try:
            ftp = conn()
            req = read(ftp, "req.txt")
            if req and req != last:
                last = req
                print("[req]", req.strip()[:80])
                handle(ftp, req)
            ftp.quit()
        except Exception as e:
            print("  (retry)", type(e).__name__, str(e)[:60])
            try:
                if ftp:
                    ftp.close()
            except Exception:
                pass
        time.sleep(3)


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else ""
    if cmd == "watch":
        watch()
    elif cmd == "say" and len(sys.argv) > 2:
        ftp = conn(); write(ftp, "resp.txt", sys.argv[2]); ftp.quit()
        print("已写入 resp.txt")
    elif cmd == "put" and len(sys.argv) > 2:
        p = sys.argv[2]
        ftp = conn()
        with open(p, "rb") as fh:
            ftp.storbinary("STOR " + os.path.basename(p), fh)
        write(ftp, "resp.txt", f"FILE: {os.path.basename(p)}\n")
        ftp.quit()
        print("已上传", os.path.basename(p))
    elif cmd == "ls":
        ftp = conn(); lines = []; ftp.retrlines("LIST", lines.append); ftp.quit()
        for l in lines:
            print(" ", l)
    else:
        print(__doc__)


if __name__ == "__main__":
    main()
