using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Security.Cryptography;
using System.Text;

namespace SChat;

/// <summary>
/// 图片的二级缓存（头像、动态配图、聊天图片共用）：内存 → 磁盘 → 网络。
///
/// 以前每次启动、每次切页都要把每个头像重新下一遍 —— 会话列表 8 个 + 好友 20 个，
/// 就是几十个请求，而这台服务器每个请求固定 1~3 秒。现在同一张图只下一次，
/// 之后从 %LOCALAPPDATA%\SChat\avatars 读，离线也能显示。
/// </summary>
static class ImageCache
{
    static readonly Dictionary<string, BitmapImage> Mem = new();
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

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

    static string KeyOf(string url) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))) + ".img";

    /// <summary>取一张图；失败返回 null（调用方保留占位方块，不闪）。</summary>
    public static async Task<BitmapImage?> GetAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (Mem.TryGetValue(url, out var cached)) return cached;

        try
        {
            var path = Path.Combine(Dir, KeyOf(url));
            byte[]? bytes = null;
            if (File.Exists(path))
            {
                try { bytes = await File.ReadAllBytesAsync(path); } catch { bytes = null; }
            }
            if (bytes is null || bytes.Length == 0)
            {
                bytes = await Http.GetByteArrayAsync(url);
                if (bytes.Length == 0) return null;
                try { await File.WriteAllBytesAsync(path, bytes); } catch { }
            }

            var bmp = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            await bmp.SetSourceAsync(ms.AsRandomAccessStream());
            Mem[url] = bmp;
            return bmp;
        }
        catch
        {
            // 网络断了、文件坏了都不该让界面挂掉：下次再试
            return null;
        }
    }

    /// <summary>把图填进占位方块。先占位再替换，避免行高跳动。</summary>
    public static async Task FillAsync(Border box, string url)
    {
        var bmp = await GetAsync(url);
        if (bmp is null) return;
        box.Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
    }

    /// <summary>已有的 Image 控件换源（动态配图、聊天里的图片走这条）。</summary>
    public static async Task FillAsync(Image img, string url)
    {
        var bmp = await GetAsync(url);
        if (bmp is not null) img.Source = bmp;
    }

    /// <summary>清盘（设置页的「清缓存」用）。</summary>
    public static int ClearDisk()
    {
        Mem.Clear();
        var n = 0;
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
