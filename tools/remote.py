#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
远控 agent 的「操控方」命令行。设计见 docs/REMOTE-AGENT.md。

目标机（Windows）跑 `SChat-Agent/agent.ps1`，它会显示 6 位配对码；
这边用配对码把命令推进去，再把结果取回来。

    python3 tools/remote.py claim  ABC123                 # 目标在不在线
    python3 tools/remote.py push   ABC123 "whoami"        # 只下命令
    python3 tools/remote.py out    ABC123                 # 只取结果
    python3 tools/remote.py run    ABC123 "whoami"        # 下命令并等结果
    python3 tools/remote.py shell  ABC123                 # 交互式：一行一条命令

配对码只用于「谁是谁」；真正校验身份的是注册时下发的 token ——
但**下命令只需要配对码**，所以配对码要当成一次性口令对待，用完让目标机重启换一个。

为什么只做命令级：这台主机每请求固定 1~3 秒、没有长连接，传桌面画面不可行。
"""
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

HOST = os.environ.get("SCHAT_HOST", "https://h-plus.gt.tc/")
UA = "SChat-Remote/1.0"
COOKIE_FILE = os.path.expanduser("~/.schat_remote_cookie")


# ---------------------------------------------------------------- 传输层
def _solve(html: str):
    """慢速 AES 挑战：AES-128-CBC 解出 __test cookie。"""
    import binascii
    import re
    import subprocess

    def grab(pat):
        m = re.search(pat, html)
        return m.group(1) if m else None

    a, b, c = (grab(r'var a=toNumbers\("([0-9a-f]+)"\)'),
               grab(r'b=toNumbers\("([0-9a-f]+)"\)'),
               grab(r'c=toNumbers\("([0-9a-f]+)"\)'))
    if not (a and b and c):
        return None
    out = subprocess.run(["openssl", "enc", "-aes-128-cbc", "-d", "-nopad",
                          "-K", a, "-iv", b],
                         input=binascii.unhexlify(c), capture_output=True).stdout
    return binascii.hexlify(out).decode()


def _cookie():
    if os.path.exists(COOKIE_FILE):
        return open(COOKIE_FILE).read().strip()
    return ""


def _store_cookie(v: str):
    open(COOKIE_FILE, "w").write(v)


def call(path: str, body: dict = None, timeout: int = 120) -> dict:
    """所有请求都过一遍挑战。`path` 形如 `touch.php?action=agent&op=claim&pair=ABC123`。"""
    url = HOST.rstrip("/") + "/" + path.lstrip("/")
    for _ in range(2):
        data = json.dumps(body).encode() if body is not None else None
        h = {"User-Agent": UA}
        ck = _cookie()
        if ck:
            h["Cookie"] = "__test=" + ck
        if data:
            h["Content-Type"] = "application/json"
        req = urllib.request.Request(url, data=data, headers=h)
        try:
            raw = urllib.request.urlopen(req, timeout=timeout).read().decode("utf-8", "replace")
        except urllib.error.HTTPError as e:
            raw = e.read().decode("utf-8", "replace")
        except Exception as e:
            return {"error": f"网络失败：{e}"}

        if "slowAES.decrypt" in raw:
            v = _solve(raw)
            if not v:
                return {"error": "解挑战失败"}
            _store_cookie(v)
            sep = "&" if "?" in url else "?"
            url = url if "i=1" in url else url + sep + "i=1"
            continue
        try:
            return json.loads(raw)
        except Exception:
            return {"error": "响应不是 JSON", "raw": raw[:200]}
    return {"error": "重试后仍然拿到挑战页"}


# ---------------------------------------------------------------- 业务层
def _q(s: str) -> str:
    return urllib.parse.quote(s, safe="")


def claim(pair: str) -> dict:
    return call(f"touch.php?action=agent&op=claim&pair={_q(pair)}")


def push(pair: str, cmd: str) -> dict:
    return call(f"touch.php?action=agent&op=push&pair={_q(pair)}", {"cmd": cmd})


def out(pair: str, after: int = 0) -> dict:
    return call(f"touch.php?action=agent&op=out&pair={_q(pair)}&after={after}")


def run(pair: str, cmd: str, wait: float = 60.0) -> dict:
    """推一条命令，等到目标机回结果为止（用一个哨兵文本判断是哪条的结果）。"""
    tag = f"#{int(time.time() * 1000) % 1000000}"
    payload = f"echo {tag}\n{cmd}"
    r = push(pair, payload)
    if not r.get("ok"):
        return r
    deadline = time.time() + wait
    while time.time() < deadline:
        time.sleep(2)
        r = out(pair)
        for item in r.get("items", []):
            if tag in item["body"]:
                return {"ok": True, "body": item["body"], "id": item["id"]}
    return {"error": f"{wait:.0f} 秒内没等到结果（目标机离线？）"}


def main() -> int:
    if len(sys.argv) < 3:
        print(__doc__)
        return 2
    action, pair = sys.argv[1], sys.argv[2].upper()

    if action == "claim":
        print(json.dumps(claim(pair), ensure_ascii=False, indent=2))
    elif action == "push":
        print(json.dumps(push(pair, sys.argv[3]), ensure_ascii=False))
    elif action == "out":
        print(json.dumps(out(pair), ensure_ascii=False, indent=2))
    elif action == "run":
        r = run(pair, sys.argv[3])
        print(r.get("body") or json.dumps(r, ensure_ascii=False))
    elif action == "shell":
        print(f"连到 {pair}，一行一条命令，空行退出。")
        while True:
            try:
                line = input("remote> ").strip()
            except (EOFError, KeyboardInterrupt):
                break
            if not line:
                break
            r = run(pair, line)
            print(r.get("body") or json.dumps(r, ensure_ascii=False))
    else:
        print(__doc__)
        return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
