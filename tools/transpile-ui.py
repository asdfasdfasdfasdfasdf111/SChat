#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
把 Android 的 Compose 布局树转译成 WinUI 3 的 XAML 布局树。

为什么这个能机械做
------------------
两端的 UI 词汇表是**封闭的**：扫过 51 个 .kt，实际出现的布局原语只有
Text / Column / Row / Box / Spacer / LazyColumn / Canvas / Dialog，
样式组件只有 metro 库那二十来个（MetroButton / MetroTextBox / MetroPivot / …），
再加 ui/ 下项目自己的组件。词汇表封闭 → 可以表驱动转译，不需要靠猜。

为什么做不到「一键全自动」
--------------------------
转译的是**布局**，不是**行为**。Compose 的 remember / LaunchedEffect / 副作用闭包
在 C# 里没有对应语法，必须手写事件。所以本工具的规则是：

  · 能映射的节点 → 直接出 XAML
  · 映射不上的组件 → 报错（不静默丢）
  · 行为语句 → 原样留在报告里，标 TODO，不假装翻过去了

用法
----
    python3 tools/transpile-ui.py                # 转译全部屏幕，出报告
    python3 tools/transpile-ui.py ChatsScreen    # 只转译一个
    python3 tools/transpile-ui.py --check        # 只检查，不写文件（退出码 1 = 有映射不上的）
    python3 tools/transpile-ui.py --stdout ChatsScreen   # 打到屏幕，不落盘

产物
----
    clients/SChat-WP/Gen/<Name>.xaml              生成的布局（工程外，不进编译）
    clients/SChat-WP/Gen/<Name>.xaml.cs           骨架（属性 + TODO 清单）
    ui/transpile-report.md                        覆盖率报告（人看的）

