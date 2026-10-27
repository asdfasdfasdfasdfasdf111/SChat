#!/usr/bin/env python3
"""一键发版：构建 APK → 上传 .apk.bin → 校验 → 改写 version 端点 → 部署 touch.php。

用法:
    python3 tools/release.py --code 31 --name "Beta 1.2" --notes "改动一|改动二"
    python3 tools/release.py --code 31 --name "Beta 1.2" --notes "..." --skip-build

设计要点（都是踩过的坑）:
  * 宿主机连不上 h-plus.gt.tc，所以本脚本只做 FTP + 本地构建，线上验证交给模拟器里的 App。
  * 新 .php 文件一律 403，所以版本信息只能写进已存在的 touch.php。
  * FTP 偶尔截断上传，所以每个文件上传后都必须读回比对字节数与 SHA256，不一致就失败退出。
  * .apk 扩展名 404，所以 APK 存成 .apk.bin。
"""
import argparse
import ftplib
import hashlib
import os
import re
import shutil
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
APK_SRC = os.path.join(ROOT, "app/build/outputs/apk/release/app-release.apk")
PHP_LOCAL = os.path.join(ROOT, "backend-chat-live.php")
FTP_HOST = "ftpupload.net"
FTP_ROOT = "/h-plus.gt.tc/htdocs"
APK_REMOTE_NAME = "SChat-bate1.3.apk.bin"  # 发版时跟着版本走
APK_REMOTE_DIR = FTP_ROOT + "/backend/uploads/attachments"
JAVA_HOME = "/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home"


def ftp_login():
    cred = os.path.expanduser("~/.schat_ftp")
    user, pw = open(cred).read().split()
    f = ftplib.FTP(FTP_HOST, timeout=180)
    f.login(user, pw)
    return f


def build():
    print("== 构建 ==")
    env = dict(os.environ, JAVA_HOME=JAVA_HOME)
    r = subprocess.run(
        ["./gradlew", ":app:assembleRelease"],
        cwd=ROOT, env=env, capture_output=True, text=True,
    )
    if r.returncode != 0:
        print(r.stdout[-3000:])
        print(r.stderr[-3000:])
        sys.exit("构建失败")
    if not os.path.exists(APK_SRC):
        sys.exit("构建成功但找不到 APK: " + APK_SRC)
    print("APK:", APK_SRC, os.path.getsize(APK_SRC), "bytes")


def upload_verified(f, local_path, remote_dir, remote_name):
    """上传并读回校验，不一致直接退出。"""
    raw = open(local_path, "rb").read()
    want = hashlib.sha256(raw).hexdigest()
    f.cwd(remote_dir)
    with open(local_path, "rb") as fh:
        f.storbinary("STOR " + remote_name, fh)
    size = f.size(remote_name)
    back = bytearray()
    f.retrbinary("RETR " + remote_name, back.extend)
    got = hashlib.sha256(bytes(back)).hexdigest()
    ok = (size == len(raw) and got == want)
    print("  %-34s %8d B  %s" % (remote_name, size, "OK" if ok else "MISMATCH"))
    if not ok:
        sys.exit("上传校验失败: %s (want %d/%s, got %d/%s)" % (remote_name, len(raw), want[:12], size, got[:12]))


def stamp_php(code, name, size, notes):
    """把版本信息写进 backend-chat-live.php 的 version 端点。"""
    s = open(PHP_LOCAL, encoding="utf-8").read()
    pat = re.compile(
        r"(if \(\$action === 'version'\) \{\s*json_out\(\[)"
        r"(.*?)"
        r"(\s*\]\);\s*\})",
        re.S,
    )
    m = pat.search(s)
    if not m:
        sys.exit("找不到 version 端点，PHP 结构变了，请手工改")
    notes_lines = "\\n".join("· " + n for n in notes)
    body = (
        "\n        'versionCode' => %d,\n"
        "        'versionName' => '%s',\n"
        "        'url'         => 'backend/uploads/attachments/%s',\n"
        "        'size'        => %d,\n"
        "        'notes'       => \"%s\","
    ) % (code, name, APK_REMOTE_NAME, size, notes_lines)
    s2 = s[:m.start()] + m.group(1) + body + m.group(3) + s[m.end():]
    open(PHP_LOCAL, "w", encoding="utf-8").write(s2)
    print("  已写入 version 端点: code=%d name=%s size=%d" % (code, name, size))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--code", type=int, required=True, help="versionCode，必须 > 线上")
    ap.add_argument("--name", required=True, help='versionName，如 "Beta 1.2"')
    ap.add_argument("--notes", default="", help="更新说明，用 | 分隔多条")
    ap.add_argument("--skip-build", action="store_true")
    args = ap.parse_args()

    if not args.skip_build:
        build()

    size = os.path.getsize(APK_SRC)
    print("== 上传 APK ==")
    f = ftp_login()
    upload_verified(f, APK_SRC, APK_REMOTE_DIR, APK_REMOTE_NAME)

    print("== 改写版本端点 ==")
    notes = [n.strip() for n in args.notes.split("|") if n.strip()]
    stamp_php(args.code, args.name, size, notes)

    print("== 部署 touch.php ==")
    upload_verified(f, PHP_LOCAL, FTP_ROOT, "touch.php")
    f.quit()

    shutil.copy(APK_SRC, os.path.expanduser("~/Desktop/SChat-%s.apk" % args.name.replace(" ", "")))
    print("\n完成: versionCode=%d  %s  %d B" % (args.code, args.name, size))
    print("桌面副本: ~/Desktop/SChat-%s.apk" % args.name.replace(" ", ""))
    print("注意: 宿主机连不上 h-plus.gt.tc，请用模拟器里的 App 检查更新来验证。")


if __name__ == "__main__":
    main()
