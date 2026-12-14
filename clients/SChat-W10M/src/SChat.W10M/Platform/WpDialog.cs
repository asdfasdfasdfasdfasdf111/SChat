// SChat W10M — WP 风格的对话框（更新弹窗 / 确认框都走它）。
// 样子照 Windows Phone 的 MessageDialog：全屏暗幕 + 一块面板，
// 标题左对齐加粗、正文小一号，按钮是底部右侧的文字按钮（Accent 色，不是大色块）。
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
                var bg = (Brush)Application.Current.Resources["BgBrush"];

                var popup = new Popup();
                var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)) };

                var panel = new Grid
                {
                    Background = new SolidColorBrush(Color.FromArgb(255, 0x1C, 0x1C, 0x1E)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(24, 0, 24, 0)
                };
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var t = new TextBlock
                {
                    Text = title ?? "",
                    FontSize = 24,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = text,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(20, 20, 20, 0)
                };
                Grid.SetRow(t, 0);
                panel.Children.Add(t);

                var m = new TextBlock
                {
                    Text = msg ?? "",
                    FontSize = 15,
                    Foreground = text,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(20, 8, 20, 4)
                };
                var ms = new ScrollViewer
                {
                    Content = m,
                    MaxHeight = 420,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                Grid.SetRow(ms, 1);
                panel.Children.Add(ms);

                // 底部：右对齐的文字按钮（WP 的 MessageDialog 就长这样）
                var btns = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 0, 8, 8)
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
