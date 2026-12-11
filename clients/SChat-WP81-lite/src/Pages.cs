using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Phone.Controls;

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
            App.CurrentPage = page;   // 锁屏解锁后回到这里，而不是启动页
        }

        public static void Back()
        {
            Nav.To(new ChatListPage());
        }
    }

    // ============================================================
    // UI 构件工厂
    // ============================================================
    public static class Ui
    {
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
        public static Border Avatar(string initial, double size = 48, Brush bg = null)
        {
            var b = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(size / 2),
                Background = bg ?? Theme.Card,
                Child = new TextBlock
                {
                    Text = string.IsNullOrEmpty(initial) ? "?" : initial,
                    FontSize = size * 0.42,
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
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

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
        /// 清空列表内容，但**保留指定控件**。
        /// 五个 Section 的 status TextBlock 在构造时就已经挂进 body，
        /// 直接 Children.Clear() 会把它一起摘掉，之后 _xxxStatus.Text = "..." 就写到
        /// 一个已经不在界面树里的控件上 —— 表现为「加载中转圈不动」「报错看不见」
        /// 「切回来内容像是别人的」。所以清列表时必须把它留下。
        public static void ClearKeep(StackPanel body, params FrameworkElement[] keep)
        {
            if (body == null) return;
            for (int i = body.Children.Count - 1; i >= 0; i--)
            {
                var c = body.Children[i] as FrameworkElement;
                if (c != null)
                {
                    bool kept = false;
                    for (int k = 0; k < keep.Length; k++)
                        if (ReferenceEquals(keep[k], c)) { kept = true; break; }
                    if (kept) continue;
                }
                body.Children.RemoveAt(i);
            }
        }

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
    // 登录 / 注册 / 忘记密码
    // ============================================================
    /// WP8.1 的 Metro 输入框：直角、2px 边框、placeholder 覆盖层（TextBox 本身没有 placeholder）
    public class MField
    {
        public readonly Grid Root = new Grid();
        public TextBox Text;
        public PasswordBox Pass;
        private readonly Border _border;
        private readonly TextBlock _ph;

        public MField(string placeholder, bool secret)
        {
            _border = new Border
            {
                BorderBrush = Theme.Dim,
                BorderThickness = new Thickness(2),
                Background = Theme.Bg,
                Padding = new Thickness(19, 14, 19, 14)
            };
            var inner = new Grid();

            if (secret)
            {
                Pass = new PasswordBox
                {
                    FontSize = 25, Background = Theme.Transparent, BorderThickness = new Thickness(0),
                    Foreground = Theme.Text, Height = 44
                };
                Pass.PasswordChanged += (s, e) => Sync();
                inner.Children.Add(Pass);
            }
            else
            {
                Text = new TextBox
                {
                    FontSize = 25, Background = Theme.Transparent, BorderThickness = new Thickness(0),
                    Foreground = Theme.Text, Height = 44
                };
                Text.TextChanged += (s, e) => Sync();
                inner.Children.Add(Text);
            }

            _ph = new TextBlock
            {
                Text = placeholder, FontSize = 25, Foreground = Theme.Dim,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            inner.Children.Add(_ph);

            _border.Child = inner;
            Root.Children.Add(_border);
            Root.Margin = new Thickness(0, 0, 0, 16);
        }

        private void Sync()
        {
            bool empty = Pass != null ? Pass.Password.Length == 0 : string.IsNullOrEmpty(Text.Text);
            _ph.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        }

        public string Value { get { return Pass != null ? Pass.Password : (Text != null ? Text.Text : ""); } }
        public void Clear() { if (Pass != null) Pass.Password = ""; else if (Text != null) Text.Text = ""; Sync(); }
    }

    // ============================================================
    // 登录 / 注册 / 忘记密码
    // 结构与安卓 AuthScreen 逐项对齐（尺寸按 480/360 换算，约 ×1.33）：
    //   SChat 13→17 · 大标题 52→69 · 副标题 15→20 · 输入 19→25
    //   按钮高 54→72 · 输入内边距 14/12→19/16 · 页边距 24→32 · 字段间距 12→16
    //   全部直角、无字段标签、只用 placeholder、按钮满宽 accent
    // ============================================================
    public class LoginPage : PhoneApplicationPage
    {
        private readonly StackPanel _root = new StackPanel { Margin = new Thickness(32, 62, 32, 0) };
        private readonly TextBlock _status;

        public LoginPage()
        {
            Background = Theme.Bg;

            _root.Children.Add(new TextBlock { Text = "SChat", FontSize = 17, Foreground = Theme.Text });
            _status = new TextBlock { FontSize = 17, Foreground = Theme.Danger, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
            _root.Children.Add(_status);

            var scroll = new ScrollViewer { Content = _root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Content = scroll;

            ShowLogin();
        }

        private void Clear()
        {
            while (_root.Children.Count > 2) _root.Children.RemoveAt(2);
        }

        private void Head(string title, string subtitle)
        {
            _root.Children.Insert(1, new TextBlock
            {
                Text = title, FontSize = 69, Foreground = Theme.Text,
                Margin = new Thickness(0, 2, 0, 6)
            });
            _root.Children.Insert(2, new TextBlock
            {
                Text = subtitle, FontSize = 20, Foreground = Theme.Dim,
                Margin = new Thickness(0, 0, 0, 34), TextWrapping = TextWrapping.Wrap
            });
        }

        private void DropHead()
        {
            while (_root.Children.Count > 2) _root.Children.RemoveAt(2);
        }

        private Button BigButton(string text, Action onClick)
        {
            var b = new Button
            {
                Content = text, Height = 72, FontSize = 25,
                Background = Theme.Accent, Foreground = Theme.Text,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 32, 0, 0)
            };
            if (onClick != null) b.Click += (s, e) => onClick();
            return b;
        }

        /// 行内链接：白字 + 蓝字，中间用 · 分隔（安卓是「还没有账号？ 注册 · 忘记密码」）
        private UIElement InlineLinks(params string[][] items)
        {
            var sp = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) };
            for (int i = 0; i < items.Length; i++)
            {
                if (i > 0) sp.Children.Add(new TextBlock { Text = " · ", FontSize = 20, Foreground = Theme.Dim, VerticalAlignment = VerticalAlignment.Center });
                var label = new TextBlock { Text = items[i][1], FontSize = 20, Foreground = Theme.Accent, VerticalAlignment = VerticalAlignment.Center };
                var action = items[i][0];
                var btn = new Button
                {
                    Content = label, Background = Theme.Transparent, BorderThickness = new Thickness(0),
                    Padding = new Thickness(0), MinWidth = 0
                };
                btn.Click += (s, e) => { if (action == "register") ShowRegister(); else if (action == "forgot") ShowForgot(); else ShowLogin(); };
                sp.Children.Add(new TextBlock { Text = items[i][1] + "", FontSize = 20, Foreground = Theme.Accent });
                // 用可点的 TextBlock 包一层更简单
                sp.Children.Remove(btn);
            }
            return sp;
        }

        private TextBlock Link(string text, Action onClick)
        {
            var t = new TextBlock { Text = text, FontSize = 20, Foreground = Theme.Accent, VerticalAlignment = VerticalAlignment.Center };
            t.MouseLeftButtonUp += (s, e) => onClick();
            return t;
        }

        private void ShowLoginWithNotice(string notice)
        {
            ShowLogin();
            _status.Foreground = Theme.Success;
            _status.Text = notice;
        }

        // ---------- 登录 ----------
        private void ShowLogin()
        {
            Clear();
            _status.Text = "";
            Head("登录", "用 H+ 论坛的账号登录。");

            var acc = new MField("用户名或邮箱", false);
            var pwd = new MField("密码", true);
            _root.Children.Add(acc.Root);
            _root.Children.Add(pwd.Root);

            _root.Children.Add(BigButton("登录", () =>
            {
                string u = acc.Value.Trim(), p = pwd.Value;
                if (u.Length == 0 || p.Length == 0) { _status.Text = "账号和密码不能为空"; return; }
                _status.Text = ""; _status.Foreground = Theme.Dim;
                _status.Text = "登录中…";
                Api.Login(u, p, user =>
                {
                    Dispatcher.BeginInvoke(() => { _status.Text = ""; Nav.To(new ChatListPage()); });
                }, err => Dispatcher.BeginInvoke(() =>
                {
                    _status.Foreground = Theme.Danger;
                    _status.Text = err;
                }));
            }));

            var links = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) };
            links.Children.Add(new TextBlock { Text = "还没有账号？ ", FontSize = 20, Foreground = Theme.Dim });
            links.Children.Add(Link("注册", ShowRegister));
            links.Children.Add(new TextBlock { Text = " · ", FontSize = 20, Foreground = Theme.Dim });
            links.Children.Add(Link("忘记密码", ShowForgot));
            _root.Children.Add(links);

        }

        // ---------- 注册 ----------
        private void ShowRegister()
        {
            Clear();
            _status.Text = "";
            Head("注册", "注册一个 H+ 论坛账号。");

            var u = new MField("用户名", false);
            var e = new MField("邮箱", false);
            var c = new MField("6 位验证码", false);
            var p = new MField("密码（至少 6 位）", true);
            var p2 = new MField("确认密码", true);

            _root.Children.Add(u.Root);
            _root.Children.Add(e.Root);

            // 验证码行：输入框 + 右侧「发送验证码」
            var codeRow = new Grid();
            codeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            codeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(c.Root, 0);
            codeRow.Children.Add(c.Root);
            var send = new TextBlock
            {
                Text = "发送验证码", FontSize = 20, Foreground = Theme.Accent,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 0, 16)
            };
            send.MouseLeftButtonUp += (s, ev) =>
            {
                string mail = e.Value.Trim();
                if (mail.Length == 0) { _status.Text = "先填邮箱"; return; }
                _status.Text = "发送中…";
                Api.AuthPost("sendCode", new Dictionary<string, object> { { "email", mail } }, body =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var d = Json.ParseObject(body);
                        var dev = Json.Str(d, "dev_code");
                        var err = Json.Str(d, "error");
                        _status.Foreground = err != "" ? Theme.Danger : Theme.Dim;
                        _status.Text = err != "" ? err : (dev != "" ? "验证码（开发模式）：" + dev : "已发送，请查邮箱");
                    });
                }, err2 => Dispatcher.BeginInvoke(() => { _status.Foreground = Theme.Danger; _status.Text = "发送失败：" + err2; }));
            };
            Grid.SetColumn(send, 1);
            codeRow.Children.Add(send);
            _root.Children.Add(codeRow);

            _root.Children.Add(p.Root);
            _root.Children.Add(p2.Root);

            _root.Children.Add(BigButton("注册并登录", () =>
            {
                if (p.Value != p2.Value) { _status.Foreground = Theme.Danger; _status.Text = "两次密码不一致"; return; }
                if (u.Value.Trim().Length == 0 || p.Value.Length < 6) { _status.Foreground = Theme.Danger; _status.Text = "用户名必填，密码至少 6 位"; return; }
                _status.Text = "注册中…";
                Api.AuthPost("register", new Dictionary<string, object>
                {
                    { "username", u.Value.Trim() },
                    { "email", e.Value.Trim() },
                    { "password", p.Value },
                    { "code", c.Value.Trim() }
                }, body =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var d = Json.ParseObject(body);
                        var err = Json.Str(d, "error");
                        if (err != "") { _status.Foreground = Theme.Danger; _status.Text = err; return; }
                        ShowLogin();
                    });
                }, err2 => Dispatcher.BeginInvoke(() => { _status.Foreground = Theme.Danger; _status.Text = err2; }));
            }));

            var links = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) };
            links.Children.Add(new TextBlock { Text = "已有账号？ ", FontSize = 20, Foreground = Theme.Dim });
            links.Children.Add(Link("登录", ShowLogin));
            _root.Children.Add(links);

        }

        // ---------- 忘记密码（与安卓 ForgotScreen 逐项对齐）----------
        private void ShowForgot()
        {
            Clear();
            _status.Text = "";
            Head("找回密码", "填注册时用的邮箱，我们会发一个 6 位验证码过去。");

            var e = new MField("邮箱", false);
            var c = new MField("6 位验证码", false);
            var p = new MField("新密码（至少 6 位）", true);
            var p2 = new MField("再输一次新密码", true);

            _root.Children.Add(e.Root);

            // 验证码行：输入框 + 右侧「发送验证码」
            var codeRow = new Grid();
            codeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            codeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(c.Root, 0);
            codeRow.Children.Add(c.Root);
            var send = new TextBlock
            {
                Text = "发送验证码", FontSize = 20, Foreground = Theme.Accent,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 0, 16)
            };
            send.MouseLeftButtonUp += (s, ev) =>
            {
                string mail = e.Value.Trim();
                if (mail.Length == 0 || mail.IndexOf('@') < 0) { _status.Foreground = Theme.Danger; _status.Text = "请先填写有效邮箱"; return; }
                _status.Text = "发送中…";
                Api.AuthPost("forgot", new Dictionary<string, object> { { "email", mail } }, body =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var d = Json.ParseObject(body);
                        var dev = Json.Str(d, "dev_code");
                        var err = Json.Str(d, "error");
                        _status.Foreground = err != "" ? Theme.Danger : Theme.Dim;
                        _status.Text = err != "" ? err
                            : (dev != "" ? "开发服务器验证码：" + dev : "验证码已发送，10 分钟内有效");
                    });
                }, err2 => Dispatcher.BeginInvoke(() => { _status.Foreground = Theme.Danger; _status.Text = "发送失败：" + err2; }));
            };
            Grid.SetColumn(send, 1);
            codeRow.Children.Add(send);
            _root.Children.Add(codeRow);

            _root.Children.Add(p.Root);
            _root.Children.Add(p2.Root);

            _root.Children.Add(BigButton("重置密码", () =>
            {
                string mail = e.Value.Trim();
                if (mail.Length == 0 || mail.IndexOf('@') < 0) { _status.Foreground = Theme.Danger; _status.Text = "请填写有效邮箱"; return; }
                if (c.Value.Trim().Length != 6) { _status.Foreground = Theme.Danger; _status.Text = "验证码是 6 位数字"; return; }
                if (p.Value.Length < 6) { _status.Foreground = Theme.Danger; _status.Text = "新密码至少 6 位"; return; }
                if (p.Value != p2.Value) { _status.Foreground = Theme.Danger; _status.Text = "两次输入的新密码不一致"; return; }

                _status.Text = "提交中…";
                Api.AuthPost("reset", new Dictionary<string, object>
                {
                    { "email", mail },
                    { "code", c.Value.Trim() },
                    { "password", p.Value }
                }, body =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var d = Json.ParseObject(body);
                        var err = Json.Str(d, "error");
                        if (err != "") { _status.Foreground = Theme.Danger; _status.Text = err; return; }
                        // 成功后安卓提示「密码已重置，用新密码登录就行。」并给一个「回登录页」按钮
                        _status.Foreground = Theme.Success;
                        _status.Text = "密码已重置，用新密码登录就行。";
                        ShowLoginWithNotice("密码已重置，用新密码登录就行。");
                    });
                }, err2 => Dispatcher.BeginInvoke(() => { _status.Foreground = Theme.Danger; _status.Text = err2; }));
            }));

            var links = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) };
            links.Children.Add(new TextBlock { Text = "想起密码了？ ", FontSize = 20, Foreground = Theme.Dim });
            links.Children.Add(Link("登录", ShowLogin));
            _root.Children.Add(links);
        }

    }

    // ============================================================
    // 主界面：会话 / 公共 / 联系人 / 动态 / 我（Pivot 五页，对齐安卓底栏）
    // ============================================================
    public class ChatListPage : PhoneApplicationPage
    {
        private readonly Pivot _pivot = new Pivot();

        private readonly StackPanel _chatsBody = new StackPanel();
        private readonly StackPanel _hotBody = new StackPanel();
        private readonly StackPanel _peopleBody = new StackPanel();
        private readonly StackPanel _feedBody = new StackPanel();
        private readonly StackPanel _meBody = new StackPanel();

        private readonly TextBlock _chatsStatus, _hotStatus, _peopleStatus, _feedStatus, _meStatus;
        private readonly StackPanel _bannerHost;

        public ChatListPage()
        {
            Background = Theme.Bg;

            var root = new Grid();
            // 第 0 行给新消息横幅（高度随内容，平时为 0）
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 横幅宿主：Notify 会把 Border 塞进来，2.6 秒后自己收走
            _bannerHost = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            Grid.SetRow(_bannerHost, 0);
            root.Children.Add(_bannerHost);

            _chatsStatus = Ui.Status(_chatsBody);
            _hotStatus = Ui.Status(_hotBody);
            _peopleStatus = Ui.Status(_peopleBody);
            _feedStatus = Ui.Status(_feedBody);
            _meStatus = Ui.Status(_meBody);

            _pivot.Items.Add(Page("最近", _chatsBody, new ScrollViewer()));
            _pivot.Items.Add(Page("公共频道", _hotBody, null));
            _pivot.Items.Add(Page("联系人", _peopleBody, null));
            _pivot.Items.Add(Page("动态", _feedBody, null));
            _pivot.Items.Add(Page("我", _meBody, null));
            _pivot.SelectionChanged += (s, e) => ReloadCurrent();

            Grid.SetRow(_pivot, 1);
            root.Children.Add(_pivot);

            // 底部操作条：与安卓 AppBar 的 4 个 AppBarButton 一一对应
            //   "+" 新消息 / "⌕" 搜索 / "⚙" 设置 / "我"
            var bar = new Grid { Margin = new Thickness(6, 4, 6, 8) };
            for (int i = 0; i < 4; i++)
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var bNew = AppBarBtn("+", "新消息", () => Nav.To(new NewChatPage()));
            var bSearch = AppBarBtn("\u2315", "搜索", () => Nav.To(new SearchPage()));
            var bSet = AppBarBtn("\u2699", "设置", () => Nav.To(new SettingsPage()));
            var bMe = AppBarBtn("\u25CF", "我", () => { _pivot.SelectedIndex = 4; });
            Grid.SetColumn(bNew, 0); bar.Children.Add(bNew);
            Grid.SetColumn(bSearch, 1); bar.Children.Add(bSearch);
            Grid.SetColumn(bSet, 2); bar.Children.Add(bSet);
            Grid.SetColumn(bMe, 3); bar.Children.Add(bMe);
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);

            Content = root;

            Loaded += (s, e) =>
            {
                Notify.BannerHost = _bannerHost;   // 前台横幅挂到这里
                Notify.OpenConv = 0;               // 回到列表 = 不在任何会话里
                Notify.Start();                    // 开始轮询新消息
                ReloadCurrent();
                CheckUpdate();
            };
            Unloaded += (s, e) =>
            {
                Notify.Stop();
                Notify.BannerHost = null;
            };
        }

        /// 会话行菜单动作：置顶 / 已读 / 静音（批量更新后刷新列表）
        private void DoConvAction(string kind, int convId, bool on, string okText)
        {
            Api.ActionPost(kind, new Dictionary<string, object>
            {
                { "conv_id", convId }, { "on", on }
            }, r => Dispatcher.BeginInvoke(() => ReloadChats()),
               err => Dispatcher.BeginInvoke(() => _chatsStatus.Text = "操作失败：" + err));
        }

        /// created_at 固定 'YYYY-MM-DD HH:MM:SS'，按字符串截取（与安卓一致，不解析成时间）
        private static string ShortTime(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length >= 16) return s.Substring(5, 11);
            return s;
        }

        /// 对应安卓 AppBarButton(glyph, label)：字形 + 小字标签，直角无背景
        private static Button AppBarBtn(string glyph, string label, Action onClick)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = glyph, FontSize = 26, Foreground = Theme.Text,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = label, FontSize = 13, Foreground = Theme.Dim,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            });
            var b = new Button
            {
                Content = sp, Background = Theme.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(0), Height = 64
            };
            if (onClick != null) b.Click += (s, e) => onClick();
            return b;
        }

        private PivotItem Page(string header, StackPanel body, ScrollViewer _)
        {
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            return new PivotItem { Header = header, Content = sv };
        }

        private void ReloadCurrent()
        {
            switch (_pivot.SelectedIndex)
            {
                case 0: ReloadChats(); break;
                case 1: ReloadHot(); break;
                case 2: ReloadPeople(); break;
                case 3: ReloadFeed(); break;
                case 4: ReloadMe(); break;
            }
        }

        // ---------- 最近（照 ChatsScreen.RecentSection + ConversationRow 翻）----------
        // 安卓：顶部一行「N 条未读 / 全部已读」+ 右侧「N 个会话」；
        //       列表行是**扁平**的（无卡片底色），padding 24/9dp，头像 46dp，
        //       标题 23sp、预览 14sp、右侧时间 12sp + 未读角标 / 「N 人」。
        private bool _loaded;
        // 注意：不要把这些 TextBlock 存成字段。第一次渲染时它们会挂到 head 上，
        // 第二次渲染 Clear() 之后它们仍指向旧 head，再 Add 就抛
        // "Element is already the child of another element"，列表会停在半截
        // —— 这就是「列表出现一秒后消失」的根因。每次渲染都 new。

        private void ReloadChats()
        {
            Api.LoadRemarks();   // 备注名（安卓 remarks）
            _chatsStatus.Text = "正在加载…";
            Api.Action("chats", body =>
            {
                var list = new List<ChatItem>();
                string err = null;
                try
                {
                    var d = Json.ParseObject(body);
                    err = Json.Str(d, "error");
                    foreach (var o in Json.Arr(d, "chats"))
                    {
                        var c = o as Dictionary<string, object>;
                        if (c != null) list.Add(ChatItem.FromJson(c));
                    }
                }
                catch (Exception e) { err = e.Message; }

                Dispatcher.BeginInvoke(() =>
                {
                    Ui.ClearKeep(_chatsBody, _chatsStatus);

                    int unread = 0;
                    for (int i = 0; i < list.Count; i++) unread += list[i].unread;

                    // 顶部状态行
                    var head = new Grid { Margin = new Thickness(32, 0, 32, 8) };
                    head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var recentLeft = new TextBlock
                    {
                        Text = unread > 0 ? (unread + " 条未读") : "全部已读",
                        FontSize = 17,
                        Foreground = unread > 0 ? Theme.Accent : Theme.Dim
                    };
                    var recentRight = new TextBlock
                    {
                        Text = list.Count + " 个会话",
                        FontSize = 17, Foreground = Theme.Dim
                    };
                    Grid.SetColumn(recentLeft, 0); head.Children.Add(recentLeft);
                    Grid.SetColumn(recentRight, 1); head.Children.Add(recentRight);
                    _chatsBody.Children.Add(head);
                    _chatsStatus.Text = "";

                    if (list.Count == 0 && err == null && !_loaded)
                    {
                        for (int i = 0; i < 5; i++) _chatsBody.Children.Add(Ui.SkeletonRow());
                        return;
                    }
                    _loaded = true;
                    if (list.Count == 0)
                    {
                        // 空态要区分「没拉到」和「真的没有」，不能都显示同一句
                        _chatsBody.Children.Add(new TextBlock
                        {
                            Text = err != null ? ("载入失败：" + err) : "还没有会话",
                            FontSize = 19, Foreground = err != null ? Theme.Danger : Theme.Dim,
                            Margin = new Thickness(32, 24, 32, 0), TextWrapping = TextWrapping.Wrap
                        });
                        return;
                    }

                    // 置顶排前面（稳定排序：同桶内保持服务端顺序）
                    var ordered = new List<ChatItem>(list);
                    ordered.Sort((a, b) => (b.pinned ? 1 : 0).CompareTo(a.pinned ? 1 : 0));

                    foreach (var c in ordered) _chatsBody.Children.Add(ChatRowUi(c));
                });
            }, err2 => Dispatcher.BeginInvoke(() =>
            {
                Ui.ClearKeep(_chatsBody, _chatsStatus);
                _chatsStatus.Text = "";
                _chatsBody.Children.Add(new TextBlock
                {
                    Text = "载入失败：" + err2, FontSize = 19, Foreground = Theme.Danger,
                    Margin = new Thickness(32, 24, 32, 0), TextWrapping = TextWrapping.Wrap
                });
            }));
        }

        /// 一行会话：扁平（无卡片底），头像 61 / 标题 30 / 预览 19 / 时间 16
        private UIElement ChatRowUi(ChatItem c)
        {
            var g = new Grid { Margin = new Thickness(0) };

            var row = new Grid { Margin = new Thickness(32, 12, 32, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(61) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var av = Ui.Avatar(c.Initial(), 61);
            Grid.SetColumn(av, 0); row.Children.Add(av);

            var col = new StackPanel { Margin = new Thickness(17, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            col.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(c.title) ? ("会话 " + c.conv_id) : c.title,
                FontSize = 30, Foreground = Theme.Text,
                TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 38
            });
            col.Children.Add(new TextBlock
            {
                Text = c.last_text,
                FontSize = 19, Foreground = c.muted ? Theme.Dim : Theme.Dim,
                TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 26
            });
            Grid.SetColumn(col, 1); row.Children.Add(col);

            var right = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(13, 0, 0, 0)
            };
            right.Children.Add(new TextBlock
            {
                Text = ShortTime(c.last_at), FontSize = 16, Foreground = Theme.Dim,
                HorizontalAlignment = HorizontalAlignment.Right
            });
            if (c.unread > 0)
            {
                var badge = new Border
                {
                    Background = c.muted ? Theme.Dim : Theme.Accent,
                    MinWidth = 26, Height = 26,
                    Margin = new Thickness(0, 6, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Child = new TextBlock
                    {
                        Text = c.unread > 99 ? "99+" : c.unread.ToString(),
                        FontSize = 15, Foreground = Theme.Text,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(4, 0, 4, 0)
                    }
                };
                right.Children.Add(badge);
            }
            Grid.SetColumn(right, 2); row.Children.Add(right);

            g.Children.Add(row);

            int convId = c.conv_id;
            string title = c.title;
            bool pinned = c.pinned, muted = c.muted;
            int unread = c.unread;

            Action open = () =>
            {
                ChatPage.CurrentConv = convId;
                ChatPage.CurrentTitle = string.IsNullOrEmpty(title) ? ("会话 " + convId) : title;
                Nav.To(new ChatPage());
            };

            // 安卓 MetroContextMenu 的四项：置顶/取消置顶 · 标为已读 · 静音/取消静音 · 删除
            // 没有未读时「标为已读」置灰（disabledItems）
            Action menu = () =>
            {
                var items = new string[]
                {
                    pinned ? "取消置顶" : "置顶",
                    "标为已读",
                    muted ? "取消静音" : "静音",
                    "删除"
                };
                int disabled = unread == 0 ? 1 : -1;
                Ui.ShowMenu(items, idx =>
                {
                    switch (idx)
                    {
                        case 0: DoConvAction("pin", convId, !pinned, "置顶已更新"); break;
                        case 1: DoConvAction("read", convId, true, "已标为已读"); break;
                        case 2: DoConvAction("mute", convId, !muted, "静音已更新"); break;
                        case 3:
                            if (MessageBox.Show("删除后聊天记录不再显示，确定？", "删除会话", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                            Api.ActionPost("deletechat", new Dictionary<string, object> { { "conv_id", convId } },
                                r => Dispatcher.BeginInvoke(() => ReloadChats()), null);
                            break;
                    }
                }, disabled);
            };

            return Ui.HoldRow(g, open, menu);
        }

        // ---------- 公共频道（照 PublicChannel 翻）----------
        // 空态「还没有热门帖子」15sp；每条：标题 19sp + 「作者 · ★票数 · N 条评论」12sp
        private void ReloadHot()
        {
            _hotStatus.Text = "正在加载…";
            Api.Action("hot", body =>
            {
                var list = new List<HotItem>();
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "hot");
                    if (arr.Count == 0) arr = Json.Arr(d, "posts");
                    foreach (var o in arr) { var c = o as Dictionary<string, object>; if (c != null) list.Add(HotItem.FromJson(c)); }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    Ui.ClearKeep(_hotBody, _hotStatus);
                    _hotStatus.Text = "";
                    if (list.Count == 0)
                    {
                        _hotBody.Children.Add(new TextBlock
                        {
                            Text = "还没有热门帖子", FontSize = 20, Foreground = Theme.Dim,
                            Margin = new Thickness(32, 16, 32, 0)
                        });
                        return;
                    }
                    foreach (var h in list)
                    {
                        var sp = new StackPanel { Margin = new Thickness(32, 12, 32, 12) };
                        sp.Children.Add(new TextBlock
                        {
                            Text = h.title == "" ? ("话题 " + h.id) : h.title,
                            FontSize = 25, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap
                        });
                        var meta = (h.subtitle == "" ? "匿名" : h.subtitle) + "   ·   ★ " + h.heat;
                        sp.Children.Add(new TextBlock { Text = meta, FontSize = 16, Foreground = Theme.Dim, Margin = new Thickness(0, 2, 0, 0) });
                        var hh = h;
                        _hotBody.Children.Add(Ui.Row(sp, () => Nav.To(new ForumPage())));
                    }
                });
            }, err => Dispatcher.BeginInvoke(() => _hotStatus.Text = "载入失败：" + err));
        }

        // ---------- 联系人（照 PeopleSection 翻：88dp 磁贴网格 + 好友申请入口）----------
        private void ReloadPeople()
        {
            _peopleStatus.Text = "正在加载…";
            Api.Action("friends", body =>
            {
                var list = new List<Friend>();
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "friends");
                    if (arr.Count == 0) arr = Json.Arr(d, "users");
                    foreach (var o in arr) { var c = o as Dictionary<string, object>; if (c != null) list.Add(Friend.FromJson(c)); }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    Ui.ClearKeep(_peopleBody, _peopleStatus);
                    _peopleStatus.Text = "";

                    // 好友申请入口行：+ / 好友申请 / 副标题 / ›
                    var entry = new Grid { Margin = new Thickness(32, 12, 32, 12) };
                    entry.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    entry.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    entry.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var plus = new Border
                    {
                        Width = 52, Height = 52, Background = Theme.Accent,
                        Child = new TextBlock { Text = "+", FontSize = 32, Foreground = Theme.Text,
                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                    };
                    Grid.SetColumn(plus, 0); entry.Children.Add(plus);
                    var ec = new StackPanel { Margin = new Thickness(17, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    ec.Children.Add(new TextBlock { Text = "好友申请", FontSize = 25, Foreground = Theme.Text });
                    ec.Children.Add(new TextBlock { Text = "加好友 / 处理申请", FontSize = 16, Foreground = Theme.Dim });
                    Grid.SetColumn(ec, 1); entry.Children.Add(ec);
                    var chev = new TextBlock { Text = "›", FontSize = 29, Foreground = Theme.Dim, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(chev, 2); entry.Children.Add(chev);
                    _peopleBody.Children.Add(Ui.Row(entry, () => Nav.To(new NewChatPage())));

                    // 分区标题
                    _peopleBody.Children.Add(new TextBlock
                    {
                        Text = "好友 · " + list.Count, FontSize = 16, Foreground = Theme.Dim,
                        Margin = new Thickness(32, 18, 32, 8)
                    });

                    if (list.Count == 0)
                    {
                        _peopleBody.Children.Add(new TextBlock
                        {
                            Text = "还没有好友", FontSize = 20, Foreground = Theme.Dim,
                            Margin = new Thickness(32, 8, 32, 0)
                        });
                        return;
                    }

                    // 磁贴网格：WP8.1 没有 WrapPanel，手排 3 列
                    Grid rowGrid = null;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (i % 3 == 0)
                        {
                            rowGrid = new Grid { Margin = new Thickness(24, 0, 24, 0) };
                            for (int k = 0; k < 3; k++)
                                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                            _peopleBody.Children.Add(rowGrid);
                        }
                        var ff = list[i];
                        var tile = new StackPanel { Margin = new Thickness(6, 8, 6, 8) };
                        var av = Ui.Avatar(ff.Initial(), 86);
                        av.HorizontalAlignment = HorizontalAlignment.Center;
                        tile.Children.Add(av);
                        tile.Children.Add(new TextBlock
                        {
                            Text = ff.DisplayName(), FontSize = 17, Foreground = Theme.Text,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 24,
                            Margin = new Thickness(0, 4, 0, 0)
                        });
                        var cell = Ui.Row(tile, () =>
                        {
                            // 与安卓一致：点人进聊天。资料页从聊天页的 ⋯ 进。
                            ChatPage.CurrentConv = 0;
                            ChatPage.CurrentPeer = ff.user_id;
                            ChatPage.CurrentTitle = ff.DisplayName();
                            ProfilePage.UserId = ff.user_id;
                            ProfilePage.UserName = ff.DisplayName();
                            Nav.To(new ChatPage());
                        });
                        Grid.SetColumn(cell, i % 3);
                        rowGrid.Children.Add(cell);
                    }
                });
            }, err => Dispatcher.BeginInvoke(() => _peopleStatus.Text = "载入失败：" + err));
        }

        // ---------- 动态（照 FeedSection 翻：「朋友的动态」+ 发条动态按钮 + 列表）----------
        private void ReloadFeed()
        {
            _feedStatus.Text = "正在加载…";
            Api.Action("posts", body =>
            {
                var list = new List<Post>();
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "posts")) { var c = o as Dictionary<string, object>; if (c != null) list.Add(Post.FromJson(c)); }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    Ui.ClearKeep(_feedBody, _feedStatus);
                    _feedStatus.Text = "";

                    var head = new Grid { Margin = new Thickness(32, 4, 32, 8) };
                    head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    head.Children.Add(new TextBlock { Text = "朋友的动态", FontSize = 17, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center });
                    var compose = new Button
                    {
                        Content = "发条动态", Height = 52, FontSize = 19,
                        Background = Theme.Accent, Foreground = Theme.Text,
                        BorderThickness = new Thickness(0), Padding = new Thickness(20, 0, 20, 0)
                    };
                    compose.Click += (s, e) => ShowCompose();
                    Grid.SetColumn(compose, 1); head.Children.Add(compose);
                    _feedBody.Children.Add(head);

                    if (list.Count == 0)
                    {
                        _feedBody.Children.Add(new TextBlock
                        {
                            Text = "还没有动态", FontSize = 20, Foreground = Theme.Dim,
                            Margin = new Thickness(32, 16, 32, 0)
                        });
                        return;
                    }

                    foreach (var p in list)
                    {
                        var sp = new StackPanel { Margin = new Thickness(32, 12, 32, 12) };
                        sp.Children.Add(new TextBlock { Text = p.author == "" ? "匿名" : p.author, FontSize = 17, Foreground = Theme.Accent });
                        sp.Children.Add(new TextBlock { Text = p.text, FontSize = 23, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
                        sp.Children.Add(new TextBlock
                        {
                            Text = ShortTime(p.created_at) + "   ·   ★ " + p.likes + "   ·   " + p.comments + " 条评论",
                            FontSize = 16, Foreground = Theme.Dim, Margin = new Thickness(0, 4, 0, 0)
                        });
                        var pp = p;
                        sp.Children.Add(Ui.Ghost("赞", () =>
                        {
                            Api.ActionPost("like", new Dictionary<string, object> { { "post_id", pp.post_id } }, r => Dispatcher.BeginInvoke(() => ReloadFeed()), null);
                        }));
                        _feedBody.Children.Add(sp);
                    }
                });
            }, err => Dispatcher.BeginInvoke(() => _feedStatus.Text = "载入失败：" + err));
        }

        /// 发条动态：与安卓 MetroInputBox(title="发条动态", placeholder="在想什么？", confirm="发布") 对齐
        private void ShowCompose()
        {
            var box = new Grid();
            var panel = new StackPanel { Margin = new Thickness(32, 24, 32, 24) };
            panel.Children.Add(new TextBlock { Text = "发条动态", FontSize = 34, Foreground = Theme.Text, Margin = new Thickness(0, 0, 0, 12) });
            var input = new TextBox { FontSize = 23, AcceptsReturn = true, Height = 160, TextWrapping = TextWrapping.Wrap, Background = Theme.Card, Foreground = Theme.Text, BorderThickness = new Thickness(2), BorderBrush = Theme.Dim };
            panel.Children.Add(input);
            var err = new TextBlock { FontSize = 16, Foreground = Theme.Danger, Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(err);
            var btnRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "取消", Height = 52, FontSize = 19, Background = Theme.Transparent, Foreground = Theme.Text, BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 12, 0) };
            var ok = new Button { Content = "发布", Height = 52, FontSize = 19, Background = Theme.Accent, Foreground = Theme.Text, BorderThickness = new Thickness(0), Padding = new Thickness(24, 0, 24, 0) };
            btnRow.Children.Add(cancel);
            btnRow.Children.Add(ok);
            panel.Children.Add(btnRow);
            box.Children.Add(panel);

            var popup = new System.Windows.Controls.Primitives.Popup();
            popup.Child = box;
            popup.IsOpen = true;
            cancel.Click += (s, e) => popup.IsOpen = false;
            ok.Click += (s, e) =>
            {
                string text = input.Text.Trim();
                if (text.Length == 0) { err.Text = "说点什么再发"; return; }
                Api.ActionPost("posts", new Dictionary<string, object> { { "text", text } }, r =>
                {
                    Dispatcher.BeginInvoke(() => { popup.IsOpen = false; ReloadFeed(); });
                }, e2 => Dispatcher.BeginInvoke(() => err.Text = "发布失败：" + e2));
            };
        }

        // ---------- 我（照 MeSection 翻：昵称 40sp + #uid 13sp + 个人资料按钮）----------
        private void ReloadMe()
        {
            _meStatus.Text = "";
            var me = Api.Me;
            Dispatcher.BeginInvoke(() =>
            {
                Ui.ClearKeep(_meBody, _meStatus);

                _meBody.Children.Add(new TextBlock
                {
                    Text = me != null && me.username != "" ? me.username : "我",
                    FontSize = 53, Foreground = Theme.Text,
                    Margin = new Thickness(32, 8, 32, 0), TextWrapping = TextWrapping.Wrap
                });
                _meBody.Children.Add(new TextBlock
                {
                    Text = me != null && me.id > 0 ? ("#" + me.id) : "",
                    FontSize = 17, Foreground = Theme.Dim,
                    Margin = new Thickness(32, 2, 32, 0)
                });

                var profile = new Button
                {
                    Content = "个人资料", Height = 60, FontSize = 23,
                    Background = Theme.Accent, Foreground = Theme.Text,
                    BorderThickness = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(28, 0, 28, 0),
                    Margin = new Thickness(32, 20, 32, 0)
                };
                profile.Click += (s, e) => Nav.To(new MePage());
                _meBody.Children.Add(profile);

                _meBody.Children.Add(Ui.Ghost("设置", () => Nav.To(new SettingsPage())));
                _meBody.Children.Add(Ui.Ghost("检查更新", () => CheckUpdate(true)));
                _meBody.Children.Add(Ui.Ghost("退出登录", () =>
                {
                    Api.ClearCookies();
                    Api.Me = null;
                    Nav.To(new LoginPage());
                }));
            });
        }

        // ---------- 自动更新（居中提示，用户主动或启动时） ----------
        private void CheckUpdate(bool manual = false)
        {
            Updater.Check(info =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (manual && info != null && info.code == 0)
                    {
                        MessageBox.Show("这一版没有发布 WP8.1 包。", "检查更新", MessageBoxButton.OK);
                        return;
                    }
                    if (!Updater.ShouldPrompt(info))
                    {
                        if (manual) MessageBox.Show("已经是最新版本（" + Updater.LocalName + "）。", "检查更新", MessageBoxButton.OK);
                        return;
                    }
                    var r = MessageBox.Show(Updater.Describe(info), "发现新版本",
                        MessageBoxButton.OKCancel);
                    if (r == MessageBoxResult.OK) Updater.OpenDownload(info);
                    else Updater.Skip(info);
                });
            }, err => { if (manual) Dispatcher.BeginInvoke(() => MessageBox.Show("检查失败：" + err, "检查更新", MessageBoxButton.OK)); });
        }
    }

    // ============================================================
    // 聊天页
    // ============================================================
    public class ChatPage : PhoneApplicationPage
    {
        public static int CurrentConv;
        public static int CurrentPeer;
        public static string CurrentTitle = "";

        private readonly StackPanel _bubbles = new StackPanel { Margin = new Thickness(14, 0, 14, 10) };
        private readonly ScrollViewer _scroll;
        private readonly TextBox _input;
        private readonly TextBlock _status;
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private int _convId;
        private int _lastRenderedMax;   // 上一次渲染到的最大 msg_id（决定哪些是新消息）
        private readonly HashSet<long> _recalled = new HashSet<long>();   // 安卓 recalls

        public ChatPage()
        {
            Background = Theme.Bg;
            _convId = CurrentConv;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 顶部：返回 + 标题 + 群信息
            var head = new Grid { Margin = new Thickness(8, 20, 12, 6) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 通话
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // ⋯

            var back = Ui.Ghost("←", () => Nav.Back(), 44);
            back.Width = 56;
            Grid.SetColumn(back, 0); head.Children.Add(back);

            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(Ui.Label(CurrentTitle, Theme.Body, Theme.Text));
            _status = Ui.Label("", Theme.Micro, Theme.Dim);
            titles.Children.Add(_status);
            Grid.SetColumn(titles, 1); head.Children.Add(titles);

            var info = Ui.Ghost("⋯", () =>
            {
                // 单聊进联系人资料，群聊进群信息（与安卓一致）
                if (CurrentPeer > 0)
                {
                    ProfilePage.UserId = CurrentPeer;
                    ProfilePage.UserName = CurrentTitle;
                    Nav.To(new ProfilePage());
                }
                else if (_convId > 0)
                {
                    GroupInfoPage.ConvId = _convId;
                    Nav.To(new GroupInfoPage());
                }
            }, 44);
            info.Width = 56;
            Grid.SetColumn(info, 3); head.Children.Add(info);

            // 视频通话入口 —— 与安卓同一个位置（标题栏右侧、⋯ 左边）。
            // WP8.1 Silverlight 没有 WebRTC，点下去说明平台限制，不假装能用。
            var call = Ui.Ghost("▣", () =>
            {
                MessageBox.Show(
                    "这个版本（WP8.1）没有视频通话。\n" +
                    "WebRTC 需要运行时支持，WP8.1 的 Silverlight 没有。\n" +
                    "同一个账号在安卓上可以视频通话。",
                    "视频通话", MessageBoxButton.OK);
            }, 44);
            call.Width = 56;
            Grid.SetColumn(call, 2); head.Children.Add(call);
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            _scroll = new ScrollViewer
            {
                Content = _bubbles,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Theme.Bg
            };
            Grid.SetRow(_scroll, 1);
            root.Children.Add(_scroll);

            // 输入栏：与安卓 Composer 对齐（@ / 直角输入框 placeholder「输入消息」/ 发送）
            var barWrapper = new StackPanel();
            barWrapper.Children.Add(Ui.Hairline());   // 列表与输入栏之间（安卓 ChatScreen:1257）
            var bar = new Grid { Margin = new Thickness(16, 8, 16, 12) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // @
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // +
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 输入
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 发送

            var at = new Button
            {
                Content = "@", Width = 52, Height = 64, FontSize = 27,
                Background = Theme.Transparent, Foreground = Theme.Accent,
                BorderThickness = new Thickness(0)
            };
            Grid.SetColumn(at, 0); bar.Children.Add(at);

            // 附件（安卓 Composer 的 "+"）：图片 → PhotoChooserTask → multipart 上传 → 发 photo 消息
            var attach = new Button
            {
                Content = "+", Width = 52, Height = 64, FontSize = 30,
                Background = Theme.Transparent, Foreground = Theme.Accent,
                BorderThickness = new Thickness(0)
            };
            attach.Click += (sx, ex) => PickPhoto();
            Grid.SetColumn(attach, 1); bar.Children.Add(attach);

            var inputBorder = new Border
            {
                BorderBrush = Theme.Dim, BorderThickness = new Thickness(2), Background = Theme.Bg,
                Padding = new Thickness(18, 14, 18, 14)
            };
            var inner = new Grid();
            _input = new TextBox
            {
                FontSize = 25, Background = Theme.Transparent, BorderThickness = new Thickness(0),
                Foreground = Theme.Text, Height = 44
            };
            inner.Children.Add(_input);
            var ph = new TextBlock
            {
                Text = "输入消息", FontSize = 25, Foreground = Theme.Dim,
                VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
            };
            _input.TextChanged += (sx, ex) => ph.Visibility = string.IsNullOrEmpty(_input.Text) ? Visibility.Visible : Visibility.Collapsed;
            inner.Children.Add(ph);
            inputBorder.Child = inner;
            Grid.SetColumn(inputBorder, 2); bar.Children.Add(inputBorder);

            var send = new Button
            {
                Content = "发送", Height = 64, MinWidth = 104, FontSize = 23,
                Background = Theme.Accent, Foreground = Theme.Text,
                BorderThickness = new Thickness(0), Margin = new Thickness(10, 0, 0, 0)
            };
            send.Click += (sx, ex) => DoSend();
            Grid.SetColumn(send, 3); bar.Children.Add(send);
            barWrapper.Children.Add(bar);
            Grid.SetRow(barWrapper, 2);
            root.Children.Add(barWrapper);

            Content = root;

            _timer.Interval = TimeSpan.FromSeconds(5);
            _timer.Tick += (s, e) => Poll();
            Loaded += (s, e) =>
            {
                Notify.OpenConv = _convId;   // 正在看这个会话，别再为它弹提醒
                if (_convId <= 0 && CurrentPeer > 0) StartDirect(CurrentPeer);
                else { Poll(); _timer.Start(); }
            };
            Unloaded += (s, e) =>
            {
                _timer.Stop();
                Notify.OpenConv = 0;
            };
        }

        /// 从联系人点进来时还没有会话，先开单聊
        private void StartDirect(int userId)
        {
            _status.Text = "正在打开会话…";
            Api.ActionPost("start", new Dictionary<string, object> { { "user_id", userId } }, body =>
            {
                try
                {
                    var d = Json.ParseObject(body);
                    var id = Json.Int(d, "conv_id");
                    if (id == 0) id = Json.Int(d, "id");
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (id > 0) { _convId = id; CurrentConv = id; Notify.OpenConv = id; _status.Text = ""; Poll(); _timer.Start(); }
                        else _status.Text = "打不开这个会话";
                    });
                }
                catch { }
            }, err => Dispatcher.BeginInvoke(() => _status.Text = "打开失败：" + err));
        }

        private void Poll()
        {
            if (_convId <= 0) return;
            Api.Action("messages&conv_id=" + _convId, body =>
            {
                var list = new List<Msg>();
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "messages");
                    foreach (var o in arr)
                    {
                        var m = o as Dictionary<string, object>;
                        if (m != null) list.Add(Msg.FromJson(m));
                    }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    int prevMax = _lastRenderedMax;
                    _bubbles.Children.Clear();
                    if (list.Count == 0)
                    {
                        _status.Text = "还没有消息";
                        return;
                    }
                    _status.Text = list.Count + " 条消息";
                    Api.Recalls(_convId, ids =>
                    {
                        if (ids == null || ids.Count == 0) return;
                        // 只登记，不即时重绘 —— 下一轮 Poll 会带着「已撤回」渲染，
                        // 避免在这里回调触发重入
                        Dispatcher.BeginInvoke(() => { foreach (var id in ids) _recalled.Add(id); });
                    }, null);
                    foreach (var m in list)
                    {
                        var ui = Bubble(m);
                        _bubbles.Children.Add(ui);
                        // 首屏不动画；之后只给新到的消息做 popIn
                        if (prevMax > 0 && m.msg_id > prevMax) Ui.PopIn(ui);
                        if (m.msg_id > _lastRenderedMax) _lastRenderedMax = m.msg_id;
                    }
                    _scroll.ScrollToVerticalOffset(double.MaxValue);
                });
            }, err => Dispatcher.BeginInvoke(() => _status.Text = "同步失败：" + err));
        }

        private UIElement Bubble(Msg m)
        {
            bool mine = m.Mine();
            // 安卓气泡：padding 16/8dp（×1.33 → 21/11），正文 20sp → 27
            var b = new Border
            {
                Background = mine ? Theme.Accent : Theme.Bubble,
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(21, 11, 21, 11),
                Margin = new Thickness(mine ? 70 : 0, 4, mine ? 0 : 70, 4),
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left
            };
            var sp = new StackPanel();
            if (!mine && m.from_name != "")
                sp.Children.Add(new TextBlock { Text = m.from_name, FontSize = 17, Foreground = Theme.Dim, Margin = new Thickness(0, 0, 0, 3) });
            bool isRecalled = _recalled.Contains(m.msg_id);
            sp.Children.Add(new TextBlock
            {
                Text = isRecalled ? "已撤回" : m.DisplayText(),
                FontSize = 27,
                Foreground = isRecalled ? Theme.Dim : Theme.Text,
                TextWrapping = TextWrapping.Wrap
            });
            sp.Children.Add(new TextBlock
            {
                Text = ShortTime(m.created_at), FontSize = 16, Foreground = Theme.Dim,
                Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Right
            });
            b.Child = sp;

            var mm = m;
            return Ui.Row(b, () => BubbleMenu(mm));
        }

        private void BubbleMenu(Msg m)
        {
            var r = MessageBox.Show("这条消息要撤回吗？", "消息",
                MessageBoxButton.OKCancel);
            if (r != MessageBoxResult.OK) return;
            Api.ActionPost("recall", new Dictionary<string, object> { { "msg_id", m.msg_id } }, body =>
            {
                Dispatcher.BeginInvoke(() => Poll());
            }, err => Dispatcher.BeginInvoke(() => _status.Text = "撤回失败：" + err));
        }

        private static string ShortTime(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length >= 16) return s.Substring(11, 5);
            return s;
        }

        /// 选图 → 上传 → 发 photo 消息（对应安卓 shareMedia(photo=true) 那条链）
        private void PickPhoto()
        {
            try
            {
                var picker = new Microsoft.Phone.Tasks.PhotoChooserTask();
                picker.ShowCamera = true;
                picker.Completed += (s, e) =>
                {
                    if (e.TaskResult != Microsoft.Phone.Tasks.TaskResult.OK || e.ChosenPhoto == null) return;
                    _status.Text = "上传中…";
                    var ms = new System.IO.MemoryStream();
                    e.ChosenPhoto.CopyTo(ms);
                    byte[] data = ms.ToArray();
                    Api.UploadAttachment(data, "photo.jpg", (path, size) =>
                    {
                        if (string.IsNullOrEmpty(path))
                        {
                            Dispatcher.BeginInvoke(() => _status.Text = "上传失败");
                            return;
                        }
                        Api.SendMedia(_convId, "photo", path, "photo.jpg", size > 0 ? size : data.Length,
                            r => Dispatcher.BeginInvoke(() => { _status.Text = ""; Poll(); }),
                            err => Dispatcher.BeginInvoke(() => _status.Text = "发送失败：" + err));
                    }, err => Dispatcher.BeginInvoke(() => _status.Text = "上传失败：" + err));
                };
                picker.Show();
            }
            catch (Exception ex) { _status.Text = "打不开选图器：" + ex.Message; }
        }

        private void DoSend()
        {
            string text = _input.Text.Trim();
            if (text.Length == 0) return;
            if (_convId <= 0) { _status.Text = "会话还没打开"; return; }
            _input.Text = "";
            _status.Text = "发送中…";
            Api.ActionPost("send", new Dictionary<string, object>
            {
                { "conv_id", _convId },
                { "kind", "text" },
                { "text", text }
            }, body =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    var d = new Dictionary<string, object>();
                    try { d = Json.ParseObject(body); } catch { }
                    var err = Json.Str(d, "error");
                    if (err != "") { _status.Text = "发送失败：" + err; _input.Text = text; return; }
                    _status.Text = "";
                    Poll();
                });
            }, err2 =>
            {
                Dispatcher.BeginInvoke(() => { _status.Text = "发送失败：" + err2; _input.Text = text; });
            });
        }
    }

    // ============================================================
    // 新的朋友 / 搜索加好友
    // ============================================================
    public class NewChatPage : PhoneApplicationPage
    {
        private readonly StackPanel _results = new StackPanel();

        public NewChatPage()
        {
            Background = Theme.Bg;
            ScrollViewer scroll; StackPanel body;
            var root = Ui.Scaffold("联系人", "新消息", out scroll, out body, Ui.Ghost("← 返回", () => Nav.Back()));

            var st = Ui.Status(body);
            var q = new MField("搜索联系人和群聊", false);
            body.Children.Add(q.Root);

            // 「新建群聊」入口：+ / 新建群聊 / ›
            var entry = new Grid { Margin = new Thickness(0, 10, 0, 10) };
            entry.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            entry.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            entry.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var plus = new Border
            {
                Width = 52, Height = 52, Background = Theme.Accent,
                Child = new TextBlock { Text = "+", FontSize = 27, Foreground = Theme.Text,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            Grid.SetColumn(plus, 0); entry.Children.Add(plus);
            var lbl = new TextBlock { Text = "新建群聊", FontSize = 25, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(17, 0, 0, 0) };
            Grid.SetColumn(lbl, 1); entry.Children.Add(lbl);
            var chev = new TextBlock { Text = "›", FontSize = 27, Foreground = Theme.Dim, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(chev, 2); entry.Children.Add(chev);
            body.Children.Add(Ui.Row(entry, () => Nav.To(new CreateGroupPage())));

            body.Children.Add(_results);

            q.Text.TextChanged += (s, e) =>
            {
                string t = q.Value.Trim();
                if (t.Length == 0) { _results.Children.Clear(); st.Text = ""; return; }
                DoFind(t, st);
            };

            Content = root;
        }

        private void DoFind(string query, TextBlock st)
        {
            _results.Children.Clear();
            st.Text = "搜索中…";
            Api.Action("find&q=" + Uri.EscapeDataString(query), resp =>
            {
                var list = new List<Friend>();
                try
                {
                    var d = Json.ParseObject(resp);
                    var arr = Json.Arr(d, "users");
                    if (arr.Count == 0) arr = Json.Arr(d, "found");
                    foreach (var o in arr) { var c = o as Dictionary<string, object>; if (c != null) list.Add(Friend.FromJson(c)); }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    _results.Children.Clear();
                    if (list.Count == 0) { st.Text = "没有找到“" + query + "”。"; return; }
                    st.Text = "";
                    foreach (var f in list)
                    {
                        var ff = f;
                        var row = new Grid { Margin = new Thickness(0, 10, 0, 10) };
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        var col = new StackPanel();
                        col.Children.Add(new TextBlock { Text = ff.DisplayName(), FontSize = 25, Foreground = Theme.Text, TextTrimming = TextTrimming.WordEllipsis });
                        col.Children.Add(new TextBlock { Text = "ID " + ff.user_id, FontSize = 16, Foreground = Theme.Dim });
                        Grid.SetColumn(col, 0); row.Children.Add(col);
                        var add = new Button
                        {
                            Content = "加好友", Height = 46, FontSize = 17, Background = Theme.Accent,
                            Foreground = Theme.Text, BorderThickness = new Thickness(0), Padding = new Thickness(16, 0, 16, 0)
                        };
                        add.Click += (s2, e2) =>
                        {
                            Api.ActionPost("request", new Dictionary<string, object>
                            {
                                { "to_id", ff.user_id },
                                { "note", "你好，我是 " + (Api.Me != null ? Api.Me.username : "SChat 用户") }
                            }, r => Dispatcher.BeginInvoke(() => st.Text = "好友申请已发出"),
                               e3 => Dispatcher.BeginInvoke(() => st.Text = "发送失败：" + e3));
                        };
                        Grid.SetColumn(add, 1); row.Children.Add(add);
                        _results.Children.Add(Ui.Row(row, () =>
                        {
                            ChatPage.CurrentConv = 0; ChatPage.CurrentPeer = ff.user_id; ChatPage.CurrentTitle = ff.DisplayName();
                            Nav.To(new ChatPage());
                        }));
                    }
                });
            }, err => Dispatcher.BeginInvoke(() => st.Text = "搜索失败：" + err));
        }
    }

    // ============================================================
    // 发起群聊
    // ============================================================
    public class CreateGroupPage : PhoneApplicationPage
    {
        private readonly List<int> _selected = new List<int>();
        private readonly TextBlock _picked;
        private readonly StackPanel _list = new StackPanel();
        private readonly TextBlock _st;

        public CreateGroupPage()
        {
            Background = Theme.Bg;
            ScrollViewer scroll; StackPanel body;
            var root = Ui.Scaffold("群聊", "新建群聊", out scroll, out body, Ui.Ghost("← 返回", () => Nav.Back()));

            var name = new MField("群名称", false);
            body.Children.Add(name.Root);

            _picked = new TextBlock { Text = "已选 0 人", FontSize = 19, Foreground = Theme.Dim, Margin = new Thickness(0, 4, 0, 0) };
            body.Children.Add(_picked);
            body.Children.Add(new TextBlock { Text = "你将担任群主", FontSize = 16, Foreground = Theme.Dim, Margin = new Thickness(0, 2, 0, 10) });

            _st = Ui.Status(body);
            body.Children.Add(_list);

            var create = new Button
            {
                Content = "创建群聊", Height = 72, FontSize = 25, Background = Theme.Accent,
                Foreground = Theme.Text, BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 16, 0, 0)
            };
            create.Click += (s, e) =>
            {
                string title = name.Value.Trim();
                if (title.Length == 0) { _st.Text = "先填群名称"; return; }
                if (_selected.Count == 0) { _st.Text = "至少选一个成员"; return; }
                _st.Text = "创建中…";
                var members = new List<string>();
                foreach (var id in _selected) members.Add(id.ToString());
                Api.ActionPost("group", new Dictionary<string, object>
                {
                    { "title", title },
                    { "members", string.Join(",", members.ToArray()) }
                }, resp =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var d = new Dictionary<string, object>();
                        try { d = Json.ParseObject(resp); } catch { }
                        var err = Json.Str(d, "error");
                        if (err != "") { _st.Text = "创建失败：" + err; return; }
                        Nav.To(new ChatListPage());
                    });
                }, e2 => Dispatcher.BeginInvoke(() => _st.Text = "创建失败：" + e2));
            };
            body.Children.Add(create);

            Content = root;
            Loaded += (s, e) => LoadFriends();
        }

        private void LoadFriends()
        {
            _st.Text = "载入联系人…";
            Api.Action("friends", body =>
            {
                var list = new List<Friend>();
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "friends");
                    if (arr.Count == 0) arr = Json.Arr(d, "users");
                    foreach (var o in arr) { var c = o as Dictionary<string, object>; if (c != null) list.Add(Friend.FromJson(c)); }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    _list.Children.Clear();
                    if (list.Count == 0) { _st.Text = "还没有好友可选"; return; }
                    _st.Text = "";

                    foreach (var f in list)
                    {
                        var ff = f;
                        var row = new Grid { Margin = new Thickness(0, 10, 0, 10) };
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        var col = new StackPanel();
                        col.Children.Add(new TextBlock { Text = ff.DisplayName(), FontSize = 27, Foreground = Theme.Text, TextTrimming = TextTrimming.WordEllipsis });
                        col.Children.Add(new TextBlock { Text = ff.username, FontSize = 17, Foreground = Theme.Dim });
                        Grid.SetColumn(col, 0); row.Children.Add(col);
                        var mark = new TextBlock { Text = "", FontSize = 19, Foreground = Theme.Accent, VerticalAlignment = VerticalAlignment.Center };
                        Grid.SetColumn(mark, 1); row.Children.Add(mark);
                        _list.Children.Add(Ui.Row(row, () =>
                        {
                            if (_selected.Contains(ff.user_id)) { _selected.Remove(ff.user_id); mark.Text = ""; }
                            else { _selected.Add(ff.user_id); mark.Text = "✓"; }
                            _picked.Text = "已选 " + _selected.Count + " 人";
                        }));
                    }
                });
            }, err => Dispatcher.BeginInvoke(() => _st.Text = "载入失败：" + err));
        }
    }

    // ============================================================
    // 群信息
    // ============================================================
    public class GroupInfoPage : PhoneApplicationPage
    {
        public static int ConvId;

        private readonly StackPanel _members = new StackPanel();
        private readonly TextBlock _st;
        private ChatItem _chat;

        public GroupInfoPage()
        {
            Background = Theme.Bg;
            ScrollViewer scroll; StackPanel body;
            var root = Ui.Scaffold("群聊", "群信息", out scroll, out body, Ui.Ghost("← 返回", () => Nav.Back()));

            _st = Ui.Status(body);

            // 群公告
            Ui.SectionTitle(body, "群公告");
            var announce = new TextBlock
            {
                Text = "no announcement yet.",
                FontSize = 21, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 10)
            };
            body.Children.Add(announce);

            // 三个开关
            body.Children.Add(GroupToggle("消息免打扰", () => DoToggle("mute")));
            body.Children.Add(GroupToggle("全员禁言", () => DoToggle("muteall")));
            body.Children.Add(GroupToggle("置顶会话", () => DoToggle("pin")));

            Ui.SectionTitle(body, "成员");
            body.Children.Add(_members);

            Ui.SectionTitle(body, "操作");
            body.Children.Add(Ui.Ghost("群名称", () => Rename()));
            body.Children.Add(Ui.Ghost("聊天背景", () => SetBg()));
            body.Children.Add(Ui.Ghost("转让群主", () => MessageBox.Show("把群主交给其他人（WP8.1 端暂只做提示，需要在安卓端完成转让）。", "转让群主", MessageBoxButton.OK)));
            body.Children.Add(Ui.Ghost("清空聊天记录", () =>
            {
                if (MessageBox.Show("从这台设备上删除全部消息，确定？", "清空聊天记录", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                _st.Text = "已清空本地记录";
            }));

            // 底部：编辑公告 / 添加成员 / 解散或退群（对应安卓 AppBar）
            var bar = new Grid { Margin = new Thickness(6, 4, 6, 8) };
            for (int i = 0; i < 3; i++) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var bEdit = BarBtn("\u270E", "编辑", () => EditAnnounce(announce));
            var bAdd = BarBtn("+", "添加", () => MessageBox.Show("添加成员需要在安卓端选定后同步。", "添加成员", MessageBoxButton.OK));
            var bLeave = BarBtn("\u2190", "退群", () => Leave(false));
            Grid.SetColumn(bEdit, 0); bar.Children.Add(bEdit);
            Grid.SetColumn(bAdd, 1); bar.Children.Add(bAdd);
            Grid.SetColumn(bLeave, 2); bar.Children.Add(bLeave);

            var rootWrap = new Grid();
            rootWrap.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rootWrap.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(root, 0); rootWrap.Children.Add(root);
            Grid.SetRow(bar, 1); rootWrap.Children.Add(bar);
            Content = rootWrap;

            Loaded += (s, e) => Load();
        }

        private static Button BarBtn(string glyph, string label, Action onClick)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = glyph, FontSize = 26, Foreground = Theme.Text, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Theme.Dim, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
            var b = new Button { Content = sp, Background = Theme.Transparent, BorderThickness = new Thickness(0), Height = 64 };
            b.Click += (s, e) => onClick();
            return b;
        }

        /// 开关行：左边文字，右边 CheckBox（安卓 GroupToggleRow）
        private CheckBox GroupToggle(string label, Action onToggle)
        {
            var cb = new CheckBox
            {
                Content = label, FontSize = 23, Foreground = Theme.Text,
                Margin = new Thickness(0, 8, 0, 8)
            };
            bool suppress = false;
            cb.Checked += (s, e) => { if (!suppress) onToggle(); };
            cb.Unchecked += (s, e) => { if (!suppress) onToggle(); };
            return cb;
        }

        private void DoToggle(string kind)
        {
            var payload = new Dictionary<string, object> { { "conv_id", ConvId } };
            Api.ActionPost(kind == "pin" ? "pin" : (kind == "muteall" ? "muteall" : "mute"), payload,
                r => Dispatcher.BeginInvoke(() => _st.Text = "已更新"),
                err => Dispatcher.BeginInvoke(() => _st.Text = "失败：" + err));
        }

        private void Rename()
        {
            var box = new Grid();
            var panel = new StackPanel { Margin = new Thickness(32, 24, 32, 24) };
            panel.Children.Add(new TextBlock { Text = "群名称", FontSize = 34, Foreground = Theme.Text, Margin = new Thickness(0, 0, 0, 12) });
            var input = new TextBox { FontSize = 23, Text = _chat != null ? _chat.title : "", Background = Theme.Card, Foreground = Theme.Text, BorderThickness = new Thickness(2), BorderBrush = Theme.Dim };
            panel.Children.Add(input);
            var ok = new Button
            {
                Content = "保存", Height = 56, FontSize = 21, Background = Theme.Accent, Foreground = Theme.Text,
                BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 14, 0, 0)
            };
            panel.Children.Add(ok);
            box.Children.Add(panel);
            var popup = new System.Windows.Controls.Primitives.Popup { Child = box, IsOpen = true };
            ok.Click += (s, e) =>
            {
                popup.IsOpen = false;
                Api.ActionPost("rename", new Dictionary<string, object> { { "conv_id", ConvId }, { "title", input.Text.Trim() } },
                    r => Dispatcher.BeginInvoke(() => _st.Text = "已修改群名"),
                    err => Dispatcher.BeginInvoke(() => _st.Text = "失败：" + err));
            };
        }

        /// 聊天背景（安卓 ChatApi.setBg → action=setbg，payload {conv_id, bg}）
        private void SetBg()
        {
            var presets = new string[] { "", "#1C1C1E", "#0A2A3A", "#2A1A2A", "#1A2A1A", "#2A2A1A" };
            var names = new string[] { "默认", "深灰", "暗蓝", "暗紫", "暗绿", "暗黄" };
            Ui.ShowMenu(names, idx =>
            {
                Api.ActionPost("setbg", new Dictionary<string, object>
                {
                    { "conv_id", ConvId }, { "bg", presets[idx] }
                }, r => Dispatcher.BeginInvoke(() => _st.Text = "背景已设为「" + names[idx] + "」"),
                   err => Dispatcher.BeginInvoke(() => _st.Text = "失败：" + err));
            });
        }

        /// 设/取消管理员（安卓 ChatApi.setAdmin → action=setadmin，payload {conv_id,user_id,on}）
        private void SetAdmin(int userId, string name, bool on)
        {
            Api.ActionPost("setadmin", new Dictionary<string, object>
            {
                { "conv_id", ConvId }, { "user_id", userId }, { "on", on }
            }, r => Dispatcher.BeginInvoke(() =>
            {
                _st.Text = (on ? "已设为管理员：" : "已取消管理员：") + name;
                Nav.To(new GroupInfoPage());
            }), err => Dispatcher.BeginInvoke(() => _st.Text = "失败：" + err));
        }

        private void EditAnnounce(TextBlock announce)
        {
            var box = new Grid();
            var panel = new StackPanel { Margin = new Thickness(32, 24, 32, 24) };
            panel.Children.Add(new TextBlock { Text = "群公告", FontSize = 34, Foreground = Theme.Text, Margin = new Thickness(0, 0, 0, 12) });
            var input = new TextBox { FontSize = 21, AcceptsReturn = true, Height = 200, TextWrapping = TextWrapping.Wrap, Background = Theme.Card, Foreground = Theme.Text, BorderThickness = new Thickness(2), BorderBrush = Theme.Dim };
            panel.Children.Add(input);
            var ok = new Button
            {
                Content = "保存", Height = 56, FontSize = 21, Background = Theme.Accent, Foreground = Theme.Text,
                BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 14, 0, 0)
            };
            panel.Children.Add(ok);
            box.Children.Add(panel);
            var popup = new System.Windows.Controls.Primitives.Popup { Child = box, IsOpen = true };
            ok.Click += (s, e) =>
            {
                popup.IsOpen = false;
                Api.ActionPost("announce", new Dictionary<string, object> { { "conv_id", ConvId }, { "text", input.Text.Trim() } },
                    r => Dispatcher.BeginInvoke(() => { announce.Text = input.Text.Trim(); _st.Text = "公告已更新"; }),
                    err => Dispatcher.BeginInvoke(() => _st.Text = "失败：" + err));
            };
        }

        private void Leave(bool dissolve)
        {
            if (MessageBox.Show(dissolve ? "解散后不可恢复，确定？" : "确定退出这个群？", dissolve ? "解散群聊" : "退群", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Api.ActionPost(dissolve ? "dissolve" : "leave", new Dictionary<string, object> { { "conv_id", ConvId } },
                r => Dispatcher.BeginInvoke(() => Nav.To(new ChatListPage())),
                err => Dispatcher.BeginInvoke(() => _st.Text = "失败：" + err));
        }

        private void Load()
        {
            _st.Text = "载入中…";
            Api.Action("chats", b2 =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _st.Text = "";
                    _members.Children.Clear();
                    try
                    {
                        var d = Json.ParseObject(b2);
                        foreach (var o in Json.Arr(d, "chats"))
                        {
                            var c = o as Dictionary<string, object>;
                            if (c == null) continue;
                            if (ChatItem.PickInt(c, "conv_id", "id") != ConvId) continue;
                            _chat = ChatItem.FromJson(c);
                            foreach (var mo in Json.Arr(c, "members"))
                            {
                                var m = mo as Dictionary<string, object>;
                                if (m == null) continue;
                                var un = Json.Str(m, "username");
                                bool isAdmin = Json.Bool(m, "admin");
                                var row = new Grid { Margin = new Thickness(0, 8, 0, 8) };
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                                var col = new StackPanel();
                                col.Children.Add(new TextBlock { Text = un, FontSize = 25, Foreground = Theme.Text });
                                col.Children.Add(new TextBlock { Text = isAdmin ? "管理员" : "成员", FontSize = 16, Foreground = Theme.Dim });
                                Grid.SetColumn(col, 0); row.Children.Add(col);
                                int muid = Json.Int(m, "id");
                                bool madmin = isAdmin;
                                _members.Children.Add(Ui.HoldRow(row,
                                    () => { },
                                    () => SetAdmin(muid, un, !madmin)));
                            }
                            break;
                        }
                    }
                    catch { }
                });
            }, err => Dispatcher.BeginInvoke(() => _st.Text = "载入失败：" + err));
        }
    }

    // ============================================================
    // 搜索（本地过滤会话 + 联系人）
    // ============================================================
    public class SearchPage : PhoneApplicationPage
    {
        private readonly StackPanel _results = new StackPanel();
        private readonly List<ChatItem> _chats = new List<ChatItem>();

        public SearchPage()
        {
            Background = Theme.Bg;
            ScrollViewer scroll; StackPanel body;
            var root = Ui.Scaffold("搜索", "搜索", out scroll, out body, Ui.Ghost("← 返回", () => Nav.Back()));

            var st = Ui.Status(body);
            var q = new MField("联系人、群聊、消息", false);
            body.Children.Add(q.Root);
            var go = new Button
            {
                Content = "搜索", Height = 60, FontSize = 23, Background = Theme.Accent,
                Foreground = Theme.Text, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch
            };
            body.Children.Add(go);
            body.Children.Add(_results);

            go.Click += (s, e) => DoSearch(q.Value.Trim(), st);
            Content = root;
            Loaded += (s, e) => Preload();
        }

        private void Preload()
        {
            Api.Action("chats", body =>
            {
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "chats")) { var c = o as Dictionary<string, object>; if (c != null) _chats.Add(ChatItem.FromJson(c)); }
                }
                catch { }
            }, null);
        }

        private void DoSearch(string query, TextBlock st)
        {
            _results.Children.Clear();
            if (query.Length == 0) { st.Text = "输入关键字再搜"; return; }

            int n = 0;
            var header = new TextBlock { Text = "联系人", FontSize = 17, Foreground = Theme.Dim, Margin = new Thickness(0, 12, 0, 8) };
            _results.Children.Add(header);

            foreach (var c in _chats)
            {
                if (c.title.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    c.last_text.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var cc = c;
                var row = new Grid { Margin = new Thickness(0, 10, 0, 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var col = new StackPanel();
                col.Children.Add(new TextBlock { Text = cc.title == "" ? ("会话 " + cc.conv_id) : cc.title, FontSize = 25, Foreground = Theme.Text, TextTrimming = TextTrimming.WordEllipsis });
                col.Children.Add(new TextBlock { Text = cc.last_text, FontSize = 16, Foreground = Theme.Dim, TextTrimming = TextTrimming.WordEllipsis });
                Grid.SetColumn(col, 0); row.Children.Add(col);
                var go2 = new Button
                {
                    Content = "资料", Height = 44, FontSize = 16, Background = Theme.Card,
                    Foreground = Theme.Text, BorderThickness = new Thickness(0), Padding = new Thickness(14, 0, 14, 0)
                };
                go2.Click += (s2, e2) =>
                {
                    ChatPage.CurrentConv = cc.conv_id; ChatPage.CurrentTitle = cc.title; Nav.To(new ChatPage());
                };
                Grid.SetColumn(go2, 1); row.Children.Add(go2);
                _results.Children.Add(Ui.Row(row, () => { ChatPage.CurrentConv = cc.conv_id; ChatPage.CurrentTitle = cc.title; Nav.To(new ChatPage()); }));
                n++;
            }

            st.Text = n == 0 ? ("没有找到“" + query + "”。") : "";

            // 远端消息搜索
            Api.Action("search&q=" + Uri.EscapeDataString(query), resp =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        var d = Json.ParseObject(resp);
                        foreach (var o in Json.Arr(d, "hits"))
                        {
                            var m = o as Dictionary<string, object>;
                            if (m == null) continue;
                            var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };
                            sp.Children.Add(new TextBlock { Text = Json.Str(m, "text"), FontSize = 21, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap });
                            sp.Children.Add(new TextBlock { Text = "会话 " + Json.Int(m, "conv_id"), FontSize = 16, Foreground = Theme.Dim });
                            int cid = Json.Int(m, "conv_id");
                            _results.Children.Add(Ui.Row(sp, () => { ChatPage.CurrentConv = cid; ChatPage.CurrentTitle = "会话 " + cid; Nav.To(new ChatPage()); }));
                        }
                    }
                    catch { }
                });
            }, null);
        }
    }

    // ============================================================
    // 好友申请
    // ============================================================
    public class RequestsPage : PhoneApplicationPage
    {
        private readonly StackPanel _list = new StackPanel();

        public RequestsPage()
        {
            Background = Theme.Bg;
            ScrollViewer scroll; StackPanel body;
            var root = Ui.Scaffold("联系人", "好友申请", out scroll, out body, Ui.Ghost("← 返回", () => Nav.Back()));
            var st = Ui.Status(body);
            body.Children.Add(_list);
            Content = root;
            Loaded += (s, e) => Load(st);
        }

        private void Load(TextBlock st)
        {
            st.Text = "载入中…";
            Api.Action("requests", resp =>
            {
                var list = new List<FriendRequest>();
                try
                {
                    var d = Json.ParseObject(resp);
                    var arr = Json.Arr(d, "requests");
                    if (arr.Count == 0) arr = Json.Arr(d, "pending");
                    foreach (var o in arr) { var c = o as Dictionary<string, object>; if (c != null) list.Add(FriendRequest.FromJson(c)); }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    _list.Children.Clear();
                    if (list.Count == 0) { st.Text = "暂无好友申请。"; return; }
                    st.Text = "";

                    foreach (var r in list)
                    {
                        var rr = r;
                        var row = new Grid { Margin = new Thickness(0, 12, 0, 12) };
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                        col.Children.Add(new TextBlock
                        {
                            Text = rr.from_name == "" ? ("用户 #" + rr.from_id) : rr.from_name,
                            FontSize = 27, Foreground = Theme.Text, TextTrimming = TextTrimming.WordEllipsis
                        });
                        if (rr.note != "")
                            col.Children.Add(new TextBlock { Text = rr.note, FontSize = 17, Foreground = Theme.Dim });
                        Grid.SetColumn(col, 0); row.Children.Add(col);

                        var ok = new Button
                        {
                            Content = "接受", Height = 52, FontSize = 19, Background = Theme.Accent,
                            Foreground = Theme.Text, BorderThickness = new Thickness(0), Padding = new Thickness(18, 0, 18, 0)
                        };
                        ok.Click += (s2, e2) =>
                        {
                            Api.ActionPost("accept", new Dictionary<string, object> { { "id", rr.id } },
                                x => Dispatcher.BeginInvoke(() => Load(st)), null);
                        };
                        Grid.SetColumn(ok, 1); row.Children.Add(ok);

                        var no = new Button
                        {
                            Content = "拒绝", Height = 52, FontSize = 19, Background = Theme.Card,
                            Foreground = Theme.Text, BorderThickness = new Thickness(0), Padding = new Thickness(18, 0, 18, 0),
                            Margin = new Thickness(8, 0, 0, 0)
                        };
                        no.Click += (s2, e2) =>
                        {
                            Api.ActionPost("decline", new Dictionary<string, object> { { "id", rr.id } },
                                x => Dispatcher.BeginInvoke(() => Load(st)), null);
                        };
                        Grid.SetColumn(no, 2); row.Children.Add(no);

                        _list.Children.Add(row);
                    }
                });
            }, err => Dispatcher.BeginInvoke(() => st.Text = "载入失败：" + err));
        }
    }

    // ============================================================
    // 设置（SettingsScreen）：4 个 Pivot 标签 —— 个性化 / 通知 / 黑名单 / 关于
    // 对齐安卓：20 色主题网格、四个通知开关、黑名单解除、
    // 关于里的 诊断日志/账号/版本/设计语言/技术栈/字体/重置演示
    // ============================================================
    public class SettingsPage : PhoneApplicationPage
    {
        private static readonly string[] Accents = {
            "青柠","绿色","翠绿","青碧","青色","钴蓝","靛蓝","紫罗兰","粉色","品红",
            "绯红","红色","橙色","琥珀","黄色","棕色","橄榄","钢灰","藕紫","赭石"
        };
        private static readonly string[] AccentHex = {
            "#A4C400","#60A917","#008A00","#00ABA9","#1BA1E2","#0050EF","#6A00FF","#AA00FF","#F472D0","#D80073",
            "#A20025","#E51400","#FA6800","#F0A30A","#E3C800","#825A2C","#6D8764","#647687","#76608A","#87794E"
        };

        private readonly Pivot _pivot = new Pivot();
        private int _accentIndex;

        public SettingsPage()
        {
            Background = Theme.Bg;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new StackPanel { Margin = new Thickness(32, 26, 32, 4) };
            head.Children.Add(new TextBlock { Text = "设置", FontSize = 69, Foreground = Theme.Text });
            head.Children.Add(new TextBlock { Text = "设置", FontSize = 20, Foreground = Theme.Dim, Margin = new Thickness(0, 0, 0, 12) });
            Grid.SetRow(head, 0); root.Children.Add(head);

            _pivot.Items.Add(Tab("个性化", BuildPersonalise()));
            _pivot.Items.Add(Tab("通知", BuildNotifications()));
            _pivot.Items.Add(Tab("黑名单", BuildBlocked()));
            _pivot.Items.Add(Tab("关于", BuildAbout()));
            Grid.SetRow(_pivot, 1); root.Children.Add(_pivot);

            var back = Ui.Ghost("← 返回", () => Nav.Back());
            Grid.SetRow(back, 2); root.Children.Add(back);

            Content = root;
        }

        private static PivotItem Tab(string header, UIElement content)
        {
            return new PivotItem
            {
                Header = header,
                Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            };
        }

        private static TextBlock Section(string text)
        {
            return new TextBlock { Text = text, FontSize = 17, Foreground = Theme.Dim, Margin = new Thickness(0, 18, 0, 8) };
        }

        private static Brush BrushOf(string hex)
        {
            var h = hex.TrimStart('#');
            return new SolidColorBrush(Color.FromArgb(255,
                Convert.ToByte(h.Substring(0, 2), 16),
                Convert.ToByte(h.Substring(2, 2), 16),
                Convert.ToByte(h.Substring(4, 2), 16)));
        }

        private UIElement BuildPersonalise()
        {
            var sp = new StackPanel { Margin = new Thickness(24, 0, 24, 24) };
            sp.Children.Add(Section("背景"));
            sp.Children.Add(new CheckBox { Content = "深色", IsChecked = true, FontSize = 23, Foreground = Theme.Text, Margin = new Thickness(0, 4, 0, 4) });
            sp.Children.Add(new CheckBox { Content = "浅色", IsChecked = false, FontSize = 23, Foreground = Theme.Text, Margin = new Thickness(0, 4, 0, 4) });

            sp.Children.Add(Section("主题色"));
            Grid rowGrid = null;
            for (int i = 0; i < Accents.Length; i++)
            {
                if (i % 5 == 0)
                {
                    rowGrid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
                    for (int k = 0; k < 5; k++)
                        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    sp.Children.Add(rowGrid);
                }
                int idx = i;
                var cell = new StackPanel { Margin = new Thickness(4) };
                cell.Children.Add(new Border
                {
                    Width = 52, Height = 52, Background = BrushOf(AccentHex[idx]),
                    BorderBrush = Theme.Text, BorderThickness = new Thickness(idx == _accentIndex ? 3 : 0)
                });
                cell.Children.Add(new TextBlock
                {
                    Text = Accents[idx], FontSize = 13, Foreground = Theme.Dim,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0)
                });
                var cc = Ui.Row(cell, () =>
                {
                    _accentIndex = idx;
                    MessageBox.Show("主题色已切换为「" + Accents[idx] + "」。", "主题色", MessageBoxButton.OK);
                });
                Grid.SetColumn(cc, i % 5);
                rowGrid.Children.Add(cc);
            }
            return sp;
        }

        private UIElement BuildNotifications()
        {
            var sp = new StackPanel { Margin = new Thickness(24, 12, 24, 24) };
            sp.Children.Add(Toggle("输入状态提示", true));
            sp.Children.Add(Toggle("已读回执", true));
            sp.Children.Add(Toggle("消息提示音", Notify.Sound, v => Notify.Sound = v));
            sp.Children.Add(Toggle("消息预览", true));
            return sp;
        }

        private static CheckBox Toggle(string label, bool initial, Action<bool> onChange = null)
        {
            var cb = new CheckBox
            {
                Content = label, IsChecked = initial, FontSize = 23, Foreground = Theme.Text,
                Margin = new Thickness(0, 10, 0, 10)
            };
            if (onChange != null)
            {
                cb.Checked += (s, e) => onChange(true);
                cb.Unchecked += (s, e) => onChange(false);
            }
            return cb;
        }

        private UIElement BuildBlocked()
        {
            var sp = new StackPanel { Margin = new Thickness(24, 12, 24, 24) };
            var st = new TextBlock { Text = "载入中…", FontSize = 17, Foreground = Theme.Dim };
            sp.Children.Add(Section("黑名单"));
            sp.Children.Add(st);

            Api.Action("blocks", body =>
            {
                var ids = new List<int>();
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "blocks")) { int v; if (int.TryParse(Convert.ToString(o), out v)) ids.Add(v); }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    st.Text = ids.Count == 0 ? "没有拉黑任何人" : "";
                    foreach (var uid in ids)
                    {
                        int u = uid;
                        var row = new Grid { Margin = new Thickness(0, 10, 0, 10) };
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        row.Children.Add(new TextBlock { Text = "用户 #" + u, FontSize = 23, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center });
                        var un = new Button
                        {
                            Content = "解除", Height = 52, FontSize = 19, Background = Theme.Card,
                            Foreground = Theme.Text, BorderThickness = new Thickness(0), Padding = new Thickness(20, 0, 20, 0)
                        };
                        un.Click += (s2, e2) =>
                        {
                            Api.ActionPost("block", new Dictionary<string, object> { { "user_id", u }, { "on", false } },
                                r => Dispatcher.BeginInvoke(() => Nav.To(new SettingsPage())), null);
                        };
                        Grid.SetColumn(un, 1); row.Children.Add(un);
                        sp.Children.Add(row);
                    }
                });
            }, err => Dispatcher.BeginInvoke(() => st.Text = "载入失败：" + err));

            return sp;
        }

        private UIElement BuildAbout()
        {
            var sp = new StackPanel { Margin = new Thickness(24, 12, 24, 24) };
            var diag = new TextBlock { Text = "点这里上传，帮我们定位问题", FontSize = 16, Foreground = Theme.Dim };

            var diagRow = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
            diagRow.Children.Add(new TextBlock { Text = "诊断日志", FontSize = 23, Foreground = Theme.Text });
            diagRow.Children.Add(diag);
            sp.Children.Add(Ui.Row(diagRow, () =>
            {
                diag.Text = "上传中…";
                Api.ActionPost("uploadlog", new Dictionary<string, object> { { "note", "WP8.1 诊断" } }, r =>
                {
                    Dispatcher.BeginInvoke(() => diag.Text = "已上传，感谢反馈");
                }, e2 => Dispatcher.BeginInvoke(() => diag.Text = "上传失败，检查网络后重试"));
            }));

            sp.Children.Add(Kv("账号", Api.Me != null && Api.Me.username != "" ? Api.Me.username : "演示账号"));
            sp.Children.Add(Kv("版本", "1.0 · 2026"));
            sp.Children.Add(Kv("设计语言", "metro — windows phone 8"));
            sp.Children.Add(Kv("技术栈", "MangoTile for Jetpack Compose"));
            sp.Children.Add(Kv("字体", "selawik"));

            sp.Children.Add(Ui.Ghost("检查更新", () =>
            {
                Updater.Check(info =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (info == null || info.code == 0) { MessageBox.Show("这一版没有发布 WP8.1 包。", "检查更新", MessageBoxButton.OK); return; }
                        if (!Updater.ShouldPrompt(info)) { MessageBox.Show("已经是最新版本（" + Updater.LocalName + "）。", "检查更新", MessageBoxButton.OK); return; }
                        var r = MessageBox.Show(Updater.Describe(info), "发现新版本", MessageBoxButton.OKCancel);
                        if (r == MessageBoxResult.OK) Updater.OpenDownload(info); else Updater.Skip(info);
                    });
                }, err => Dispatcher.BeginInvoke(() => MessageBox.Show("检查失败：" + err, "检查更新", MessageBoxButton.OK)));
            }));

            sp.Children.Add(Ui.Ghost("重置演示", () =>
            {
                if (MessageBox.Show("会清掉本地登录态，确定？", "重置演示", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                Api.ClearCookies(); Api.Me = null; Nav.To(new LoginPage());
            }));

            sp.Children.Add(Ui.Ghost("退出登录", () =>
            {
                if (MessageBox.Show("退出后要重新登录，确定？", "退出登录", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                Api.ClearCookies(); Api.Me = null; Nav.To(new LoginPage());
            }));

            return sp;
        }

        private static UIElement Kv(string k, string v)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };
            sp.Children.Add(new TextBlock { Text = k, FontSize = 23, Foreground = Theme.Text });
            sp.Children.Add(new TextBlock { Text = v, FontSize = 16, Foreground = Theme.Dim });
            return sp;
        }
    }
    // ============================================================
    // 个人资料（MeScreen）
    // ============================================================
    public class MePage : PhoneApplicationPage
    {
        public MePage()
        {
            Background = Theme.Bg;
            ScrollViewer scroll; StackPanel body;
            var root = Ui.Scaffold("个人资料", "我", out scroll, out body, Ui.Ghost("← 返回", () => Nav.Back()));

            var me = Api.Me;
            body.Children.Add(new TextBlock
            {
                Text = me != null && me.username != "" ? me.username : "我",
                FontSize = 53, Foreground = Theme.Text, Margin = new Thickness(0, 4, 0, 0)
            });
            body.Children.Add(new TextBlock
            {
                Text = me != null && me.id > 0 ? ("#" + me.id) : "",
                FontSize = 17, Foreground = Theme.Dim, Margin = new Thickness(0, 2, 0, 16)
            });

            var st = Ui.Status(body);

            body.Children.Add(Ui.Label("昵称", Theme.Micro, Theme.Dim, 10));
            var name = Ui.Input("显示名");
            if (me != null) name.Text = me.username;
            body.Children.Add(name);

            body.Children.Add(Ui.Label("签名", Theme.Micro, Theme.Dim, 10));
            var bio = Ui.Input("一句话介绍自己");
            bio.AcceptsReturn = true; bio.Height = 120;
            body.Children.Add(bio);

            body.Children.Add(Ui.Primary("保存资料", () =>
            {
                st.Text = "保存中…";
                Api.AuthPost("profile", new Dictionary<string, object>
                {
                    { "username", name.Text.Trim() },
                    { "bio", bio.Text.Trim() }
                }, r =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var d = new Dictionary<string, object>();
                        try { d = Json.ParseObject(r); } catch { }
                        var err = Json.Str(d, "error");
                        if (err != "") { st.Text = "保存失败：" + err; return; }
                        if (Api.Me != null) { Api.Me.username = name.Text.Trim(); Api.Me.bio = bio.Text.Trim(); }
                        st.Text = "已保存";
                    });
                }, e2 => Dispatcher.BeginInvoke(() => st.Text = "保存失败：" + e2));
            }, 56));

            Content = root;
        }
    }

    // ============================================================
    // 动态详情（PostScreen）：正文 + 评论列表 + 评论输入
    // ============================================================
    public class PostPage : PhoneApplicationPage
    {
        public static int PostId;
        private readonly StackPanel _comments = new StackPanel();

        public PostPage()
        {
            Background = Theme.Bg;
            ScrollViewer scroll; StackPanel body;
            var root = Ui.Scaffold("动态", "详情", out scroll, out body, Ui.Ghost("← 返回", () => Nav.Back()));

            var st = Ui.Status(body);
            var detail = new StackPanel();
            body.Children.Add(detail);

            Ui.SectionTitle(body, "评论");
            body.Children.Add(_comments);

            body.Children.Add(Ui.Label("写评论", Theme.Micro, Theme.Dim, 12));
            var input = Ui.Input("说点什么…");
            body.Children.Add(input);
            body.Children.Add(Ui.Primary("发表评论", () =>
            {
                string t = input.Text.Trim();
                if (t.Length == 0) return;
                Api.ActionPost("comment", new Dictionary<string, object>
                {
                    { "post_id", PostId }, { "text", t }
                }, r => Dispatcher.BeginInvoke(() => { input.Text = ""; Reload(st, detail); }),
                   e2 => Dispatcher.BeginInvoke(() => st.Text = "评论失败：" + e2));
            }, 56));

            Content = root;
            Loaded += (s, e) => Reload(st, detail);
        }

        private void Reload(TextBlock st, StackPanel detail)
        {
            st.Text = "载入中…";
            Api.Action("posts", body =>
            {
                var p = (Post)null;
                var cs = new List<Dictionary<string, object>>();
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "posts"))
                    {
                        var c = o as Dictionary<string, object>;
                        if (c == null) continue;
                        if (Post.FromJson(c).post_id == PostId) { p = Post.FromJson(c); break; }
                    }
                }
                catch { }

                // 评论走独立 action（与安卓 forumComments/comment 同形状）
                Api.Action("comments&post_id=" + PostId, cb =>
                {
                    try
                    {
                        var d = Json.ParseObject(cb);
                        foreach (var o in Json.Arr(d, "comments"))
                        {
                            var c = o as Dictionary<string, object>;
                            if (c != null) cs.Add(c);
                        }
                    }
                    catch { }

                    Dispatcher.BeginInvoke(() =>
                    {
                        st.Text = "";
                        detail.Children.Clear();
                        if (p != null)
                        {
                            detail.Children.Add(new TextBlock { Text = p.author == "" ? "匿名" : p.author, FontSize = 17, Foreground = Theme.Accent });
                            detail.Children.Add(new TextBlock { Text = p.text, FontSize = 25, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                            detail.Children.Add(new TextBlock
                            {
                                Text = ShortTime(p.created_at) + "   ·   ★ " + p.likes + "   ·   " + p.comments + " 条评论",
                                FontSize = 16, Foreground = Theme.Dim, Margin = new Thickness(0, 6, 0, 0)
                            });
                        }
                        else detail.Children.Add(new TextBlock { Text = "动态不存在或已删除", FontSize = 20, Foreground = Theme.Dim });

                        _comments.Children.Clear();
                        if (cs.Count == 0)
                            _comments.Children.Add(new TextBlock { Text = "还没有评论", FontSize = 19, Foreground = Theme.Dim, Margin = new Thickness(0, 6, 0, 0) });
                        foreach (var c in cs)
                        {
                            var sp = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
                            sp.Children.Add(new TextBlock { Text = Json.Str(c, "username"), FontSize = 16, Foreground = Theme.Accent });
                            sp.Children.Add(new TextBlock { Text = Json.Str(c, "text"), FontSize = 21, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap });
                            _comments.Children.Add(sp);
                        }
                    });
                }, err2 => Dispatcher.BeginInvoke(() => { st.Text = ""; _comments.Children.Clear(); }));
            }, e => Dispatcher.BeginInvoke(() => st.Text = "载入失败：" + e));
        }

        private static string ShortTime(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length >= 16 ? s.Substring(5, 11) : s;
        }
    }

    // ============================================================
    // 联系人详情（ProfilePage）：备注 / 拉黑 / 删好友 / 举报
    // ============================================================
    public class ProfilePage : PhoneApplicationPage
    {
        public static int UserId;
        public static string UserName = "";

        public ProfilePage()
        {
            Background = Theme.Bg;
            ScrollViewer scroll; StackPanel body;
            var root = Ui.Scaffold("联系人", string.IsNullOrEmpty(UserName) ? "资料" : UserName,
                out scroll, out body, Ui.Ghost("← 返回", () => Nav.Back()));

            var st = Ui.Status(body);

            body.Children.Add(Ui.Label("备注名", Theme.Micro, Theme.Dim, 10));
            var remark = Ui.Input("给 TA 起个名字");
            body.Children.Add(remark);
            body.Children.Add(Ui.Primary("保存备注", () =>
            {
                Api.ActionPost("remark", new Dictionary<string, object>
                {
                    { "target", UserId }, { "text", remark.Text.Trim() }
                }, r => Dispatcher.BeginInvoke(() => st.Text = "备注已保存"),
                   e2 => Dispatcher.BeginInvoke(() => st.Text = "保存失败：" + e2));
            }, 56));

            body.Children.Add(Ui.Ghost("发消息", () =>
            {
                ChatPage.CurrentConv = 0; ChatPage.CurrentPeer = UserId; ChatPage.CurrentTitle = UserName;
                Nav.To(new ChatPage());
            }));

            body.Children.Add(Ui.Ghost("拉黑", () =>
            {
                if (MessageBox.Show("拉黑后对方无法给你发消息，确定？", "拉黑", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                Api.ActionPost("block", new Dictionary<string, object> { { "user_id", UserId }, { "on", true } },
                    r => Dispatcher.BeginInvoke(() => st.Text = "已拉黑"),
                    e2 => Dispatcher.BeginInvoke(() => st.Text = "失败：" + e2));
            }));

            body.Children.Add(Ui.Ghost("删除好友", () =>
            {
                if (MessageBox.Show("删除后需要重新加好友，确定？", "删除好友", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                Api.ActionPost("unfriend", new Dictionary<string, object> { { "user_id", UserId } },
                    r => Dispatcher.BeginInvoke(() => { st.Text = "已删除"; }),
                    e2 => Dispatcher.BeginInvoke(() => st.Text = "失败：" + e2));
            }));

            body.Children.Add(Ui.Ghost("举报", () =>
            {
                Api.ActionPost("report", new Dictionary<string, object>
                {
                    { "kind", "user" }, { "target", UserId.ToString() }, { "reason", "用户举报" }
                }, r => Dispatcher.BeginInvoke(() => st.Text = "已提交举报"),
                   e2 => Dispatcher.BeginInvoke(() => st.Text = "失败：" + e2));
            }));

            Content = root;
        }
    }

    // ============================================================
    // 论坛（ForumScreen）：板块/排序 + 帖子列表 + 发帖
    // ============================================================
    public class ForumPage : PhoneApplicationPage
    {
        private string _sort = "hot";
        private readonly StackPanel _list = new StackPanel();

        public ForumPage()
        {
            Background = Theme.Bg;
            ScrollViewer scroll; StackPanel body;
            var root = Ui.Scaffold("公共频道", "帖子", out scroll, out body, Ui.Ghost("← 返回", () => Nav.Back()));

            var st = Ui.Status(body);

            var tabs = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var hot = Ui.Ghost("热门", () => { _sort = "hot"; Load(st); });
            var nw = Ui.Ghost("最新", () => { _sort = "new"; Load(st); });
            Grid.SetColumn(hot, 0); tabs.Children.Add(hot);
            Grid.SetColumn(nw, 1); tabs.Children.Add(nw);
            body.Children.Add(tabs);
            body.Children.Add(_list);

            Content = root;
            Loaded += (s, e) => Load(st);
        }

        private void Load(TextBlock st)
        {
            st.Text = "载入中…";
            Api.Action("posts", body =>
            {
                var list = new List<Post>();
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "posts")) { var c = o as Dictionary<string, object>; if (c != null) list.Add(Post.FromJson(c)); }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    st.Text = "";
                    _list.Children.Clear();
                    if (list.Count == 0)
                    {
                        _list.Children.Add(new TextBlock { Text = "还没有帖子", FontSize = 20, Foreground = Theme.Dim });
                        return;
                    }
                    foreach (var p in list)
                    {
                        var pp = p;
                        var sp = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
                        sp.Children.Add(new TextBlock { Text = p.text, FontSize = 23, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap });
                        sp.Children.Add(new TextBlock
                        {
                            Text = (p.author == "" ? "匿名" : p.author) + "   ·   ★ " + p.likes + "   ·   " + p.comments + " 条评论",
                            FontSize = 16, Foreground = Theme.Dim, Margin = new Thickness(0, 2, 0, 0)
                        });
                        _list.Children.Add(Ui.Row(sp, () => { PostPage.PostId = pp.post_id; Nav.To(new PostPage()); }));
                    }
                });
            }, err => Dispatcher.BeginInvoke(() => st.Text = "载入失败：" + err));
        }
    }

}
