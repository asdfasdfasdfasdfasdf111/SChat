#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
发布一个 Windows（WinUI 3）更新包。

    python3 tools/publish-wp.py <包.zip> --code 53 --name "Beta 3.4" [--notes "改了什么"] [--write-code]

做四件事：
  1. 算 sha256 和总大小（客户端更新时会用它们校验）
  2. 超过 19MB 就切成多片（主机单文件上限 20MB），逐片传到 action=upload
  3. 把清单写成 SChat-WP.json 传上去（服务端 action=version 会读它）
  4. --write-code 时顺带把 backend 里的 versionCode 也改成新号（会提示要重新部署）

为什么更新包要切片：InfinityFree 单文件 20MB，自带运行时的包里 41MB，
不切传不上去。客户端 Updater 支持 wpParts（多片顺序下载后拼接，再校验整体 sha256）。

注意：包是从 Windows 机器上 `Compress-Archive` 出来的，需要先把它弄到本机
（ToDesk 互传文件 / QQ 最快；文件隧道 4 车道约 1 KB/s，41MB 要十几小时，不划算）。
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, "/tmp")

import upload as up  # noqa: E402   复用 /tmp/upload.py 的多部分上传 + 登录态

PART_LIMIT = 19 * 1024 * 1024


def sha256_of(path: str) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("package")
    ap.add_argument("--code", type=int, required=True, help="新版本号（要比当前客户端大）")
    ap.add_argument("--name", required=True, help="版本名，例如 Beta 3.4")
    ap.add_argument("--notes", default="", help="更新说明")
    args = ap.parse_args()

    pkg = os.path.abspath(args.package)
    if not os.path.isfile(pkg):
        print("找不到包:", pkg)
        return 2

    size = os.path.getsize(pkg)
    digest = sha256_of(pkg)
    print("包 %s  %.1f MB  sha256=%s" % (os.path.basename(pkg), size / 1048576, digest[:16]))

    up.sess.login()
    parts = []
    if size <= PART_LIMIT:
        code, text = up.upload(pkg)
        path = json.loads(text).get("path", "")
        if not path:
            print("上传失败:", text)
            return 3
        parts = [path]
        print("单片上传完成:", path)
    else:
        tmp = tempfile.mkdtemp(prefix="wp-parts-")
        try:
            n = (size + PART_LIMIT - 1) // PART_LIMIT
            with open(pkg, "rb") as f:
                for i in range(n):
                    piece = os.path.join(tmp, "SChat-WP-%d-%02d.bin" % (args.code, i))
                    with open(piece, "wb") as o:
                        o.write(f.read(PART_LIMIT))
                    code, text = up.upload(piece)
                    path = json.loads(text).get("path", "")
                    if not path:
                        print("第 %d 片上传失败: %s" % (i, text))
                        return 3
                    parts.append(path)
                    print("  %d/%d 片 -> %s" % (i + 1, n, path))
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    manifest = {
        "code": args.code,
        "name": args.name,
        "url": parts[0] if len(parts) == 1 else "",
        "size": size,
        "sha256": digest,
        "parts": parts if len(parts) > 1 else [],
        "notes": args.notes,
    }
    # 清单落到固定文件名（upload 会按哈希改名，所以走专门的 setwpman）
    code, text = up.sess.request("POST", "touch.php?action=setwpman",
                                 json.dumps(manifest, ensure_ascii=False))
    print("清单:", code, text[:200])
    if code != 200:
        print("清单写入失败，客户端不会看到这次更新")
        return 4

    if args.write_code:
        src = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "backend-chat-live.php")
        t = open(src, encoding="utf-8").read()
        t2 = re.sub(r"'versionCode' => \d+,", "'versionCode' => %d," % args.code, t, count=1)
        if t2 != t:
            open(src, "w", encoding="utf-8").write(t2)
            print("backend 的 versionCode 已改成 %d（记得重新部署 touch.php）" % args.code)

    print()
    print("发布完成。客户端设置页「检查更新」会看到 %s（code=%d）。" % (args.name, args.code))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
