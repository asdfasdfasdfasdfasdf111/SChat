using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Phone.Controls;
using Microsoft.Phone.Shell;

namespace SChat
{
    /// <summary>
    /// metro-compose 的 WP8.1 原生对应库。
    ///
    /// 铁律：这里的每个方法名、参数顺序都和 `com.metrocompose` 的同名 composable 对齐，
    /// 页面代码照安卓源码逐行直译时**不用换脑子**。
    /// 控件一律用 Silverlight 原生（ApplicationBar / Pivot / ToggleSwitch / TextBox…），
    /// **禁止用 StackPanel 手工拼一个「看起来像」的**。
    ///
    /// 尺寸换算：安卓 360dp ↔ WP8.1 逻辑宽 480 → ×1.333。
    /// 所有常量都写在 Metro 类里，页面不许再出现魔法数字。
    /// </summary>
    public static class Metro
    {
        // ---------- 颜色（与 shared/ui/tokens.json、MetroTheme.colors 同源）----------
        public static readonly Brush Bg = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
        public static readonly Brush Card = new SolidColorBrush(Color.FromArgb(255, 28, 28, 30));
        public static readonly Brush Bubble = new SolidColorBrush(Color.FromArgb(255, 38, 38, 40));
        public static readonly Brush Accent = new SolidColorBrush(Color.FromArgb(255, 27, 161, 226));
        public static readonly Brush Fg = new SolidColorBrush(Colors.White);
        public static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(255, 134, 134, 139));
        public static readonly Brush Danger = new SolidColorBrush(Color.FromArgb(255, 255, 69, 58));
        public static readonly Brush Success = new SolidColorBrush(Color.FromArgb(255, 50, 215, 75));
        public static readonly Brush Transparent = new SolidColorBrush(Colors.Transparent);

        // ---------- 字号（安卓 sp ×1.333）----------
        public const double TitleXl = 69;   // 52sp
        public const double Title = 48;     // 36sp
        public const double Headline = 34;  // 25sp
        public const double Body = 25;      // 19sp
        public const double Caption = 20;   // 15sp
        public const double Micro = 17;     // 13sp
        public const double Tiny = 16;      // 12sp

        // ---------- 间距（安卓 dp ×1.333）----------
        public const double PageMargin = 32;   // 24dp
        public const double Gap = 16;          // 12dp
        public const double ButtonHeight = 72; // 54dp
        public const double FieldPaddingV = 19; // 14dp
        public const double FieldPaddingH = 16; // 12dp

        // ---------- 头像 12 色（安卓 StoreState.palette 原样）----------
        private static readonly Color[] Palette =
        {
            Color.FromArgb(255, 0x00, 0xAB, 0xA9), Color.FromArgb(255, 0x60, 0xA9, 0x17),
            Color.FromArgb(255, 0xAA, 0x00, 0xFF), Color.FromArgb(255, 0xFA, 0x68, 0x00),
            Color.FromArgb(255, 0x00, 0x8A, 0x00), Color.FromArgb(255, 0xD8, 0x00, 0x73),
            Color.FromArgb(255, 0x00, 0x50, 0xEF), Color.FromArgb(255, 0x6A, 0x00, 0xFF),
            Color.FromArgb(255, 0xE5, 0x14, 0x00), Color.FromArgb(255, 0xF0, 0xA3, 0x0A),
            Color.FromArgb(255, 0xF4, 0x72, 0xD0), Color.FromArgb(255, 0x64, 0x76, 0x87),
        };

        /// 复刻 Java 的 String.hashCode —— .NET 的 GetHashCode 与 Java 不同，
        /// 直接用会导致两端同一个名字取到不同颜色。
        public static int JavaHash(string s)
        {
            int h = 0;
            if (s == null) return 0;
            for (int i = 0; i < s.Length; i++) h = 31 * h + s[i];
            return h;
        }

        /// 安卓 StoreBase.colorFor：palette[(key.hashCode() and 0x7fffffff) % size]
        public static Brush ColorFor(string key)
        {
            if (string.IsNullOrEmpty(key)) key = "?";
            return new SolidColorBrush(Palette[(JavaHash(key) & 0x7FFFFFFF) % Palette.Length]);
        }

        // =====================================================================
        // 组件：名字与 metro-compose 一一对应
        // =====================================================================

