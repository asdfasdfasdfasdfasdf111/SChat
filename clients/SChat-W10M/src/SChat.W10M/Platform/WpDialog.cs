// SChat W10M — WP 风格的对话框（更新弹窗 / 关于 / 确认框都走它），从零写的一套。
// 版式照 Windows Phone 的 MessageDialog：全屏暗幕 + 贴在屏幕底部的面板；
// 标题左对齐加粗、正文可滚动（再长也不会把按钮挤出屏幕）、
// 按钮是右下角的文字按钮（Accent 色）。
using System;
using System.Threading.Tasks;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;

namespace SChat.W10M.Platform
{
    public static class WpDialog
    {
        static bool _busy;

        public static void Choice(string title, string msg, Action onOk, Action onCancel)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                var accent = (Brush)Application.Current.Resources["AccentBrush"];
                var text = (Brush)Application.Current.Resources["TextBrush"];

                var popup = new Popup();
                var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)) };

                var panel = new Grid
                {
                    Background = new SolidColorBrush(Color.FromArgb(255, 0x1C, 0x1C, 0x1E)),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(12, 0, 12, 12)
                };
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var t = new TextBlock
                {
                    Text = title ?? "",
                    FontSize = 20,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = text,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(20, 18, 20, 0)
                };
                Grid.SetRow(t, 0);
                panel.Children.Add(t);

                // 正文可滚：再长也不会把按钮顶出屏幕
                var m = new TextBlock
                {
                    Text = msg ?? "",
                    FontSize = 15,
                    Foreground = text,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 22
                };
                var ms = new ScrollViewer
                {
                    Content = m,
                    MaxHeight = 300,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Margin = new Thickness(20, 8, 20, 0)
                };
                Grid.SetRow(ms, 1);
                panel.Children.Add(ms);

                var btns = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 8, 8, 8)
                };

                if (onCancel != null)
                {
                    var cc = new Button
                    {
                        Content = "取消",
                        MinWidth = 76,
                        Height = 40,
                        FontSize = 16,
                        Foreground = accent,
                        Background = new SolidColorBrush(Colors.Transparent),
                        BorderThickness = new Thickness(0)
                    };
                    cc.Click += delegate
                    {
                        popup.IsOpen = false;
                        _busy = false;
                        onCancel();
                    };
                    btns.Children.Add(cc);
                }

                var ok = new Button
                {
                    Content = "确定",
                    MinWidth = 76,
                    Height = 40,
                    FontSize = 16,
                    Foreground = accent,
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0)
                };
                ok.Click += delegate
                {
                    popup.IsOpen = false;
                    _busy = false;
                    if (onOk != null) onOk();
                };
                btns.Children.Add(ok);

                Grid.SetRow(btns, 2);
                panel.Children.Add(btns);

                shade.Children.Add(panel);
                popup.Child = shade;
                popup.IsOpen = true;
            }
            catch (Exception)
            {
                _busy = false;
            }
        }

        /// <summary>确定 → true；取消 → false。</summary>
        public static Task<bool> ChoiceAsync(string title, string msg)
        {
            var tcs = new TaskCompletionSource<bool>();
            Choice(title, msg, delegate { tcs.TrySetResult(true); }, delegate { tcs.TrySetResult(false); });
            return tcs.Task;
        }
    }
}
