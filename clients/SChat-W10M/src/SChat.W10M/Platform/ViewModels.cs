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
        // 别人的头像：旧 SChat 那 12 色盘，按名字哈希取一种（五彩，一人一色）。
        // 用户 2026-12-17：天蓝只给「我」页那个头像，别人不能全是天蓝。
        static readonly string[] Palette =
        {
            "#FF00ABA9", "#FF60A917", "#FFAA00FF", "#FFFA6800", "#FF008A00", "#FFD80073",
            "#FF0050EF", "#FF6A00FF", "#FFE51400", "#FFF0A30A", "#FFF472D0", "#FF647687"
        };

        /// <summary>「我」页的头像底色：WP 天蓝 #1BA1E2（和 AccentColor 同一个）。只有这一个用天蓝。</summary>
        public static readonly SolidColorBrush MeBrush =
            new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x1B, 0xA1, 0xE2));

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
            int h = 0;
            foreach (char c in name ?? "") h = h * 31 + c;
            string hex = Palette[(h & 0x7FFFFFFF) % Palette.Length];
            byte a = Convert.ToByte(hex.Substring(1, 2), 16), r = Convert.ToByte(hex.Substring(3, 2), 16),
                 g = Convert.ToByte(hex.Substring(5, 2), 16), b = Convert.ToByte(hex.Substring(7, 2), 16);
            return new SolidColorBrush(Windows.UI.Color.FromArgb(a, r, g, b));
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
