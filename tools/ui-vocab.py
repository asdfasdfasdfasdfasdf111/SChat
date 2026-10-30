#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
量一下 Android 的界面代码到底有多少是「可机械转译到 WinUI」的。

背景
----
用户的想法是「一端写完直接转成另一端」。这件事成不成，取决于界面代码有没有
被约束在一个**小的、封闭的**子集里。这个脚本就是量这个子集的。

分三类统计（只扫 feature/ 和 app/，ui/ 是部件实现本身，不扫）：

  LAYOUT  布局与静态呈现 —— 有确定的 XAML 等价物，可以生成
  STATE   状态与侧效（remember / LaunchedEffect / 事件回调）—— 必须各端手写，不能生成
  NATIVE  子集外的能力（Canvas 自绘、Dialog、动画高级用法）—— 生成不了，只能各端实现

退出码 1 表示出现了「子集外的布局原语」，也就是转译会漏东西 —— 新增界面时拿它拦一道。

用法： python3 tools/ui-vocab.py [--verbose]
"""
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "app/src/main/java/com/mango/chat"

# 有确定 XAML 等价物的布局容器
CONTAINERS = {
    "Column": "StackPanel Orientation=Vertical",
    "Row": "StackPanel Orientation=Horizontal",
    "Box": "Grid",
    "LazyColumn": "ListView（或 ScrollViewer+ItemsRepeater）",
    "LazyRow": "ListView Orientation=Horizontal",
}

# 有确定 XAML 等价物的叶子
LEAVES = {
    "Text": "TextBlock",
    "Image": "Image",
    "Icon": "FontIcon",
    "Divider": "Border/Rectangle",
    "Spacer": "（尺寸占位）",
}

# 尺寸类修饰符：高度冗余，全部可映射
MODIFIERS = {
    "height": "Height", "width": "Width", "size": "Width+Height",
    "padding": "Padding", "weight": "Grid 行列 * 权重",
    "fillMaxWidth": "HorizontalAlignment=Stretch", "fillMaxSize": "Stretch*2",
    "widthIn": "MinWidth/MaxWidth", "clickable": "Tapped", "align": "H/V Alignment",
    "imePadding": "InputPane 边距", "animateItem": "ItemContainerTransitions",
    "metroContinuum": "（无对应，需自实现）",
}

# 状态与侧效：允许使用，但属于「各端手写」部分，不计入可转译
STATE_FUNCS = {
    "remember", "rememberSaveable", "rememberCoroutineScope", "rememberLazyListState",
    "LaunchedEffect", "DisposableEffect", "derivedStateOf", "mutableStateOf",
    "mutableStateListOf", "mutableStateMapOf", "collectAsState", "produceState",
    "snapshotFlow", "animateFloatAsState", "animateColorAsState", "rememberInfiniteTransition",
    "infiniteRepeatable", "animateFloat", "AnimatedVisibility", "Crossfade",
}

# 子集外：生成不了
NATIVE_ONLY = {
    "Canvas": "自绘，XAML 要 WriteableBitmap/Composition 才能等价",
    "Dialog": "自建覆盖层，WinUI 用 ContentDialog（结构不同）",
    "drawBehind": "自绘",
    "Path": "自绘",
    "Brush.linearGradient": "自绘",
}

LAYOUT_CALL = re.compile(r"\b(" + "|".join(list(CONTAINERS) + list(LEAVES)) + r")\s*\(")
MODIFIER_USE = re.compile(r"Modifier\.([A-Za-z]+)")
STATE_CALL = re.compile(r"\b(" + "|".join(sorted(STATE_FUNCS)) + r")\s*[({]")
NATIVE_CALL = re.compile(r"\b(" + "|".join(NATIVE_ONLY.keys()) + r")\s*[({]")


def scan():
    files = sorted((SRC / "feature").rglob("*.kt")) + sorted((SRC / "app").glob("*.kt"))
    per_file = {}
    totals = {"LAYOUT": 0, "STATE": 0, "NATIVE": 0, "lines": 0}
    outside = []          # 子集外的布局原语
    modifier_kinds = {}

    for f in files:
        text = f.read_text(encoding="utf-8")
        rel = f.relative_to(SRC)
        rows = text.count("\n") + 1
        totals["lines"] += rows

        layout = len(LAYOUT_CALL.findall(text))
        state = len(STATE_CALL.findall(text))
        native = NATIVE_CALL.findall(text)

        for m in MODIFIER_USE.findall(text):
            modifier_kinds[m] = modifier_kinds.get(m, 0) + 1

        totals["LAYOUT"] += layout
        totals["STATE"] += state
        totals["NATIVE"] += len(native)
        per_file[rel] = {"layout": layout, "state": state, "native": native, "lines": rows}

        # 子集外的 Compose 原语（不是容器也不是叶子，但看起来像 UI 组件）
        for name in re.findall(r"\b([A-Z][A-Za-z0-9]+)\s*\(", text):
            if name in CONTAINERS or name in LEAVES or name in STATE_FUNCS or name in NATIVE_ONLY:
                continue
            if name in {"Box", "Column", "Row", "Text", "Spacer", "Image", "Icon", "Divider"}:
                continue
            # 只关心已知的 Compose UI 组件，避免把业务函数算进来
            if name[0].isupper() and name in {
                "Surface", "Card", "Scaffold", "TextField", "OutlinedTextField", "Button",
                "IconButton", "AlertDialog", "ModalBottomSheet", "TopAppBar", "Divider",
                "HorizontalDivider", "VerticalDivider", "Badge", "Chip", "Tab", "TabRow",
            }:
                outside.append((str(rel), name))

    return per_file, totals, outside, modifier_kinds


def main() -> int:
    verbose = "--verbose" in sys.argv
    per_file, totals, outside, modifier_kinds = scan()

    total_calls = totals["LAYOUT"] + totals["STATE"] + totals["NATIVE"]
    pct = (totals["LAYOUT"] / total_calls * 100) if total_calls else 0

    print(f"{'文件':<34} {'行数':>5} {'可转译':>7} {'状态':>5} {'要手写':>6}")
    print("-" * 62)
    for rel, d in sorted(per_file.items(), key=lambda kv: -kv[1]["layout"]):
        if d["layout"] + d["state"] + len(d["native"]) == 0:
            continue
        print(f"{str(rel):<34} {d['lines']:>5} {d['layout']:>7} {d['state']:>5} {len(d['native']):>6}")
    print("-" * 62)
    print(f"{'合计':<34} {totals['lines']:>5} {totals['LAYOUT']:>7} {totals['STATE']:>5} {totals['NATIVE']:>6}")
    print()
    print(f"界面调用点 {total_calls} 个，其中布局 {totals['LAYOUT']} 个（{pct:.0f}%）可机械转到 XAML；")
    print(f"剩下 {totals['STATE']} 个状态/侧效必须两端各写一份。")
    print()
    print(f"Modifier 词表共 {len(modifier_kinds)} 种：" + "、".join(sorted(modifier_kinds)))

    unknown_mods = sorted(set(modifier_kinds) - set(MODIFIERS))
    if unknown_mods:
        print("  未登记（新增了修饰符要补进 MODIFIERS 并想清楚 XAML 怎么表达）：" + "、".join(unknown_mods))

    if outside:
        print("\n!! 子集外的布局原语（转译会漏，先换成自有部件或补进映射）：")
        for rel, name in sorted(set(outside)):
            print(f"   {rel}: {name}")
    if verbose:
        print("\nNATIVE_ONLY 命中：")
        for rel, d in sorted(per_file.items()):
            if d["native"]:
                print(f"   {rel}: {', '.join(d['native'])}")

    return 1 if outside or unknown_mods else 0


if __name__ == "__main__":
    raise SystemExit(main())
