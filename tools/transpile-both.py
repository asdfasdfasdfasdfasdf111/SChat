#!/usr/bin/env python3
"""一份 UI 声明 → 两个平台的两份 UI 代码。

为什么可以这么做：安卓的视觉语言本来就是复刻 WP8.1 Metro（直角、大字、深色、色块头像），
所以两端的控件词汇是同一套。差别只在 API 形状：

    语义            WP8.1 (Silverlight/C#)          Android (Compose/Kotlin)
    标题            TextBlock(FontSize=34)           Text(fontSize=34.sp)
    卡片             Border(CornerRadius=14)         Box(background, RoundedCornerShape(14.dp))
    输入            TextBox / PasswordBox            TextField
    主按钮          Button(Background=accent)        Button
    列表行          Button(Content=Grid)             Row + clickable
    状态行          TextBlock(Foreground=dim)        Text(color=dim)

输入：shared/ui/tokens.json（colors / typography / strings / screens）
输出：
    clients/SChat-WP81-lite/src/Gen.gen.cs
    app/src/main/java/com/mango/chat/gen/Gen.kt

设计约束（踩过坑才这么写）：
  * WP8.1 纯代码不能用 DataTemplate，列表行一律 Button.Content = UIElement
  * 颜色写 #AARRGGBB（AOSP 顺序），不是 #RRGGBBAA —— 搞反会得到 alpha=17 的隐形色
  * 生成的类名统一加 Gen 前缀，避免和手写 Pages.cs 撞名
"""
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOKENS = os.path.join(ROOT, "shared/ui/tokens.json")
WP_OUT = os.path.join(ROOT, "clients/SChat-WP81-lite/src/Gen.gen.cs")
KT_OUT = os.path.join(ROOT, "app/src/main/java/com/mango/chat/gen/Gen.kt")


def css(hex6: str) -> str:
    """"#RRGGBB" → "255, R, G, B"（AOSP 的 AARRGGBB，alpha 放最前）"""
    h = hex6.lstrip("#")
    return f"255, {int(h[0:2], 16)}, {int(h[2:4], 16)}, {int(h[4:6], 16)}"


def load():
    with open(TOKENS, encoding="utf-8") as f:
        return json.load(f)


# ---------------------------------------------------------------- WP8.1 (C#)
WP_HEADER = """// 由 tools/transpile-both.py 从 shared/ui/tokens.json 生成，不要手改。
// 改样式/文案请改 tokens.json 再跑生成器。
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SChat
{
    public static class GenTheme
    {
@@COLORS@@
@@FONTS@@
        public static readonly Brush Line = new SolidColorBrush(Color.FromArgb(255, 42, 42, 45));
@@EXTRA@@
    }

    public static class GenUi
    {
        public static TextBlock Title(string t) => new TextBlock
        {
            Text = t, FontSize = GenTheme.Headline, Foreground = GenTheme.Text,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 24, 18, 6)
        };

        public static TextBlock Dim(string t) => new TextBlock
        {
            Text = t, FontSize = GenTheme.Micro, Foreground = GenTheme.TextDim,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 2, 18, 2)
        };

        public static Border Card(UIElement child) => new Border
        {
            Background = GenTheme.Card, CornerRadius = new CornerRadius(GenTheme.RadiusCard),
            Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(14, 4, 14, 4),
            Child = child
        };

        public static Border Circle(string initial, double size) => new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            Background = GenTheme.Accent,
            Child = new TextBlock
            {
                Text = string.IsNullOrEmpty(initial) ? "?" : initial,
                FontSize = size * 0.42, Foreground = GenTheme.Text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        /// WP8.1 没有 DataTemplate：整行用 Button 承载，Content 放任意 UIElement
        public static Button TapRow(UIElement content, Action onClick)
        {
            var b = new Button
            {
                Content = content, Background = GenTheme.Transparent,
                BorderThickness = new Thickness(0), Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            if (onClick != null) b.Click += (s, e) => onClick();
            return b;
        }

        /// 一行：圆形首字 + 标题 + 副标题
        public static Button ListRow(string initial, string title, string sub, Action onClick)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(GenTheme.Avatar + 10) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var av = Circle(initial, GenTheme.Avatar);
            Grid.SetColumn(av, 0); g.Children.Add(av);
            var col = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            col.Children.Add(new TextBlock { Text = title, FontSize = GenTheme.Body, Foreground = GenTheme.Text });
            if (!string.IsNullOrEmpty(sub))
                col.Children.Add(new TextBlock
                {
                    Text = sub, FontSize = GenTheme.Micro, Foreground = GenTheme.TextDim,
                    TextTrimming = TextTrimming.WordEllipsis
                });
            Grid.SetColumn(col, 1); g.Children.Add(col);
            return TapRow(Card(g), onClick);
        }
    }
@@PAGES@@
}
"""

