using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Phone.Controls;

namespace SChat
{
    // 与 Android 端一致的配色
    public static class Theme
    {
        public static readonly Brush Bg      = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
        public static readonly Brush Card    = new SolidColorBrush(Color.FromArgb(255, 28, 28, 30));
        public static readonly Brush Accent  = new SolidColorBrush(Color.FromArgb(255, 27, 161, 226));
        public static readonly Brush Text    = new SolidColorBrush(Colors.White);
        public static readonly Brush Dim     = new SolidColorBrush(Color.FromArgb(255, 134, 134, 139));
        public static readonly Brush Bubble  = new SolidColorBrush(Color.FromArgb(255, 38, 38, 40));
        public static readonly Brush Mine    = new SolidColorBrush(Color.FromArgb(255, 27, 161, 226));

        public static TextBlock Label(string t, double size, Brush b, double top = 0)
        {
            return new TextBlock
            {
                Text = t, FontSize = size, Foreground = b,
                Margin = new Thickness(0, top, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
        }
    }

    public static class Nav
    {
        // 没有 XAML 页面就没有可 Navigate 的 Uri，直接换 RootFrame.Content
        public static void To(PhoneApplicationPage page)
        {
            var frame = Application.Current.RootVisual as PhoneApplicationFrame;
            if (frame != null) frame.Content = page;
        }
    }

    public class LoginPage : PhoneApplicationPage
    {
        private readonly TextBlock _status;
        private readonly TextBox _user;
        private readonly PasswordBox _pass;

        public LoginPage()
        {
            Background = Theme.Bg;
            var root = new StackPanel { Margin = new Thickness(24, 60, 24, 0) };

            root.Children.Add(Theme.Label("SChat", 64, Theme.Text));
            root.Children.Add(Theme.Label("聊天，本该这么轻。", 16, Theme.Dim, -10));
            _status = Theme.Label("", 13, Theme.Accent, 16);
            root.Children.Add(_status);

            root.Children.Add(Theme.Label("账号", 12, Theme.Dim, 28));
            _user = new TextBox { Height = 68, FontSize = 20 };
            root.Children.Add(_user);

            root.Children.Add(Theme.Label("密码", 12, Theme.Dim, 14));
            _pass = new PasswordBox { Height = 68, FontSize = 20 };
            root.Children.Add(_pass);

            var btn = new Button
            {
                Content = "登录", Height = 68, FontSize = 22,
                Margin = new Thickness(0, 26, 0, 0),
                Background = Theme.Accent, Foreground = Theme.Text
            };
            btn.Click += OnLogin;
            root.Children.Add(btn);

            Content = root;
        }

        private void OnLogin(object sender, RoutedEventArgs e)
        {
            string u = _user.Text.Trim();
            string p = _pass.Password;
            if (u.Length == 0 || p.Length == 0) { _status.Text = "账号和密码都要填"; return; }
            _status.Text = "登录中…";
            Api.Login(u, p, s =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _status.Text = "登录成功，正在加载会话…";
                    Nav.To(new ChatListPage());
                });
            }, err => Dispatcher.BeginInvoke(() => _status.Text = "登录失败：" + err));
        }
    }

    public class ChatListPage : PhoneApplicationPage
    {
        private readonly ListBox _list = new ListBox();
        private readonly TextBlock _status;

        public ChatListPage()
        {
            Background = Theme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new StackPanel { Margin = new Thickness(18, 30, 18, 8) };
            head.Children.Add(Theme.Label("会话", 48, Theme.Text));
            _status = Theme.Label("", 12, Theme.Accent, -6);
            head.Children.Add(_status);
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            _list.Background = Theme.Bg;
            _list.ItemTemplate = BuildTemplate();
            _list.SelectionChanged += OnPick;
            Grid.SetRow(_list, 1);
            root.Children.Add(_list);

            Content = root;
            Loaded += (s, e) => Reload();
        }

        private DataTemplate BuildTemplate()
        {
            // 纯 C# 建模板：头像 + 标题 + 最后一条 + 时间
            var g = new Grid { Margin = new Thickness(12, 8, 12, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var av = new Border
            {
                Width = 48, Height = 48, CornerRadius = new CornerRadius(24),
                Background = Theme.Card
            };
            var initial = new TextBlock
            {
                FontSize = 20, Foreground = Theme.Text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            initial.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("initial"));
            av.Child = initial;
            Grid.SetColumn(av, 0);
            g.Children.Add(av);

            var col = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
            var title = new TextBlock { FontSize = 20, Foreground = Theme.Text };
            title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("title"));
            var last = new TextBlock { FontSize = 13, Foreground = Theme.Dim, TextTrimming = TextTrimming.WordEllipsis };
            last.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("last_text"));
            col.Children.Add(title);
            col.Children.Add(last);
            Grid.SetColumn(col, 1);
            g.Children.Add(col);

            return new DataTemplate { Content = g };
        }

        private void Reload()
        {
            Api.Get("chats", body =>
            {
                var rows = new List<ChatRow>();
                try
                {
                    var d = Json.ParseObject(body);
                    object arr;
                    if (d.TryGetValue("chats", out arr) && arr is List<object>)
                    {
                        foreach (var o in (List<object>)arr)
                        {
                            var c = (Dictionary<string, object>)o;
                            rows.Add(new ChatRow
                            {
                                conv_id = Json.Int(c, "conv_id"),
                                title = Json.Str(c, "title"),
                                last_text = Json.Str(c, "last_text"),
                                last_at = Json.Str(c, "last_at")
                            });
                        }
                    }
                }
                catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    _list.ItemsSource = rows;
                    _status.Text = rows.Count == 0 ? "还没有会话" : (rows.Count + " 个会话");
                });
            }, err => Dispatcher.BeginInvoke(() => _status.Text = "拉取失败：" + err));
        }

        private void OnPick(object sender, SelectionChangedEventArgs e)
        {
            var row = _list.SelectedItem as ChatRow;
            if (row == null) return;
            ChatPage.CurrentConv = row.conv_id;
            ChatPage.CurrentTitle = row.title;
            _list.SelectedIndex = -1;
            Nav.To(new ChatPage());
        }
    }

    public class ChatRow
    {
        public int conv_id { get; set; }
        public string title { get; set; }
        public string last_text { get; set; }
        public string last_at { get; set; }
        public string initial
        {
            get { return string.IsNullOrEmpty(title) ? "?" : title.Substring(0, 1).ToUpperInvariant(); }
        }
    }

    public class ChatPage : PhoneApplicationPage
    {
        public static int CurrentConv;
        public static string CurrentTitle = "";

        private readonly ListBox _list = new ListBox();
        private readonly TextBox _input = new TextBox();
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private readonly List<Message> _msgs = new List<Message>();

        public ChatPage()
        {
            Background = Theme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = Theme.Label(CurrentTitle, 34, Theme.Text);
            head.Margin = new Thickness(18, 24, 18, 8);
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            _list.Background = Theme.Bg;
            _list.ItemTemplate = BuildBubble();
            Grid.SetRow(_list, 1);
            root.Children.Add(_list);

            var bar = new Grid { Margin = new Thickness(12, 6, 12, 12) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _input.Height = 64;
            _input.FontSize = 20;
            Grid.SetColumn(_input, 0);
            bar.Children.Add(_input);
            var send = new Button { Content = "发送", Height = 64, Width = 110, Margin = new Thickness(8, 0, 0, 0), Background = Theme.Accent };
            send.Click += OnSend;
            Grid.SetColumn(send, 1);
            bar.Children.Add(send);
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);

            Content = root;

            _timer.Interval = TimeSpan.FromSeconds(5);
            _timer.Tick += (s, e) => Poll();
            Loaded += (s, e) => { Poll(); _timer.Start(); };
            Unloaded += (s, e) => _timer.Stop();
        }

        private DataTemplate BuildBubble()
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(12, 4, 12, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = Theme.Bubble
            };
            var t = new TextBlock { FontSize = 20, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap };
            t.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("text"));
            b.Child = t;
            return new DataTemplate { Content = b };
        }

        private void Poll()
        {
            Api.Get("messages&conv_id=" + CurrentConv, body =>
            {
                try
                {
                    var d = Json.ParseObject(body);
                    object arr;
                    if (d.TryGetValue("messages", out arr) && arr is List<object>)
                    {
                        var fresh = new List<Message>();
                        foreach (var o in (List<object>)arr)
                        {
                            var m = (Dictionary<string, object>)o;
                            fresh.Add(new Message
                            {
                                msg_id = Json.Int(m, "msg_id"),
                                conv_id = Json.Int(m, "conv_id"),
                                from_id = Json.Int(m, "from_id"),
                                from_name = Json.Str(m, "from_name"),
                                kind = Json.Str(m, "kind"),
                                text = Json.Str(m, "text"),
                                created_at = Json.Str(m, "created_at")
                            });
                        }
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (fresh.Count != _msgs.Count)
                            {
                                _msgs.Clear();
                                _msgs.AddRange(fresh);
                                _list.ItemsSource = null;
                                _list.ItemsSource = _msgs;
                                if (_msgs.Count > 0) _list.ScrollIntoView(_msgs[_msgs.Count - 1]);
                            }
                        });
                    }
                }
                catch { }
            }, null);
        }

        private void OnSend(object sender, RoutedEventArgs e)
        {
            string text = _input.Text.Trim();
            if (text.Length == 0) return;
            _input.Text = "";
            string body = "{\"conv_id\":" + CurrentConv + ",\"kind\":\"text\",\"text\":\"" + Json.Esc(text) + "\"}";
            Api.Post("send", body, r => Dispatcher.BeginInvoke(() => Poll()), err => Dispatcher.BeginInvoke(() => _input.Text = text));
        }
    }
}
