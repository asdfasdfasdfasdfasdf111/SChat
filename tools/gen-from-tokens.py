#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
从 shared/ui/tokens.json 生成两端 UI 骨架。

定位（2026-12-11 定）：**先直译保一致，再人工保编译。**
- 直译负责「两端的控件顺序、文案、尺寸完全同源」，结构不会漂移；
- 人工负责「状态绑定、事件回调、平台差异」，让生成物真能编译、真能跑。

所以生成的函数/类都**接收状态与回调作为参数**，不自己持有状态 ——
这样人工接进来时只需传参，不必改生成物。

用法：
    python3 tools/gen-from-tokens.py            # 生成
    python3 tools/gen-from-tokens.py --check    # 只检查生成物是否最新

产物：
    app/src/main/java/com/mango/chat/gen/Gen.kt
    clients/SChat-WP81-lite/src/Gen.gen.cs

只依赖两端已有的 public API：
    安卓  com.metrocompose.{MetroButton, MetroTheme, MetroLight, MetroRegular, MetroSemilight}
          com.mango.chat.ui.MetroField
    WP    Ui.Scaffold / Ui.Label / Ui.Primary / Ui.Ghost / MField / Theme
"""
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOKENS = os.path.join(ROOT, "shared/ui/tokens.json")
OUT_KT = os.path.join(ROOT, "app/src/main/java/com/mango/chat/gen/Gen.kt")
OUT_CS = os.path.join(ROOT, "clients/SChat-WP81-lite/src/Gen.gen.cs")

# 安卓 dp/sp 与 WP 逻辑单位的换算：360dp ↔ 480
RATIO = 480.0 / 360.0


def load():
    return json.load(open(TOKENS, encoding="utf-8"))


def kt_ident(s):
    return "".join(w[:1].upper() + w[1:] for w in s.replace("-", "_").split("_") if w)


def py_json(v):
    return json.dumps(v, ensure_ascii=False)


# ─────────────────────────────────────────────── Kotlin（安卓）

KT_HEAD = """// 由 tools/gen-from-tokens.py 从 shared/ui/tokens.json 生成，不要手改。
// 定位：直译保一致（控件顺序/文案/尺寸同源），人工保编译（状态与回调由调用方传入）。
package com.mango.chat.gen

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.clickable
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.mango.chat.ui.MetroField
import com.metrocompose.Metro
import com.metrocompose.MetroButton
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme

/** tokens 里的颜色，供生成页直接用。 */
object GenTokens {
@@COLORS@@
}

