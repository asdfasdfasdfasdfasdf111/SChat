#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
分层体检：Android 端「目录即分层」这条规矩的自动执行者。

规矩来自用户自己那个 SL 项目（验证过的三条：目录即分层 / 不用 DI 容器 / 文档只写真实结构）。
SChat 的允许方向：

    app  →  feature →  ui / store →  infra →  core
    （app 是装配根，可以引用所有人；core 谁都不许引用）

为什么要有这个脚本
------------------
第一轮重构是「人工把 9,780 行拆成六层」，拆完靠肉眼看有没有反向依赖——看不出来。
`import` 是唯一客观证据，所以让它每次 `sync-all.sh` 都跑一遍：一旦有人从 core 里
import 了 store，退出码立刻 1。

用法
----
    python3 tools/check-layers.py            # 检查，有问题退出码 1
    python3 tools/check-layers.py --list     # 顺便把每层文件数和行数打出来

退出码：0 = 没有反向依赖；1 = 有越层引用（下面会点名文件）
"""
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "app/src/main/java/com/mango/chat"

# 允许的依赖：key 这一层可以 import value 这些层
ALLOWED = {
    "app":     {"app", "feature", "ui", "store", "infra", "core"},
    "feature": {"feature", "ui", "store", "core", "infra"},
    "ui":      {"ui", "core", "infra"},
    "store":   {"store", "core", "infra"},
    "infra":   {"infra", "core"},
    "core":    {"core"},
}

LAYERS = ["app", "feature", "ui", "store", "infra", "core"]


def main() -> int:
    if not SRC.is_dir():
        print(f"!! 找不到 {SRC}")
        return 2

    violations = []
    counts = {l: [0, 0] for l in LAYERS}   # 文件数 / 行数
    root_files = []

    for p in sorted(SRC.rglob("*.kt")):
        rel = p.relative_to(SRC).parts
        text = p.read_text(encoding="utf-8")
        n = text.count("\n") + 1
        if len(rel) == 1:
            root_files.append((rel[0], n))
            continue
        me = rel[0]
        if me not in ALLOWED:
            continue
        counts[me][0] += 1
        counts[me][1] += n
        for m in re.finditer(r"^import com\.mango\.chat\.(\w+)", text, re.M):
            dep = m.group(1)
            if dep in ALLOWED and dep != me and dep not in ALLOWED[me]:
                violations.append((f"{me}/{rel[-1]}", me, dep))

    if "--list" in sys.argv or True:
        print("   层         文件   行数")
        for l in LAYERS:
            f, n = counts[l]
            print(f"   {l:10s} {f:4d} {n:6d}")
        if root_files:
            print("   包根（故意留的）：" + "、".join(f"{n}({c}行)" for n, c in root_files))

    if violations:
        print(f"   ✗ 反向依赖 {len(violations)} 处：")
        for f, me, dep in violations:
            print(f"     {f}   {me} → {dep}")
        return 1

    print("   ✓ 没有反向依赖（core 不 import 任何人；feature 只往下走）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
