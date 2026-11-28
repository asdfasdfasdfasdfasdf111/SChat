using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SChat.Win7;

public partial class MainWindow : Window
{
    static readonly Color Accent = Color.FromRgb(0x1B, 0xA1, 0xE2);
    static readonly Color Panel = Color.FromRgb(0x1F, 0x1F, 0x1F);
    static readonly Color Subtle = Color.FromRgb(0x9A, 0x9A, 0x9A);
    static readonly Color Dim = Color.FromRgb(0x6B, 0x6B, 0x6B);

    /// <summary>会话 id → 消息。和 WinUI 版同一套做法：内存里按会话分桶，消息只有一份。</summary>
    readonly Dictionary<int, List<Msg>> _cache = new();
    List<Conv> _chats = new();
    List<Friend> _friends = new();
    readonly DispatcherTimer _poll = new();
    int _tab;
    int _busy;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Boot();
        // 轮询间隔按实测耗时自适应：这台服务器单个请求就要 1 秒多，
        // 固定 3 秒只会让请求排队。最少 3 秒、最多 20 秒、至少是耗时的 2 倍。
        _poll.Interval = TimeSpan.FromSeconds(3);
        _poll.Tick += async (_, _) => await PollTick();
        Closed += (_, _) => _poll.Stop();
    }

    async Task Boot()
    {
        Status.Text = "正在加载…";
        var b = await Api.Boot(Storage.SyncCursor);
        if (b is null)
        {
            Status.Text = "连不上服务器，点「刷新」重试";
            return;
        }
        Api.MyId = b.MyId;
        Api.MyName = b.MyName;

        _chats = b.Chats;
        _friends = b.Friends;
        foreach (var m in b.Messages)
        {
            if (!_cache.TryGetValue(m.ConvId, out var l)) _cache[m.ConvId] = l = new List<Msg>();
            if (l.All(x => x.Id != m.Id)) l.Add(m);
        }
        if (b.Messages.Count > 0)
            Storage.SyncCursor = Math.Max(Storage.SyncCursor, b.Messages.Max(x => x.Id));

        Render();
        Status.Text = "已连接 " + Api.MyName;
        _poll.Start();
    }

    // ---------------- 标签 ----------------
    void Tab_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBlock tb || tb.Tag is not string tag) return;
        _tab = int.Parse(tag);
        for (int i = 0; i < 5; i++)
        {
            var el = (TextBlock)FindName("Tab" + i);
            if (el is null) continue;
            el.Foreground = i == _tab ? new SolidColorBrush(Accent) : new SolidColorBrush(Dim);
        }
        _ = ShowTab();
    }

    async Task ShowTab()
    {
        Render();
        // 公共频道 / 联系人 / 动态 都是懒加载：切过去才拉
        if (_tab == 1 && List.Items.Count == 0)
        {
            Status.Text = "正在拉公共频道…";
            var hot = await Api.Hot();
            List.Items.Clear();
            if (hot.Count == 0) List.Items.Add(Note("公共频道暂时没有内容"));
            foreach (var p in hot) List.Items.Add(RowForPost(p.Text, p.Username, p.Time));
            Status.Text = "";
        }
        else if (_tab == 3 && List.Items.Count == 0)
        {
            Status.Text = "正在拉动态…";
            var posts = await Api.Posts();
            List.Items.Clear();
            if (posts.Count == 0) List.Items.Add(Note("还没有动态"));
            foreach (var p in posts) List.Items.Add(RowForPost(p.Text, p.Username, p.Time));
            Status.Text = "";
        }
    }

    // ---------------- 渲染 ----------------
    void Render()
    {
        List.Items.Clear();

        if (_tab == 0)
        {
            var unread = _chats.Sum(c => UnreadOf(c.Id));
            Summary.Text = (unread > 0 ? unread + " 条未读" : "全部已读") + "    " + _chats.Count + " 个会话";
            if (_chats.Count == 0) { List.Items.Add(Note("还没有会话。去「联系人」找个人聊聊。")); return; }
            foreach (var c in _chats) List.Items.Add(RowForConv(c));
        }
        else if (_tab == 1)
        {
            Summary.Text = "公共频道";
            if (List.Items.Count == 0) List.Items.Add(Note("下拉刷新试试"));
        }
        else if (_tab == 2)
        {
            Summary.Text = _friends.Count + " 位联系人";
            if (_friends.Count == 0) { List.Items.Add(Note("还没有好友。用下面的号码把人加进来。")); return; }
            foreach (var f in _friends) List.Items.Add(RowForFriend(f));
        }
        else if (_tab == 3)
        {
            Summary.Text = "动态";
            if (List.Items.Count == 0) List.Items.Add(Note("下拉刷新试试"));
        }
        else
        {
            Summary.Text = "我";
            List.Items.Add(Note(Api.MyName + "   #" + Api.MyId));
            List.Items.Add(Note("版本 " + UiSpec.VersionName + "（" + UiSpec.VersionCode + "）· Windows 7 版"));
        }
    }

    UIElement Note(string text) => new TextBlock
    {
        Text = text,
        Foreground = new SolidColorBrush(Subtle),
        FontSize = 14,
        Margin = new Thickness(2, 18, 2, 18),
        TextWrapping = TextWrapping.Wrap,
    };

    int UnreadOf(int convId)
    {
        if (!_cache.TryGetValue(convId, out var list)) return 0;
        var read = Storage.LastRead(convId);
        return list.Count(m => m.Id > read && m.UserId != Api.MyId);
    }

    UIElement RowForConv(Conv c)
    {
        var grid = new Grid { Height = 68, Tag = c };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var av = Avatar(c.Display, c.PeerAvatar);
        Grid.SetColumn(av, 0);
        grid.Children.Add(av);

        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        mid.Children.Add(new TextBlock
        {
            Text = c.Display, Foreground = Brushes.White, FontSize = 19,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        mid.Children.Add(new TextBlock
        {
            Text = LastLine(c), Foreground = new SolidColorBrush(Subtle), FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0),
        });
        Grid.SetColumn(mid, 1);
        grid.Children.Add(mid);

        var unread = UnreadOf(c.Id);
        var right = new TextBlock
        {
            Text = unread > 0 ? unread > 9 ? "9+" : unread.ToString() : "",
            Foreground = Brushes.White, Background = new SolidColorBrush(Accent),
            FontSize = 12, Padding = new Thickness(6, 2, 6, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var item = new ListBoxItem
        {
            Content = grid,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0, 0, 0, 2),
        };
        item.PreviewMouseLeftButtonUp += (_, _) => OpenChat(c);
        return item;
    }

    string LastLine(Conv c)
    {
        if (_cache.TryGetValue(c.Id, out var list) && list.Count > 0)
        {
            var m = list[list.Count - 1];
            return m.Kind switch
            {
                "photo" => "[图片]",
                "file" => "[文件] " + m.FileName,
                "voice" => "[语音]",
                "system" => m.Text,
                _ => m.Text.Length > 0 ? m.Text : " ",
            };
        }
        return c.LastText.Length > 0 ? c.LastText : "还没有消息";
    }

    UIElement RowForFriend(Friend f)
    {
        var grid = new Grid { Height = 60, Tag = f };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var av = Avatar(f.Username, f.Avatar);
        Grid.SetColumn(av, 0);
        grid.Children.Add(av);
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        mid.Children.Add(new TextBlock { Text = f.Username, Foreground = Brushes.White, FontSize = 17 });
        mid.Children.Add(new TextBlock { Text = f.Number, Foreground = new SolidColorBrush(Dim), FontSize = 12 });
        Grid.SetColumn(mid, 1);
        grid.Children.Add(mid);
        var item = new ListBoxItem
        {
            Content = grid, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(0),
        };
        item.PreviewMouseLeftButtonUp += async (_, _) => await StartWith(f);
        return item;
    }

    UIElement RowForPost(string text, string who, string time)
    {
        var sp = new StackPanel { Margin = new Thickness(2, 10, 2, 10) };
        sp.Children.Add(new TextBlock { Text = who + " · " + time, Foreground = new SolidColorBrush(Dim), FontSize = 12 });
        sp.Children.Add(new TextBlock
        {
            Text = text, Foreground = Brushes.White, FontSize = 14,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        });
        var item = new ListBoxItem
        {
            Content = sp, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(0),
        };
        return item;
    }

    /// <summary>44px 方块头像：有图就上图，没图就用名字首字色块。和两端一致。</summary>
    UIElement Avatar(string name, string url)
    {
        var border = new Border
        {
            Width = 44, Height = 44,
            Background = new SolidColorBrush(ColorOf(name)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var host = new Grid();
        host.Children.Add(border);

        if (!string.IsNullOrEmpty(url))
        {
            // 走 ImageCache（内存→磁盘→网络）：同一张图只下一次，
            // 离线也有图。以前每渲染一行就新建 BitmapImage，等于每切页重下一遍。
            var img = new Image { Stretch = Stretch.UniformToFill, Width = 44, Height = 44 };
            _ = ImageCache.FillAsync(img, Api.Absolute(url));
            host.Children.Add(img);
        }
        else
        {
            host.Children.Add(new TextBlock
            {
                Text = Initials(name), Foreground = Brushes.White, FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        return host;
    }

    static string Initials(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        var t = name.Trim();
        return t.Length >= 2 ? t.Substring(0, 2).ToUpperInvariant() : t.ToUpperInvariant();
    }

    static Color ColorOf(string name)
    {
        Color[] palette =
        {
            Color.FromRgb(0x00, 0xAB, 0xA9), Color.FromRgb(0x60, 0xA9, 0x17),
            Color.FromRgb(0xAA, 0x00, 0xFF), Color.FromRgb(0xFA, 0x68, 0x00),
            Color.FromRgb(0x00, 0x8A, 0x00), Color.FromRgb(0xD8, 0x00, 0x73),
            Color.FromRgb(0x00, 0x50, 0xEF), Color.FromRgb(0x6A, 0x00, 0xFF),
            Color.FromRgb(0xE5, 0x14, 0x00), Color.FromRgb(0xF0, 0xA3, 0x0A),
        };
        var h = 0;
        foreach (var ch in name ?? "") h = (h * 31 + ch) & 0x7FFFFFFF;
        return palette[h % palette.Length];
    }

    // ---------------- 打开会话 ----------------
    void OpenChat(Conv c)
    {
        var w = new ChatWindow(c, _cache);
        w.Show();
    }

    async Task StartWith(Friend f)
    {
        Status.Text = "正在打开与 " + f.Username + " 的会话…";
        var r = await Api.StartDirect(f.Id);
        var convId = r?["conv_id"]?.GetValue<int>() ?? 0;
        Status.Text = "";
        if (convId <= 0) { Status.Text = "打不开会话：" + (r?["error"]?.GetValue<string>() ?? "未知原因"); return; }
        await Boot();
        var conv = _chats.FirstOrDefault(x => x.Id == convId);
        if (conv != null) OpenChat(conv);
    }

    // ---------------- 轮询 ----------------
    async Task PollTick()
    {
        if (System.Threading.Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var t0 = DateTime.UtcNow;
            var r = await Api.Sync(Storage.SyncCursor);
            if (r is null) { Status.Text = "网络不稳定，稍后重试"; return; }

            var fresh = r.Where(m => !_cache.TryGetValue(m.ConvId, out var l) || l.All(x => x.Id != m.Id)).ToList();
            foreach (var m in fresh)
            {
                if (!_cache.TryGetValue(m.ConvId, out var l)) _cache[m.ConvId] = l = new List<Msg>();
                l.Add(m);
            }
            foreach (var l in _cache.Values) l.Sort((a, b) => a.Id.CompareTo(b.Id));
            if (r.Count > 0) Storage.SyncCursor = Math.Max(Storage.SyncCursor, r.Max(m => m.Id));

            if (fresh.Count > 0)
            {
                // 会话列表的预览行要跟着更新
                var convs = await Api.Chats();
                if (convs.Count > 0) _chats = convs;
                if (_tab == 0) Render();
                Status.Text = "新消息 " + fresh.Count + " 条";
            }

            var spent = (DateTime.UtcNow - t0).TotalMilliseconds;
            _poll.Interval = TimeSpan.FromMilliseconds(Math.Min(20000, Math.Max(3000, spent * 2)));
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _busy, 0);
        }
    }

    // ---------------- 按钮 ----------------
    async void Reload_Click(object sender, RoutedEventArgs e)
    {
        Reload.IsEnabled = false;
        try
        {
            await Boot();
            await ShowTab();
        }
        finally { Reload.IsEnabled = true; }
    }

    void Quit_Click(object sender, RoutedEventArgs e)
    {
        _poll.Stop();
        new LoginWindow().Show();
        Close();
    }
}
