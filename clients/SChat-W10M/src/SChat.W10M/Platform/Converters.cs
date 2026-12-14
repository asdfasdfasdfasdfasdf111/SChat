// SChat W10M — XAML 绑定用的转换器（只剩 bool -> Visibility 这一个）。
using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Data;

namespace SChat.W10M.Platform
{
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            return value is bool && (bool)value ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) { throw new NotImplementedException(); }
    }
}
