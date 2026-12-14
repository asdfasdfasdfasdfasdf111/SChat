// SChat W10M — 登录页（套壳后：用 SChat 账号登录，用户名 + 密码）。
using System;
using System.Threading;
using System.Threading.Tasks;
using SChat.Core;
using SChat.W10M.Platform;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed partial class LoginPage : Page
    {
        CancellationTokenSource _configuring;

        public LoginPage()
        {
            InitializeComponent();
            try { _addr.Text = App.Context.GetConfig("addr") ?? ""; } catch (Exception) { }
            Session.Event += OnEvent;
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Session.Event -= OnEvent;
        }

        void OnEvent(DcEvent ev)
        {
            if (ev.Id == DcEventId.ConfigureProgress)
            {
                if (ev.Data1 == 0) _status.Text = ev.Text ?? Strings.Get("LoginFailed");
                else if (ev.Data1 < 1000) _status.Text = Strings.Get("LoginConnecting") + " " + (ev.Data1 / 100) + "%";
            }
            else if (ev.Id == DcEventId.Warning || ev.Id == DcEventId.Error)
                _status.Text = ev.Text;
        }

        void OnPasswordKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) OnSignIn(sender, e);
        }

        async void OnSignIn(object sender, RoutedEventArgs e)
        {
            var ctx = App.Context;
            string addr = (_addr.Text ?? "").Trim();
            if (addr.Length == 0 || _password.Password.Length == 0)
            {
                _status.Text = Strings.Get("LoginNeedBoth");
                return;
            }
            ctx.SetConfig("addr", addr);
            ctx.SetConfig("mail_pw", _password.Password);
            await ConfigureAsync();
        }

        async Task ConfigureAsync()
        {
            if (_configuring != null) return;
            _configuring = new CancellationTokenSource();
            _busy.IsActive = true;
            _signIn.IsEnabled = false;
            _status.Text = Strings.Get("LoginConnecting");
            try
            {
                bool ok = await App.Context.ConfigureAsync(_configuring.Token);
                if (ok)
                {
                    App.Context.StartIo();
                    var arranging = BackgroundWork.ApplyAsync();
                    Frame.Navigate(typeof(MainPage));
                    Frame.BackStack.Clear();
                    App.UpdateBackButton(Frame);
                }
            }
            catch (Exception ex) { _status.Text = ex.Message; }
            finally
            {
                _busy.IsActive = false;
                _signIn.IsEnabled = true;
                _configuring = null;
            }
        }
    }
}
