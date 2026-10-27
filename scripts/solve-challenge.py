#!/usr/bin/env python3
"""读完 slowAES 挑战页，打印 __test cookie 的十六进制值；不是挑战页就什么都不打印。

和 App 里 HPlus.kt 的 solveChallenge 是同一件事：AES-128-CBC 解密 c，key=a，iv=b，
明文转 hex 就是 cookie。这里用 openssl 做那块，避免依赖 pycryptodome。
"""
import sys, re, subprocess, binascii

page = sys.stdin.read()

def grab(pat):
    m = re.search(pat, page)
    return m.group(1) if m else ""

a = grab(r'var a=toNumbers\("([0-9a-f]+)"\)')
b = grab(r'b=toNumbers\("([0-9a-f]+)"\)')
c = grab(r'c=toNumbers\("([0-9a-f]+)"\)')
if not (a and b and c):
    raise SystemExit(0)

plain = subprocess.run(
    ["openssl", "enc", "-aes-128-cbc", "-d", "-nopad", "-K", a, "-iv", b],
    input=binascii.unhexlify(c), capture_output=True,
).stdout
sys.stdout.write(binascii.hexlify(plain).decode())
