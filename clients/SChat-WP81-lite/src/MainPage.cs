using System;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;
using Microsoft.Phone.Controls;

namespace SChat
{
    public class MainPage : PhoneApplicationPage
    {
        private readonly TextBlock _status;

        public MainPage()
        {
            Background = new SolidColorBrush(Colors.Black);

            var root = new StackPanel { Margin = new Thickness(18, 30, 18, 0) };

            root.Children.Add(new TextBlock
            {
                Text = "SChat",
                FontSize = 56,
                Foreground = new SolidColorBrush(Colors.White),
                FontWeight = FontWeights.Light
            });
            root.Children.Add(new TextBlock
            {
                Text = "聊天，本该这么轻。",
                FontSize = 16,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 134, 134, 139)),
                Margin = new Thickness(0, -8, 0, 0)
            });

            _status = new TextBlock
            {
                Text = "正在连接…",
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 27, 161, 226)),
                Margin = new Thickness(0, 14, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            root.Children.Add(_status);

            var user = new TextBox { Height = 72, Margin = new Thickness(0, 20, 0, 0) };
            user.Name = "UserBox";
            root.Children.Add(user);
            root.Children.Add(new TextBlock
            {
                Text = "账号", FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 134, 134, 139)),
                Margin = new Thickness(8, -6, 0, 8)
            });

            var pass = new PasswordBox { Height = 72, Name = "PassBox" };
            root.Children.Add(pass);
            root.Children.Add(new TextBlock
            {
                Text = "密码", FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 134, 134, 139)),
                Margin = new Thickness(8, -6, 0, 8)
            });

            var btn = new Button
            {
                Content = "登录",
                Height = 72,
                Margin = new Thickness(0, 8, 0, 0),
                Background = new SolidColorBrush(Color.FromArgb(255, 27, 161, 226)),
                Foreground = new SolidColorBrush(Colors.Black)
            };
            btn.Click += OnLoginClick;
            root.Children.Add(btn);

            Content = root;
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            var req = (HttpWebRequest)WebRequest.Create("https://h-plus.gt.tc/touch.php?action=version");
            req.BeginGetResponse(ar =>
            {
                try
                {
                    using (var resp = (HttpWebResponse)req.EndGetResponse(ar))
                        Dispatcher.BeginInvoke(() => _status.Text = "已连接后端（HTTP " + (int)resp.StatusCode + "）");
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(() => _status.Text = "连不上后端：" + ex.Message);
                }
            }, null);
        }

        private void OnLoginClick(object sender, RoutedEventArgs e)
        {
            _status.Text = "登录需要先连上后端";
        }
    }
}
