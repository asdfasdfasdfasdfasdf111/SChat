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
        // 彩虹配色：色相按首字母的哈希撒到 360° 上（同一字母同色，不同字母不同色）。
        static readonly SolidColorBrush[] Ring = BuildRing();
        static readonly Dictionary<string, WeakReference<BitmapImage>> cache = new Dictionary<string, WeakReference<BitmapImage>>();

        static SolidColorBrush[] BuildRing()
        {
            var a = new SolidColorBrush[24];
            for (int i = 0; i < a.Length; i++) a[i] = new SolidColorBrush(FromHsl(i * (360.0 / a.Length), 0.78, 0.46));
            return a;
        }

        static Windows.UI.Color FromHsl(double h, double s, double l)
        {
            double c = (1 - Math.Abs(2 * l - 1)) * s;
            double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
            double m = l - c / 2;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }
            return Windows.UI.Color.FromArgb(255,
                (byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }

        public static string InitialOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            foreach (char c in name)
                if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
            return name.Substring(0, 1);
        }

        public static Brush BrushFor(string name)
        {
            string key = InitialOf(name);
            int h = 0;
            foreach (char c in key) h = h * 31 + c;
            return Ring[(h & 0x7FFFFFFF) % Ring.Length];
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
