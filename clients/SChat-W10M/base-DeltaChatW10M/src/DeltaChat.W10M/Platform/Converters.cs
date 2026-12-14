// DeltaChat for Windows 10 Mobile - a Delta Chat client built on the Miranda NG DeltaChat protocol.
// Copyright (C) 2026
//
// This program is free software; you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation; either version 2 of the License, or (at your option) any later
// version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program; see the LICENSE file. If not, see <https://www.gnu.org/licenses/>.

// The value converters XAML bindings use.
using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Media;

namespace DeltaChat.W10M.Platform
{
    /// <summary>Today: the time. This week: the weekday. Older: the date.</summary>
    public sealed class TimeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (!(value is DateTime)) return "";
            DateTime t = ((DateTime)value).ToLocalTime();
            if (t.Year < 1980) return "";
            DateTime now = DateTime.Now;
            if (t.Date == now.Date) return t.ToString("HH:mm");
            if ((now.Date - t.Date).TotalDays < 7) return t.ToString("ddd HH:mm");
            if (t.Year == now.Year) return t.ToString("d MMM");
            return t.ToString("d MMM yyyy");
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) { throw new NotImplementedException(); }
    }

    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            return value is bool && (bool)value ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) { throw new NotImplementedException(); }
    }

    public sealed class InverseBoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            return value is bool && (bool)value ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) { throw new NotImplementedException(); }
    }

    public sealed class StringVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            return string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) { throw new NotImplementedException(); }
    }

    public sealed class UnreadConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            int n = value is int ? (int)value : 0;
            return n > 99 ? "99+" : n.ToString();
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) { throw new NotImplementedException(); }
    }

    /// <summary>Own messages on the right, others on the left, info lines centred.</summary>
    public sealed class MessageAlignmentConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var row = value as MessageRow;
            if (row == null) return HorizontalAlignment.Left;
            if (row.IsInfo) return HorizontalAlignment.Center;
            return row.Out ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) { throw new NotImplementedException(); }
    }

    public sealed class MessageBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var row = value as MessageRow;
            string key = row == null ? "IncomingBubbleBrush" : row.IsInfo ? "InfoBubbleBrush" : row.Out ? "OutgoingBubbleBrush" : "IncomingBubbleBrush";
            return (Brush)Application.Current.Resources[key];
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) { throw new NotImplementedException(); }
    }
}
