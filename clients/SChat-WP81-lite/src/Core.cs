using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Phone.Controls;
using Microsoft.Phone.Shell;

namespace SChat
{
    // ============================================================
    // 主题：与安卓 / shared/ui/tokens.json 一致的深色 Metro 配色
    // ============================================================
    public static class Theme
    {
        public static readonly Brush Bg = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
        public static readonly Brush Card = new SolidColorBrush(Color.FromArgb(255, 28, 28, 30));
        public static readonly Brush Bubble = new SolidColorBrush(Color.FromArgb(255, 38, 38, 40));
        public static readonly Brush Accent = new SolidColorBrush(Color.FromArgb(255, 27, 161, 226));
        public static readonly Brush Text = new SolidColorBrush(Colors.White);
        public static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(255, 134, 134, 139));
        public static readonly Brush Danger = new SolidColorBrush(Color.FromArgb(255, 255, 69, 58));
        public static readonly Brush Success = new SolidColorBrush(Color.FromArgb(255, 50, 215, 75));

        public static readonly Brush Transparent = new SolidColorBrush(Colors.Transparent);

        // 字号梯度（对应 tokens: title_xl 64 / title 48 / headline 34 / body 20 / caption 13 / micro 12）
        public const double TitleXl = 64;
        public const double Title = 48;
        public const double Headline = 34;
        public const double Body = 20;
        public const double Caption = 13;
        public const double Micro = 12;
    }

    // ============================================================
    // 导航：没有 XAML 就没有可 Navigate 的 Uri，直接换 RootFrame.Content
    // ============================================================
    public static class Nav
    {
        public static void To(PhoneApplicationPage page)
        {
            var frame = Application.Current.RootVisual as PhoneApplicationFrame;
            if (frame != null) frame.Content = page;
            // 登记当前页：锁屏解锁后要回到这里，而不是启动页
            App.CurrentPage = page;
        }

        public static void Back()
        {
            Nav.To(new ChatsPage());
        }
    }

    // ============================================================
    // UI 构件工厂
    // ============================================================
    public static class Ui
    {
        /// 原子替换：先在一个全新的 StackPanel 里把内容搭好，最后一次性换掉旧内容。
        /// 这样即使中途抛异常，屏幕上仍是上一帧的完整列表，不会变成一片黑
        /// —— 「列表出现后 0.5 秒又消失」就是非原子渲染造成的。
        public static void Swap(StackPanel host, Action<StackPanel> build)
        {
            if (host == null || build == null) return;
            var fresh = new StackPanel();
            try
            {
                build(fresh);
            }
            catch (Exception ex)
            {
                // 搭建失败：保留旧内容，只把错误写到日志，不动屏幕
                try { Api.Diag("Swap build failed: " + ex); } catch { }
                return;
            }
            host.Children.Clear();
            for (int i = 0; i < fresh.Children.Count; i++) host.Children.Add(fresh.Children[i]);
        }

        /// 复用同一个控件实例再 Add 会抛 "Element is already the child of another element"，
        /// 刷新列表时很容易撞。复用前先摘父节点。
        public static void Detach(FrameworkElement e)
        {
            if (e == null) return;
            var p = e.Parent as Panel;
            if (p != null) { p.Children.Remove(e); return; }
            var c = e.Parent as ContentControl;
            if (c != null && ReferenceEquals(c.Content, e)) { c.Content = null; return; }
            var b = e.Parent as Border;
            if (b != null && ReferenceEquals(b.Child, e)) { b.Child = null; }
        }

        public static TextBlock Label(string t, double size, Brush b, double top = 0)
        {
            return new TextBlock
            {
                Text = t,
                FontSize = size,
                Foreground = b,
                Margin = new Thickness(0, top, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
        }

        public static TextBlock Micro(string t, Brush b)
        {
            var x = Label(t, Theme.Micro, b);
            x.TextTrimming = TextTrimming.WordEllipsis;
            return x;
        }

        /// 圆角方块头像，用名字首字代替图片（WP8.1 端不做网络图片加载）
        // 安卓 StoreState.palette 的 12 色
        private static readonly Color[] Palette =
        {
            Color.FromArgb(255, 0x00, 0xAB, 0xA9), Color.FromArgb(255, 0x60, 0xA9, 0x17),
            Color.FromArgb(255, 0xAA, 0x00, 0xFF), Color.FromArgb(255, 0xFA, 0x68, 0x00),
            Color.FromArgb(255, 0x00, 0x8A, 0x00), Color.FromArgb(255, 0xD8, 0x00, 0x73),
            Color.FromArgb(255, 0x00, 0x50, 0xEF), Color.FromArgb(255, 0x6A, 0x00, 0xFF),
            Color.FromArgb(255, 0xE5, 0x14, 0x00), Color.FromArgb(255, 0xF0, 0xA3, 0x0A),
            Color.FromArgb(255, 0xF4, 0x72, 0xD0), Color.FromArgb(255, 0x64, 0x76, 0x87),
        };

        /// 复刻 Java String.hashCode：.NET 的 GetHashCode 与 Java 不同，
        /// 直接用会让同一个名字在两端取到不同颜色。
        private static int JavaHash(string s)
        {
            int h = 0;
            for (int i = 0; i < s.Length; i++) h = 31 * h + s[i];
            return h;
        }

        /// 头像：安卓 Atoms.kt 的 Avatar 是**方形色块**（没有 clip(CircleShape)），
        /// 颜色取自 12 色 palette。之前做成圆形+灰色是照截图猜的，已纠正。
        public static Border Avatar(string initial, double size = 48, Brush bg = null)
        {
            var key = string.IsNullOrEmpty(initial) ? "?" : initial;
            var b = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(0),
                Background = bg ?? new SolidColorBrush(Palette[(JavaHash(key) & 0x7FFFFFFF) % Palette.Length]),
                Child = new TextBlock
                {
                    Text = key,
                    FontSize = size * 0.36,
                    Foreground = Theme.Text,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            return b;
        }

        /// 整行可点：用 Button 承载任意内容，比 ListBox 选中项可靠（WP8.1 无 DataTemplate 纯代码）
        public static Button Row(UIElement content, Action onClick)
        {
            var b = new Button
            {
                Content = content,
                Background = Theme.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 1)
            };
            if (onClick != null) b.Click += (s, e) => onClick();
            return b;
        }

        public static Border Card(Brush bg = null, double radius = 14)
        {
            return new Border
            {
                Background = bg ?? Theme.Card,
                CornerRadius = new CornerRadius(radius),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 4, 0, 4)
            };
        }

        public static TextBox Input(string placeholder, bool password = false)
        {
            var t = new TextBox
            {
                Height = 64,
                FontSize = Theme.Body,
                Margin = new Thickness(0, 6, 0, 0)
            };
            // WP8.1 的 TextBox 没有 PasswordChar，密码输入请用 Ui.Secret()（PasswordBox）
            return t;
        }

        public static PasswordBox Secret()
        {
            return new PasswordBox { Height = 64, FontSize = Theme.Body, Margin = new Thickness(0, 6, 0, 0) };
        }

        public static Button Primary(string text, Action onClick, double height = 68)
        {
            var b = new Button
            {
                Content = text,
                Height = height,
                FontSize = Theme.Body,
                Background = Theme.Accent,
                Foreground = Theme.Text,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 14, 0, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            if (onClick != null) b.Click += (s, e) => onClick();
            return b;
        }

        public static Button Ghost(string text, Action onClick, double height = 56)
        {
            var b = new Button
            {
                Content = text,
                Height = height,
                FontSize = Theme.Caption + 2,
                Background = Theme.Transparent,
                Foreground = Theme.Accent,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 6, 0, 0)
            };
            if (onClick != null) b.Click += (s, e) => onClick();
            return b;
        }

        /// 页面骨架：与安卓 SubPage(overline, title, onBack) 一致
        /// 第一行是「← + 小分类(13sp)」，第二行是大标题，然后是滚动内容
        public static Grid Scaffold(string overline, string title, out ScrollViewer scroll, out StackPanel body, FrameworkElement bottom = null)
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var head = new StackPanel { Margin = new Thickness(10, 26, 18, 6) };

            // 行 1：返回箭头 + 分类（SubPage 的 overline 行，高 44dp→58）
            var topRow = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                Height = 58,
                VerticalAlignment = VerticalAlignment.Center
            };
            var back = new TextBlock
            {
                Text = "\u2190", FontSize = 30, Foreground = Theme.Text,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 14, 0)
            };
            back.MouseLeftButtonUp += (s2, e2) => Nav.Back();
            topRow.Children.Add(back);
            topRow.Children.Add(new TextBlock
            {
                Text = overline, FontSize = 17, Foreground = Theme.Text,
                VerticalAlignment = VerticalAlignment.Center
            });
            head.Children.Add(topRow);

            // 行 2：大标题（padding start 22 / bottom 20）
            head.Children.Add(new TextBlock
            {
                Text = title, FontSize = 69, Foreground = Theme.Text,
                Margin = new Thickness(22, 0, 0, 20), TextWrapping = TextWrapping.Wrap
            });
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            body = new StackPanel { Margin = new Thickness(18, 0, 18, 12) };
            scroll = new ScrollViewer
            {
                Content = body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Theme.Bg
            };
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            if (bottom != null)
            {
                Grid.SetRow(bottom, 2);
                root.Children.Add(bottom);
            }
            return root;
        }

        /// 安卓 MetroContextMenu：长按弹出一列菜单项，索引回调。
        /// WP8.1 没有 ContextMenu 引用库，用 Popup 自绘；点空白处关闭。
        public static void ShowMenu(string[] items, Action<int> onSelect, int disabledIndex = -1)
        {
            var overlay = new Grid { Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)) };
            var panel = new StackPanel
            {
                Background = Theme.Card,
                Margin = new Thickness(64, 0, 64, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var popup = new System.Windows.Controls.Primitives.Popup { Child = overlay };
            overlay.Children.Add(panel);

            for (int i = 0; i < items.Length; i++)
            {
                int idx = i;
                bool off = (idx == disabledIndex);
                var row = new TextBlock
                {
                    Text = items[i], FontSize = 25,
                    Foreground = off ? Theme.Dim : Theme.Text,
                    Margin = new Thickness(24, 18, 24, 18),
                    TextWrapping = TextWrapping.Wrap
                };
                if (!off)
                {
                    row.MouseLeftButtonUp += (s2, e2) =>
                    {
                        popup.IsOpen = false;
                        if (onSelect != null) onSelect(idx);
                    };
                }
                panel.Children.Add(row);
                if (i < items.Length - 1) panel.Children.Add(Hairline());
            }

            // 点菜单外的黑色区域关闭
            overlay.MouseLeftButtonUp += (s2, e2) => popup.IsOpen = false;
            popup.IsOpen = true;
        }

        /// 长按行：按住 550ms 触发 onHold，轻点触发 onTap（安卓 combinedClickable）
        public static Button HoldRow(UIElement content, Action onTap, Action onHold)
        {
            var b = new Button
            {
                Content = content, Background = Theme.Transparent,
                BorderThickness = new Thickness(0), Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            bool held = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                held = true;
                if (onHold != null) onHold();
            };
            // metroPress：按下时背景变白 7%（安卓 Modifiers.kt:39-50）
            var pressTint = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
            Action down = () => { b.Background = pressTint; };
            Action up = () => { b.Background = Theme.Transparent; };

            b.AddHandler(UIElement.ManipulationStartedEvent,
                new EventHandler<System.Windows.Input.ManipulationStartedEventArgs>((s, e) => { held = false; down(); timer.Start(); }), true);
            b.AddHandler(UIElement.ManipulationCompletedEvent,
                new EventHandler<System.Windows.Input.ManipulationCompletedEventArgs>((s, e) => { up(); timer.Stop(); }), true);
            b.AddHandler(UIElement.ManipulationDeltaEvent,
                new EventHandler<System.Windows.Input.ManipulationDeltaEventArgs>((s, e) => { up(); timer.Stop(); }), true);
            b.Click += (s, e) =>
            {
                up();
                timer.Stop();
                if (held) { held = false; return; }
                if (onTap != null) onTap();
            };
            return b;
        }

        /// 安卓 popIn()：透明度 0→1 + 上移 10dp→0，220ms。
        /// 只对「本次新到的消息」用 —— 全量重建时无脑加会让每轮轮询都闪一次。
        public static void PopIn(UIElement el)
        {
            var tt = new TranslateTransform { Y = 13 };
            el.RenderTransform = tt;
            el.Opacity = 0;

            var sb = new System.Windows.Media.Animation.Storyboard();
            var fade = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(220)
            };
            System.Windows.Media.Animation.Storyboard.SetTarget(fade, el);
            System.Windows.Media.Animation.Storyboard.SetTargetProperty(fade, new PropertyPath("Opacity"));

            var slide = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = 13, To = 0, Duration = TimeSpan.FromMilliseconds(220)
            };
            System.Windows.Media.Animation.Storyboard.SetTarget(slide, tt);
            System.Windows.Media.Animation.Storyboard.SetTargetProperty(slide, new PropertyPath("Y"));

            sb.Children.Add(fade);
            sb.Children.Add(slide);
            sb.Begin();
        }

        /// 安卓 Hairline()：1dp 线，fg 12% 透明
        public static Border Hairline()
        {
            return new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(31, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
        }

        /// 安卓 SkeletonRow()：44dp 方块 + 两行占位，形状与真实会话行一致
        public static UIElement SkeletonRow()
        {
            var row = new Grid { Margin = new Thickness(32, 12, 32, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(61) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var box = new Border { Width = 61, Height = 61, Background = Theme.Card };
            Grid.SetColumn(box, 0); row.Children.Add(box);
            var col = new StackPanel { Margin = new Thickness(17, 8, 0, 0) };
            col.Children.Add(new Border { Height = 20, Width = 180, Background = Theme.Card, HorizontalAlignment = HorizontalAlignment.Left });
            col.Children.Add(new Border { Height = 14, Width = 240, Background = Theme.Card, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) });
            Grid.SetColumn(col, 1); row.Children.Add(col);
            return row;
        }

        /// 空态 / 状态行
        public static TextBlock Status(StackPanel body)
        {
            var t = Label("", Theme.Micro, Theme.Dim, 8);
            body.Children.Add(t);
            return t;
        }

        public static TextBlock SectionTitle(StackPanel body, string text)
        {
            body.Children.Add(Hairline());          // 安卓在分区之间放 Hairline
            var t = Label(text, Theme.Caption, Theme.Dim, 14);
            body.Children.Add(t);
            return t;
        }
    }

    // ============================================================
}
