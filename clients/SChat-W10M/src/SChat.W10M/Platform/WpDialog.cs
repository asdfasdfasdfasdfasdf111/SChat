// SChat W10M — WP 原生样式的确认框（从旧 SChatUwp 的 UwpCompat.ShowDialog 原样搬来）。
//
// 为什么不用 ContentDialog：桌面 UWP 的灰底大圆角对话框在手机上不是 WP 风格（9.8.5 那条
// 记录就是为这个改的）。这里保持旧客户端的样子：
//   全屏遮罩(160 黑) + 中央面板 + 标题居中 SemiBold(25) + 正文 17 + 两个 62 高的横排按钮
//   （左边「取消」是透明底、Accent 字；右边「确定」是 Accent 底、白字）。
// 点遮罩不关闭（WP 行为：必须显式选择）。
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
                var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)) };

                var panel = new Grid
                {
                    Background = bg,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(24, 0, 24, 0)
                };
                panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });
                panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });
                panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });

                var t = new TextBlock
                {
                    Text = title ?? "",
                    FontSize = 25,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = text,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(24, 28, 24, 0)
                };
                Grid.SetRow(t, 0);
                panel.Children.Add(t);

                var m = new TextBlock
                {
                    Text = msg ?? "",
                    FontSize = 17,
                    Foreground = text,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(24, 12, 24, 0)
                };
                Grid.SetRow(m, 1);
                panel.Children.Add(m);

                var btns = new Grid { Margin = new Thickness(0, 24, 0, 0) };
                btns.ColumnDefinitions.Add(new ColumnDefinition());
                if (onCancel != null) btns.ColumnDefinitions.Add(new ColumnDefinition());

                var ok = new Button
                {
                    Content = "确定",
                    Height = 62,
                    FontSize = 19,
                    Background = accent,
                    Foreground = text,
                    BorderThickness = new Thickness(0)
                };
                Grid.SetColumn(ok, onCancel != null ? 1 : 0);
                ok.Click += delegate
                {
                    popup.IsOpen = false;
                    _busy = false;
                    if (onOk != null) onOk();
                };
                btns.Children.Add(ok);

                if (onCancel != null)
                {
                    var cc = new Button
                    {
                        Content = "取消",
                        Height = 62,
                        FontSize = 19,
                        Background = new SolidColorBrush(Colors.Transparent),
                        Foreground = accent,
                        BorderThickness = new Thickness(0)
                    };
                    Grid.SetColumn(cc, 0);
                    cc.Click += delegate
                    {
                        popup.IsOpen = false;
                        _busy = false;
                        onCancel();
                    };
                    btns.Children.Add(cc);
                }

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