WP_PAGE = """
    // ---- 生成页：@@ID@@ (@@KIND@@) ----
    public class Gen@@CLS@@Page : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public Gen@@CLS@@Page()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title(@@TITLE@@);
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
@@BODY@@
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }
"""


def emit_wp(tok):
    colors = "\n".join(
        f"        public static readonly Brush {''.join(p.capitalize() for p in k.split('_'))} = "
        f"new SolidColorBrush(Color.FromArgb({css(v)}));"
        for k, v in tok["colors"].items()
    )
    ty = tok["typography"]
    fonts = "\n".join(
        f"        public const double {''.join(p.capitalize() for p in k.split('_'))} = {v};"
        for k, v in ty.items()
    )
    extra = ("\n        public static readonly Brush Transparent = new SolidColorBrush(Colors.Transparent);"
             f"\n        public const double RadiusCard = {tok['radius']['card']};"
             f"\n        public const double Avatar = {tok['spacing']['tap_min']};")
    pages = ""
    for s in tok["screens"]:
        sid = s["id"]
        cls = "".join(p.capitalize() for p in sid.split("_"))
        kind = s.get("kind") or ("form" if s.get("fields") else ("list" if s.get("list") else "profile"))
        body = []
        if kind == "form":
            for f in s.get("fields", []):
                label = tok["strings"].get(f, f)
                body.append(f'            body.Children.Add(GenUi.Dim({json.dumps(label, ensure_ascii=False)}));')
                ctor = "PasswordBox()" if f == "password" else "TextBox()"
                body.append(f'            body.Children.Add(new {ctor} {{ Height = 64, FontSize = GenTheme.Body, Margin = new Thickness(14, 4, 14, 8) }});')
            for a in s.get("actions", []):
                label = tok["strings"].get(a, a)
                body.append(f'            body.Children.Add(GenUi.TapRow(GenUi.Card(new TextBlock {{ Text = {json.dumps(label, ensure_ascii=False)}, FontSize = GenTheme.Body, Foreground = GenTheme.Text }}), null));')
        elif kind == "list":
            # 真实列表在运行期填充；这里生成占位行证明结构与绑定点
            body.append(f'            body.Children.Add(GenUi.Dim("（列表：{s.get("list")}）"));')
            body.append('            body.Children.Add(GenUi.ListRow("A", "示例条目", "由生成器产出的行结构", null));')
        else:
            for a in s.get("actions", []) or ["profile"]:
                label = tok["strings"].get(a, a)
                body.append(f'            body.Children.Add(GenUi.ListRow("·", {json.dumps(label, ensure_ascii=False)}, "", null));')
        pages += (WP_PAGE
                  .replace("@@ID@@", sid).replace("@@KIND@@", kind).replace("@@CLS@@", cls)
                  .replace("@@TITLE@@", json.dumps(tok["strings"].get(sid, s.get("title", sid)), ensure_ascii=False))
                  .replace("@@BODY@@", "\n".join(body) if body else '            body.Children.Add(GenUi.Dim(""));'))
    out = WP_HEADER.replace("@@COLORS@@", colors).replace("@@FONTS@@", fonts).replace("@@PAGES@@", pages).replace("@@EXTRA@@", extra)
    return out