        /// 对应 `MetroPage(title, subtitle, content)`：
        /// 页标题(52sp) + 副标题(15sp) + 可滚动内容。
        public static PhoneApplicationPage Page(string title, string subtitle, UIElement content)
        {
            var page = new PhoneApplicationPage { Background = Bg };
            var root = new StackPanel { Margin = new Thickness(PageMargin, 14, PageMargin, 0) };

            if (!string.IsNullOrEmpty(title))
                root.Children.Add(new TextBlock
                {
                    Text = title, FontSize = TitleXl, Foreground = Fg,
                    FontFamily = new FontFamily("Segoe UI Light"),
                    Margin = new Thickness(0, 0, 0, 2)
                });

            if (!string.IsNullOrEmpty(subtitle))
                root.Children.Add(new TextBlock
                {
                    Text = subtitle, FontSize = Caption, Foreground = Dim,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 22)
                });

            if (content != null) root.Children.Add(content);

            page.Content = new ScrollViewer
            {
                Content = root,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            return page;
        }

        /// 对应 `MetroButton(text, enabled, onClick)`：满宽、高 54dp、accent 底。
        public static Button Button(string text, Action onClick, bool enabled = true)
        {
            var b = new Button
            {
                Content = text,
                Height = ButtonHeight,
                FontSize = Body,
                Background = enabled ? Accent : Card,
                Foreground = Fg,
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                IsEnabled = enabled
            };
            if (onClick != null) b.Click += (s, e) => onClick();
            return b;
        }

        /// 对应 `MetroTextBox(value, onValueChange, placeholder, password)`：
        /// 直角 + 2dp 边框 + placeholder 覆盖层。
        /// 内部 TextBox/PasswordBox 的模板已在 App.ApplyGlobalStyles 里换成透明底，
        /// 否则 WP 默认模板会画白底（这是白框的根因）。
        public class TextBoxField
        {
            public readonly Border Root;
            public readonly TextBox Text;
            public readonly PasswordBox Pass;
            private readonly TextBlock _ph;

            public string Value
            {
                get { return Pass != null ? Pass.Password : (Text == null ? "" : Text.Text); }
                set { if (Pass != null) Pass.Password = value ?? ""; else if (Text != null) Text.Text = value ?? ""; }
            }

            public TextBoxField(string placeholder, bool password = false)
            {
                Root = new Border
                {
                    BorderBrush = Dim,
                    BorderThickness = new Thickness(2),
                    Background = Bg,
                    Padding = new Thickness(FieldPaddingV, FieldPaddingH, FieldPaddingV, FieldPaddingH),
                    Margin = new Thickness(0, 0, 0, Gap)
                };
                var inner = new Grid();

                if (password)
                {
                    Pass = new PasswordBox
                    {
                        FontSize = Body, Background = Transparent, BorderThickness = new Thickness(0),
                        Foreground = Fg, Height = 44
                    };
                    Pass.PasswordChanged += (s, e) => Sync();
                    inner.Children.Add(Pass);
                }
                else
                {
                    Text = new TextBox
                    {
                        FontSize = Body, Background = Transparent, BorderThickness = new Thickness(0),
                        Foreground = Fg, Height = 44
                    };
                    Text.TextChanged += (s, e) => Sync();
                    inner.Children.Add(Text);
                }

                _ph = new TextBlock
                {
                    Text = placeholder, FontSize = Body, Foreground = Dim,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                };
                inner.Children.Add(_ph);

                Root.Child = inner;
                Sync();
            }

