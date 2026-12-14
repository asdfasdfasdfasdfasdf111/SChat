// SChat W10M — 页面导航小助手（和旧 SChatUwp 的 Nav 同一个用法）。
using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace SChat.W10M
{
    public static class Nav
    {
        public static Frame Root
        {
            get { return Window.Current.Content as Frame; }
        }

        public static void To(Type page)
        {
            var f = Root;
            if (f != null) f.Navigate(page);
        }

        public static void To(Type page, object parameter)
        {
            var f = Root;
            if (f != null) f.Navigate(page, parameter);
        }

        public static void Back()
        {
            var f = Root;
            if (f != null && f.CanGoBack) f.GoBack();
        }

        public static void Reset(Type page)
        {
            var f = Root;
            if (f == null) return;
            f.BackStack.Clear();
            f.Navigate(page);
        }
    }
}
