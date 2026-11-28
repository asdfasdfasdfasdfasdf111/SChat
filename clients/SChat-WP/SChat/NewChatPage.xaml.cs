using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace SChat;

/// <summary>新建聊天：列出全量用户目录（action=users），点谁就跟谁开会话。</summary>
public sealed partial class NewChatPage : Page
{
    static readonly Windows.UI.Color Accent = Windows.UI.Color.FromArgb(255, 0x1B, 0xA1, 0xE2);
    static readonly Windows.UI.Color Dim = Windows.UI.Color.FromArgb(255, 0x6B, 0x6B, 0x6B);
    static readonly Windows.UI.Color Subtle = Windows.UI.Color.FromArgb(255, 0x9A, 0x9A, 0x9A);

    public NewChatPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Load("");
    }

    void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(MainPage));
    }

    void Query_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) { e.Handled = true; _ = Load(QueryBox.Text.Trim()); }
    }

    void Filter_Click(object sender, RoutedEventArgs e) => _ = Load(QueryBox.Text.Trim());

    async Task Load(string q)
    {
        ListBox.Children.Clear();
        var users = await Api.Users(q);
        if (users.Count == 0)
        {
            ListBox.Children.Add(new TextBlock
            {
                Text = "没有找到人", Foreground = new SolidColorBrush(Dim), FontSize = 15, Margin = new Thickness(2, 12, 0, 0)
            });
            return;
        }
        foreach (var u in users)
        {
            var uu = u;
            var grid = new Grid { Padding = new Thickness(4, 8, 4, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var av = new Border { Width = 40, Height = 40, Background = new SolidColorBrush(Accent), VerticalAlignment = VerticalAlignment.Center };
            av.Child = new TextBlock
            {
                Text = string.IsNullOrEmpty(uu.Name) ? "?" : uu.Name.Substring(0, 1).ToUpper(),
                FontSize = 16, Foreground = new SolidColorBrush(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            if (!string.IsNullOrEmpty(uu.Avatar)) _ = ImageCache.FillAsync(av, Api.Absolute(uu.Avatar));
            Grid.SetColumn(av, 0);
            grid.Children.Add(av);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Spacing = 2 };
            info.Children.Add(new TextBlock { Text = uu.Name, FontSize = 16, Foreground = new SolidColorBrush(Colors.White) });
            info.Children.Add(new TextBlock { Text = "#" + uu.Id, FontSize = 11, Foreground = new SolidColorBrush(Subtle) });
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            var row = new Border
            {
                Child = grid,
                BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            row.Tapped += async (_, _) =>
            {
                var r = await Api.StartDirect(uu.Id);
                var cid = r?["conv_id"]?.GetValue<int>() ?? 0;
                if (cid > 0) Frame.Navigate(typeof(ChatPage), new ChatArgs(cid, uu.Name, false, ""));
            };
            ListBox.Children.Add(row);
        }
    }
}
