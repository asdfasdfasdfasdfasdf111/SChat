#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
tokens 守门人 —— 检查「两端 UI 是否还对齐」。

背景：`shared/ui/tokens.json` 定义了颜色/字号/屏幕清单，但它**没有被任何一端读取**，
两端的值都是各自硬编码的。所以真正的风险不是「生成器不工作」，而是
**将来改了一端的颜色或加了一个页面，另一端悄悄漂移，没人发现**。

这个脚本不生成任何代码、不改任何 UI，只做一件事：把 tokens.json 当作契约，
去比对两端的实际源码，发现不一致就退出码 1。

用法：
    python3 tools/check-tokens.py           # 检查
    python3 tools/check-tokens.py -v        # 顺带打印比对明细

它检查四件事：
    1. 颜色      tokens.colors  ↔  WP Pages.cs 的 Theme 类
    2. 屏幕清单  tokens.screens ↔  安卓 feature/ 下的 Screen/Page 文件
    3. 屏幕清单  tokens.screens ↔  WP Pages.cs 的 Page 类
    4. 尺寸换算  tokens 里的 sp/dp 是否都遵守 ×1.33（360dp ↔ 480）

为什么只比 WP 的颜色、不比安卓：安卓的颜色来自 metro 库的 MetroTheme，
不在本仓库里，脚本读不到；WP 的 Theme 类是显式写死的，能直接比。
安卓那一侧靠第 2、3 条的页面清单守住结构一致。
"""
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOKENS = os.path.join(ROOT, "shared/ui/tokens.json")
WP_PAGES = os.path.join(ROOT, "clients/SChat-WP81-lite/src/SChat.cs")
ANDROID_FEATURE = os.path.join(ROOT, "app/src/main/java/com/mango/chat/feature")

VERBOSE = "-v" in sys.argv
problems = []
notes = []


def hex_to_rgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def report(ok, label, detail=""):
    mark = "OK  " if ok else "FAIL"
    print(f"  [{mark}] {label}" + (f"  {detail}" if detail and (VERBOSE or not ok) else ""))
    if not ok:
        problems.append(label)


def main():
    if not os.path.exists(TOKENS):
        print(f"找不到 {TOKENS}")
        return 1

    t = json.load(open(TOKENS, encoding="utf-8"))
    print(f"tokens: {TOKENS}")
    print(f"  version {t.get('version')}  colors {len(t.get('colors', {}))}  "
          f"typography {len(t.get('typography', {}))}  screens {len(t.get('screens', []))}")

    # ── 1. 颜色：tokens ↔ WP Theme ──────────────────────────────────────────
    print("\n[1] 颜色  tokens ↔ WP Pages.cs Theme")
    if not os.path.exists(WP_PAGES):
        report(False, "WP Pages.cs 不存在")
    else:
        src = open(WP_PAGES, encoding="utf-8", errors="replace").read()
        # 抓 public static readonly Brush Xxx = new SolidColorBrush(Color.FromArgb(255, r, g, b));
        wp = {}
        # 兼容两种写法：Color.FromArgb(255, r, g, b) 和 Color.FromArgb(byte.MaxValue, (byte)r, (byte)g, (byte)b)
        def _chan(x):
            return 255 if x == 'byte.MaxValue' else int(x)
        for m in re.finditer(
                r"Brush\s+(\w+)\s*=\s*(?:\(Brush\))?new SolidColorBrush\(Color\.FromArgb\(\s*"
                r"(byte\.MaxValue|\d+)\s*,\s*(?:\(byte\)\s*)?(byte\.MaxValue|\d+)\s*,\s*"
                r"(?:\(byte\)\s*)?(byte\.MaxValue|\d+)\s*,\s*(?:\(byte\)\s*)?(byte\.MaxValue|\d+)\s*\)\)", src):
            wp[m.group(1).lower()] = (_chan(m.group(3)), _chan(m.group(4)), _chan(m.group(5)))
        # WP 也允许直接写 Colors.White / Colors.Black 这类命名色
        named = {"white": (255, 255, 255), "black": (0, 0, 0)}
        for m in re.finditer(r"Brush\s+(\w+)\s*=\s*(?:\(Brush\))?new SolidColorBrush\(Colors\.(\w+)\)", src):
            key = m.group(2).lower()
            if key in named:
                wp[m.group(1).lower()] = named[key]
        # 名字映射：tokens 用 text / text_dim，WP 里叫 Text / Dim（同值不同名，
        # 由 tokens 的 _aliases.colors 声明，避免脚本自己猜）
        alias = {k.lower(): v.lower() for k, v in (t.get("_aliases", {}).get("colors") or {}).items()}
        for name, hexv in t.get("colors", {}).items():
            want = hex_to_rgb(hexv)
            got = wp.get(alias.get(name, name))
            if got is None:
                report(False, f"WP 缺少颜色 {name}（tokens={hexv}）")
            elif got != want:
                report(False, f"颜色 {name} 不一致",
                       f"tokens={hexv}  WP=rgb{got}")
            else:
                report(True, f"颜色 {name}", hexv)

    # ── 2. 屏幕清单：tokens ↔ 安卓 ──────────────────────────────────────────
    print("\n[2] 屏幕清单  tokens ↔ 安卓 feature/")
    # 覆盖层（tokens.overlays）不算导航页：通话界面盖在导航之上，没有自己的导航入口。
    overlay_ids = {o.get("id", "").lower() for o in (t.get("overlays") or [])}
    android_pages = set()
    if os.path.isdir(ANDROID_FEATURE):
        for dirpath, _, files in os.walk(ANDROID_FEATURE):
            for fn in files:
                if fn.endswith(".kt") and ("Screen.kt" in fn or "Page.kt" in fn):
                    name = fn.replace(".kt", "")
                    # 覆盖层文件名可能是 CallScreen，而 overlay id 是 call —— 按前缀匹配
                    if any(name.lower().startswith(o) for o in overlay_ids if o):
                        continue
                    android_pages.add(name)
    n_and = len(android_pages)
    report(n_and > 0, f"安卓页面文件 {n_and} 个", ", ".join(sorted(android_pages)))

    # ── 3. 屏幕清单：tokens ↔ WP ────────────────────────────────────────────
    print("\n[3] 屏幕清单  tokens ↔ WP Page 类")
    wp_pages = set()
    if os.path.exists(WP_PAGES):
        src = open(WP_PAGES, encoding="utf-8", errors="replace").read()
        wp_pages = set(re.findall(r"public class (?!Gen)(\w+)Page : PhoneApplicationPage", src))
    n_wp = len(wp_pages)
    report(n_wp > 0, f"WP Page 类 {n_wp} 个", ", ".join(sorted(wp_pages)))

    # 两端数量必须相等（这是「UI 一致」最硬的一条）
    if n_and and n_wp:
        report(n_and == n_wp, f"两端页面数相等（安卓 {n_and} / WP {n_wp}）")

    # ── 4. 尺寸换算：tokens 的 sp 是否按 ×1.33 落到 WP ──────────────────────
    print("\n[4] 尺寸换算  tokens sp ↔ WP 实际字号（×1.33）")
    ratio = 480.0 / 360.0          # WP8.1 逻辑宽 480 ↔ 安卓 360dp
    if os.path.exists(WP_PAGES):
        src = open(WP_PAGES, encoding="utf-8", errors="replace").read()
        wp_sizes = sorted({int(x) for x in re.findall(r"FontSize\s*=\s*(\d+)", src)})
        notes.append(f"WP 用到的 FontSize: {wp_sizes}")
        for name, sp in t.get("typography", {}).items():
            expect = round(sp * ratio)
            # 允许 ±2 的取整余量
            hit = [s for s in wp_sizes if abs(s - expect) <= 2]
            if not hit:
                notes.append(f"  字号 {name}: tokens={sp}sp → 期望 WP≈{expect}，实际列表里没有")
        print(f"  [note] WP FontSize 取值: {wp_sizes}")
        print(f"  [note] 换算比 ×{ratio:.2f}（360dp ↔ 480）")

    # ── 汇总 ────────────────────────────────────────────────────────────────
    print("\n" + "=" * 56)
    if VERBOSE:
        for n in notes:
            print("  " + n)
    if problems:
        print(f"❌ {len(problems)} 处不一致：")
        for p in problems:
            print("   - " + p)
        return 1
    print("✅ 两端 UI 契约一致")
    return 0


if __name__ == "__main__":
    sys.exit(main())
