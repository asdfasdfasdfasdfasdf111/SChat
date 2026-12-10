// 由 tools/transpile-both.py 从 shared/ui/tokens.json 生成，不要手改。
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
        public static readonly Brush Bg = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
        public static readonly Brush Card = new SolidColorBrush(Color.FromArgb(255, 28, 28, 30));
        public static readonly Brush Bubble = new SolidColorBrush(Color.FromArgb(255, 38, 38, 40));
        public static readonly Brush Accent = new SolidColorBrush(Color.FromArgb(255, 27, 161, 226));
        public static readonly Brush Text = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255));
        public static readonly Brush TextDim = new SolidColorBrush(Color.FromArgb(255, 134, 134, 139));
        public static readonly Brush Danger = new SolidColorBrush(Color.FromArgb(255, 255, 69, 58));
        public static readonly Brush Success = new SolidColorBrush(Color.FromArgb(255, 50, 215, 75));
        public const double TitleXl = 64;
        public const double Title = 48;
        public const double Headline = 34;
        public const double Body = 20;
        public const double Caption = 13;
        public const double Micro = 12;
        public static readonly Brush Line = new SolidColorBrush(Color.FromArgb(255, 42, 42, 45));

        public static readonly Brush Transparent = new SolidColorBrush(Colors.Transparent);
        public const double RadiusCard = 14;
        public const double Avatar = 48;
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

    // ---- 生成页：login (form) ----
    public class GenLoginPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenLoginPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("登录");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("账号"));
            body.Children.Add(new TextBox() { Height = 64, FontSize = GenTheme.Body, Margin = new Thickness(14, 4, 14, 8) });
            body.Children.Add(GenUi.Dim("密码"));
            body.Children.Add(new PasswordBox() { Height = 64, FontSize = GenTheme.Body, Margin = new Thickness(14, 4, 14, 8) });
            body.Children.Add(GenUi.TapRow(GenUi.Card(new TextBlock { Text = "登录", FontSize = GenTheme.Body, Foreground = GenTheme.Text }), null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：register (form) ----
    public class GenRegisterPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenRegisterPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("注册");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("账号"));
            body.Children.Add(new TextBox() { Height = 64, FontSize = GenTheme.Body, Margin = new Thickness(14, 4, 14, 8) });
            body.Children.Add(GenUi.Dim("密码"));
            body.Children.Add(new PasswordBox() { Height = 64, FontSize = GenTheme.Body, Margin = new Thickness(14, 4, 14, 8) });
            body.Children.Add(GenUi.TapRow(GenUi.Card(new TextBlock { Text = "register", FontSize = GenTheme.Body, Foreground = GenTheme.Text }), null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：forgot (form) ----
    public class GenForgotPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenForgotPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("找回密码");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("账号"));
            body.Children.Add(new TextBox() { Height = 64, FontSize = GenTheme.Body, Margin = new Thickness(14, 4, 14, 8) });
            body.Children.Add(GenUi.TapRow(GenUi.Card(new TextBlock { Text = "发送", FontSize = GenTheme.Body, Foreground = GenTheme.Text }), null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：chat_list (list) ----
    public class GenChatListPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenChatListPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("会话");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("（列表：chat_list）"));
            body.Children.Add(GenUi.ListRow("A", "示例条目", "由生成器产出的行结构", null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：chat (list) ----
    public class GenChatPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenChatPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("聊天");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("（列表：chat）"));
            body.Children.Add(GenUi.ListRow("A", "示例条目", "由生成器产出的行结构", null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：contacts (list) ----
    public class GenContactsPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenContactsPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("通讯录");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("（列表：contacts）"));
            body.Children.Add(GenUi.ListRow("A", "示例条目", "由生成器产出的行结构", null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：new_chat (form) ----
    public class GenNewChatPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenNewChatPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("新的朋友");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("账号"));
            body.Children.Add(new TextBox() { Height = 64, FontSize = GenTheme.Body, Margin = new Thickness(14, 4, 14, 8) });
            body.Children.Add(GenUi.TapRow(GenUi.Card(new TextBlock { Text = "search", FontSize = GenTheme.Body, Foreground = GenTheme.Text }), null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：create_group (form) ----
    public class GenCreateGroupPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenCreateGroupPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("发起群聊");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("账号"));
            body.Children.Add(new TextBox() { Height = 64, FontSize = GenTheme.Body, Margin = new Thickness(14, 4, 14, 8) });
            body.Children.Add(GenUi.TapRow(GenUi.Card(new TextBlock { Text = "create", FontSize = GenTheme.Body, Foreground = GenTheme.Text }), null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：requests (list) ----
    public class GenRequestsPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenRequestsPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("好友申请");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("（列表：requests）"));
            body.Children.Add(GenUi.ListRow("A", "示例条目", "由生成器产出的行结构", null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：search (form) ----
    public class GenSearchPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenSearchPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("搜索");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("账号"));
            body.Children.Add(new TextBox() { Height = 64, FontSize = GenTheme.Body, Margin = new Thickness(14, 4, 14, 8) });
            body.Children.Add(GenUi.TapRow(GenUi.Card(new TextBlock { Text = "search", FontSize = GenTheme.Body, Foreground = GenTheme.Text }), null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：forum (list) ----
    public class GenForumPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenForumPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("公共频道");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("（列表：forum）"));
            body.Children.Add(GenUi.ListRow("A", "示例条目", "由生成器产出的行结构", null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：post (list) ----
    public class GenPostPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenPostPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("动态详情");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.Dim("（列表：post）"));
            body.Children.Add(GenUi.ListRow("A", "示例条目", "由生成器产出的行结构", null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：me (profile) ----
    public class GenMePage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenMePage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("我");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.ListRow("·", "profile", "", null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：group_info (profile) ----
    public class GenGroupInfoPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenGroupInfoPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("群信息");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.ListRow("·", "profile", "", null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

    // ---- 生成页：settings (profile) ----
    public class GenSettingsPage : Microsoft.Phone.Controls.PhoneApplicationPage
    {
        public GenSettingsPage()
        {
            Background = GenTheme.Bg;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = GenUi.Title("设置");
            Grid.SetRow(head, 0); root.Children.Add(head);

            var body = new StackPanel();
            body.Children.Add(GenUi.ListRow("·", "profile", "", null));
            var sv = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(sv, 1); root.Children.Add(sv);
            Content = root;
        }
    }

}
