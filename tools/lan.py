#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
局域网直连通道 —— 不走互联网，所以：不烧主机 hits、不要密码、没有账号、速度快到局域网带宽。

Windows 那台跑 `SChat-Remote/lan_agent.ps1`（TCP 8730 / UDP 8731），这边这样用：

    python3 tools/lan.py                       # 广播找机器 → 选一台 → 进交互
    python3 tools/lan.py find                  # 只列出局域网里的机器
    python3 tools/lan.py "DESKTOP-X" ls        # 列文件（默认看 agent 的文件目录）
    python3 tools/lan.py "DESKTOP-X" exec "ipconfig"
    python3 tools/lan.py "DESKTOP-X" put  ./big.zip big.zip
    python3 tools/lan.py "DESKTOP-X" get  big.zip ./big.zip
    python3 tools/lan.py "DESKTOP-X" rm   big.zip

文件传输是分块并行的（默认 8 条连接），1GB 也就几十秒；命令走 `powershell -EncodedCommand`，
和互联网那条通道同一套执行逻辑，但延迟从 1~3 秒降到局域网 RTT。
"""
import argparse
import base64
import json
import os
import socket
import sys
import time
from concurrent.futures import ThreadPoolExecutor

UDP_PORT = 8731
TCP_PORT = 8730
CHUNK = 256 * 1024
UP_PARALLEL = 8
DOWN_PARALLEL = 8


# ---------------------------------------------------------------- 发现
def discover(wait: float = 1.5):
    """广播一问，收集所有应答。返回 [{'host':..,'ip':..,'port':..}, ...]"""
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
    s.settimeout(0.3)
    for m in (255,):
        try:
            s.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, m)
        except Exception:
            pass
    found = {}
    deadline = time.time() + wait
    try:
        s.sendto(b"SChat-DISCOVER", ("255.255.255.255", UDP_PORT))
        try:
            s.sendto(b"SChat-DISCOVER", ("127.0.0.1", UDP_PORT))
        except Exception:
            pass
        while time.time() < deadline:
            try:
                data, addr = s.recvfrom(2048)
            except socket.timeout:
                continue
            txt = data.decode("utf-8", "replace")
            parts = txt.split()
            if len(parts) >= 3 and parts[0] == "SChat-HERE":
                found[addr[0]] = {"host": parts[1], "ip": addr[0], "port": int(parts[2])}
    finally:
        s.close()
    return list(found.values())


# ---------------------------------------------------------------- 单请求
class Conn:
    def __init__(self, ip: str, port: int = TCP_PORT, timeout: float = 600):
        self.sock = socket.create_connection((ip, port), timeout=timeout)
        self.sock.settimeout(timeout)
        self.buf = b""

    def call(self, req: dict) -> dict:
        self.sock.sendall((json.dumps(req, ensure_ascii=False) + "\n").encode("utf-8"))
        while b"\n" not in self.buf:
            data = self.sock.recv(65536)
            if not data:
                raise RuntimeError("连接被关闭")
            self.buf += data
        line, self.buf = self.buf.split(b"\n", 1)
        return json.loads(line.decode("utf-8", "replace"))

    def close(self):
        try:
            self.call({"op": "bye"})
        except Exception:
            pass
        try:
            self.sock.close()
        except Exception:
            pass


def one(ip: str, port: int, req: dict, timeout: float = 600) -> dict:
    c = Conn(ip, port, timeout)
    try:
        return c.call(req)
    finally:
        try:
            c.sock.close()
        except Exception:
            pass


# ---------------------------------------------------------------- 定位机器
def resolve(name: str, wait: float = 2.0):
    hosts = discover(wait)
    if not hosts:
        raise SystemExit("局域网里没找到在跑 lan_agent.ps1 的机器")
    for h in hosts:
        if name == "" or h["host"].lower() == name.lower() or h["ip"] == name:
            return h
    raise SystemExit("没找到 %s。现在能找到：%s" % (
        name, ", ".join("%s(%s)" % (h["host"], h["ip"]) for h in hosts)))


def pick(wait: float = 2.0):
    hosts = discover(wait)
    if not hosts:
        print("局域网里没有机器在跑 lan_agent.ps1。")
        print("在那台 Windows 上跑：powershell -ExecutionPolicy Bypass -File lan_agent.ps1")
        return None
    print("局域网里的机器：")
    for i, h in enumerate(hosts, 1):
        print("  %d. ● %-22s %s" % (i, h["host"], h["ip"]))
    try:
        sel = input("\n选一个（回车退出）: ").strip()
    except (EOFError, KeyboardInterrupt):
        return None
    if not sel.isdigit() or not (1 <= int(sel) <= len(hosts)):
        return None
    return hosts[int(sel) - 1]


# ---------------------------------------------------------------- 传输
def do_put(host, local, remote):
    size = os.path.getsize(local)
    parts = []
    off = 0
    with open(local, "rb") as f:
        while off < size:
            parts.append((off, f.read(CHUNK)))
            off += len(parts[-1][1])
    print("上传 %s（%.1f MB，%d 片，%d 并发）" % (remote, size / 1048576.0, len(parts), UP_PARALLEL))

    def send(i):
        off, buf = parts[i]
        req = {"op": "put", "name": remote, "off": off,
               "b64": base64.b64encode(buf).decode(), "first": i == 0}
        return one(host["ip"], host["port"], req)

    t0 = time.time()
    if parts:
        parts[0] = parts[0]
        # 第一片先落地（负责建/截断文件）
        one(host["ip"], host["port"], {"op": "put", "name": remote, "off": 0,
                                       "b64": base64.b64encode(parts[0][1]).decode(), "first": True})
    rest = list(range(1, len(parts)))
    if rest:
        with ThreadPoolExecutor(max_workers=UP_PARALLEL) as ex:
            for n, _ in enumerate(ex.map(send, rest), 1):
                if n % 8 == 0 or n == len(rest):
                    print("  %d/%d  %.1f MB/s" % (n + 1, len(parts), (size / 1048576.0) / max(0.1, time.time() - t0)))
    st = one(host["ip"], host["port"], {"op": "stat", "name": remote})
    print("完成：远端 %s 字节，用时 %.1f 秒" % (st.get("size", "?"), time.time() - t0))


def do_get(host, remote, local):
    st = one(host["ip"], host["port"], {"op": "stat", "name": remote})
    if not st.get("ok"):
        raise SystemExit("远端没有这个文件：" + remote)
    total = int(st["size"])
    offsets = list(range(0, total, CHUNK))
    print("下载 %s（%.1f MB，%d 片，%d 并发）" % (remote, total / 1048576.0, len(offsets), DOWN_PARALLEL))

    def fetch(off):
        return one(host["ip"], host["port"], {"op": "get", "name": remote, "off": off, "len": CHUNK})

    t0 = time.time()
    buf = bytearray(total)
    with ThreadPoolExecutor(max_workers=DOWN_PARALLEL) as ex:
        for n, r in enumerate(ex.map(fetch, offsets), 1):
            if not r.get("ok"):
                if r.get("eof"):
                    continue
                raise SystemExit("下载失败：" + str(r.get("err")))
            chunk = base64.b64decode(r["b64"])
            off = int(r["off"])
            buf[off:off + len(chunk)] = chunk
            if n % 8 == 0 or n == len(offsets):
                print("  %d/%d  %.1f MB/s" % (n, len(offsets), (total / 1048576.0) / max(0.1, time.time() - t0)))
    with open(local, "wb") as f:
        f.write(bytes(buf))
    print("落盘 %s  %d 字节，用时 %.1f 秒" % (local, total, time.time() - t0))


# ---------------------------------------------------------------- 交互
def shell(host):
    c = Conn(host["ip"], host["port"])
    hello = c.call({"op": "hello"})
    print("已连上 %s（%s）  目录 %s" % (hello.get("host"), host["ip"], hello.get("root")))
    print("直接打命令；/ls /put /get /rm 走文件通道；空行退出\n")
    while True:
        try:
            line = input("%s> " % hello.get("host")).strip()
        except (EOFError, KeyboardInterrupt):
            break
        if not line:
            break
        try:
            if line.startswith("/ls"):
                r = c.call({"op": "ls"})
                for it in r.get("items", []):
                    print("  %-40s %10d  %s" % (it["name"], it["size"], it["time"]))
            elif line.startswith("/put "):
                _, local, remote = (line.split(None, 2) + [os.path.basename(line.split()[-1])])[:3]
                c.close()
                do_put(host, local, remote)
                c = Conn(host["ip"], host["port"])
            elif line.startswith("/get "):
                _, remote, local = (line.split(None, 2) + [remote if False else os.path.basename(line.split()[-1])])[:3]
                c.close()
                do_get(host, remote, local)
                c = Conn(host["ip"], host["port"])
            elif line.startswith("/rm "):
                print(c.call({"op": "del", "name": line[4:].strip()}))
            else:
                r = c.call({"op": "exec", "cmd": line})
                print(r.get("out", "").rstrip())
                print("[exit %s]" % r.get("exit"))
        except Exception as e:
            print("出错：%s" % e)
    c.close()
    return 0


def main() -> int:
    ap = argparse.ArgumentParser(description="SChat 局域网直连通道")
    ap.add_argument("host", nargs="?", default=None, help="机器名或 IP；省略则列出所有机器让你选")
    ap.add_argument("action", nargs="?", default=None,
                    choices=[None, "find", "exec", "ls", "put", "get", "rm", "roots"])
    ap.add_argument("a1", nargs="?")
    ap.add_argument("a2", nargs="?")
    args = ap.parse_args()

    # `find` 可能被 argparse 吃进 host 位
    if args.action is None and args.host in ("find", "list", "ls-hosts"):
        args.host, args.action = None, "find"

    if args.action == "find":
        hosts = discover()
        if not hosts:
            print("（没找到）")
        for h in hosts:
            print("%-24s %s:%d" % (h["host"], h["ip"], h["port"]))
        return 0

    if args.host is None:
        h = pick()
        if h is None:
            return 1
        return shell(h)

    host = resolve(args.host)

    if args.action is None:
        return shell(host)
    if args.action == "exec":
        r = one(host["ip"], host["port"], {"op": "exec", "cmd": args.a1 or ""})
        print(r.get("out", "").rstrip())
        return 0 if r.get("exit") == 0 else 1
    if args.action == "ls":
        r = one(host["ip"], host["port"], {"op": "ls", "dir": args.a1 or ""})
        print("目录：" + str(r.get("dir")))
        for it in r.get("items", []):
            print("  %-44s %10d  %s" % (it["name"], it["size"], it["time"]))
        return 0
    if args.action == "roots":
        print(one(host["ip"], host["port"], {"op": "roots"}).get("roots"))
        return 0
    if args.action == "put":
        do_put(host, args.a1, args.a2 or os.path.basename(args.a1))
        return 0
    if args.action == "get":
        do_get(host, args.a1, args.a2 or os.path.basename(args.a1))
        return 0
    if args.action == "rm":
        print(one(host["ip"], host["port"], {"op": "del", "name": args.a1}))
        return 0
    return 2


if __name__ == "__main__":
    raise SystemExit(main())
