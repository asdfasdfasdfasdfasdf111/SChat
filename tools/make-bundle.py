#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
把 CI 的三个产物拼成一个「SChat整合包.zip」。

为什么不用命令行 `zip`：它不给中文名置 UTF-8 标志位（通用标志 bit 11），
Windows 上解压出来是 `µ║ÉτáüΦ»┤µÿÄ.md` 这种乱码。Python 的 zipfile 会自动置位。
（这个坑在这个项目里踩过两次，见 docs/TAKEOVER.md。）
"""
import pathlib
import sys
import zipfile

ROOT = pathlib.Path(".")
BOX = ROOT / "box" / "SChat整合包"
OUT = ROOT / "SChat整合包.zip"

README = """SChat 整合包
============
Android/SChat.apk                 安卓手机，Android 5.0+
Windows/10-11/SChat-启动.exe       Win10 1809+ / Win11，双击这个（不是 SChat.exe）
Windows/7-8.1/SChat7.exe           Win7 SP1 / 8.1，需要 .NET Framework 4.8
测试账号 swim111 / asd123，三端连同一台服务器。
"""


def main() -> int:
    if not BOX.is_dir():
        print(f"!! 没有 {BOX}")
        return 2
    (BOX / "先看我.txt").write_text(README, encoding="utf-8")
    n = 0
    with zipfile.ZipFile(OUT, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for p in sorted(BOX.rglob("*")):
            if p.is_file():
                z.write(p, p.relative_to(ROOT / "box").as_posix())
                n += 1
    size = OUT.stat().st_size / 1048576
    print(f"打包 {OUT}：{n} 个条目，{size:.1f} MB")
    # 自检：随便挑一个中文名，确认 UTF-8 标志位置上了
    with zipfile.ZipFile(OUT) as z:
        for info in z.infolist():
            if not info.filename.isascii():
                ok = bool(info.flag_bits & 0x800)
                print(f"中文名 {info.filename} UTF-8 标志位：{'已置' if ok else '没置（会乱码）'}")
                return 0 if ok else 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