"""

KT_SCREEN = """/**
 * 生成页：@@ID@@（@@TITLE@@）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun Gen@@CLS@@Screen(
@@PARAMS@@
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
@@BODY@@
    }
}

"""


def kt_screen(tok, s):
    sid = s["id"]
    cls = kt_ident(sid)
    ctrls = s.get("controls") or []
    title = tok["strings"].get(sid, s.get("title", sid))
    overline = s.get("overline", "")
    subtitle = s.get("subtitle", "")

    params, body = [], []
    for c in ctrls:
        t = c["t"]
        if t == "field":
            b = c["bind"]
            params.append(f"    {b}: String,")
            params.append(f"    on{kt_ident(b)}Change: (String) -> Unit,")
        elif t == "error":
            params.append(f"    {c['bind']}: String,")
        elif t == "button":
            params.append(f"    on{kt_ident(c['action'])}: () -> Unit,")
        elif t == "links":
            for it in (c.get("items") or []):
                aid = it["id"] if isinstance(it, dict) else it
                params.append(f"    on{kt_ident(aid)}: () -> Unit,")

    if overline:
        body.append(f'        Text({py_json(overline)}, color = colors.fg, '
                    f'fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)')
    body.append(f'        Text({py_json(title)}, color = colors.fg, fontFamily = MetroLight, '
                f'fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))')
    if subtitle:
        body.append(f'        Text({py_json(subtitle)}, color = colors.subtle, '
                    f'fontFamily = MetroRegular, fontSize = 15.sp, '
                    f'modifier = Modifier.padding(bottom = 30.dp))')

    for c in ctrls:
        t = c["t"]
        if t == "field":
            b = c["bind"]
            extra = ", password = true" if c.get("password") else ""
            body.append(f"        MetroField(")
            body.append(f"            value = {b},")
            body.append(f"            onValueChange = on{kt_ident(b)}Change,")
            body.append(f'            placeholder = {py_json(c.get("ph", ""))}{extra}')
            body.append(f"        )")
            body.append(f"        Spacer(Modifier.height(12.dp))")
        elif t == "error":
            body.append(f'        if ({c["bind"]}.isNotEmpty()) {{')
            body.append(f'            Text({c["bind"]}, color = Metro.Red, '
                        f'fontFamily = MetroRegular, fontSize = 13.sp, '
                        f'modifier = Modifier.padding(top = 10.dp))')
            body.append(f"        }}")
        elif t == "button":
            filled = "filled = true" if c.get("filled") else ""
            body.append(f"        Spacer(Modifier.height(24.dp))")
            body.append(f"        MetroButton({py_json(c['text'])}{', ' + filled if filled else ''}) "
                        f"{{ on{kt_ident(c['action'])}() }}")
        elif t == "links":
            body.append(f"        Spacer(Modifier.height(24.dp))")
            body.append(f"        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {{")
            if c.get("prefix"):
                body.append(f'            Text({py_json(c["prefix"])}, color = colors.subtle, '
                            f'fontFamily = MetroRegular, fontSize = 14.sp)')
            for it in (c.get("items") or []):
                aid = it["id"] if isinstance(it, dict) else it
                txt = it.get("text", aid) if isinstance(it, dict) else it
                body.append(f'            Text({py_json(txt)}, color = colors.accent, '
                            f'fontFamily = MetroRegular, fontSize = 14.sp, '
                            f'textDecoration = TextDecoration.Underline, '
                            f'modifier = Modifier.clickable {{ on{kt_ident(aid)}() }})')
            body.append(f"        }}")
        elif t == "pivot":
            pitems = c.get("items") or (tok.get("navigation", {}).get(c.get("ref"), {}) or {}).get("items", [])
            body.append(f'        Text({py_json(" / ".join(pitems))}, '
                        f'color = colors.fg, fontFamily = MetroLight, fontSize = 34.sp, '
                        f'modifier = Modifier.padding(bottom = 12.dp))')
        elif t == "list":
            body.append(f'        Text({py_json("（列表：" + str(c.get("name", "")) + "）")}, '
                        f'color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)')
        elif t == "avatar":
            body.append('        Spacer(Modifier.height(8.dp))')
            body.append('        Text("（头像）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)')
        elif t == "section":
            body.append('        Spacer(Modifier.height(18.dp))')
            body.append(f'        Text({py_json(c.get("text", ""))}, color = colors.fg, fontFamily = MetroRegular, fontSize = 20.sp)')
        elif t == "colors":
            body.append('        Spacer(Modifier.height(8.dp))')
            body.append('        Text("（头像颜色）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)')
        elif t == "toggle":
            body.append(f'        Text({py_json(c.get("text", ""))}, color = colors.fg, fontFamily = MetroRegular, fontSize = 15.sp)')
        elif t == "composer":
            body.append(f"        Spacer(Modifier.height(12.dp))")
            body.append(f'        Text({py_json(c.get("ph", ""))}, color = colors.subtle, '
                        f'fontFamily = MetroRegular, fontSize = 13.sp)')

    if not body:
        body.append('        Text("", color = colors.fg)')

    return (KT_SCREEN
            .replace("@@ID@@", sid).replace("@@CLS@@", cls).replace("@@TITLE@@", title)
            .replace("@@PARAMS@@", "\n".join(params) if params else "")
            .replace("@@BODY@@", "\n".join(body)))


def emit_kt(tok):
    colors = "\n".join(
        f'    val {kt_ident(k)} = androidx.compose.ui.graphics.Color(0xFF{v.lstrip("#").upper()})'
        for k, v in tok["colors"].items())
    out = KT_HEAD.replace("@@COLORS@@", colors)
    for s in tok["screens"]:
        if s.get("controls"):
            out += kt_screen(tok, s)
    return out


# ─────────────────────────────────────────────── C#（WP8.1）

CS_HEAD = """// 由 tools/gen-from-tokens.py 从 shared/ui/tokens.json 生成，不要手改。
// 定位：直译保一致（控件顺序/文案/尺寸同源），人工保编译（事件由调用方挂）。
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;
using Microsoft.Phone.Controls;

namespace SChat
{
    /// <summary>tokens 里的颜色，供生成页直接用。</summary>
    public static class GenTheme
    {
@@COLORS@@
    }

"""

CS_PAGE = """    /// <summary>
    /// 生成页：@@ID@@（@@TITLE@@）
    /// 交互通过事件暴露，页面本身不持有业务状态。
    /// </summary>
    public class Gen@@CLS@@Page : PhoneApplicationPage
    {
@@EVENTS@@
        public Gen@@CLS@@Page()
        {
            ScrollViewer scroll;
            StackPanel body;
@@SCAFFOLD@@
            Content = root;
@@BODY@@
        }
    }

"""


def cs_screen(tok, s):
    sid = s["id"]
    cls = kt_ident(sid)
    ctrls = s.get("controls") or []
    title = tok["strings"].get(sid, s.get("title", sid))
    overline = s.get("overline", "")

    events, body = [], []
    for c in ctrls:
        t = c["t"]
        if t == "button":
            events.append(f"        public event Action {kt_ident(c['action'])};")
        elif t == "links":
            for it in (c.get("items") or []):
                aid = it["id"] if isinstance(it, dict) else it
                events.append(f"        public event Action {kt_ident(aid)};")

    for c in ctrls:
        t = c["t"]
        if t == "field":
            b = c["bind"]
            secret = "true" if c.get("password") else "false"
            body.append(f'            var {b} = new MField({py_json(c.get("ph", ""))}, {secret});')
            body.append(f'            body.Children.Add({b}.Root);')
            body.append(f'            body.Children.Add(new Border {{ Height = 12 }});')
        elif t == "error":
            body.append(f'            var {c["bind"]} = Ui.Label("", 17, Theme.Danger);')
            body.append(f'            body.Children.Add({c["bind"]});')
        elif t == "button":
            filled = c.get("filled")
            label = py_json(c["text"])
            if filled:
                body.append(f'            body.Children.Add(Ui.Primary({label}, '
                            f'() => {{ if ({kt_ident(c["action"])} != null) {kt_ident(c["action"])}(); }}));')
            else:
                body.append(f'            body.Children.Add(Ui.Ghost({label}, '
                            f'() => {{ if ({kt_ident(c["action"])} != null) {kt_ident(c["action"])}(); }}));')
        elif t == "links":
            items = (c.get("items") or [])
            if items:
                body.append(f'            var linkRow = new StackPanel {{ Orientation = System.Windows.Controls.Orientation.Horizontal }};')
                if c.get("prefix"):
                    body.append(f'                linkRow.Children.Add(Ui.Label({py_json(c["prefix"])}, 19, Theme.Dim));')
                for it in items:
                    aid = it["id"] if isinstance(it, dict) else it
                    txt = it.get("text", aid) if isinstance(it, dict) else it
                    ev = kt_ident(aid)
                    body.append(f'                linkRow.Children.Add(Ui.Ghost({py_json(txt)}, '
                                f'() => {{ if ({ev} != null) {ev}(); }}, 44));')
                body.append(f'            body.Children.Add(linkRow);')
        elif t == "pivot":
            pitems = c.get("items") or (tok.get("navigation", {}).get(c.get("ref"), {}) or {}).get("items", [])
            joined = " / ".join(pitems)
            body.append(f'            body.Children.Add(Ui.Label({py_json(joined)}, 45, Theme.Text, 0));')
        elif t == "list":
            body.append(f'            body.Children.Add(Ui.Label({py_json("（列表：" + str(c.get("name", "")) + "）")}, 17, Theme.Dim));')
        elif t == "avatar":
            body.append(f'            body.Children.Add(Ui.Avatar("S", 96));')
        elif t == "section":
            body.append(f'            body.Children.Add(Ui.SectionTitle(body, {py_json(c.get("text", ""))}));')
        elif t == "colors":
            body.append(f'            body.Children.Add(Ui.Label("（头像颜色）", 17, Theme.Dim));')
        elif t == "toggle":
            body.append(f'            body.Children.Add(Ui.Label({py_json(c.get("text", ""))}, 20, Theme.Text));')
        elif t == "composer":
            body.append(f'            body.Children.Add(Ui.Label({py_json(c.get("ph", ""))}, 17, Theme.Dim));')

    scaffold = (f'            var root = Ui.Scaffold({py_json(overline)}, {py_json(title)}, '
                f'out scroll, out body);')
    return (CS_PAGE
            .replace("@@ID@@", sid).replace("@@CLS@@", cls).replace("@@TITLE@@", title)
            .replace("@@EVENTS@@", "\n".join(events) if events else "")
            .replace("@@SCAFFOLD@@", scaffold)
            .replace("@@BODY@@", "\n".join(body) if body else '            body.Children.Add(Ui.Label("", 17, Theme.Text));'))


def emit_cs(tok):
    colors = "\n".join(
        f'        public static readonly Brush {kt_ident(k)} = '
        f'new SolidColorBrush(Color.FromArgb(255, {int(v[1:3],16)}, {int(v[3:5],16)}, {int(v[5:7],16)}));'
        for k, v in tok["colors"].items())
    out = CS_HEAD.replace("@@COLORS@@", colors)
    for s in tok["screens"]:
        if s.get("controls"):
            out += cs_screen(tok, s)
    out += "}\n"
    return out


def main():
    tok = load()
    kt = emit_kt(tok)
    cs = emit_cs(tok)
    check = "--check" in sys.argv
    if check:
        bad = 0
        for path, want in ((OUT_KT, kt), (OUT_CS, cs)):
            cur = open(path, encoding="utf-8").read() if os.path.exists(path) else ""
            if cur != want:
                print(f"  [stale] {os.path.relpath(path, ROOT)}")
                bad += 1
        print("✅ 生成物是最新的" if not bad else f"❌ {bad} 个文件过期，跑一次不带 --check")
        return 1 if bad else 0

    os.makedirs(os.path.dirname(OUT_KT), exist_ok=True)
    open(OUT_KT, "w", encoding="utf-8").write(kt)
    open(OUT_CS, "w", encoding="utf-8").write(cs)
    n = len([s for s in tok["screens"] if s.get("controls")])
    print(f"生成 {n} 个页面")
    print(f"  {os.path.relpath(OUT_KT, ROOT)}  {len(kt)} B")
    print(f"  {os.path.relpath(OUT_CS, ROOT)}  {len(cs)} B")
    return 0


if __name__ == "__main__":
    sys.exit(main())
