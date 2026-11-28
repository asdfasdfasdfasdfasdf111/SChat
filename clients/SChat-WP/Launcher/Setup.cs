using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Windows.Forms;

// SChat 启动器（前置小程序）
// 只依赖 .NET Framework 4.x —— 那是 Windows 自带的组件，所以这个 exe 只有十几 KB。
// 作用：先看运行环境在不在；缺了就问一句，然后自动下载官方安装包、装好、再把 SChat 拉起来。
static class Setup
{
    const string DotnetUrl = "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe";
    const string WinAppUrl = "https://aka.ms/windowsappsdk/1.6/latest/windowsappruntimeinstall-x64.exe";

    static string Here()
    {
        return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
    }

    static string AppExe()
    {
        var direct = Path.Combine(Here(), "SChat.exe");
        if (File.Exists(direct)) return direct;
        foreach (var sub in Directory.GetDirectories(Here()))
        {
            var p = Path.Combine(sub, "SChat.exe");
            if (File.Exists(p)) return p;
        }
        return direct;
    }

    // .NET 8 桌面运行时：%ProgramFiles%\dotnet\shared\Microsoft.WindowsDesktop.App\8.x
    static bool HasDotnet8()
    {
        string[] roots = new string[]
        {
            Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetEnvironmentVariable("ProgramFiles(x86)")
        };
        foreach (var root in roots)
        {
            if (root == null || root.Length == 0) continue;
            var dir = Path.Combine(root, Path.Combine("dotnet", Path.Combine("shared", "Microsoft.WindowsDesktop.App")));
            if (!Directory.Exists(dir)) continue;
            foreach (var v in Directory.GetDirectories(dir))
                if (Path.GetFileName(v).StartsWith("8.")) return true;
        }
        return false;
    }

    // 直接试跑一下最准：能起来就是环境齐了
    static bool TryRun(int seconds)
    {
        var exe = AppExe();
        if (!File.Exists(exe)) return false;
        try
        {
            var psi = new ProcessStartInfo(exe);
            psi.WorkingDirectory = Path.GetDirectoryName(exe);
            psi.UseShellExecute = false;
            var p = Process.Start(psi);
            if (p == null) return false;
            if (!p.WaitForExit(seconds * 1000)) return true;   // 还在跑 = 起来了
            return false;                                      // 秒退 = 环境不全
        }
        catch
        {
            return false;
        }
    }

    static string Download(string url, string name)
    {
        try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }
        var dest = Path.Combine(Path.GetTempPath(), name);
        if (File.Exists(dest)) File.Delete(dest);
        using (var wc = new WebClient())
        {
            wc.Headers.Add("User-Agent", "SChat-Setup/1.0");
            wc.DownloadFile(url, dest);
        }
        return dest;
    }

    static bool Install(string exePath, string quietArgs)
    {
        try
        {
            var psi = new ProcessStartInfo(exePath, quietArgs);
            psi.UseShellExecute = true;
            psi.Verb = "runas";          // 装运行时需要管理员
            var p = Process.Start(psi);
            if (p == null) return false;
            p.WaitForExit();
            return p.ExitCode == 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("安装失败：" + ex.Message, "SChat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        var checkOnly = args.Length > 0 && args[0] == "/check";
        var app = AppExe();
        var hasNet = HasDotnet8();

        if (checkOnly)
        {
            Console.WriteLine("app=" + app + " exists=" + File.Exists(app));
            Console.WriteLine("dotnet8=" + hasNet);
            Console.WriteLine("run probe=" + TryRun(6));
            return 0;
        }

        if (!File.Exists(app))
        {
            MessageBox.Show("找不到 SChat.exe。请把本程序和 SChat-WP-精简版 文件夹放在一起。",
                "SChat", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }

        // 先直接试；能起来就不打扰用户
        if (TryRun(6)) return 0;

        var before = hasNet;
        var msg = "SChat 需要两个微软运行环境才能运行：\r\n\r\n"
                + "  1. .NET 8 桌面运行时（约 55 MB）" + (hasNet ? "  —— 已安装" : "  —— 缺少") + "\r\n"
                + "  2. Windows App Runtime 1.6（约 40 MB）\r\n\r\n"
                + "要现在自动下载并安装吗？只需装一次，装完所有同类程序都能用。\r\n"
                + "下载会打开管理员确认框。";
        if (MessageBox.Show(msg, "SChat 运行环境", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return 1;

        if (!hasNet)
        {
            try
            {
                MessageBox.Show("开始下载 .NET 8 桌面运行时…", "SChat", MessageBoxButtons.OK, MessageBoxIcon.Information);
                var f = Download(DotnetUrl, "windowsdesktop-runtime-8-x64.exe");
                if (!Install(f, "/install /passive /norestart"))
                {
                    MessageBox.Show("没装上 .NET 运行时就退出了。可以手动装：\r\n" + DotnetUrl, "SChat",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 3;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("下载失败：" + ex.Message + "\r\n可以手动装：\r\n" + DotnetUrl, "SChat",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 3;
            }
        }

        // Windows App Runtime：装过就很快返回，没装就真的装
        try
        {
            var f2 = Download(WinAppUrl, "windowsappruntimeinstall-x64.exe");
            Install(f2, "--quiet");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Windows App Runtime 安装没成功：" + ex.Message + "\r\n可以手动装：\r\n" + WinAppUrl,
                "SChat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (TryRun(8)) return 0;

        MessageBox.Show("环境装完了但还是起不来。请把本程序右键用管理员运行一次，或者手动装上面两个运行时后再试。",
            "SChat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return 4;
    }
}
