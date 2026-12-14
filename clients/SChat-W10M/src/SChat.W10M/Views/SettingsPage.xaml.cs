// SChat W10M — 设置（WP 风格，只有真用得上的几项）。
using System;
using SChat.W10M.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _account.Text = App.Context.SelfAddr;
            _about.Text = "UWP " + Updater.AppVersionText() + "  ·  数据走 SChat 网关";
        }

        void OnBack(object sender, RoutedEventArgs e) { if (Frame.CanGoBack) Frame.GoBack(); }

        async void OnCheckUpdate(object sender, RoutedEventArgs e)
        {
            _status.Text = "检查更新…";
            var info = await Updater.CheckAsync();
            if (info == null) { _status.Text = "检查更新失败"; return; }
            if (!Updater.IsNewer(info)) { _status.Text = "已经是最新版本"; return; }
            _status.Text = "";
            await Updater.PromptAsync(info);
        }

        async void OnLogout(object sender, RoutedEventArgs e)
        {
            var dlg = new ContentDialog
            {
                Title = "退出登录",
                Content = "退出后要重新填账号密码登录。",
                PrimaryButtonText = "退出",
                SecondaryButtonText = "取消",
            };
            if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
            App.Context.StopIo();
            App.Context.DeleteAllData();
            Frame.Navigate(typeof(LoginPage));
            Frame.BackStack.Clear();
            App.UpdateBackButton(Frame);
        }
    }
}