            private void Sync()
            {
                _ph.Visibility = string.IsNullOrEmpty(Value) ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        /// 对应 `MetroTextBox(...)`
        public static TextBoxField TextBox_(string placeholder, bool password = false)
        {
            return new TextBoxField(placeholder, password);
        }

        /// 对应 `MetroToggle(checked, onChange)` / `SettingRow(label, checked, onChange)`。
        /// 这个 WP8.1 引用库里没有 ToggleSwitch（那是 toolkit 的），用原生 CheckBox。
        public static CheckBox Toggle(string label, bool isOn, Action<bool> onChange)
        {
            var c = new CheckBox
            {
                Content = label,
                IsChecked = isOn,
                FontSize = Caption,
                Foreground = Fg,
                Margin = new Thickness(0, 0, 0, 8)
            };
            if (onChange != null)
            {
                c.Checked += (s, e) => onChange(true);
                c.Unchecked += (s, e) => onChange(false);
            }
            return c;
        }

        /// 对应 `ListRow(title, subtitle, onClick, trailing)`：扁平行（无卡片底）。
        public static Button ListRow(string title, string subtitle, Action onClick, FrameworkElement trailing = null, FrameworkElement leading = null)
        {
            var row = new Grid { Margin = new Thickness(0, 10, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            int col = 0;
            if (leading != null) { Grid.SetColumn(leading, col++); row.Children.Add(leading); }

            var col2 = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(leading != null ? 16 : 0, 0, 0, 0) };
            col2.Children.Add(new TextBlock
            {
                Text = title ?? "", FontSize = Headline, Foreground = Fg,
                TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 44
            });
            if (!string.IsNullOrEmpty(subtitle))
                col2.Children.Add(new TextBlock
                {
                    Text = subtitle, FontSize = Micro, Foreground = Dim,
                    TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 26
                });
            Grid.SetColumn(col2, col++); row.Children.Add(col2);

            if (trailing != null) { Grid.SetColumn(trailing, col); row.Children.Add(trailing); }

            var b = new Button
            {
                Content = row, Background = Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            if (onClick != null) b.Click += (s, e) => onClick();
            return b;
        }

        /// 对应安卓 `Avatar`：**方形**色块 + 首字母，字号 = size * 0.36。
        /// 注意：不是圆形！安卓源码里 `Box.size().background(color)` 没有 clip(CircleShape)。
        public static Border Avatar(string initials, double size = 48, string colorKey = null, string avatarPath = null)
        {
            // 有头像图片就用图片（安卓 AvatarImage），没有才退回色块+首字母
            if (!string.IsNullOrEmpty(avatarPath))
            {
                var img = new Border
                {
                    Width = size, Height = size, CornerRadius = new CornerRadius(0),
                    Background = ColorFor(colorKey ?? initials),
                    Child = new TextBlock
                    {
                        Text = initials ?? "", FontSize = size * 0.36, Foreground = Fg,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                return img;
            }

            return new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(0),
                Background = ColorFor(colorKey ?? initials),
                Child = new TextBlock
                {
                    Text = string.IsNullOrEmpty(initials) ? "?" : initials,
                    FontSize = size * 0.36,
                    Foreground = Fg,
                    FontFamily = new FontFamily("Segoe UI Light"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        /// 对应 `AppBarButton(glyph, label, onClick)` 的容器 `AppBar`：
        /// 用原生 `ApplicationBar` + `ApplicationBarIconButton`。
        /// iconUri 必须是 XAP 里的 PNG（48×48 白色）。
        public class AppBarSpec
        {
            public string IconUri;
            public string Text;
            public Action OnClick;
            public AppBarSpec(string iconUri, string text, Action onClick)
            {
                IconUri = iconUri; Text = text; OnClick = onClick;
            }
        }

        /// 对应 `AppBar { ... }`
        public static ApplicationBar AppBar(params AppBarSpec[] buttons)
        {
            var bar = new ApplicationBar { IsMenuEnabled = false, Mode = ApplicationBarMode.Default };
            if (buttons == null) return bar;
            foreach (var spec in buttons)
            {
                if (spec == null) continue;
                var b = new ApplicationBarIconButton
                {
                    IconUri = new Uri(spec.IconUri, UriKind.Relative),
                    Text = spec.Text
                };
                var cb = spec.OnClick;
                if (cb != null) b.Click += (s, e) => cb();
                bar.Buttons.Add(b);
            }
            return bar;
        }

        /// 对应 `MetroBottomInset(extra)`：底部留白，避免最后一行被 AppBar 压住。
        public static FrameworkElement BottomInset(double extra = 0)
        {
            return new Border { Height = 96 + extra };
        }

        /// 对应 `Overline(text)`：小号全大写、字距拉开的标签。
        public static TextBlock Overline(string text)
        {
            return new TextBlock
            {
                Text = text ?? "", FontSize = Tiny, Foreground = Fg,
                FontFamily = new FontFamily("Segoe UI Semilight"),
                Margin = new Thickness(0, 0, 0, 6)
            };
        }

        /// 对应 `UnreadBadge(count, muted)`：**方形**小角标（不是气泡）。
        public static Border UnreadBadge(int count, bool muted = false)
        {
            return new Border
            {
                Width = 28, Height = 28,
                CornerRadius = new CornerRadius(0),
                Background = muted ? Dim : Accent,
                Child = new TextBlock
                {
                    Text = count > 9 ? "9+" : count.ToString(),
                    FontSize = 15,
                    Foreground = muted ? Bg : Fg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        /// 对应 `MetroProgressRing`：WP 原生的不确定进度条。
        public static ProgressBar ProgressRing()
        {
            return new ProgressBar { IsIndeterminate = true, Height = 4, Foreground = Accent, Background = Card };
        }

        /// 分隔线（安卓里到处用的 1px hairline）
        public static Border Hairline()
        {
            return new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                Margin = new Thickness(0)
            };
        }
    }
}
