#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
文件隧道：把那台 Windows 机器当文件服务器用，走同一条 HTTP 收发通道。

隧道在不在，取决于那台机器上的 tunnel.ps1 进程在不在 —— 它掉线，隧道就暂时不可用
（不会假装在线）。文件存在目标机的 %USERPROFILE%\\SChatTunnel，保留 15 天自动清。

用法：
    python3 tools/tunnel.py ping [--name 名字]
    python3 tools/tunnel.py ls   [--name 名字]
    python3 tools/tunnel.py put  <本地文件> [远端名]
    python3 tools/tunnel.py get  <远端名> [本地路径]
    python3 tools/tunnel.py rm   <远端名>
    python3 tools/tunnel.py purge

隧道名默认 `<COMPUTERNAME>-fs`，可用 --name 或环境变量 SCHAT_TUNNEL 覆盖。

限制（都是这台主机的物理限制，不是没做完）：
  · 每次请求固定 1~3 秒，所以吞吐约 0.7~1.5 KB/s；传 1 MB 大概 20~30 分钟
  · 上行一包 2250 字节，下行一包 1500 字节
"""
import argparse
import base64
import hashlib
import importlib.util
import json
import os
import sys
import time

_spec = importlib.util.spec_from_file_location(
    "remote", os.path.join(os.path.dirname(os.path.abspath(__file__)), "remote.py"))
remote = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(remote)

UP_CHUNK = 3000          # base64 字符数，命令总长要压在 4000 字节以下
DOWN_CHUNK = 1500        # 每包请求的原始字节数（base64 后 ~2000）

DEFAULT_NAME = os.environ.get("SCHAT_TUNNEL", "")


def _tag() -> str:
    return "#%d" % (int(time.time() * 1000) % 1000000)


def run(name: str, job: dict, wait: float = 90.0) -> str:
    """推一条 JSON 作业，等回执。超时抛 RuntimeError（多半是隧道掉线）。"""
    tag = _tag()
    payload = tag + "\n" + json.dumps(job, ensure_ascii=False, separators=(",", ":"))
    if len(payload.encode()) > 3900:
        raise RuntimeError("作业太大（%d 字节），请减小分片" % len(payload.encode()))
    r = remote.push(name, payload)
    if not r.get("ok"):
        raise RuntimeError("入队失败: %s" % r)

    deadline = time.time() + wait
    while time.time() < deadline:
        time.sleep(2)
        got = remote.out(name)
        for item in got.get("items", []):
            if tag in item["body"]:
                body = item["body"]
                head, sep, rest = body.partition("\n---\n")
                if not sep:
                    raise RuntimeError("回执格式不对: %r" % body[:120])
                meta = dict(l.split("=", 1) for l in head.split("\n")[1:] if "=" in l)
                if meta.get("exit", "0") not in ("0", ""):
                    raise RuntimeError(rest.strip()[:300])
                return rest
    raise RuntimeError("隧道没响应（那台机器上的 tunnel.ps1 停了？）")


def _resolve(args) -> str:
    name = args.name or DEFAULT_NAME
    if not name:
        raise SystemExit("需要隧道名：--name DESKTOP-XXXX-fs，或设环境变量 SCHAT_TUNNEL")
    return name


def cmd_ping(args) -> int:
    print(run(_resolve(args), {"op": "ping"}).strip())
    return 0


def cmd_ls(args) -> int:
    body = run(_resolve(args), {"op": "list"}).strip()
    if not body:
        print("（空）")
        return 0
    total = 0
    for line in body.split("\n"):
        parts = line.rstrip("\r").split("\t")
        if len(parts) == 3:
            total += int(parts[1])
            print("%-40s %10d  %s" % (parts[0], int(parts[1]), parts[2]))
        else:
            print(line)
    print("—" * 60)
    print("合计 %d 字节" % total)
    return 0


def cmd_put(args) -> int:
    name = _resolve(args)
    local = args.local
    remote_name = args.remote or os.path.basename(local)
    data = open(local, "rb").read()
    chunks = [data[i:i + 2250] for i in range(0, len(data), 2250)] or [b""]
    print("上传 %s (%d 字节, %d 片)" % (remote_name, len(data), len(chunks)))
    t0 = time.time()
    for i, ch in enumerate(chunks):
        run(name, {"op": "put", "name": remote_name,
                   "b64": base64.b64encode(ch).decode(), "first": i == 0})
        done = min((i + 1) * 2250, len(data))
        print("  %d/%d  %d%%  %.0fs" % (i + 1, len(chunks),
                                        int(done * 100 / max(1, len(data))), time.time() - t0))
    print("完成，用时 %.0f 秒" % (time.time() - t0))
    return 0


def cmd_get(args) -> int:
    name = _resolve(args)
    out_path = args.local or args.remote_file
    off, buf = 0, bytearray()
    t0 = time.time()
    while True:
        body = run(name, {"op": "get", "name": args.remote_file,
                          "off": off, "len": DOWN_CHUNK}).strip()
        if body.startswith("EOF"):
            break
        try:
            chunk = base64.b64decode(body)
        except Exception:
            raise SystemExit("回执无法解码: %r" % body[:120])
        if not chunk:
            break
        buf += chunk
        off += len(chunk)
        print("  已取 %d 字节  %.0fs" % (off, time.time() - t0))
    open(out_path, "wb").write(bytes(buf))
    sha = hashlib.sha256(bytes(buf)).hexdigest()
    print("落盘 %s  %d 字节  sha256=%s" % (out_path, len(buf), sha[:16]))
    return 0


def cmd_rm(args) -> int:
    print(run(_resolve(args), {"op": "del", "name": args.remote_file}).strip())
    return 0


def cmd_purge(args) -> int:
    print(run(_resolve(args), {"op": "purge"}).strip())
    return 0


def main() -> int:
    ap = argparse.ArgumentParser(description="文件隧道（Windows 目标机当文件服务器）")
    ap.add_argument("--name", default=None, help="隧道名，默认 SCHAT_TUNNEL 或 <COMPUTERNAME>-fs")
    ap.add_argument("--wait", type=float, default=90.0, help="单条作业等待秒数")
    sub = ap.add_subparsers(dest="cmd", required=True)

    sub.add_parser("ping").set_defaults(func=cmd_ping)
    sub.add_parser("ls").set_defaults(func=cmd_ls)
    sub.add_parser("purge").set_defaults(func=cmd_purge)

    p = sub.add_parser("put"); p.add_argument("local"); p.add_argument("remote", nargs="?")
    p.set_defaults(func=cmd_put)

    g = sub.add_parser("get"); g.add_argument("remote_file"); g.add_argument("local", nargs="?")
    g.set_defaults(func=cmd_get)

    d = sub.add_parser("rm"); d.add_argument("remote_file")
    d.set_defaults(func=cmd_rm)

    args = ap.parse_args()
    args.wait = getattr(args, "wait", 90.0)
    return args.func(args)


if __name__ == "__main__":
    raise SystemExit(main())
