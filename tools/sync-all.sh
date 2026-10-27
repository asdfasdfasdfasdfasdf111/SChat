#!/bin/zsh
# 一条命令：从 ui/screens.json 重新生成两端界面常量 → 编 Android → 打包 WP 源码。
# 用法：./tools/sync-all.sh          （只生成，不编译）
#       ./tools/sync-all.sh --build  （生成 + 编 APK）
set -e
cd "$(dirname "$0")/.."

echo "① 生成两端界面常量"
python3 tools/gen-ui.py

echo "② 校验两端是否一致"
python3 - <<'PY'
import re, pathlib
kt = pathlib.Path("app/src/main/java/com/mango/chat/UiSpec.kt").read_text(encoding="utf-8")
cs = pathlib.Path.home() / "Downloads/SChat-WP/SChat/UiSpec.cs"
if not cs.exists():
    print("   （WP 目录不在，跳过）"); raise SystemExit
cs = cs.read_text(encoding="utf-8")
def grab(t, pat):
    m = re.search(pat, t); return m.group(1) if m else None
for name, pat in [("ACCENT", r'ACCENT = "([^"]+)"|Accent = "([^"]+)"')]:
    pass
a_kt = grab(kt, r'ACCENT = "([^"]+)"'); a_cs = grab(cs, r'Accent = "([^"]+)"')
t_kt = grab(kt, r'TITLE_SIZE = (\d+)');  t_cs = grab(cs, r'TitleSize = (\d+)')
ok = (a_kt == a_cs) and (t_kt == t_cs)
print(f"   强调色 {a_kt} / {a_cs} · 标题字号 {t_kt} / {t_cs} →", "一致" if ok else "不一致！")
raise SystemExit(0 if ok else 1)
PY

echo "③ 打包 WP 源码"
cd "$HOME/Downloads/SChat-WP" && rm -f ../SChat-WP.zip && zip -qr ../SChat-WP.zip SChat -x "*.DS_Store" && cd - >/dev/null
echo "   ~/Downloads/SChat-WP.zip"

if [[ "${1:-}" == "--build" ]]; then
  echo "④ 编译 APK"
  JAVA_HOME=/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home ./gradlew :app:assembleRelease --offline -q
  echo "   app/build/outputs/apk/release/app-release.apk"
fi
echo "完成"
