using System.Net;
using System.Windows;

namespace SChat.Win7;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Win7 默认只开 TLS 1.0，对端只接受 1.2 时会在握手阶段直接失败，
        // 表现是「登录没反应」而不是报错。启动时补上，比事后猜要省事。
        try
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.Expect100Continue = false;
        }
        catch { /* 老系统上个别枚举值不存在，忽略 */ }

        base.OnStartup(e);
    }
}
