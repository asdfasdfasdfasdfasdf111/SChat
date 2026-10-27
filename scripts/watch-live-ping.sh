#!/bin/zsh
# 盯线上 chat.php?action=ping：等主机放行新上传的 PHP，一通过就报出来。
# 关键点：URL 每次带一个随机参数，否则 Chrome 认为「已经在这个地址」而不重新加载。
export PATH=$PATH:$HOME/Library/Android/sdk/platform-tools
A="adb -s ${ADB_SERIAL:-emulator-5554}"
BASE="http://h-plus.gt.tc/backend/chat.php?action=ping"
LIMIT=${1:-900}
END=$((SECONDS + LIMIT))
i=0
while (( SECONDS < END )); do
  i=$((i + 1))
  $A shell am start -a android.intent.action.VIEW -d "${BASE}&_=$(date +%s)" >/dev/null 2>&1
  sleep 9
  $A shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1
  $A pull /sdcard/ui.xml /tmp/ping_ui.xml >/dev/null 2>&1
  txt=$(python3 -c "
import re, io, sys
try:
    s = io.open('/tmp/ping_ui.xml', encoding='utf-8', errors='replace').read()
except Exception:
    print(''); sys.exit()
t = [x for x in re.findall(r'text=\"([^\"]*)\"', s) if x.strip()]
print(' | '.join(t[:4])[:160])
")
  echo "[$(date +%H:%M:%S)] #$i ${txt:-(空)}"
  case "$txt" in
    *403*) : ;;
    *ok*|*build*)
      echo "[$(date +%H:%M:%S)] === 通了 === $txt"
      exit 0;;
  esac
  sleep 36
done
echo "[$(date +%H:%M:%S)] 到时间还没放行"
