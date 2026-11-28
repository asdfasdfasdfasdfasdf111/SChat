using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SChat;

/// <summary>独立的好友申请页（对齐 Android 的 RequestsScreen）。</summary>
public sealed partial class RequestsPage : Page
{
    static readonly Windows.UI.Color Accent = Windows.UI.Color.FromArgb(255, 0x1B, 0xA1, 0xE2);
    static readonly Windows.UI.Color Dim = Windows.UI.Color.FromArgb(255, 0x6B, 0x6B, 0x6B);
    static readonly Windows.UI.Color Subtle = Windows.UI.Color.FromArgb(255, 0x9A, 0x9A, 0x9A);

    public RequestsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Load();
    }

    void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(MainPage));
    }

    void Refresh_Click(object sender, RoutedEventArgs e) => _ = Load();

    async Task Load()
    {
        ListBox.Children.Clear();
        var reqs = await Api.Requests();
        if (reqs.Count == 0)
        {
            ListBox.Children.Add(new TextBlock
            {
                Text = "还没有新的好友申请", Foreground = new SolidColorBrush(Dim), FontSize = 15, Margin = new Thickness(2, 12, 0, 0)
            });
            return;
        }

        foreach (var r in reqs)
        {
            var id = r.Id;
            var grid = new Grid { Padding = new Thickness(10, 10, 10, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Spacing = 3 };
            left.Children.Add(new TextBlock { Text = r.Username, FontSize = 17, Foreground = new SolidColorBrush(Colors.White) });
            if (!string.IsNullOrEmpty(r.Note))
                left.Children.Add(new TextBlock { Text = r.Note, FontSize = 12, Foreground = new SolidColorBrush(Subtle) });
            left.Children.Add(new TextBlock { Text = "#" + r.FromId, FontSize = 11, Foreground = new SolidColorBrush(Dim) });
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            var yes = new Button
            {
                Content = "接受", FontSize = 13, Background = new SolidColorBrush(Accent),
                Foreground = new SolidColorBrush(Colors.White), BorderThickness = new Thickness(0)
            };
            var no = new Button { Content = "拒绝", FontSize = 13 };
            var fid = r.FromId;
            yes.Click += async (_, _) =>
            {
                await Api.Accept(id);
                var res = await Api.StartDirect(fid);      // 和 Android 一样：接受后直接进会话
                var cid = res?["conv_id"]?.GetValue<int>() ?? 0;
                if (cid > 0) Frame.Navigate(typeof(ChatPage), new ChatArgs(cid, r.Username, false, ""));
                else await Load();
            };
            no.Click += async (_, _) => { await Api.Decline(id); await Load(); };
            btns.Children.Add(yes);
            btns.Children.Add(no);
            Grid.SetColumn(btns, 1);
            grid.Children.Add(btns);

            ListBox.Children.Add(new Border
            {
                Child = grid,
                BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(0, 0, 0, 1)
            });
        }
    }
}
