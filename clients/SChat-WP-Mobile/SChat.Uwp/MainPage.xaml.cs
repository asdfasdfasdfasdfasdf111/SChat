using System;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace SChat.Uwp;

/// <summary>
/// Win10 Mobile 主界面。这一版只做「能装、能跑、能连上后端」的最小闭环，
/// 布局后续按 Gen/ 里已转译的屏继续搬（ChartsScreen / ChatScreen …）。
/// </summary>
public sealed partial class MainPage : Page
{
    // 与安卓/Windows 同一个后端；换域名只改这一行
    private const string Base = "https://h-plus.gt.tc/";

    private static readonly HttpClient Http = new();

    public MainPage()
    {
        InitializeComponent();
        Loaded += async (_, __) => await PingAsync();
    }

    private async Task PingAsync()
    {
        try
        {
            var r = await Http.GetAsync(Base + "touch.php?action=version");
            StatusText.Text = r.IsSuccessStatusCode
                ? $"已连接后端（HTTP {(int)r.StatusCode}）"
                : $"后端返回 {(int)r.StatusCode}";
        }
        catch (Exception ex)
        {
            StatusText.Text = "连不上后端：" + ex.Message;
        }
    }

    private async void OnLogin(object sender, RoutedEventArgs e)
    {
        var u = UserBox.Text?.Trim() ?? "";
        var p = PassBox.Password ?? "";
        if (u.Length == 0 || p.Length == 0) { StatusText.Text = "账号和密码都要填"; return; }
        StatusText.Text = "登录中…";
        try
        {
            var body = new StringContent(
                $"{{\"login\":\"{u}\",\"password\":\"{p}\"}}",
                System.Text.Encoding.UTF8, "application/json");
            var r = await Http.PostAsync(Base + "backend/auth.php?action=login", body);
            StatusText.Text = r.IsSuccessStatusCode ? "登录请求已送达（下一步接会话）"
                                                    : $"登录失败 HTTP {(int)r.StatusCode}";
        }
        catch (Exception ex) { StatusText.Text = "登录出错：" + ex.Message; }
    }
}
