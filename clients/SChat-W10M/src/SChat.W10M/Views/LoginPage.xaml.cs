// SChat W10M — 登录页（SChat 账号 + 密码，走 SChat 网关的 /backend/auth.php）。
using System;
using System.Threading;
using SChat.Core;
using SChat.W10M.Platform;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace SChat.W10M.Views
{
    public sealed partial class LoginPage : Page
    {
        CancellationTokenSource _cts;

        public LoginPage()
        {
            InitializeComponent();
            try
            {
                _user.Text = (string)Windows.Storage.ApplicationData.Current.LocalSettings.Values["last_login"] ?? "";
            }
            catch { }
        }

        void OnPassKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) OnLogin(sender, null);
        }

        async void OnLogin(object sender, RoutedEventArgs e)
        {
            var ctx = App.Context;
            string user = (_user.Text ?? "").Trim();
            string pass = _pass.Password ?? "";
            if (user.Length == 0 || pass.Length == 0)
            {
                _status.Text = "账号和密码不能为空";
                return;
            }

            _loginBtn.IsEnabled = false;
            _status.Foreground = (Brush)Application.Current.Resources["DimBrush"];
            _status.Text = "登录中…";
            try
            {
                ctx.SetConfig("addr", user);
                ctx.SetConfig("mail_pw", pass);
                _cts = new CancellationTokenSource();
                bool ok = await ctx.ConfigureAsync(_cts.Token);
                if (!ok)
                {
                    _status.Foreground = (Brush)Application.Current.Resources["DangerBrush"];
                    _status.Text = string.IsNullOrEmpty(Session.LastError) ? "登录失败" : Session.LastError;
                    return;
                }
                try { Windows.Storage.ApplicationData.Current.LocalSettings.Values["last_login"] = user; } catch { }
                _status.Text = "";
                ctx.StartIo();
                var arranging = BackgroundWork.ApplyAsync();
                Frame.Navigate(typeof(MainPage));
                Frame.BackStack.Clear();
                App.UpdateBackButton(Frame);
                _pass.Password = "";
            }
            catch (Exception ex)
            {
                _status.Foreground = (Brush)Application.Current.Resources["DangerBrush"];
                _status.Text = ex.Message;
            }
            finally
            {
                _loginBtn.IsEnabled = true;
                _cts = null;
            }
        }

        async void OnRegister(object sender, RoutedEventArgs e)
        {
            await ShowInfo("注册", "注册账号请先用安卓端 / 网页端完成（或让管理员开通），完成后再回来登录。");
        }

        async void OnForgot(object sender, RoutedEventArgs e)
        {
            await ShowInfo("忘记密码", "找回密码请先用安卓端 / 网页端完成，改好后再回来登录。");
        }

        async System.Threading.Tasks.Task ShowInfo(string title, string text)
        {
            try
            {
                var d = new ContentDialog
                {
                    Title = title,
                    Content = text,
                    PrimaryButtonText = "好",
                    DefaultButton = ContentDialogButton.Primary
                };
                await d.ShowAsync();
            }
            catch { }
        }
    }
}