退出码：0 = 全部节点都映射上了；1 = 有映射不上的组件（发布前必须清零或加映射）
"""
import argparse
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
KOTLIN = ROOT / "app/src/main/java/com/mango/chat"
FEATURE = KOTLIN / "feature"
OUT_XAML = ROOT / "clients/SChat-WP/Gen"
REPORT = ROOT / "ui/transpile-report.md"

# ---------------------------------------------------------------- 映射表
# 布局原语 → WinUI 3 控件
ELEMENT = {
    "Column": "StackPanel",
    "Row": 'StackPanel Orientation="Horizontal"',
    "Box": "Grid",
    "LazyColumn": "ListView",
    "LazyRow": 'ListView SelectionMode="None"',
    "Canvas": "Canvas",
    "Dialog": "ContentDialog",
    "Text": "TextBlock",
    "Spacer": "Border",
    "Divider": "Border",
    "Icon": "FontIcon",
    "Image": "Image",
}

# metro 风格库（第三方还原库）→ WinUI 原生控件
ELEMENT.update({
    "MetroButton": "Button",
    "MetroTextBox": "TextBox",
    "MetroField": "TextBox",
    "BasicTextField": "TextBox",
    "OutlinedTextField": "TextBox",
    "MetroListBox": "ListView",
    "MetroMessageBox": "ContentDialog",
    "MetroToggle": "ToggleSwitch",
    "MetroIcon": "FontIcon",
    "MetroLineIcon": "FontIcon",
    "MetroPivot": "Pivot",
    "MetroPanorama": 'ScrollViewer HorizontalScrollBarVisibility="Auto" VerticalScrollBarVisibility="Disabled"',
    "MetroPanoramaSection": "StackPanel",
    "AppBarButton": "AppBarButton",
    "AppBar": "CommandBar",
    "MetroSlider": "Slider",
    "MetroSwap": None,          # 纯动画，没有视觉节点
    "MetroTheme": None,         # 主题包装，无节点
    "MetroBottomInset": None,   # Android 底部安全区，Windows 不需要
    "MetroContextMenu": "MenuFlyout",
    "ListRow": "ListViewItem",
    "Hairline": "Border",
})

# 纯行为调用：Compose 的副作用/状态 API，不是视觉节点，原样留给 C#
BEHAVIOR = {
    "LaunchedEffect", "DisposableEffect", "SideEffect", "remember",
    "rememberCoroutineScope", "rememberScrollState", "produceState",
    "rememberLauncherForActivityResult", "derivedStateOf", "snapshotFlow",
}

# 明确没有视觉节点、也不用动手写的
IGNORE = {"MetroBottomInset", "MetroTheme", "MetroSwap", "MetroPage", "MetroBackStack"}

# 项目自己的组件 → 说明（这些在 C# 侧是 page 内的局部方法，转译时只留占位）
PROJECT = {
    "Avatar": "AvatarHelper",
    "AvatarImage": "AvatarHelper",
    "ChatAvatar": "AvatarHelper",
    "Hairline": "Hairline",
    "Hint": "HintBlock",
    "SectionLabel": "SectionLabel",
    "SubPage": "SubPageHelper",
    "SubPageTitle": "SubPageTitle",
    "PersonTile": "PersonTile",
    "ActionTile": "ActionTile",
    "ChatTile": "ChatTile",
    "ToggleRow": "ToggleRow",
    "ThemeTile": "ThemeTile",
    "AccentSwatch": "AccentSwatch",
    "OnlineDot": "OnlineDot",
    "UnreadBadge": "UnreadBadge",
    "BackArrow": "BackArrow",
    "SendArrow": "SendArrow",
    "Overline": "Overline",
    "DaySeparator": "DaySeparator",
    "InputDialog": "ContentDialog",
    "AvatarCropDialog": "ContentDialog",
}

# 主题色 token：两端名字不同但同义，一一对应（WpXxx 是 SChat-WP/App.xaml 里的资源键）
COLOR = {
    "bg": "{StaticResource WpBg}",
    "fg": "{StaticResource WpTitle}",
    "dim": "{StaticResource WpDim}",
    "subtle": "{StaticResource WpSubtle}",
    "accent": "{StaticResource WpAccent}",
    "panel": "{StaticResource WpPanel}",
}

# Modifier → XAML 属性
MODIFIER = {
    "fillMaxWidth": {"HorizontalAlignment": "Stretch"},
    "fillMaxHeight": {"VerticalAlignment": "Stretch"},
    "fillMaxSize": {"HorizontalAlignment": "Stretch", "VerticalAlignment": "Stretch"},
    "wrapContentSize": {},
}

# 命名的 Compose 参数 → XAML 属性
ATTR = {
    "fontSize": "FontSize",
    "letterSpacing": "CharacterSpacing",
    "textAlign": "TextAlignment",
    "maxLines": "MaxLines",
    "fontWeight": "FontWeight",
    "fontFamily": None,      # 字体族：metro 的 MetroLight/MetroSemilight 在 WP 侧是 Style，不逐个翻
    "lineHeight": "LineHeight",
    "contentDescription": "AutomationProperties.Name",
    "text": "Text",
    "placeholder": "PlaceholderText",
    "checked": "IsOn",
    "enabled": "IsEnabled",
    "visible": "Visibility",
    "title": "Title",
    "glyph": "Glyph",
}

TEXTALIGN = {"Center": "Center", "Start": "Left", "End": "Right", "Justify": "Justify"}


# ---------------------------------------------------------------- Kotlin 子集解析
def strip_comments(src: str) -> str:
    out, i, n = [], 0, len(src)
    while i < n:
        c = src[i]
        if c == '"':
            j = i + 1
            while j < n and src[j] != '"':
                j += 2 if src[j] == "\\" else 1
            out.append(src[i:j + 1])
            i = j + 1
        elif src.startswith("//", i):
            j = src.find("\n", i)
            j = n if j < 0 else j
            out.append(" " * (j - i))
            i = j
        elif src.startswith("/*", i):
            j = src.find("*/", i)
            j = n if j < 0 else j + 2
            out.append(re.sub(r"[^\n]", " ", src[i:j]))
            i = j
        else:
            out.append(c)
            i += 1
    return "".join(out)


def match_brace(src: str, start: int) -> int:
    """src[start] == '{'，返回配对的 '}' 下标。"""
    depth, i, n = 0, start, len(src)
    while i < n:
        c = src[i]
        if c == '"':
            i += 1
            while i < n and src[i] != '"':
                i += 2 if src[i] == "\\" else 1
        elif c == "{":
            depth += 1
        elif c == "}":
            depth -= 1
            if depth == 0:
                return i
        i += 1
    return -1


def split_top(text: str, sep: str = ","):
    parts, depth, cur, i, n = [], 0, [], 0, len(text)
    while i < n:
        c = text[i]
        if c == '"':
            j = i + 1
            while j < n and text[j] != '"':
                j += 2 if text[j] == "\\" else 1
            cur.append(text[i:j + 1])
            i = j + 1
            continue
        if c in "([{":
            depth += 1
        elif c in ")]}":
            depth -= 1
        if c == sep and depth == 0:
            parts.append("".join(cur))
            cur = []
        else:
            cur.append(c)
        i += 1
    if "".join(cur).strip():
        parts.append("".join(cur))
    return [p.strip() for p in parts if p.strip()]


CALL_RE = re.compile(r"([A-Z][A-Za-z0-9_]*)\s*\(")


class Node:
    def __init__(self, kind, name="", line=0, args=None, children=None, text=""):
        self.kind = kind            # 'call' | 'logic'
        self.name = name
        self.line = line
        self.args = args or {}
        self.positional = []
        self.children = children or []
        self.text = text

    def __repr__(self):
        return f"<{self.kind} {self.name} {len(self.children)}>"


def parse_args(argtext: str):
    args, positional = {}, []
    for part in split_top(argtext):
        m = re.match(r"^([a-zA-Z_][\w]*)\s*=\s*(.+)$", part, re.S)
        if m and not part.startswith("=="):
            args[m.group(1)] = m.group(2).strip()
        else:
            positional.append(part)
    return args, positional


def parse_body(text: str, base_line: int):
    """把一段 Compose 语句块解析成节点序列。不认识的语句 → logic 节点。"""
    nodes = []
    i, n = 0, len(text)
    while i < n:
        while i < n and text[i] in " \t\r\n;,":
            i += 1
        if i >= n:
            break
        line = base_line + text[:i].count("\n")
        m = CALL_RE.match(text, i)
        if not m:
            # 跳过一条不认识的语句：到行尾或到配对的 } 
            j = i
            depth = 0
            while j < n:
                c = text[j]
                if c == '"':
                    j += 1
                    while j < n and text[j] != '"':
                        j += 2 if text[j] == "\\" else 1
                elif c in "([{":
                    depth += 1
                elif c in ")]}":
                    if depth == 0:
                        break
                    depth -= 1
                elif c == "\n" and depth == 0:
                    break
                j += 1
            stmt = text[i:j].strip()
            # if / when / else 里的布局是要转的，不能整块丢掉
            cond = parse_cond_from(text, i, base_line)
            if cond is not None:
                nodes.append(cond[0]); i = cond[1]
                continue
            if stmt and not stmt.startswith("//"):
                nodes.append(Node("logic", line=line, text=stmt))
            i = j + 1
            continue

        name = m.group(1)
        popen = m.end() - 1
        # 找配对的 ')'
        depth, j = 0, popen
        while j < n:
            c = text[j]
            if c == '"':
                j += 1
                while j < n and text[j] != '"':
                    j += 2 if text[j] == "\\" else 1
            elif c in "([{":
                depth += 1
            elif c in ")]}":
                depth -= 1
                if depth == 0:
                    break
            j += 1
        argtext = text[popen + 1:j]
        args, positional = parse_args(argtext)
        node = Node("call", name=name, line=line, args=args)
        node.positional = positional
        # 尾随 lambda
        k = j + 1
        while k < n and text[k] in " \t\r\n":
            k += 1
        if k < n and text[k] == "{":
            end = match_brace(text, k)
            if end > 0:
                node.children = parse_body(text[k + 1:end], base_line + text[:k + 1].count("\n"))
                j = end
        nodes.append(node)
        i = j + 1
    return nodes



COND_RE = re.compile(r"\b(if|when|else)\b")


def parse_cond_from(text: str, start: int, base_line: int):
    """从 start 处解析 if/when/else 结构，把每个分支的**布局**收成子节点。

    返回 (Node, 结束下标) 或 None。
    """
    m = re.match(r"(if|when)\s*\(", text[start:])
    else_m = re.match(r"else\b", text[start:])
    if not m and not else_m:
        return None

    header_end = start
    if m:
        popen = start + m.end() - 1
        depth, k = 0, popen
        while k < len(text):
            if text[k] == "(":
                depth += 1
            elif text[k] == ")":
                depth -= 1
                if depth == 0:
                    break
            k += 1
        header = " ".join(text[start:k + 1].split())
        header_end = k + 1
    else:
        header = "else"
        header_end = start + 4

    children = []
    cursor = header_end
    # 收集紧跟的一个或多个 { ... }（含 else 链）
    while True:
        k = cursor
        while k < len(text) and text[k] in " \t\r\n":
            k += 1
        if k < len(text) and text[k] == "{":
            end = match_brace(text, k)
            if end < 0:
                break
            block = text[k + 1:end]
            if header.startswith("when"):
                block = re.sub(r"(?m)^\s*(?:else\s*)?[\w.\"'()$ ]+\s*->\s*", "", block)
            children.extend(parse_body(block, base_line + text[:k + 1].count("\n")))
            cursor = end + 1
            nxt = cursor
            while nxt < len(text) and text[nxt] in " \t\r\n":
                nxt += 1
            if text.startswith("else", nxt):
                cursor = nxt
                header_extra = "else"
                header = header + " / " + header_extra
                cursor += 4
                if text.startswith(" if", cursor):
                    cursor += 3
                    continue
                continue
            break
        break
    node = Node("cond", line=base_line + text[:start].count("\n"), text=header)
    node.children = children
    return node, max(cursor, start + 1)



def find_composables(src: str):
    """[(name, params_text, body_nodes, start_line)]"""
    clean = strip_comments(src)
    out = []
    for m in re.finditer(r"@Composable[\s\S]{0,200}?\bfun\s+([A-Za-z_]\w*)\s*\(", clean):
        name = m.group(1)
        popen = clean.index("(", m.end() - 1)
        depth, j = 0, popen
        while j < len(clean):
            if clean[j] == "(":
                depth += 1
            elif clean[j] == ")":
                depth -= 1
                if depth == 0:
                    break
            j += 1
        params = clean[popen + 1:j]
        k = j + 1
        while k < len(clean) and clean[k] in " \t\r\n:":
            k += 1
        if k >= len(clean) or clean[k] != "{":
            continue
        end = match_brace(clean, k)
        if end < 0:
            continue
        body = clean[k + 1:end]
        line = clean[:m.start()].count("\n") + 1
        out.append((name, params, parse_body(body, line), line))
    return out


# ---------------------------------------------------------------- 值 → XAML 值
def xaml_value(expr: str):
    e = expr.strip()
    m = re.fullmatch(r"colors\.(\w+)", e)
    if m:
        return COLOR.get(m.group(1), f"{{StaticResource Wp{m.group(1).capitalize()}}}")
    m = re.fullmatch(r'"(.*)"', e)
    if m:
        return m.group(1)
    m = re.fullmatch(r"(-?\d+(?:\.\d+)?)\.(sp|dp)", e)
    if m:
        return m.group(1)
    m = re.fullmatch(r"(-?\d+(?:\.\d+)?)", e)
    if m:
        return m.group(1)
    if e in ("true", "false"):
        return e.capitalize()
    if e in TEXTALIGN:
        return TEXTALIGN[e]
    m = re.fullmatch(r"Metro(?:Light|Semilight|Regular|Semibold|Bold)", e)
    if m:
        return None
    return None     # 表达式（变量/函数调用）→ 交给 TODO 清单


def modifier_props(mod: str):
    """Modifier.fillMaxWidth().padding(16.dp).background(colors.bg) → XAML 属性"""
    props, todos = {}, []
    for m in re.finditer(r"\.([a-zA-Z][\w]*)\s*\(([^()]*(?:\([^()]*\)[^()]*)*)\)", mod):
        fn, arg = m.group(1), m.group(2).strip()
        if fn in MODIFIER:
            props.update(MODIFIER[fn])
        elif fn == "padding":
            v = xaml_value(arg.split(",")[0])
            if v is not None:
                props["Margin"] = v
            else:
                todos.append(f"padding({arg})")
        elif fn in ("width", "height", "size"):
            vals = split_top(arg)
            if fn == "size" and len(vals) == 1:
                props["Width"] = xaml_value(vals[0]) or f"TODO({vals[0]})"
                props["Height"] = xaml_value(vals[0]) or f"TODO({vals[0]})"
            elif vals:
                key = "Width" if fn in ("width", "size") else "Height"
                props[key] = xaml_value(vals[0]) or f"TODO({vals[0]})"
        elif fn == "background":
            v = xaml_value(arg)
            if v:
                props["Background"] = v
        elif fn == "border":
            todos.append(f"border({arg})")
        elif fn in ("clickable", "combinedClickable", "pointerInput"):
            todos.append(f"event:{fn}")
        elif fn in ("offset", "graphicsLayer", "alpha", "rotate", "scale"):
            todos.append(f"transform:{fn}({arg})")
        else:  # metroPress / metroTilt / onAccent / … 纯观感
            todos.append(f"modifier:{fn}")
    return props, todos


# ---------------------------------------------------------------- 生成 XAML
class Emitter:
    def __init__(self):
        self.lines = []
        self.todos = []
        self.unmapped = []
        self.mapped_nodes = 0
        self.logic_nodes = 0
        self.n = 0

    def name_for(self, base):
        self.n += 1
        safe = re.sub(r"[^A-Za-z0-9]", "", base)
        return f"{safe}{self.n}"

    def emit(self, node, depth, parent=None):
        pad = "    " * depth
        if node.kind == "logic":
            self.logic_nodes += 1
            snippet = node.text.replace("--", "——").strip()
            if len(snippet) > 120:
                snippet = snippet[:117] + "…"
            self.lines.append(f"{pad}<!-- 行为（需手写 C#）: {snippet} -->")
            self.todos.append(f"L{node.line} 行为: {self._short(node.text)}")
            return

        if node.name in BEHAVIOR:
            self.logic_nodes += 1
            self.todos.append(f"L{node.line} 行为: {self._short(node.name + '(' + ', '.join(node.positional) + ')')}")
            self.lines.append(f"{pad}<!-- 行为（需手写 C#）: {node.name}… -->")
            return
        if node.name in IGNORE:
            return

        if node.kind == "cond":
            self.lines.append(f"{pad}<!-- 条件分支（XAML 用 Visibility 绑定）: {self._short(node.text)} -->")
            self.todos.append(f"L{node.line} 条件渲染: {self._short(node.text)}")
            self.lines.append(f"{pad}<StackPanel Tag=\"cond\">")
            for c in node.children:
                self.emit(c, depth + 1, node)
            self.lines.append(f"{pad}</StackPanel>")
            return

        spec = ELEMENT.get(node.name)
        # 本地自定义 Composable：就地展开它的布局树（参数靠 TODO 点名）
        if spec is None and node.name in PROJECT and False:
            pass
        if spec is None and node.name not in PROJECT and node.name in LOCAL and depth <= 12:
            params, body, sline, spath = LOCAL[node.name]
            self.mapped_nodes += 1
            self.lines.append(f"{pad}<!-- 展开自 {node.name}() @ {spath.name}:{sline} -->")
            if node.positional or node.args:
                given = ", ".join(list(node.positional) + [f"{k}={v}" for k, v in node.args.items()])
                self.todos.append(f"L{node.line} {node.name}({self._short(given)}) 的入参要接上")
            self.lines.append(f"{pad}<StackPanel>")
            for c in body:
                self.emit(c, depth + 1, node)
            self.lines.append(f"{pad}</StackPanel>")
            return

        if spec is None and node.name in PROJECT:
            # 项目组件：C# 侧同名 helper，XAML 里留占位
            self.mapped_nodes += 1
            self.lines.append(f'{pad}<StackPanel Tag="{node.name}">')
            self.lines.append(f'{pad}    <TextBlock Text="[{node.name}]" Opacity="0.35" FontSize="10"/>')
            for c in node.children:
                self.emit(c, depth + 1, node)
            self.lines.append(f"{pad}</StackPanel>")
            self.todos.append(f"L{node.line} 项目组件 {node.name} → C# 同名方法（子节点已展开在里面）")
            return
        if spec is None:
            self.unmapped.append((node.name, node.line))
            self.lines.append(f"{pad}<!-- 映射不上: {node.name}() -->")
            return

        if spec is False:
            self.unmapped.append((node.name, node.line))
            return

        self.mapped_nodes += 1
        attrs = {}
        positional = [p for p in node.positional if not p.startswith("Modifier")]
        if positional and positional[0].startswith("Modifier"):
            positional = positional[1:]
        if node.name == "Text" and positional:
            v = xaml_value(positional[0])
            if v is not None:
                attrs["Text"] = v
            else:
                attrs["Text"] = "{Binding TODO}"
                self.todos.append(f"L{node.line} Text 内容是表达式: {self._short(positional[0])}")
        elif positional and node.name not in ("Column", "Row", "Box", "LazyColumn", "LazyRow"):
            attrs["Content"] = xaml_value(positional[0]) or "TODO"
        for k, v in node.args.items():
            if k == "modifier":
                props, todos = modifier_props(v)
                attrs.update(props)
                for t in todos:
                    self.todos.append(f"L{node.line} {t}")
                continue
            target = ATTR.get(k)
            if target is None:
                continue
            val = xaml_value(v)
            if val is None:
                self.todos.append(f"L{node.line} {node.name}.{k} 是表达式: {self._short(v)}")
                continue
            attrs[target] = val

        attr_txt = "".join(f' {k}="{v}"' for k, v in attrs.items())
        tag = spec.split(" ")[0] if " " in spec else spec
        extra = " " + spec.split(" ", 1)[1] if " " in spec else ""
        if node.children:
            self.lines.append(f"{pad}<{tag}{extra}{attr_txt}>")
            for c in node.children:
                self.emit(c, depth + 1, node)
            self.lines.append(f"{pad}</{tag}>")
        else:
            self.lines.append(f"{pad}<{tag}{extra}{attr_txt}/>")

    @staticmethod
    def _short(s):
        s = " ".join(s.split())
        return s if len(s) <= 70 else s[:67] + "…"


LOCAL = {}


def collect_local():
    """全仓扫一遍 @Composable 定义，供就地展开用。"""
    LOCAL.clear()
    for p in sorted(KOTLIN.rglob("*.kt")):
        try:
            src = p.read_text(encoding="utf-8")
        except Exception:
            continue
        for nm, params, body, line in find_composables(src):
            LOCAL.setdefault(nm, (params, body, line, p))


def transpile(name, params, body, line):
    em = Emitter()
    for node in body:
        em.emit(node, 1)
    xaml = [
        '<?xml version="1.0" encoding="utf-8"?>',
        f'<!-- 由 tools/transpile-ui.py 从 Android {name} 生成，不要手改 -->',
        '<Page',
        '    x:Class="SChat.Gen.' + name + '"',
        '    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"',
        '    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"',
        '    Background="{StaticResource WpBg}">',
        '  <Grid>',
        *em.lines,
        '  </Grid>',
        '</Page>',
    ]
    return "\n".join(xaml) + "\n", em


def page_cs(name, em):
    def safe(s):
        s = " ".join(s.split())
        return s.replace("{", "［").replace("}", "］")
    todos = "\n".join("        // TODO " + safe(t) for t in em.todos) or "        // （无）"
    return f"""// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class {name} : Page
{{
    public {name}()
    {{
        InitializeComponent();
        WireEvents();
    }}

    void WireEvents()
    {{
{todos}
    }}
}}
"""


def screens(only=None):
    out = []
    for p in sorted(FEATURE.rglob("*.kt")):
        src = p.read_text(encoding="utf-8")
        for name, params, body, line in find_composables(src):
            if not name.endswith("Screen") and not name.endswith("Page"):
                continue
            if only and name != only:
                continue
            out.append((name, p, params, body, line))
    return out


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("only", nargs="?", help="只转译这一个 Composable")
    ap.add_argument("--check", action="store_true", help="只检查不写文件")
    ap.add_argument("--stdout", action="store_true", help="打到标准输出")
    a = ap.parse_args()

    collect_local()
    items = screens(a.only)
    if not items:
        print("!! 没找到任何 *Screen/*Page 的 @Composable")
        return 2

    rows, total_mapped, total_logic, total_unmapped, total_todo = [], 0, 0, 0, 0
    unmapped_names = {}
    if not a.check and not a.stdout:
        OUT_XAML.mkdir(parents=True, exist_ok=True)

    for name, path, params, body, line in items:
        xaml, em = transpile(name, params, body, line)
        total_mapped += em.mapped_nodes
        total_logic += em.logic_nodes
        total_todo += len(em.todos)
        total_unmapped += len(em.unmapped)
        for nm, ln in em.unmapped:
            unmapped_names[nm] = unmapped_names.get(nm, 0) + 1

        if a.stdout:
            print(f"===== {name} （{path.relative_to(ROOT)}:{line}）=====")
            print(xaml)
        elif not a.check:
            (OUT_XAML / f"{name}.xaml").write_text(xaml, encoding="utf-8")
            (OUT_XAML / f"{name}.xaml.cs").write_text(page_cs(name, em), encoding="utf-8")

        rows.append({
            "屏幕": name,
            "来源": str(path.relative_to(ROOT)),
            "布局节点": em.mapped_nodes,
            "行为语句": em.logic_nodes,
            "待手写": len(em.todos),
            "映射不上": len(em.unmapped),
            "卡住的组件": "、".join(sorted({n for n, _ in em.unmapped})) or "—",
        })

    pct = (total_mapped / (total_mapped + total_unmapped) * 100) if (total_mapped + total_unmapped) else 0.0

    md = ["# Compose → WinUI 3 转译报告", "",
          f"- 屏幕数：**{len(rows)}**",
          f"- 布局节点映射成功：**{total_mapped}**",
          f"- 映射不上的节点：**{total_unmapped}**（覆盖率 **{pct:.1f}%**）",
          f"- 行为语句（必须手写 C#）：**{total_logic}**",
          f"- 具体待手写条目：**{total_todo}**", "",
          "| 屏幕 | 来源 | 布局节点 | 行为语句 | 待手写 | 映射不上 | 卡住的组件 |",
          "|---|---|---:|---:|---:|---:|---|"]
    for r in rows:
        md.append(f"| {r['屏幕']} | `{r['来源']}` | {r['布局节点']} | {r['行为语句']} | "
                  f"{r['待手写']} | {r['映射不上']} | {r['卡住的组件']} |")
    if unmapped_names:
        md += ["", "## 需要补映射表的组件", "",
               "| 组件 | 出现次数 |", "|---|---:|"]
        for k, v in sorted(unmapped_names.items(), key=lambda x: -x[1]):
            md.append(f"| `{k}` | {v} |")
    md += ["", "## 这份报告怎么读", "",
           "- `布局节点` = 已经机械转成 XAML 的控件数。",
           "- `行为语句` = Compose 的副作用/状态/条件渲染，**转译器不猜**，原样留在 XAML 注释和 .xaml.cs 的 TODO 里。",
           "- `映射不上` = 词汇表里没有这一项。补 `tools/transpile-ui.py` 的 `ELEMENT` / `PROJECT` 表即可，不要手改产物。"]

    if not a.check and not a.stdout:
        REPORT.parent.mkdir(parents=True, exist_ok=True)
        REPORT.write_text("\n".join(md) + "\n", encoding="utf-8")

    print(f"屏幕 {len(rows)}：布局节点 {total_mapped}，映射不上 {total_unmapped}（覆盖 {pct:.1f}%），"
          f"行为语句 {total_logic}，待手写 {total_todo}")
    if a.check or not a.stdout:
        print(f"报告 → {REPORT}")
    return 0 if total_unmapped == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
