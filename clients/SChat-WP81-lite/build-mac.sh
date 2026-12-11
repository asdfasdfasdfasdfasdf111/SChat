#!/bin/bash
# Mac 上编 WP8.1 XAP（不需要 Windows）。踩过的坑见 build/README。
# 依赖：brew install mono msitools；引用库已从 ISO 解到 ~/wp81refs（首次跑会自动解）。
set -e
export PATH=/opt/homebrew/bin:$PATH
HERE="$(cd "$(dirname "$0")" && pwd)"
SRC="$HERE/src"
OUT=/tmp/wp81build
REFDIR=/tmp/wp81ref

# 1) 引用库：优先 /tmp/wp81ref（无空格），否则从 ~/wp81refs 拷
if [ ! -d "$REFDIR" ] || [ -z "$(ls -A "$REFDIR" 2>/dev/null)" ]; then
  mkdir -p "$REFDIR"
  BASE=~/wp81refs/"Reference Assemblies/Microsoft/Framework/WindowsPhone/v8.1"
  if [ ! -d "$BASE" ]; then
    echo "解引用库：需要 ~/Downloads/windowsphone81sdkupdate1.iso"
    hdiutil attach -nobrowse -mountpoint /tmp/wpiso ~/Downloads/windowsphone81sdkupdate1.iso >/dev/null 2>&1 || true
    mkdir -p ~/wp81refs
    (cd ~/wp81refs && msiextract /tmp/wpiso/packages/WindowsPhone81GDR1SDK/WindowsPhoneSdk-ARM.msi >/dev/null)
    hdiutil detach /tmp/wpiso >/dev/null 2>&1 || true
  fi
  cp "$BASE"/*.dll "$REFDIR"/
fi

# 2) 编译（/noconfig 在命令行；引用全目录避开 CS1703）
mkdir -p "$OUT"
REFS=""
for d in "$REFDIR"/*.dll; do REFS="$REFS -r:$d"; done
mcs -nostdlib -noconfig -target:library -out:"$OUT/SChat.dll" $REFS "$SRC"/*.cs "$SRC"/Pages/*.cs
echo "DLL: $(ls -la "$OUT/SChat.dll" | awk '{print $5}') bytes"

# 3) 打 XAP：逐条 CreateEntry，条目名强制 /（CreateFromDirectory 写 \ 手机解不开）
python3 "$HERE/build/mkxap.py" "$OUT/SChat.dll" "$HERE/SChat.xap"
echo "XAP: $(stat -f%z "$HERE/SChat.xap") bytes"
echo "SHA256: $(shasum -a 256 "$HERE/SChat.xap" | cut -d' ' -f1)"
echo ""
echo "注意：mcs 会写入随机 MVID，重建出来的 XAP 哈希必然变化。"
echo "每次重新构建并发布时，必须同步更新线上 SChat-WP81.json 的 size/sha256，"
echo "否则元数据与实际文件不符（本项目历史上已因类似漂移踩过三次坑）。"
