// SChat W10M — 头像配色（和旧 SChatUwp Ui.Palette 同一套 12 色 + Java String.hashCode）。
using System;
using Windows.UI;
using Windows.UI.Xaml.Media;

namespace SChat.W10M
{
    public static class Ui
    {
        private static readonly Color[] Palette = new Color[12]
        {
            Color.FromArgb(255, 0, 171, 169),
            Color.FromArgb(255, 96, 169, 23),
            Color.FromArgb(255, 170, 0, 255),
            Color.FromArgb(255, 250, 104, 0),
            Color.FromArgb(255, 0, 138, 0),
            Color.FromArgb(255, 216, 0, 115),
            Color.FromArgb(255, 0, 80, 239),
            Color.FromArgb(255, 106, 0, 255),
            Color.FromArgb(255, 229, 20, 0),
            Color.FromArgb(255, 240, 163, 10),
            Color.FromArgb(255, 244, 114, 208),
            Color.FromArgb(255, 100, 118, 135)
        };

        private static int JavaHash(string s)
        {
            int h = 0;
            if (s != null)
            {
                for (int i = 0; i < s.Length; i++) h = 31 * h + s[i];
            }
            return h;
        }

        public static Brush AvatarBrush(string key)
        {
            int idx = (JavaHash(key ?? "") & 0x7FFFFFFF) % Palette.Length;
            return new SolidColorBrush(Palette[idx]);
        }
    }
}
