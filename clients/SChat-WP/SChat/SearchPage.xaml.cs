using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace SChat;

/// <summary>
/// 全局搜索 —— 对齐 Android 的 SearchScreen：
/// 联系人 / 会话 / 消息 三段结果，消息走服务端 action=search（只搜自己参与的会话）。
/// </summary>
public sealed partial class SearchPage : Page
{
    static readonly Windows.UI.Color Accent = Windows.UI.Color.FromArgb(255, 0x1B, 0xA1, 0xE2);
    static readonly Windows.UI.Color Dim = Windows.UI.Color.FromArgb(255, 0x6B, 0x6B, 0x6B);
    static readonly Windows.UI.Color Subtle = Windows.UI.Color.FromArgb(255, 0x9A, 0x9A, 0x9A);

    bool _busy;

    public SearchPage()
    {
        InitializeComponent();
        Loaded += (_, _) => QueryBox.Focus(FocusState.Programmatic);
    }

    void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(MainPage));
    }

    void Query_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) { e.Handled = true; _ = RunSearch(); }
    }

    void Go_Click(object sender, RoutedEventArgs e) => _ = RunSearch();

    async Task RunSearch()
    {
        if (_busy) return;
        var q = QueryBox.Text.Trim();
        if (q.Length == 0) { Hint.Text = "输入关键词再搜。"; return; }

        _busy = true;
        Hint.Text = "搜索中…";
        ContactBox.Children.Clear();
        ConvBox.Children.Clear();
        MsgBox.Children.Clear();
        ContactHeader.Visibility = Visibility.Collapsed;
        ConvHeader.Visibility = Visibility.Collapsed;
        MsgHeader.Visibility = Visibility.Collapsed;

        try
        {
            var lower = q.ToLowerInvariant();

            // 1) 联系人：好友列表里按名字/号码过滤（本地，零请求）
            var friends = (await Api.Friends()).Where(f =>
                f.Username.ToLowerInvariant().Contains(lower) || f.Id.ToString().Contains(lower)).ToList();
            foreach (var f in friends)
            {
                var fid = f.Id;
                var row = Row(f.Username, "#" + f.Number, null);
                row.Tapped += async (_, _) =>
                {
                    var r = await Api.StartDirect(fid);
                    var cid = r?["conv_id"]?.GetValue<int>() ?? 0;
                    if (cid > 0) Frame.Navigate(typeof(ChatPage), new ChatArgs(cid, f.Username, false, ""));
                };
                ContactBox.Children.Add(row);
            }
            ContactHeader.Visibility = friends.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (friends.Count > 0) ContactHeader.Text = "联系人 · " + friends.Count;

            // 2) 会话：按标题过滤
            var convs = (await Api.Chats()).Where(c => c.Display.ToLowerInvariant().Contains(lower)).ToList();
            foreach (var c in convs)
            {
                var cc = c;
                var row = Row(c.Display, string.IsNullOrEmpty(c.LastText) ? "还没有消息" : c.LastText, null);
                row.Tapped += (_, _) =>
                    Frame.Navigate(typeof(ChatPage), new ChatArgs(cc.Id, cc.Display, cc.IsGroup, cc.Bg));
                ConvBox.Children.Add(row);
            }
            ConvHeader.Visibility = convs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (convs.Count > 0) ConvHeader.Text = "会话 · " + convs.Count;

            // 3) 消息：服务端搜（action=search，只搜自己参与的会话，最多 50 条）
            var hits = await Api.SearchMessages(q);
            foreach (var h in hits)
            {
                var title = string.IsNullOrEmpty(h.Name) ? "会话 " + h.ConvId : h.Name;
                var row = Row(title, h.Preview, h.Time);
                row.Tapped += (_, _) =>
                    Frame.Navigate(typeof(ChatPage), new ChatArgs(h.ConvId, title, false, ""));
                MsgBox.Children.Add(row);
            }
            MsgHeader.Visibility = hits.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (hits.Count > 0) MsgHeader.Text = "消息 · " + hits.Count;

            Hint.Text = (friends.Count + convs.Count + hits.Count) == 0 ? "没有匹配的结果。" : "";
        }
        catch (Exception ex)
        {
            Hint.Text = "搜索失败：" + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    static Border Row(string title, string subtitle, string? time)
    {
        var grid = new Grid { Padding = new Thickness(10, 8, 10, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 2 };
        left.Children.Add(new TextBlock
        {
            Text = title, FontSize = 17, Foreground = new SolidColorBrush(Colors.White),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrEmpty(subtitle))
            left.Children.Add(new TextBlock
            {
                Text = subtitle, FontSize = 12, Foreground = new SolidColorBrush(Subtle),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        if (!string.IsNullOrEmpty(time))
        {
            var t = new TextBlock { Text = time, FontSize = 11, Foreground = new SolidColorBrush(Dim), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(t, 1);
            grid.Children.Add(t);
        }

        return new Border
        {
            Child = grid,
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(30, 255, 255, 255)),
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
    }
}
