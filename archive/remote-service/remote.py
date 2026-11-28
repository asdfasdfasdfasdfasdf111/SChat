#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
远控 agent 的「操控方」命令行。设计见 docs/REMOTE-AGENT.md。

目标机（Windows）跑 `SChat-Remote/agent.ps1`，它一启动就上线，**不需要配对码**。
这边直接用**机器名**（或 list 里给的 8 位 key）当地址：

    python3 tools/remote.py                               # 列出在线机器，选一个直接进 shell（最常用）
    python3 tools/remote.py list                          # 只列出来
    python3 tools/remote.py run   DESKTOP-ABC "whoami"     # 下一条命令并等结果
    python3 tools/remote.py shell DESKTOP-ABC              # 一行一条，交互式
    python3 tools/remote.py push  DESKTOP-ABC "whoami"     # 只下命令
    python3 tools/remote.py out   DESKTOP-ABC              # 只取结果

机器名里可以有中文和空格，服务端用 sha1(机器名) 前 8 位当内部键，两边算得一样。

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


def targets() -> dict:
    """现在有哪些机器在线。"""
    return call("touch.php?action=agent&op=list")


def _resolve(name: str) -> str:
    """机器名原样传给服务端，让它自己算 sha1 前 8 位；传 8 位 key 也行。"""
    return name


def push(name: str, cmd: str) -> dict:
    return call(f"touch.php?action=agent&op=push&name={_q(name)}", {"cmd": cmd})


def out(name: str, after: int = 0) -> dict:
    return call(f"touch.php?action=agent&op=out&name={_q(name)}&after={after}")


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


def shell_loop(name: str, online: bool = True) -> int:
    """对着已经选定的机器开一个「一行一条命令」的循环。"""
    print(f"\n已连接 {name}（{'在线' if online else '离线，命令会排队等它上线'}）")
    print("一行一条命令，空行退出。\n")
    while True:
        try:
            line = input(f"{name}> ").strip()
        except (EOFError, KeyboardInterrupt):
            break
        if not line or line in ("exit", "quit"):
            break
        res = run(name, line)
        print(res.get("body") or json.dumps(res, ensure_ascii=False))
        print()
    return 0


def pick_and_control(name: str = "") -> int:
    """列出在线机器，选一个直接进 shell —— 不用敲名字。
    给了 name 就跳过列表，直接连那一台。"""
    if name:
        known = {it["name"]: bool(it.get("online")) for it in (targets().get("targets") or [])}
        if name not in known:
            print(f"注意：列表里没有「{name}」。命令会排在那，等这台机器上线后再执行。")
        return shell_loop(name, online=known.get(name, False))

    r = targets()
    ts = r.get("targets") or []
    if not ts:
        print(r.get("error") or "现在没有机器在线。")
        print("先让目标机在它的 Windows 上跑：powershell -ExecutionPolicy Bypass -File agent.ps1")
        return 1

    print("在线的机器：")
    for i, it in enumerate(ts, 1):
        mark = "●" if it.get("online") else "○"
        print(f"  {i}. {mark} {it['name']}    最后在线 {it['last_seen']}")
    print()

    try:
        sel = input("选一个（输入序号，回车退出）: ").strip()
    except (EOFError, KeyboardInterrupt):
        return 0
    if not sel:
        return 0
    if not sel.isdigit() or not (1 <= int(sel) <= len(ts)):
        print("序号不对")
        return 2

    target = ts[int(sel) - 1]
    return shell_loop(target["name"], online=bool(target.get("online")))


def do_list() -> int:
    r = targets()
    for it in r.get("targets", []):
        print(f'{"●" if it["online"] else "○"} {it["name"]:<24} key={it["key"]}  最后在线 {it["last_seen"]}')
    if not r.get("targets"):
        print(r.get("error") or "（没有机器在线：先让它在目标机上跑 agent.ps1）")
    return 0


def main() -> int:
    argv = sys.argv[1:]
    verbs = {"list", "push", "out", "run", "shell"}

    # 不带参数：列出来、选一个、直接控 —— 最常用的入口
    if not argv:
        return pick_and_control()
    action = argv[0]

    if action == "list":
        return do_list()

    # 只给一个机器名（不是动词）：跳过列表，直接连它
    if action not in verbs:
        return pick_and_control(action)

    if len(argv) < 2:
        print(__doc__)
        return 2
    pair = argv[1]

    if action == "shell":
        return shell_loop(pair)
    elif action == "push":
        if len(argv) < 3:
            print(__doc__)
            return 2
        print(json.dumps(push(pair, argv[2]), ensure_ascii=False))
    elif action == "out":
        print(json.dumps(out(pair), ensure_ascii=False, indent=2))
    elif action == "run":
        if len(argv) < 3:
            print(__doc__)
            return 2
        r = run(pair, argv[2])
        print(r.get("body") or json.dumps(r, ensure_ascii=False))
    else:
        print(__doc__)
        return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
