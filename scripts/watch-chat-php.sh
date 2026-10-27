#!/bin/zsh
# 盯线上 backend/chat.php：每 20 秒问一次，最多 WATCH_SECONDS 秒（默认 600）。
#
# 为什么要绕模拟器：这台机器的 shell 出不了网（curl 到 443/80 都是 000），
# 但模拟器有网，所以探测通过 `adb shell ... nc` 发出去。
#
# 判据：
#   - 拿到 slowAES 挑战页                        → 服务器活着、chat.php 被 PHP 解析
#   - 解出 __test cookie 后拿到 {"error":"未登录"} → 文件语法正常
#   - 变成 500 / 空白 / PHP 报错文本              → 文件可能被传坏
set -u
export PATH=$PATH:$HOME/Library/Android/sdk/platform-tools
SERIAL="${ADB_SERIAL:-emulator-5554}"
TARGET="${TARGET:-h-plus.gt.tc}"
Q="${Q:-/backend/chat.php?action=chats}"
LIMIT="${WATCH_SECONDS:-600}"
STEP="${STEP:-20}"
HERE="${0:A:h}"
DEADLINE=$((SECONDS + LIMIT))
n=0
ok=0
last=""

adb_() { adb -s "$SERIAL" "$@"; }

ask() { # $1 = extra raw header line (may be empty)
  adb_ shell "printf 'GET $Q HTTP/1.0\r\nHost: $TARGET\r\n$1\r\n' | timeout 12 nc $TARGET 80" 2>/dev/null
}

solve() { # stdin: slowAES 挑战页 -> 十六进制 cookie（不是挑战页就空）
  python3 "$HERE/solve-challenge.py"
}
echo "开始盯 $TARGET$Q ，最多 ${LIMIT}s，每 ${STEP}s 一次"
while (( SECONDS < DEADLINE )); do
  n=$((n + 1))
  first=$(ask "")
  cookie=$(print -r -- "$first" | solve)
  if [[ -n "$cookie" ]]; then
    body=$(ask "Cookie: __test=$cookie")
    body=$(print -r -- "$body" | tail -c 160 | tr -d '\r\n')
    ok=$((ok + 1))
  else
    body="(没有挑战页 — 连不上，或文件不是 PHP)"
  fi
  if [[ "$body" != "$last" ]]; then
    echo "[$(date +%H:%M:%S)] #$n 变化 → $body"
    last="$body"
  else
    echo "[$(date +%H:%M:%S)] #$n 同上"
  fi
  sleep $STEP
done

echo "—— ${LIMIT}s 到，共探测 $n 次，正常应答 $ok 次 ——"
echo "最后一次：$last"
