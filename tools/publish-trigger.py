#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
在 CI 里触发站点的 action=publish（站点自己从 GitHub Release 拉包写盘）。

为什么不让 CI 直接上传包：这台免费主机会删掉 FTP 上传的 >10MB 文件
（实测 10MB 存活、12MB 起上传后 2 秒就 550 不存在）。而站点 PHP 自己从 GitHub
下、自己写盘的文件没事——用户那个 SL 项目的 18MB 安装包就是这么发的。

为什么这里要解挑战：action=publish 挂在 touch.php 上，主机对它的每个请求都先回一段
slowAES 挑战页，得算出 __test cookie 再带回去。用 openssl 解（和 /tmp/api.py 同一套）。

用法：
    python3 tools/publish-trigger.py --key KEY --tag v3.3.0 [--asset SChat-WP.zip]
                                    [--base https://h-plus.gt.tc]
"""
import argparse
import binascii
import json
import re
import subprocess
import sys
import urllib.parse
import urllib.request

UA = "SChat-Publish/1.0"


def solve(html: str):
    a = re.search(r'var a=toNumbers\("([0-9a-f]+)"\)', html)
    if not a:
        return None
    b = re.search(r'b=toNumbers\("([0-9a-f]+)"\)', html).group(1)
    c = re.search(r'c=toNumbers\("([0-9a-f]+)"\)', html).group(1)
    plain = subprocess.run(
        ["openssl", "enc", "-aes-128-cbc", "-d", "-nopad", "-K", a.group(1), "-iv", b],
        input=binascii.unhexlify(c), capture_output=True).stdout
    return binascii.hexlify(plain).decode()


def call(url: str, cookie: str | None = None) -> str:
    headers = {"User-Agent": UA}
    if cookie:
        headers["Cookie"] = "__test=" + cookie
    req = urllib.request.Request(url, headers=headers)
    with urllib.request.urlopen(req, timeout=900) as r:
        return r.read().decode("utf-8", "replace")


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--key", required=True)
    ap.add_argument("--tag", required=True)
    ap.add_argument("--asset", default="SChat-WP.zip")
    ap.add_argument("--base", default="https://h-plus.gt.tc")
    a = ap.parse_args()

    q = urllib.parse.urlencode({"action": "publish", "key": a.key, "tag": a.tag, "asset": a.asset})
    url = f"{a.base}/touch.php?{q}"
    body = call(url)
    cv = solve(body)
    if cv:
        sep = "&" if "?" in url else "?"
        body = call(url + sep + "i=1", cv)
    print(body[:600])
    try:
        j = json.loads(body)
    except Exception:
        print("!! 返回的不是 JSON（可能是挑战页没过，或被主机拦了）")
        return 1
    if not j.get("ok"):
        return 1
    print(f"✓ 站点已就位：{j.get('wrote')}  {j.get('size')} B  sha256 {str(j.get('sha256'))[:16]}…")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