# ------------------------------------------------------------- Android (Kotlin)
KT = """// 由 tools/transpile-both.py 从 shared/ui/tokens.json 生成，不要手改。
package com.mango.chat.gen

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

object GenTokens {{
{kt_colors}
{kt_fonts}
    val RadiusCard: Dp = {radius}.dp
    val Avatar: Dp = {avatar}.dp
}}

@Composable
fun GenTitle(text: String) {{
    Text(text, color = GenTokens.Text, fontSize = GenTokens.Headline.sp,
         modifier = Modifier.padding(start = 18.dp, end = 18.dp, top = 24.dp, bottom = 6.dp))
}}

@Composable
fun GenDim(text: String) {{
    Text(text, color = GenTokens.TextDim, fontSize = GenTokens.Micro.sp,
         modifier = Modifier.padding(horizontal = 18.dp, vertical = 2.dp))
}}

@Composable
fun GenCard(content: @Composable () -> Unit) {{
    androidx.compose.foundation.layout.Box(
        Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 4.dp)
            .background(GenTokens.Card, RoundedCornerShape(GenTokens.RadiusCard))
            .padding(horizontal = 14.dp, vertical = 12.dp)
    ) {{ content() }}
}}

@Composable
fun GenCircle(initial: String, size: Dp = GenTokens.Avatar) {{
    androidx.compose.foundation.layout.Box(
        Modifier.size(size).background(GenTokens.Accent, CircleShape),
        contentAlignment = Alignment.Center
    ) {{ Text(if (initial.isEmpty()) "?" else initial, color = GenTokens.Text, fontSize = 17.sp) }}
}}

@Composable
fun GenListRow(initial: String, title: String, sub: String, onClick: (() -> Unit)? = null) {{
    val row: @Composable () -> Unit = {{
        Row(
            Modifier.fillMaxWidth().padding(14.dp, 12.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {{
            GenCircle(initial)
            Column(Modifier.padding(start = 10.dp)) {{
                Text(title, color = GenTokens.Text, fontSize = GenTokens.Body.sp)
                if (sub.isNotEmpty()) Text(sub, color = GenTokens.TextDim, fontSize = GenTokens.Micro.sp)
            }}
        }}
    }}
    if (onClick != null) {{
        androidx.compose.foundation.layout.Box(Modifier.clickable {{ onClick() }}) {{ row() }}
    }} else row()
}}
{pages}
"""

KT_PAGE = """
/** 生成页：{id}（{kind}） */
@Composable
fun Gen{cls}Screen() {{
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {{
        GenTitle({title_lit})
{body}
    }}
}}
"""


def emit_kt(tok):
    kt_colors = "\n".join(
        f"    val {''.join(p.capitalize() for p in k.split('_'))} = Color(0xFF{ v.lstrip('#').upper() })"
        for k, v in tok["colors"].items()
    )
    kt_fonts = "\n".join(
        f"    const val {''.join(p.capitalize() for p in k.split('_'))} = {v}"
        for k, v in tok["typography"].items()
    )
    pages = ""
    for s in tok["screens"]:
        sid = s["id"]
        cls = "".join(p.capitalize() for p in sid.split("_"))
        kind = s.get("kind") or ("form" if s.get("fields") else ("list" if s.get("list") else "profile"))
        body = []
        if kind == "form":
            for f in s.get("fields", []):
                label = tok["strings"].get(f, f)
                body.append(f"        GenDim({json.dumps(label, ensure_ascii=False)})")
                body.append("        GenCard { BasicTextField(value = \"\", onValueChange = {}, "
                            "textStyle = TextStyle(color = GenTokens.Text, fontSize = GenTokens.Body.sp)) }")
            for a in s.get("actions", []):
                label = tok["strings"].get(a, a)
                body.append(f"        GenCard {{ Text({json.dumps(label, ensure_ascii=False)}, "
                            "color = GenTokens.Text, fontSize = GenTokens.Body.sp) }")
        elif kind == "list":
            body.append(f"        GenDim(\"（列表：{s.get('list')}）\")")
            body.append("        GenListRow(\"A\", \"示例条目\", \"由生成器产出的行结构\")")
        else:
            for a in s.get("actions", []) or ["profile"]:
                label = tok["strings"].get(a, a)
                body.append(f"        GenListRow(\"·\", {json.dumps(label, ensure_ascii=False)}, \"\")")
        pages += KT_PAGE.format(
            id=sid, kind=kind, cls=cls,
            title_lit=json.dumps(tok["strings"].get(sid, s.get("title", sid)), ensure_ascii=False),
            body="\n".join(body) if body else "        GenDim(\"\")"
        )
    return KT.format(
        kt_colors=kt_colors, kt_fonts=kt_fonts,
        radius=tok["radius"]["card"], avatar=tok["spacing"]["tap_min"],
        pages=pages
    )


def main():
    tok = load()
    wp = emit_wp(tok)
    kt = emit_kt(tok)
    os.makedirs(os.path.dirname(WP_OUT), exist_ok=True)
    os.makedirs(os.path.dirname(KT_OUT), exist_ok=True)
    with open(WP_OUT, "w", encoding="utf-8") as f:
        f.write(wp)
    with open(KT_OUT, "w", encoding="utf-8") as f:
        f.write(kt)
    print(f"WP8.1 : {WP_OUT}  ({len(wp.splitlines())} 行, {len(tok['screens'])} 屏)")
    print(f"Android: {KT_OUT}  ({len(kt.splitlines())} 行, {len(tok['screens'])} 屏)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
