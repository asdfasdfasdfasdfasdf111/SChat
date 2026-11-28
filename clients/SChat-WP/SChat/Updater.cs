using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace SChat;

/// <summary>
/// 自动更新（对齐 Android 的 Updater.kt，但 Windows 上换了个做法）。
///
/// 为什么不能像安卓那样「下载完直接装」：exe 正在运行，文件被自己占用，没法覆盖自己。
/// 标准做法是「下载 → 校验 → 起一个更新脚本 → 自己退出 → 脚本覆盖目录 → 脚本把应用拉起来」。
///
/// 更新包是一个 zip（整个应用目录）。包地址由服务端 action=version 给（wpUrl），
/// 太大时可以切成几片（wpParts），逐片下载后拼起来，最后用 wpSha256 校验。
/// </summary>
public static class Updater
{
    static string Dir
    {
        get
        {
            var d = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SChat", "update");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public record Info(int Code, string Name, string Url, long Size, string Sha256, List<string> Parts);

    /// <summary>问服务端有没有新版本；没有就返回 null。</summary>
    public static async Task<Info?> CheckAsync()
    {
        var o = await Api.Get("touch.php?action=version");
        if (o?["wpCode"] is null) return null;

        var code = o["wpCode"]!.GetValue<int>();
        var url = o["wpUrl"]?.GetValue<string>() ?? "";
        if (code <= UiSpec.VersionCode || url.Length == 0) return null;

        var parts = new List<string>();
        if (o["wpParts"] is JsonArray arr)
            foreach (var p in arr)
            {
                var s = p?.GetValue<string>();
                if (!string.IsNullOrEmpty(s)) parts.Add(s);
            }

        return new Info(
            code,
            o["wpName"]?.GetValue<string>() ?? "",
            url,
            o["wpSize"]?.GetValue<long>() ?? 0,
            o["wpSha256"]?.GetValue<string>() ?? "",
            parts);
    }

    /// <summary>下载（可分片）到一个固定的包文件，返回路径。progress 是 0~1。</summary>
    public static async Task<string> DownloadAsync(Info info, IProgress<double>? progress = null)
    {
        var pkg = Path.Combine(Dir, "pkg.zip");
        if (File.Exists(pkg)) File.Delete(pkg);

        var allParts = info.Parts.Count > 0 ? info.Parts : new List<string> { info.Url };
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        long done = 0;

        using (var outStream = File.Create(pkg))
        {
            foreach (var rel in allParts)
            {
                var abs = Api.Absolute(rel);
                using var resp = await http.GetAsync(abs, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();

                // 静态文件在免费主机上也有概率被挑战页拦住：拿到的不是 zip 就直接报错，
                // 别拼出一个坏包让用户以为下好了。
                if (resp.Content.Headers.ContentType?.MediaType is string mt && mt.Contains("html"))
                    throw new Exception("服务器返回的是网页而不是安装包（可能被防护页拦了）");

                using var s = await resp.Content.ReadAsStreamAsync();
                var buf = new byte[81920];
                int n;
                while ((n = await s.ReadAsync(buf)) > 0)
                {
                    await outStream.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (info.Size > 0) progress?.Report(Math.Min(1.0, (double)done / info.Size));
                }
            }
        }

        var len = new FileInfo(pkg).Length;
        if (info.Size > 0 && len != info.Size)
            throw new Exception($"包大小不对（拿到 {len}，应该 {info.Size}）");

        if (info.Sha256.Length >= 32)
        {
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(pkg);
            var hash = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
            if (!hash.StartsWith(info.Sha256.ToLowerInvariant()))
                throw new Exception("包校验失败（sha256 对不上）");
        }

        progress?.Report(1.0);
        return pkg;
    }

    /// <summary>
    /// 应用更新并重启：解到 staging → 写一个 cmd → 启动它 → 自己退出。
    /// cmd 做三件事：等本进程退出、把 staging 覆盖到安装目录、把应用重新拉起来。
    /// </summary>
    public static void ApplyAndRestart(string packagePath)
    {
        var exe = Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrEmpty(exe)) throw new Exception("拿不到自己的 exe 路径");
        var installDir = Path.GetDirectoryName(exe)!;

        var stage = Path.Combine(Dir, "stage");
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
        Directory.CreateDirectory(stage);
        ZipFile.ExtractToDirectory(packagePath, stage, true);

        // 包里可能多套了一层目录（SChat-WP/...），把它摊平
        var entries = Directory.GetFileSystemEntries(stage);
        if (entries.Length == 1 && Directory.Exists(entries[0]) &&
            File.Exists(Path.Combine(entries[0], "SChat.exe")))
        {
            var inner = entries[0];
            foreach (var f in Directory.GetFiles(inner)) File.Copy(f, Path.Combine(stage, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(inner))
                Directory.CreateDirectory(Path.Combine(stage, Path.GetFileName(d)));
            foreach (var d in Directory.GetDirectories(inner))
                CopyTree(d, Path.Combine(stage, Path.GetFileName(d)));
        }

        var cmd = Path.Combine(Dir, "apply.cmd");
        var pid = Environment.ProcessId;
        var script = string.Join("\r\n", new[]
        {
            "@echo off",
            "chcp 65001 >nul",
            ":wait",
            "tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul && (timeout /t 1 /nobreak >nul & goto wait)",
            "robocopy \"" + stage + "\" \"" + installDir + "\" /E /NFL /NDL /NJH /NJS >nul",
            "start \"\" \"" + exe + "\"",
            "rmdir /s /q \"" + stage + "\" 2>nul",
            "del \"%~f0\" 2>nul"
        });
        File.WriteAllText(cmd, script, System.Text.Encoding.Default);

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c \"" + cmd + "\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });

        Microsoft.UI.Xaml.Application.Current.Exit();
    }

    static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>离线场景：用户自己挑一个 zip 更新（不联网也能升级）。</summary>
    public static async Task<string?> PickPackage()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".zip");
        if (App.MainWindow is null) return null;
        WinRT.Interop.InitializeWithWindow.Initialize(picker,
            WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        var f = await picker.PickSingleFileAsync();
        return f?.Path;
    }
}
