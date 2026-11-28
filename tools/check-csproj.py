#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
静态检查所有 .csproj。

起因：交付的 `SChat.Win7.csproj` 里 `<Project Sdk="Microsoft.NET.Sdk">` 少了
MSBuild 命名空间，用户那边直接报

    MSB4041: 项目的默认 XML 命名空间必须为 MSBuild XML 命名空间

新版 MSBuild 对 SDK 风格工程可以容忍省略 xmlns，但旧版 MSBuild / Visual Studio
会直接拒绝。加这一行零成本，所以要求所有 csproj 都必须写全。

这个脚本在 macOS 上就能跑，用来替代「没有 Windows 编不了」时的最低限度体检。

用法： python3 tools/check-csproj.py
退出码：0 全部通过；1 有问题
"""
import pathlib
import sys
import xml.etree.ElementTree as ET

MSBUILD_NS = "http://schemas.microsoft.com/developer/msbuild/2003"

ROOTS = [
    pathlib.Path(__file__).resolve().parent.parent / "clients" / "SChat-WP",
    pathlib.Path(__file__).resolve().parent.parent / "clients" / "SChat-Win7",
    pathlib.Path.home() / "Downloads" / "SChat-WP",
    pathlib.Path.home() / "Downloads" / "SChat-Win7",
]

# 期望值：目录名 → 该工程的判定条件
EXPECT = {
    "SChat-WP": {"tf": "net8.0-windows", "wpf": False},
    "SChat-Win7": {"tf": "net48", "wpf": True},
}


def check(path: pathlib.Path, want: dict) -> list:
    problems = []

    try:
        text = path.read_text(encoding="utf-8")
    except Exception as e:
        return [f"读不出来：{e}"]

    # 1) XML 是否合法
    try:
        root = ET.fromstring(text)
    except ET.ParseError as e:
        return [f"XML 解析失败：{e}"]

    # 2) 根节点与命名空间 —— 这条就是 MSB4041 的成因
    if root.tag != f"{{{MSBUILD_NS}}}Project":
        problems.append(
            f"<Project> 缺少 MSBuild 命名空间（当前 root={root.tag!r}）—— 会报 MSB4041；"
            f'请写成 <Project Sdk="Microsoft.NET.Sdk" xmlns="{MSBUILD_NS}">'
        )

    def prop(name):
        el = root.find(f"{{{MSBUILD_NS}}}{name}")
        if el is None:
            el = root.find(f"{{{MSBUILD_NS}}}PropertyGroup/{{{MSBUILD_NS}}}{name}")
        return (el.text or "").strip() if el is not None else None

    # 3) 用到的 SDK 属性在不在
    tf = prop("TargetFramework")
    if not tf:
        problems.append("缺少 <TargetFramework>")
    elif want["tf"] not in tf:
        problems.append(f"TargetFramework 期望含 {want['tf']}，实际 {tf}")

    use_wpf = (prop("UseWPF") or "").lower() == "true"
    if want["wpf"] and not use_wpf:
        problems.append("WPF 工程缺少 <UseWPF>true</UseWPF>")
    if not want["wpf"] and use_wpf:
        problems.append("WinUI 工程不该设置 <UseWPF>")

    # 4) 重复属性（MSBuild 会静默取最后一个，容易藏 bug）
    seen = {}
    for pg in root.findall(f"{{{MSBUILD_NS}}}PropertyGroup"):
        for child in pg:
            tag = child.tag.split('}')[-1]
            seen[tag] = seen.get(tag, 0) + 1
    dup = [k for k, v in seen.items() if v > 1]
    # TargetFramework 允许在条件 PropertyGroup 里重复，这里只提示不报错
    if dup:
        problems.append(f"重复的属性（后者覆盖前者，确认是否有意）：{', '.join(sorted(dup))}")

    # 5) PackageReference 必须都带 Version（否则 restore 时才会炸）
    for pr in root.findall(f"{{{MSBUILD_NS}}}ItemGroup/{{{MSBUILD_NS}}}PackageReference"):
        inc = pr.get("Include")
        ver = None
        v = pr.find(f"{{{MSBUILD_NS}}}Version")
        if v is not None:
            ver = (v.text or "").strip()
        if not ver and not pr.get("Version"):
            problems.append(f"PackageReference {inc} 没有 Version")

    return problems


def main() -> int:
    total = 0
    bad = 0
    for root_dir in ROOTS:
        if not root_dir.exists():
            print(f"（跳过不存在的目录：{root_dir}）")
            continue
        want = EXPECT.get(root_dir.name, {"tf": "", "wpf": False})
        for csproj in sorted(root_dir.rglob("*.csproj")):
            if "obj" in csproj.parts or "bin" in csproj.parts:
                continue
            total += 1
            problems = check(csproj, want)
            name = csproj.relative_to(root_dir)
            if problems:
                bad += 1
                print(f"✗ {name}")
                for p in problems:
                    print(f"    - {p}")
            else:
                print(f"✓ {name}")

    print(f"\n共 {total} 个 csproj，{total - bad} 个通过")
    return 1 if bad else 0


if __name__ == "__main__":
    raise SystemExit(main())
