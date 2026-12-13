#!/bin/bash
# 起一个干净的本地测试网关（不碰线上、不碰仓库文件），供页面端到端测试使用
set -u
T=/tmp/schat-gw-test
NODE=/Users/apple/.workbuddy/binaries/node/versions/22.22.2-3/bin/node
rm -rf "$T"
cp -R /Users/apple/Downloads/111/mangochat/cloud/gateway "$T"
cd "$T" || exit 1
PORT=3999 SCHAT_CLOUD_KEY=local-dummy SCHAT_ADMIN_KEY=testkey-123 "$NODE" server.js > "$T/server.log" 2>&1 &
echo $!
