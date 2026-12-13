#!/usr/bin/env python3
"""SChat 客户端诊断日志接收端。

客户端 Api 会把日志 POST 到 http://192.168.1.27:8099/log。
之前这个脚本放在 /tmp，一次清理就丢了，日志全推给空气 —— 所以挪进仓库。

用法：python3 tools/logrecv/server.py [端口]
日志：tools/logrecv/schatlog.txt（追加写）
"""
import sys, json, datetime, pathlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 8099
OUT = pathlib.Path(__file__).parent / "schatlog.txt"

class H(BaseHTTPRequestHandler):
    def _cors(self):
        self.send_header("Access-Control-Allow-Origin", "*")
        self.send_header("Access-Control-Allow-Headers", "*")
        self.send_header("Access-Control-Allow-Methods", "POST, GET, OPTIONS")

    def do_OPTIONS(self):
        self.send_response(204); self._cors(); self.end_headers()

    def do_GET(self):
        # 便于用浏览器直接看最后若干行
        try:
            tail = OUT.read_text(encoding="utf-8", errors="ignore").splitlines()[-200:]
        except Exception:
            tail = []
        body = "\n".join(tail).encode()
        self.send_response(200); self._cors()
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers(); self.wfile.write(body)

    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(n) if n else b""
        ts = datetime.datetime.now().strftime("%H:%M:%S")
        try:
            obj = json.loads(raw.decode("utf-8", "ignore"))
            text = obj.get("text") or obj.get("log") or json.dumps(obj, ensure_ascii=False)
        except Exception:
            text = raw.decode("utf-8", "ignore")
        with OUT.open("a", encoding="utf-8") as f:
            for line in str(text).splitlines():
                f.write(f"[{ts}] {line}\n")
        self.send_response(200); self._cors()
        self.send_header("Content-Type", "text/plain")
        self.end_headers(); self.wfile.write(b"ok")

    def log_message(self, *a):
        pass

if __name__ == "__main__":
    OUT.touch()
    print(f"listening 0.0.0.0:{PORT}  ->  {OUT}")
    ThreadingHTTPServer(("0.0.0.0", PORT), H).serve_forever()
