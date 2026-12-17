// SChat W10M — 注册页（走网关 /backend/auth.php?action=sendcode|register）。
using System;
using System.Threading;
using SChat.Core;
using SChat.W10M.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace SChat.W10M.Views
{
    public sealed partial class RegisterPage : Page
    {
        public RegisterPage() { InitializeComponent(); }

        async void OnSendCode(object sender, RoutedEventArgs e)
        {
            string email = (_email.Text ?? "").Trim();
            if (email.Length < 3 || email.IndexOf('@') < 1) { SetStatus("请先填邮箱", true); return; }
            _sendBtn.IsEnabled = false;
            SetStatus("发送中…", false);
            ScRegResult r = await ScApi.SendCodeAsync(email);
            _sendBtn.IsEnabled = true;
            if (!r.Ok) { SetStatus(string.IsNullOrEmpty(r.Error) ? "发送失败" : r.Error, true); return; }
            if (!string.IsNullOrEmpty(r.Token))
            {
                _code.Text = r.Token;             // 开发服务器把验证码回在 dev_code 里
                SetStatus("验证码已填好。", false);
            }
            else SetStatus("验证码已发到邮箱，10 分钟内有效。", false);
        }

        async void OnRegister(object sender, RoutedEventArgs e)
        {
            string user = (_user.Text ?? "").Trim();
            string email = (_email.Text ?? "").Trim();
            string code = (_code.Text ?? "").Trim();
            string pass = _pass.Password ?? "";
            string pass2 = _pass2.Password ?? "";

            if (user.Length == 0) { SetStatus("请填用户名", true); return; }
            if (email.Length < 3 || email.IndexOf('@') < 1) { SetStatus("请填邮箱", true); return; }
            if (code.Length != 6) { SetStatus("验证码是 6 位数字", true); return; }
            if (pass.Length < 6) { SetStatus("密码至少 6 位", true); return; }
            if (pass != pass2) { SetStatus("两次输入的密码不一致", true); return; }

            _regBtn.IsEnabled = false;
            SetStatus("注册中…", false);
            try
            {
                ScRegResult r = await ScApi.RegisterAsync(user, email, pass, code);
                if (!r.Ok)
                {
                    _regBtn.IsEnabled = true;
                    SetStatus(string.IsNullOrEmpty(r.Error) ? "注册失败" : r.Error, true);
                    return;
                }

                // 注册成功 → 和登录页同一条路：写 addr/mail_pw → ConfigureAsync → StartIo → MainPage
                var ctx = App.Context;
                ctx.SetConfig("addr", user);
                ctx.SetConfig("mail_pw", pass);
                bool ok = await ctx.ConfigureAsync(new CancellationToken());
                if (!ok)
                {
                    _regBtn.IsEnabled = true;
                    SetStatus(string.IsNullOrEmpty(Session.LastError) ? "注册成功但登录失败，请返回登录" : Session.LastError, true);
                    return;
                }
                try { Windows.Storage.ApplicationData.Current.LocalSettings.Values["last_login"] = user; } catch { }
                ctx.StartIo();
                Frame.Navigate(typeof(MainPage));
                Frame.BackStack.Clear();
                App.UpdateBackButton(Frame);
            }
            catch (Exception ex)
            {
                _regBtn.IsEnabled = true;
                SetStatus(ex.Message, true);
            }
        }

        void OnBack(object sender, RoutedEventArgs e) { if (Frame.CanGoBack) Frame.GoBack(); }

        void SetStatus(string text, bool bad)
        {
            _status.Foreground = (Brush)Application.Current.Resources[bad ? "DangerBrush" : "DimBrush"];
            _status.Text = text ?? "";
        }
    }
}
