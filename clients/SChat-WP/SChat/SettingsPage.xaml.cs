using Microsoft.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.Storage;

namespace SChat;

public sealed partial class SettingsPage : Page
{
    public SettingsPage() { InitializeComponent(); Loaded += (_, _) => Load(); }

    void Load()
    {
        var s = ApplicationData.Current.LocalSettings;
        NickBox.Text = s.Values.TryGetValue("nick", out var n) ? n as string ?? "" : "";
        BioBox.Text = s.Values.TryGetValue("bio", out var b) ? b as string ?? "" : "";
        AccountLine.Text = Api.MyName + "   #" + Api.MyId;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = ApplicationData.Current.LocalSettings;
        s.Values["nick"] = NickBox.Text.Trim();
        s.Values["bio"] = BioBox.Text.Trim();
        Hint.Text = "已保存";
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(MainPage));
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        Hint.Text = "检查中…";
        Updater.Info? info;
        try { info = await Updater.CheckAsync(); }
        catch (Exception ex) { Hint.Text = "检查失败：" + ex.Message; return; }

        if (info is null)
        {
            Hint.Text = "已经是最新版本（" + UiSpec.VersionName + "）";
            return;
        }

        var dlg = new ContentDialog
        {
            Title = "有新版本 " + info.Name,
            Content = new TextBlock
            {
                Text = "当前 " + UiSpec.VersionCode + "，最新 " + info.Code + "\n"
                     + (info.Size > 0 ? "包大小 " + (info.Size / 1024 / 1024) + " MB\n" : "")
                     + "\n更新时应用会自己关掉、覆盖文件、再起来（几秒）。",
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = "下载并更新",
            CloseButtonText = "以后",
            XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;

        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Width = 320 };
        var prog = new ContentDialog
        {
            Title = "正在下载",
            Content = bar,
            CloseButtonText = "取消",
            XamlRoot = XamlRoot
        };
        _ = prog.ShowAsync();

        try
        {
            var progress = new Progress<double>(v => bar.Value = v);
            var pkg = await Updater.DownloadAsync(info, progress);
            prog.Hide();
            Updater.ApplyAndRestart(pkg);       // 自己会退出
        }
        catch (Exception ex)
        {
            prog.Hide();
            Hint.Text = "更新失败：" + ex.Message;
        }
    }

    private async void LocalUpdate_Click(object sender, RoutedEventArgs e)
    {
        var pkg = await Updater.PickPackage();
        if (pkg is null) return;
        var dlg = new ContentDialog
        {
            Title = "从文件更新",
            Content = new TextBlock { Text = "用选中的 zip 覆盖当前安装目录并重启？", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "更新",
            CloseButtonText = "取消",
            XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        try { Updater.ApplyAndRestart(pkg); }
        catch (Exception ex) { Hint.Text = "更新失败：" + ex.Message; }
    }

    private async void Log_Click(object sender, RoutedEventArgs e)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("SChat WP " + UiSpec.VersionName + " (" + UiSpec.VersionCode + ")");
        sb.AppendLine("user: " + Api.MyName + " #" + Api.MyId);
        sb.AppendLine("os: " + System.Runtime.InteropServices.RuntimeInformation.OSDescription);
        sb.AppendLine("time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine("sync_cursor: " + Storage.SyncCursor);
        sb.AppendLine("last_error: " + (Api.LastSyncError ?? "(无)"));
        var r = await Api.UploadLog(sb.ToString(), "wp 设置页手动上传");
        Hint.Text = r?["error"]?.GetValue<string>() ?? "日志已上传";
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        var n = ImageCache.ClearDisk();
        Hint.Text = "已清图片缓存（" + n + " 个文件）";
    }

    private async void Blocks_Click(object sender, RoutedEventArgs e)
    {
        var blocks = await Api.Blocks();
        var panel = new StackPanel { Spacing = 6 };
        if (blocks.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "没有拉黑任何人", Foreground = new SolidColorBrush(Color.FromArgb(255, 0x6B, 0x6B, 0x6B))
            });
        }
        foreach (var b in blocks)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock
            {
                Text = b.Name + "  #" + b.UserId, Foreground = new SolidColorBrush(Colors.White),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(name, 0);
            row.Children.Add(name);

            var uid = b.UserId;
            var btn = new Button { Content = "解除", FontSize = 13 };
            btn.Click += async (_, _) => { await Api.Block(uid, false); };
            Grid.SetColumn(btn, 1);
            row.Children.Add(btn);

            panel.Children.Add(new Border
            {
                Child = row,
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 6, 0, 6)
            });
        }

        var dlg = new ContentDialog
        {
            Title = "黑名单",
            Content = new ScrollViewer { Content = panel, Height = 300 },
            CloseButtonText = "关闭",
            XamlRoot = XamlRoot
        };
        await dlg.ShowAsync();
    }

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        _ = Api.PostJson("auth.php?action=logout", new { });
        ApplicationData.Current.LocalSettings.Values.Remove("sync_cursor");
        Frame.Navigate(typeof(LoginPage));
    }
}
