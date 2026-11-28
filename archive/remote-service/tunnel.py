#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
文件隧道：把那台 Windows 机器当文件服务器用，走同一条 HTTP 收发通道。

隧道在不在，取决于目标机上的 tunnel.ps1 进程在不在 —— 它掉线，隧道就暂时不可用
（不会假装在线）。文件存在目标机 %USERPROFILE%\\SChatTunnel，保留 15 天自动清。

**多线程**：目标机上有 4 条隧道车道（-fs1..-fs4），同一个存储目录。
每个请求固定 1~3 秒是这台主机的物理延迟，靠并发把延迟摊掉 ——
4 车道大约 3.5~4 倍吞吐，具体见 docs/FILE-TUNNEL.md 的实测。

用法：
    python3 tools/tunnel.py ping   [--name 基名]
    python3 tools/tunnel.py ls     [--name 基名]
    python3 tools/tunnel.py put    <本地文件> [远端名]
    python3 tools/tunnel.py get    <远端名> [本地路径]
    python3 tools/tunnel.py rm     <远端名>
    python3 tools/tunnel.py purge  [--name 基名]

基名默认取 --name 或 SCHAT_TUNNEL，车道名 = <基名>-fs1 ... <基名>-fs4。
--lanes 1 跑单线程（对照用）。
"""
import argparse
import base64
import hashlib
import importlib.util
import json
import os
import sys
import time
from concurrent.futures import ThreadPoolExecutor

_spec = importlib.util.spec_from_file_location(
    "remote", os.path.join(os.path.dirname(os.path.abspath(__file__)), "remote.py"))
remote = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(remote)

UP_BYTES = 1800          # 每片原始字节（base64 后 2400 字符，命令压在 4000 以内）
DOWN_BYTES = 1500        # 每包请求的原始字节
DEFAULT_LANES = 4
BASE = os.environ.get("SCHAT_TUNNEL", "")


def lanes_of(base: str, n: int):
    return ["%s-fs%d" % (base, i) for i in range(1, n + 1)]


def run(name: str, job: dict, wait: float = 90.0) -> str:
    tag = "#%d%d" % (int(time.time() * 1000) % 1000000, os.getpid() % 1000)
    payload = tag + "\n" + json.dumps(job, ensure_ascii=False, separators=(",", ":"))
    if len(payload.encode()) > 3900:
        raise RuntimeError("作业太大（%d 字节）" % len(payload.encode()))
    r = remote.push(name, payload)
    if not r.get("ok"):
        raise RuntimeError("入队失败: %s" % r)

    deadline = time.time() + wait
    while time.time() < deadline:
        time.sleep(1.5)
        for item in remote.out(name).get("items", []):
            if tag in item["body"]:
                head, sep, rest = item["body"].partition("\n---\n")
                if not sep:
                    raise RuntimeError("回执格式不对: %r" % item["body"][:120])
                meta = dict(l.split("=", 1) for l in head.split("\n")[1:] if "=" in l)
                if meta.get("exit", "0") not in ("0", ""):
                    raise RuntimeError(rest.strip()[:300])
                return rest
    raise RuntimeError("车道 %s 没响应（tunnel.ps1 停了？）" % name)


def _base(args) -> str:
    b = args.name or BASE
    if not b:
        raise SystemExit("需要基名：--name DESKTOP-XXXX，或设环境变量 SCHAT_TUNNEL")
    return b


def _parallel(tasks, workers: int, label: str):
    """tasks: [(lane, job)]，全部并发跑；返回 {index: 结果}。"""
    out, done = {}, 0
    t0 = time.time()
    with ThreadPoolExecutor(max_workers=max(1, workers)) as ex:
        futs = {ex.submit(run, lane, job): i for i, (lane, job) in enumerate(tasks)}
        for f in futs:
            pass
        from concurrent.futures import as_completed
        for f in as_completed(futs):
            i = futs[f]
            out[i] = f.result()          # 异常往上抛，别静默
            done += 1
            if done % 2 == 0 or done == len(tasks):
                print("  %s %d/%d  %.0fs" % (label, done, len(tasks), time.time() - t0))
    return out


def cmd_ping(args) -> int:
    for lane in lanes_of(_base(args), args.lanes):
        try:
            print("%-24s %s" % (lane, run(lane, {"op": "ping"}, wait=40).strip()))
        except Exception as e:
            print("%-24s 不可用：%s" % (lane, e))
    return 0


def cmd_ls(args) -> int:
    body = run(lanes_of(_base(args), args.lanes)[0], {"op": "list"}).strip()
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
    base, lanes = _base(args), lanes_of(_base(args), args.lanes)
    local = args.local
    name = args.remote or os.path.basename(local)
    data = open(local, "rb").read()
    print("上传 %s（%d 字节，%d 车道，每片 %d 字节）" % (name, len(data), len(lanes), UP_BYTES))

    # 第一片单独同步跑：它负责创建/截断文件，必须先落地
    first = data[:UP_BYTES]
    run(lanes[0], {"op": "put", "name": name, "first": True,
                   "b64": base64.b64encode(first).decode(), "off": 0})
    off = len(first)

    tasks = []
    while off < len(data):
        ch = data[off:off + UP_BYTES]
        lane = lanes[len(tasks) % len(lanes)]
        tasks.append((lane, {"op": "put", "name": name, "off": off,
                             "b64": base64.b64encode(ch).decode()}))
        off += len(ch)

    t0 = time.time()
    if tasks:
        _parallel(tasks, len(lanes), "片")
    print("完成 %d 字节，用时 %.0f 秒（%.1f KB/s）"
          % (len(data), time.time() - t0, len(data) / 1024.0 / max(0.1, time.time() - t0)))
    return 0


def cmd_get(args) -> int:
    base, lanes = _base(args), lanes_of(_base(args), args.lanes)
    remote_name = args.remote_file
    out_path = args.local or remote_name

    size_txt = run(lanes[0], {"op": "stat", "name": remote_name}).strip()
    size = int(size_txt.split("=", 1)[1])
    print("下载 %s（%d 字节，%d 车道，每包 %d 字节）" % (remote_name, size, len(lanes), DOWN_BYTES))

    tasks = []
    for i, off in enumerate(range(0, size, DOWN_BYTES)):
        lane = lanes[i % len(lanes)]
        tasks.append((lane, {"op": "get", "name": remote_name, "off": off, "len": DOWN_BYTES}))

    t0 = time.time()
    results = _parallel(tasks, len(lanes), "包") if tasks else {}

    buf = bytearray(size)
    for i, b64 in results.items():
        off = i * DOWN_BYTES
        chunk = base64.b64decode(b64.strip())
        buf[off:off + len(chunk)] = chunk

    open(out_path, "wb").write(bytes(buf))
    sha = hashlib.sha256(bytes(buf)).hexdigest()
    dur = max(0.1, time.time() - t0)
    print("落盘 %s  %d 字节  sha256=%s" % (out_path, len(buf), sha[:16]))
    print("用时 %.0f 秒（%.1f KB/s）" % (dur, size / 1024.0 / dur))
    return 0


def cmd_rm(args) -> int:
    print(run(lanes_of(_base(args), args.lanes)[0],
              {"op": "del", "name": args.remote_file}).strip())
    return 0


def cmd_purge(args) -> int:
    print(run(lanes_of(_base(args), args.lanes)[0], {"op": "purge"}).strip())
    return 0


def main() -> int:
    ap = argparse.ArgumentParser(description="文件隧道（Windows 目标机当文件服务器，多车道并行）")
    ap.add_argument("--name", default=None, help="基名，车道为 <基名>-fs1..fsN")
    ap.add_argument("--lanes", type=int, default=DEFAULT_LANES, help="并发车道数（默认 4）")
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
    return args.func(args)


if __name__ == "__main__":
    raise SystemExit(main())
