#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
打源码包（Android / Windows Phone 各一份）。

用 Python 的 zipfile 而不是命令行 zip，是因为 macOS 自带的 `zip` 和 `ditto`
都不会给中文文件名打 UTF-8 标志位（general purpose bit 11），
在 Windows 上解压会变成 µ║ÉτáüΦ»┤µÿÄ.md 这种乱码。
Python 遇到非 ASCII 名字会自动写 UTF-8 并置位，Windows 10+ 能正确识别。

用法：
    python3 tools/pack-src.py            # 打两个包到 ~/Downloads
    python3 tools/pack-src.py --android  # 只打 Android
"""
import os
import sys
import time
import pathlib
import zipfile

HOME = pathlib.Path.home()
DOWNLOADS = HOME / "Downloads"

ANDROID_ROOT = DOWNLOADS / "111" / "mangochat"
ANDROID_OUT = DOWNLOADS / "SChat-Android-src.zip"
ANDROID_EXCLUDE_DIRS = {".git", "build", ".gradle", ".idea", ".kotlin", "captures"}
ANDROID_EXCLUDE_DIR_NAMES = {"build"}  # 任意层级的 build/（app/build、顶层 build）
ANDROID_EXCLUDE_FILES = {".DS_Store", "local.properties.bak"}
ANDROID_EXCLUDE_SUFFIX = (".log", ".hprof", ".iml")

WP_ROOT = DOWNLOADS / "SChat-WP"
WP_OUT = DOWNLOADS / "SChat-WP-src.zip"

# Windows 7 那条线是另一个工程（WPF + net48），WinUI 3 跑不了 Win7，见它的 README-WIN7.md
# 注意：远控/隧道那套（agent.ps1 + tools/remote.py）已停用并归档到 archive/remote-service/，
# 不再打进交付包 —— 它会常驻轮询主机、烧 hits（账号被封过一次），谁都不该再捡回来。
REMOTE_ROOT = DOWNLOADS / "SChat-Remote"
REMOTE_OUT = DOWNLOADS / "SChat-Remote-src.zip"

WIN7_ROOT = DOWNLOADS / "SChat-Win7"
WIN7_OUT = DOWNLOADS / "SChat-Win7-src.zip"
WIN7_EXCLUDE_DIRS = {"bin", "obj", ".vs", ".git"}
WP_EXCLUDE_DIRS = {"bin", "obj", "publish", ".vs", ".git"}
WP_EXCLUDE_FILES = {".DS_Store", "build.log"}


def add_file(zf: zipfile.ZipFile, path: pathlib.Path, arcname: str) -> None:
    # 固定时间戳，同一份源码打两次得到同样的包（可复现）
    zi = zipfile.ZipInfo(arcname, date_time=time.localtime(path.stat().st_mtime)[:6])
    zi.compress_type = zipfile.ZIP_DEFLATED
    zi.external_attr = (0o644 & 0xFFFF) << 16
    with open(path, "rb") as f:
        zf.writestr(zi, f.read())


def walk(root: pathlib.Path, skip_dirs, skip_files, skip_suffix, prefix: str):
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = sorted(
            d for d in dirnames
            if d not in skip_dirs and not d.endswith(".xcodeproj")
        )
        for name in sorted(filenames):
            if name in skip_files or name.endswith(skip_suffix):
                continue
            full = pathlib.Path(dirpath) / name
            rel = full.relative_to(root)
            yield full, f"{prefix}/{rel.as_posix()}"


def pack_android() -> pathlib.Path:
    if ANDROID_OUT.exists():
        ANDROID_OUT.unlink()
    n = 0
    with zipfile.ZipFile(ANDROID_OUT, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for full, arc in walk(ANDROID_ROOT, ANDROID_EXCLUDE_DIRS, ANDROID_EXCLUDE_FILES,
                              ANDROID_EXCLUDE_SUFFIX, "mangochat"):
            add_file(zf, full, arc)
            n += 1
    print(f"  {ANDROID_OUT}  {ANDROID_OUT.stat().st_size/1e6:.2f} MB  {n} 个文件")
    return ANDROID_OUT


def pack_wp() -> pathlib.Path:
    if WP_OUT.exists():
        WP_OUT.unlink()
    n = 0
    with zipfile.ZipFile(WP_OUT, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        # SChat/ 子目录用前缀 SChat-WP/ 保持和 Android 包同构
        for full, arc in walk(WP_ROOT / "SChat", WP_EXCLUDE_DIRS, WP_EXCLUDE_FILES,
                              (".log",), "SChat-WP/SChat"):
            add_file(zf, full, arc)
            n += 1
        for name in ("build.cmd", "README.md", "HANDOFF.md", "SOURCE-NOTES.md"):
            p = WP_ROOT / name
            if p.exists():
                add_file(zf, p, f"SChat-WP/{name}")
                n += 1
    print(f"  {WP_OUT}  {WP_OUT.stat().st_size/1e6:.3f} MB  {n} 个文件")
    return WP_OUT


def pack_win7() -> pathlib.Path:
    if not WIN7_ROOT.exists():
        print(f"  （{WIN7_ROOT} 不存在，跳过）")
        return WIN7_OUT
    if WIN7_OUT.exists():
        WIN7_OUT.unlink()
    n = 0
    with zipfile.ZipFile(WIN7_OUT, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for full, arc in walk(WIN7_ROOT, WIN7_EXCLUDE_DIRS, {".DS_Store", "build.log"},
                              (".log", ".user"), "SChat-Win7"):
            add_file(zf, full, arc)
            n += 1
    print(f"  {WIN7_OUT}  {WIN7_OUT.stat().st_size/1e6:.3f} MB  {n} 个文件")
    return WIN7_OUT


def pack_remote() -> pathlib.Path:
    if not REMOTE_ROOT.exists():
        print(f"  （{REMOTE_ROOT} 不存在，跳过）")
        return REMOTE_OUT
    if REMOTE_OUT.exists():
        REMOTE_OUT.unlink()
    n = 0
    with zipfile.ZipFile(REMOTE_OUT, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for full, arc in walk(REMOTE_ROOT, {".git"}, {".DS_Store"}, (".log",), "SChat-Remote"):
            add_file(zf, full, arc)
            n += 1
    print(f"  {REMOTE_OUT}  {REMOTE_OUT.stat().st_size/1e6:.3f} MB  {n} 个文件")
    return REMOTE_OUT


def verify(path: pathlib.Path) -> bool:
    """确认每个非 ASCII 文件名都置了 UTF-8 标志位。"""
    ok = True
    with zipfile.ZipFile(path) as zf:
        for info in zf.infolist():
            if any(ord(c) > 127 for c in info.filename) and not (info.flag_bits & 0x800):
                print(f"  !! 未置 UTF-8 位：{info.filename}")
                ok = False
        bad = zf.testzip()
        if bad:
            print(f"  !! 坏条目：{bad}")
            ok = False
    return ok


def main() -> int:
    only = "--android" in sys.argv
    print("打包源码：")
    targets = [pack_android] if only else [pack_android, pack_wp, pack_win7, pack_remote]
    for fn in targets:
        out = fn()
        print("   校验:", "OK" if verify(out) else "FAIL")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
