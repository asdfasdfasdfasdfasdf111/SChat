using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace SChat;

/// <summary>
/// 系统通知（对齐 Android 的前台服务通知）。非打包的 WinUI 3 应用靠
/// AppNotificationManager.Register() 注册，失败就静默降级 —— 不能因为没通知权限就崩。
/// </summary>
public static class Notifier
{
    static bool _ready;

    public static void Init()
    {
        try
        {
            AppNotificationManager.Default.Register();
            _ready = true;
        }
        catch
        {
            _ready = false;
        }
    }

    public static void Show(string title, string body)
    {
        if (!_ready) return;
        try
        {
            var n = new AppNotificationBuilder()
                .AddText(title)
                .AddText(body.Length > 120 ? body.Substring(0, 120) : body)
                .BuildNotification();
            AppNotificationManager.Default.Show(n);
        }
        catch { }
    }
}
