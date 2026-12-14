#!/bin/bash
# SChat W10M（新 UWP 客户端）Mac 侧出包脚本：打包 → 传 Win11 → 编译 → 取回 appx。
#
# 用法： bash build.sh
# 前置： Win11 在线（192.168.1.64:2222）。掉线就先让用户开机，别反复重试。
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
SRC="$HERE/src"
PROJ="$SRC/SChat.W10M"
OUT="$HOME/Desktop/SChat-W10M"
mkdir -p "$OUT"

echo "== 1. 探活 Win11"
if ! nc -z -w 5 192.168.1.64 2222 2>/dev/null; then
  echo "Win11 掉线（192.168.1.64:2222 不通）。请开机后重试。"
  exit 1
fi

echo "== 2. 打包源码"
TMP="$(mktemp -d /tmp/w10m.XXXXXX)"
COPYFILE_DISABLE=1 tar czf "$TMP/w10m.tgz" -C "$SRC" --exclude='bin' --exclude='obj' --exclude='AppPackages' --exclude='._*' .
scp -q -o ConnectTimeout=20 -i ~/.ssh/w11 -P 2222 "$TMP/w10m.tgz" 'asus@192.168.1.64:C:/Users/ASUS/w10m.tgz'

echo "== 3. 上传构建脚本"
scp -q -o ConnectTimeout=20 -i ~/.ssh/w11 -P 2222 "$HERE/build-win11.ps1" 'asus@192.168.1.64:C:/Users/ASUS/build-w10m.ps1'

echo "== 4. 编译"
ssh -i ~/.ssh/w11 -p 2222 -o ConnectTimeout=20 asus@192.168.1.64 \
  'powershell -NoProfile -ExecutionPolicy Bypass -Command "if (Test-Path C:\Users\ASUS\w10m) { Remove-Item C:\Users\ASUS\w10m -Recurse -Force }; New-Item -ItemType Directory C:\Users\ASUS\w10m\src | Out-Null; tar xzf C:\Users\ASUS\w10m.tgz -C C:\Users\ASUS\w10m\src; & C:\Users\ASUS\build-w10m.ps1"' \
  2>&1 | tr -d '\000' | tee "$TMP/build.log" | tail -60

echo "== 5. 取回 appx"
scp -q -o ConnectTimeout=20 -i ~/.ssh/w11 -P 2222 'asus@192.168.1.64:C:/Users/ASUS/SChat-W10M.appx' "$OUT/SChat-W10M.appx"
ls -la "$OUT/SChat-W10M.appx"
echo "== DONE -> $OUT/SChat-W10M.appx"
