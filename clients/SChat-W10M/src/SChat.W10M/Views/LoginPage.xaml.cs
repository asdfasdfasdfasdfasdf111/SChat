// SChat W10M — 登录页。
using System;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed partial class LoginPage : Page
    {
        public LoginPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            try
            {
                _user.Text = (string)Windows.Storage.ApplicationData.Current.LocalSettings.Values["last_login"] ?? "";
            }
            catch { }
        }

        private void OnPassKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) OnLogin(sender, null);
        }

        private async void OnLogin(object sender, RoutedEventArgs e)
        {
            string user = (_user.Text ?? "").Trim();
            string pass = _pass.Password ?? "";
            if (user.Length == 0 || pass.Length == 0)
            {
                _status.Text = "账号和密码不能为空";
                return;
            }

            _loginBtn.IsEnabled = false;
            _status.Foreground = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["DimBrush"];
            _status.Text = "登录中…";
            try
            {
                LoginResult r = await ScApi.Login(user, pass);
                if (!r.Ok)
                {
                    _status.Foreground = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["DangerBrush"];
                    _status.Text = r.Error == "" ? "登录失败" : r.Error;
                    return;
                }

                AppState.SaveToken(r.Token);
                AppState.Me = r.User;
                try { Windows.Storage.ApplicationData.Current.LocalSettings.Values["last_login"] = user; } catch { }

                _status.Text = "";
                Nav.Reset(typeof(MainPage));
            }
            catch (Exception ex)
            {
                Diag.Crash("LoginPage.OnLogin", ex);
                _status.Foreground = (Windows.UI.Xaml.Media.Brush)Application.Current.Resources["DangerBrush"];
                _status.Text = ScApi.FriendlyNetError(ex);
            }
            finally
            {
                _loginBtn.IsEnabled = true;
            }
        }

        private async void OnRegister(object sender, RoutedEventArgs e)
        {
            await ShowInfo("注册", "注册账号请先用安卓端 / 网页端完成（或让管理员开通），完成后再回来登录。");
        }

        private async void OnForgot(object sender, RoutedEventArgs e)
        {
            await ShowInfo("忘记密码", "找回密码请先用安卓端 / 网页端完成，改好后再回来登录。");
        }

        private async System.Threading.Tasks.Task ShowInfo(string title, string text)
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
