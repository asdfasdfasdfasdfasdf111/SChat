// SChat W10M — 关于：版本、账号、服务器、许可。
using System;
using SChat.Core;
using SChat.W10M.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed partial class AboutPage : Page
    {
        public AboutPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _ver.Text = "UWP " + Updater.AppVersionText() + "（内部版本 " + Updater.LocalCode + "）";
            string addr = App.Context.SelfAddr;
            _account.Text = "账号：" + (string.IsNullOrEmpty(addr) ? "未登录" : addr);
            _server.Text = "服务器：" + ScApi.BaseUrl.Replace("https://", "");
            _license.Text = "工程骨架来自 Symnok/DeltaChatW10M（GPL-2.0），本程序同样以 GPL-2.0 发布。";
        }

        void OnBack(object sender, RoutedEventArgs e) { if (Frame.CanGoBack) Frame.GoBack(); }
    }
}
