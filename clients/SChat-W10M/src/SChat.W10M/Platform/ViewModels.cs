// SChat W10M — 头像：首字母 + 颜色盘，或 blob 目录里的图片。
using System;
using System.Collections.Generic;
using System.IO;
using SChat.Core;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace SChat.W10M.Platform
{
    public static class Avatars
    {
        // 头像底色：Windows Phone 的天蓝 #1BA1E2（和 AccentColor 同一个）。
        // 之前是 24 色 HSL 彩虹环、按首字母哈希取色，用户不要那个 —— 所有头像一律 WP 天蓝。
        static readonly SolidColorBrush Tile = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x1B, 0xA1, 0xE2));
        static readonly Dictionary<string, WeakReference<BitmapImage>> cache = new Dictionary<string, WeakReference<BitmapImage>>();

        public static string InitialOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            foreach (char c in name)
                if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
            return name.Substring(0, 1);
        }

        public static Brush BrushFor(string name)
        {
            return Tile;      // 所有用户同一张 WP 天蓝
        }

        public static ImageSource Load(DcContext ctx, string blob)
        {
            if (string.IsNullOrEmpty(blob)) return null;
            string path = ctx.BlobPath(blob);
            try
            {
                if (!File.Exists(path)) return null;
                WeakReference<BitmapImage> wr;
                BitmapImage img;
                if (cache.TryGetValue(path, out wr) && wr.TryGetTarget(out img)) return img;
                img = new BitmapImage();
                img.DecodePixelWidth = 480;
                byte[] bytes = File.ReadAllBytes(path);
                var stream = new InMemoryRandomAccessStream();
                Stream w = stream.AsStreamForWrite();
                w.Write(bytes, 0, bytes.Length);
                w.Flush();
                stream.Seek(0);
                img.SetSource(stream);
                cache[path] = new WeakReference<BitmapImage>(img);
                return img;
            }
            catch (Exception ex) { Session.Note("Could not show image " + blob + ": " + ex.Message); return null; }
        }
    }
}
