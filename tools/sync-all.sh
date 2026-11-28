#!/bin/zsh
# 一条命令出 Windows Phone 版。
#
#   ./tools/sync-all.sh            翻译 + 校验 + 打包
#   ./tools/sync-all.sh --build    再把 Android APK 编出来
#   ./tools/sync-all.sh --check    只校验，不打包（CI / 提交前用）
#
# 「翻译」翻的是能机械翻的四层契约：样式数字、路由清单、接口清单、界面文案。
# 翻不了的（Compose → XAML 的逐条对应）不硬翻，而是由 gen-wp.py 列进 SChat/GAPS.md 点名，
# 所以 Windows 端不会静默落后于 Android。
# pipefail 必须开：`python3 gen-wp.py | sed ...` 这种写法里，$? 是 sed 的退出码，
# 翻译校验的失败会被静默吞掉（这次就吞了一条「boot 没登记」）。
set -euo pipefail
cd "$(dirname "$0")/.."
# 源码已经进仓库（clients/），优先用仓库里的；没有才回退到 ~/Downloads 的老布局
if [ -d clients/SChat-WP ]; then WP="clients/SChat-WP"; else WP="$HOME/Downloads/SChat-WP"; fi
export WP
MODE="${1:-}"

echo "① Android → 两端共享的样式/页面常量（ui/screens.json）"
python3 tools/gen-ui.py | sed 's/^/   /'

echo "② Android → Windows：路由 / 接口 / 文案（gen-wp.py）"
if ! python3 tools/gen-wp.py | sed 's/^/   /'; then
  echo "   ✗ 翻译校验没通过：上面带 !! 的行是不一致的地方。修完再跑。"
  exit 1
fi

echo "②b Android → Windows：布局树转译（transpile-ui.py，表驱动）"
if ! python3 tools/transpile-ui.py | sed 's/^/   /'; then
  echo "   ✗ 有 Composable 映射不上：补 tools/transpile-ui.py 的 ELEMENT / PROJECT 表，别手改产物。"
  exit 1
fi

echo "③b 分层体检（报事实，不下判决）"
# 只有结构事实（环、core 反向依赖）才拦截；跨层引用只列出来给人看。
# 发布前想看严一点就跑：python3 tools/check-layers.py --strict
if ! python3 tools/check-layers.py --list | sed 's/^/   /'; then
  echo "   ✗ 出现结构事实问题（环 / core 引用上层）。这个不是口味问题，改掉再跑。"
  exit 1
fi

echo "③ 两端一致性断言"
python3 - <<'PY'
import json, pathlib, re, sys

root = pathlib.Path(".")
import os
wp = pathlib.Path(os.environ.get("WP", "clients/SChat-WP")) / "SChat"
if not wp.exists():
    wp = pathlib.Path.home() / "Downloads" / "SChat-WP/SChat"
kt = (root / "app/src/main/java/com/mango/chat/UiSpec.kt").read_text(encoding="utf-8")
cs = (wp / "UiSpec.cs").read_text(encoding="utf-8")
spec = (wp / "Spec.g.cs").read_text(encoding="utf-8")
screens = json.loads((root / "ui/screens.json").read_text(encoding="utf-8"))

def grab(text, pat):
    m = re.search(pat, text)
    return m.group(1) if m else None

checks = []
def same(name, a, b):
    checks.append((name, a, b, a == b))

same("强调色", grab(kt, r'ACCENT = "([^"]+)"'), grab(cs, r'Accent = "([^"]+)"'))
same("底色", grab(kt, r'BACKGROUND = "([^"]+)"'), grab(cs, r'Background = "([^"]+)"'))
same("标题字号", grab(kt, r'TITLE_SIZE = (\d+)'), grab(cs, r'TitleSize = (\d+)'))
same("Pivot 字号", grab(kt, r'PIVOT_SIZE = (\d+)'), grab(cs, r'PivotSize = (\d+)'))
same("行高", grab(kt, r'ROW_HEIGHT = (\d+)'), grab(cs, r'RowHeight = (\d+)'))
same("头像", grab(kt, r'AVATAR = (\d+)'), grab(cs, r'Avatar = (\d+)'))
same("版本号", grab(kt, r'VERSION_CODE = (\d+)'), grab(cs, r'VersionCode = (\d+)'))
same("版本名", grab(kt, r'VERSION_NAME = "([^"]+)"'), grab(cs, r'VersionName = "([^"]+)"'))

kt_pivots = re.findall(r'Pivot\("([a-z]+)", "([^"]+)"', kt)
cs_pivots = re.findall(r'new Pivot\("([a-z]+)", "([^"]+)"', cs)
same("Pivot 列表", kt_pivots, cs_pivots)

routes_block = re.search(r'string\[\] Routes\s*=\s*\{(.*?)\};', spec, re.S)
spec_routes = set(re.findall(r'"([a-z]+)"', routes_block.group(1))) if routes_block else set()
cov = json.loads((root / "ui/wp-coverage.json").read_text(encoding="utf-8"))
covered = spec_routes | set(cov.get("routes", {}).keys())
want = {s["id"] for s in screens["screens"]} | {p["id"] for p in screens["pivots"]}
missing = sorted(want - covered)
checks.append(("screens.json 的每个 id 都有落点", sorted(want), sorted(want - set(missing)), not missing))
if missing:
    print("   缺落点的 id：" + "、".join(missing))

bad = 0
for name, a, b, ok in checks:
    if ok:
        print(f"   ✓ {name}: {a}")
    else:
        bad += 1
        print(f"   ✗ {name}: Android={a}  WP={b}")
if bad:
    print(f"   {bad} 处不一致")
    sys.exit(1)
print(f"   {len(checks)} 项全部一致")
PY

if [[ "$MODE" == "--check" ]]; then
  echo "④ 只校验，结束"
  exit 0
fi

echo "④ 打包源码（~/Downloads）"
python3 tools/pack-src.py | sed 's/^/   /'

if [[ "$MODE" == "--build" ]]; then
  echo "⑤ 编 Android APK"
  JAVA_HOME=/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home \
    ./gradlew :app:assembleRelease -q
  echo "   app/build/outputs/apk/release/app-release.apk"
fi

echo ""
echo "完成。Windows 端差异清单：$WP/SChat/GAPS.md"
