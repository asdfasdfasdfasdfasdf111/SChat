using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace SChat.Win7;

/// <summary>
/// 图片二级缓存：内存 → 磁盘 → 网络。
/// 以前每渲染一行就新建一次 BitmapImage，等于每次切页都把头像重下一遍；
/// 这台服务器每个请求固定 1~3 秒，几十个头像就是几十秒。
/// </summary>
static class ImageCache
{
    static readonly Dictionary<string, BitmapImage> Mem = new Dictionary<string, BitmapImage>();
    static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

    static string Dir
    {
        get
        {
            var d = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SChat", "avatars");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }
    }

    static string KeyOf(string url)
    {
        // net48 没有 SHA1.HashData，只能走 Create()。
        // 用弃用警告也认了：这是唯一在 net48 上可用的写法。
        using (var sha = SHA1.Create())
        {
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash) sb.Append(b.ToString("x2"));
            return sb + ".img";
        }
    }

    public static async Task<BitmapImage> GetAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        lock (Mem) { if (Mem.TryGetValue(url, out var hit)) return hit; }

        try
        {
            var path = Path.Combine(Dir, KeyOf(url));
            byte[] bytes;
            if (File.Exists(path))
            {
                bytes = File.ReadAllBytes(path);
                if (bytes.Length == 0) bytes = null;
            }
            else bytes = null;

            if (bytes == null)
            {
                bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(false);
                if (bytes == null || bytes.Length == 0) return null;
                try { File.WriteAllBytes(path, bytes); } catch { }
            }

            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(bytes))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
            }
            bmp.Freeze();               // 冻结后可跨线程用
            lock (Mem) { Mem[url] = bmp; }
            return bmp;
        }
        catch
        {
            return null;                // 断网/坏图都不该让界面挂掉
        }
    }

    /// <summary>异步换源，回到 UI 线程再赋值。</summary>
    public static async Task FillAsync(Image img, string url)
    {
        var bmp = await GetAsync(url).ConfigureAwait(false);
        if (bmp == null) return;
        await img.Dispatcher.InvokeAsync(() => { img.Source = bmp; });
    }

    public static int ClearDisk()
    {
        int n = 0;
        lock (Mem) { Mem.Clear(); }
        try
        {
            foreach (var f in Directory.GetFiles(Dir))
            {
                try { File.Delete(f); n++; } catch { }
            }
        }
        catch { }
        return n;
    }
}
