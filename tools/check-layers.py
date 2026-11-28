#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
分层体检（分级版）—— 报事实，不下判决。

为什么改成"分级"
----------------
上一版是「越层 = 退出码 1」。那等于把我自己写的一张表当成真理：
只要定义什么是"越层"，我就能证明任何仓库都在越层。
对人立规矩没问题（规矩是共识，人能自己判断例外）；对机器不能这样用——
**能判死的只有结构事实，不能判死的是口味和取舍。**

所以分三级：

    error  结构事实，任何拆法都不成立
           · 循环依赖（A ↔ B）
           · core/ 引用任何其它层（共享内核一旦指向上层，所有人都被拖进来）
    note   跨层引用，但很可能是合理的（需要人看一眼，不是缺陷）
           · ui/ 引用 infra/、feature/ 引用 infra/ 之类
    ✓      其余

退出码：默认 0（有 note 也照样过）。加 --strict 才把 note 当失败——用在
"发布前我自己想再看一遍"的场合，不用在 CI 上天天拦人。

用法：
    python3 tools/check-layers.py            # 报表 + 结构事实检查
    python3 tools/check-layers.py --strict   # note 也算问题（发布前自查用）
    python3 tools/check-layers.py --list     # 附带每层文件数/行数
"""
import pathlib
import re
import sys
from collections import Counter, defaultdict

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "app/src/main/java/com/mango/chat"

# 参考方向（不是判决依据）：app → feature → ui/store → infra → core
LAYERS = ["app", "feature", "ui", "store", "infra", "core"]

# 看一眼前就能解释通的跨层引用，直接归到 note，不反复提：
KNOWN_EDGES = {
    ("ui", "infra"): "UI 组件直接用 infra 的 IO/缓存（头像、图片），正常",
    ("feature", "infra"): "功能层用 infra 的传输/服务（发媒体、上传），正常",
    ("store", "infra"): "状态层用 infra 的网络/存储，这是设计方向本身",
}


def collect():
    files = sorted(SRC.rglob("*.kt"))
    per_file = {}
    counts = {l: [0, 0] for l in LAYERS}
    root_files = []
    for p in files:
        rel = p.relative_to(SRC).parts
        text = p.read_text(encoding="utf-8")
        if len(rel) == 1:
            root_files.append((rel[0], text.count("\n") + 1))
            continue
        me = rel[0]
        if me not in LAYERS:
            continue
        counts[me][0] += 1
        counts[me][1] += text.count("\n") + 1
        deps = set(re.findall(r"^import com\.mango\.chat\.(\w+)", text, re.M))
        per_file[f"{me}/{rel[-1]}"] = (me, {d for d in deps if d in LAYERS and d != me})
    return per_file, counts, root_files


def compute_cycles(per_file):
    """层与层之间的环（粗粒度，按层算）。环是结构事实：它必然让独立编译/独立测试变难。"""
    edges = defaultdict(set)
    for _, (me, deps) in per_file.items():
        for d in deps:
            edges[me].add(d)
    cycles = set()
    for a in edges:
        for b in edges[a]:
            if a in edges.get(b, ()):
                cycles.add(tuple(sorted((a, b))))
    return cycles, edges


def main() -> int:
    if not SRC.is_dir():
        print(f"!! 找不到 {SRC}")
        return 2
    strict = "--strict" in sys.argv

    per_file, counts, root_files = collect()
    cycles, edges = compute_cycles(per_file)

    errors, notes = [], []
    for name, (me, deps) in sorted(per_file.items()):
        for d in sorted(deps):
            if d == "core" or me == "core":
                # core 既不许被反向引用，也不许引用别人
                if me == "core" and d != "core":
                    errors.append((name, me, d, "core/ 是共享内核，不许引用上层"))
                continue
            key = (me, d)
            if key in KNOWN_EDGES:
                notes.append((name, me, d, KNOWN_EDGES[key]))
            else:
                notes.append((name, me, d, "跨层引用：可能是没抽接口，也可能就是该这么写，人看一眼"))
    for a, b in sorted(cycles):
        errors.append((f"{a} ↔ {b}", a, b, "两层互相引用（环）"))

    if "--list" in sys.argv:
        print("   层         文件   行数")
        for l in LAYERS:
            f, n = counts[l]
            print(f"   {l:10s} {f:4d} {n:6d}")
        if root_files:
            print("   包根（故意留的）：" + "、".join(f"{n}({c}行)" for n, c in root_files))

    # 事实：层间边一览（给人看结构长什么样，不是打勾清单）
    print("   层间引用：" + ("、".join(f"{a}→{b}" for a in sorted(edges) for b in sorted(edges[a])) or "无"))

    if errors:
        print(f"   ✗ 结构事实问题 {len(errors)} 处：")
        for name, me, d, why in errors:
            print(f"     {name}  {me} → {d}  （{why}）")
    else:
        print("   ✓ 没有环，core/ 也没指向任何人")

    if notes:
        kinds = Counter((me, d) for _, me, d, _ in notes)
        print(f"   · 跨层引用 {len(notes)} 处（不是缺陷，列出来给人看）：")
        for (me, d), c in kinds.most_common():
            print(f"     {me} → {d}：{c} 处 —— {KNOWN_EDGES.get((me, d), '人看一眼')}")

    if errors:
        return 1
    if notes and strict:
        print("   （--strict：把上面的跨层引用也当问题）")
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
