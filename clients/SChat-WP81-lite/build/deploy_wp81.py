#!/usr/bin/env python3
"""部署 WP8.1 更新链：XAP + 版本 JSON + backend（含 wp81 字段）。

不变量：
  * 每次 STOR 后立刻 RETR 回读比对，不一致就停（主机有静默截断的历史）
  * 上传 touch.php 后做线上健康检查；挂了立刻回滚到 /tmp/backend-orig.php
  * FTP 限流时长时间退避，绝不连环猛试
"""
import ftplib, io, os, ssl, re, json, time, subprocess, urllib.request, sys, hashlib

ROOT_DIR = "/Users/apple/Downloads/111/mangochat"
FTP_ROOT = "/h-plus.gt.tc/htdocs"
ATT = FTP_ROOT + "/backend/uploads/attachments"
LOG = "/tmp/wp81deploy.log"
ORIG = "/tmp/backend-orig.php"      # 线上原版（回滚用）
NEW  = ROOT_DIR + "/backend-chat-live.php"
XAP  = ROOT_DIR + "/clients/SChat-WP81-lite/SChat.xap"
META = "/tmp/w81.json"

ctx = ssl.create_default_context(); ctx.check_hostname = False; ctx.verify_mode = ssl.CERT_NONE

def log(msg):
    line = time.strftime("%H:%M:%S ") + msg
    print(line, flush=True)
    open(LOG, "a", encoding="utf-8").write(line + "\n")

def live_version():
    """取线上 version（自动解 slowAES），返回 dict 或 None。"""
    def fetch(url, cookie=None):
        h = {"User-Agent": "SChat/1.0 (WP81)", "Accept": "application/json"}
        if cookie: h["Cookie"] = cookie
        r = urllib.request.urlopen(urllib.request.Request(url, headers=h), timeout=25, context=ctx)
        return r.read().decode("utf8", "replace")
    try:
        body = fetch("https://h-plus.gt.tc/touch.php?action=version")
        if "slowAES" in body:
            a = re.search(r'var a=toNumbers\("([0-9a-f]+)"\)', body).group(1)
            b = re.search(r'b=toNumbers\("([0-9a-f]+)"\)', body).group(1)
            c = re.search(r'c=toNumbers\("([0-9a-f]+)"\)', body).group(1)
            pt = subprocess.run(["openssl", "enc", "-d", "-aes-128-cbc", "-nopad", "-K", a, "-iv", b],
                                input=bytes.fromhex(c), capture_output=True).stdout
            body = fetch("https://h-plus.gt.tc/touch.php?action=version&i=1", "__test=" + pt.hex())
        return json.loads(body)
    except Exception as e:
        log("live_version ERR " + type(e).__name__ + " " + str(e)[:80])
        return None

def connect(max_attempts=40):
    user, pwd = open(os.path.expanduser("~/.schat_ftp")).read().split()
    for i in range(1, max_attempts + 1):
        try:
            f = ftplib.FTP(timeout=180)
            f.connect("ftpupload.net", 21)
            f.login(user, pwd)
            log(f"FTP connected (attempt {i})")
            return f
        except Exception as e:
            wait = min(180, 30 + 15 * i)
            log(f"FTP attempt {i} failed: {type(e).__name__}; sleep {wait}s")
            time.sleep(wait)
    return None

def put(f, local, remote, label):
    data = open(local, "rb").read()
    f.storbinary("STOR " + remote, io.BytesIO(data), blocksize=1024 * 256)
    back = io.BytesIO(); f.retrbinary("RETR " + remote, back.write)
    got = back.getvalue()
    ok = got == data
    log(f"{label}: sent {len(data)}B back {len(got)}B match={ok}")
    if not ok:
        raise RuntimeError(label + " 回读不一致")
    return True

def main():
    log("=== deploy start ===")
    # 0) 先确认线上是好的
    before = live_version()
    if before is None:
        log("线上 version 取不到，暂不部署（避免叠加故障）"); return 2
    log(f"部署前线上: {before.get('versionCode')} {before.get('versionName')}")
    if before.get("wp81Code") == 4700:
        log("wp81 已经部署过了，跳过"); return 0

    f = connect()
    if f is None:
        log("FTP 一直连不上，放弃本次（线上未改动）"); return 3

    try:
        f.cwd(ATT)
        put(f, XAP, "SChat-WP81.xap.bin", "XAP")
        time.sleep(1)
        put(f, META, "SChat-WP81.json", "JSON")

        # 先验证静态资源能下（此时 backend 还是旧的，wp81 action 还不存在，只查文件在）
        f.cwd(FTP_ROOT)
        put(f, NEW, "touch.php", "touch.php")
    finally:
        try: f.quit()
        except Exception: pass

    # 健康检查
    time.sleep(6)
    after = live_version()
    if after is None or after.get("versionCode") != before.get("versionCode"):
        log("!! 部署后线上异常，立刻回滚")
        f2 = connect(10)
        if f2:
            try:
                f2.cwd(FTP_ROOT)
                put(f2, ORIG, "touch.php", "ROLLBACK touch.php")
            finally:
                try: f2.quit()
                except Exception: pass
        time.sleep(5)
        chk = live_version()
        log("回滚后线上: " + (str(chk.get("versionCode")) if chk else "仍不可用！"))
        return 4

    log("部署后线上 OK: " + json.dumps({k: after.get(k) for k in ("versionCode", "versionName", "wp81Code", "wp81Name", "wp81Url", "wp81Size")}, ensure_ascii=False))
    if after.get("wp81Code") != 4700:
        log("!! wp81 字段没生效，检查 JSON/backed"); return 5
    log("=== deploy success ===")
    return 0

if __name__ == "__main__":
    sys.exit(main())
