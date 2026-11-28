using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace SChat;

public sealed partial class MainPage : Page
{
    static readonly Color Accent = Color.FromArgb(255, 27, 161, 226);
    static readonly Color Dim = Color.FromArgb(255, 107, 107, 107);
    static readonly Color Subtle = Color.FromArgb(255, 154, 154, 154);

    readonly Dictionary<int, List<Msg>> _cache = new();
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(3) };

    public MainPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Boot();
        _poll.Tick += async (_, _) => await PollTick();
    }

    async Task Boot()
    {
        // 一次往返拿全：我 + 会话 + 历史消息 + 好友申请 + 好友 + 版本信息。
        // 服务器每个请求固定要 1 秒多，原来是 me→chats→version 三个往返，现在一个。
        var b = await Api.Boot(Storage.SyncCursor);
        if (b is null || b.MyId == 0)
        {
            Frame.Navigate(typeof(LoginPage));
            return;
        }
        Api.MyId = b.MyId; Api.MyName = b.MyName;
        MeName.Text = b.MyName; MeNumber.Text = "#" + b.MyId;
        // 历史消息先灌进缓存，进会话时不用再从 0 拉一遍
        foreach (var m in b.Messages)
        {
            if (!_cache.TryGetValue(m.ConvId, out var l)) _cache[m.ConvId] = l = new List<Msg>();
            if (l.All(x => x.Id != m.Id)) l.Add(m);
        }
        if (b.Messages.Count > 0) Storage.SyncCursor = Math.Max(Storage.SyncCursor, b.Messages.Max(x => x.Id));
        ShowChats(b.Chats);
        await CheckUpdate(b);
        _poll.Start();
    }

    // ---------------- 标签切换（FlipView 驱动） ----------------
    // FlipView 自带横向滑动 + 页吸附，这就是 WP Pivot 的核心手感。
    // 点标题只是把 SelectedIndex 挪过去，真实滑动由它自己完成。
    private void Tab_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is StackPanel sp && int.TryParse(sp.Tag?.ToString(), out var index))
            Pages.SelectedIndex = index + 1;   // +1：前面有一个影子页
    }

    // 影子页跳转期间不要再触发一次逻辑，否则会来回弹。
    bool looping = false;

    private async void Pages_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (looping) return;
        var raw = Pages.SelectedIndex;

        // 页序：[影] 最近 公共频道 联系人 动态 我 [影]
        // 滑到从头影子页 → 直接落到真实的「我」；滑到末尾影子页 → 落到真实的「最近」。
        if (raw == 0)
        {
            looping = true; Pages.SelectedIndex = 5; looping = false; return;
        }
        if (raw == 6)
        {
            looping = true; Pages.SelectedIndex = 1; looping = false; return;
        }

        var i = raw - 1;   // 真实页索引 0..4
        var tabs = new[] { Tab0, Tab1, Tab2, Tab3, Tab4 };
        var lines = new[] { Line0, Line1, Line2, Line3, Line4 };
        for (var k = 0; k < tabs.Length; k++)
        {
            tabs[k].Foreground = new SolidColorBrush(k == i ? Accent : Dim);
            lines[k].Background = new SolidColorBrush(k == i ? Accent : Colors.Transparent);
        }

        if (i == 0) await ShowChats();
        else if (i == 1) await ShowForum();
        else if (i == 2) await ShowPeople();
        else if (i == 3) await ShowFeed();
    }

    // ---------------- 会话 ----------------
    DateTime _chatsAt = DateTime.MinValue;
    long _chatsCursor = -1;

    /// <summary>
    /// force=false 时 3 秒内不重复拉：切回「最近」页时不再白跑一个请求。
    /// 有新消息（PollTick）或刚同意好友，传 true 立刻刷新。
    /// </summary>
    async Task ShowChats(bool force = false)
    {
        if (!force && (DateTime.Now - _chatsAt).TotalSeconds < 3) return;
        _chatsAt = DateTime.Now;

        // 先用手上的（本地库）铺一屏，别让用户对着空列表等网络
        if (ConvList.Items.Count == 0)
        {
            var cached = MessageStore.LoadConvs();
            if (cached.Count > 0) ShowChats(cached);
        }

        var fresh = await Api.Chats();
        if (fresh.Count > 0)
        {
            MessageStore.SaveConvs(fresh);
            ShowChats(fresh);
        }
    }

    void ShowChats(List<Conv> convs)
    {
        // 置顶的排前面（和 Android 的 togglePin 一致）
        convs = convs.OrderByDescending(c => Storage.Pinned(c.Id)).ToList();
        ConvList.Items.Clear();
        if (convs.Count == 0)
        {
            ConvList.Items.Add(Empty("还没有会话。去「联系人」找个人聊聊。"));
            return;
        }
        foreach (var c in convs) ConvList.Items.Add(RowForConv(c));
    }

    UIElement RowForConv(Conv c)
    {
        var grid = new Grid { Height = 68, Tag = c };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var av = AvatarFor(c.Display, c.PeerAvatar);
        Grid.SetColumn(av, 0);
        grid.Children.Add(av);

        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        mid.Children.Add(new TextBlock
        {
            Text = c.Display, FontSize = 19, Foreground = new SolidColorBrush(Colors.White),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        mid.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(c.LastText) ? "还没有消息" : c.LastText,
            FontSize = 13, Foreground = new SolidColorBrush(Subtle), TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(mid, 1);
        grid.Children.Add(mid);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(new TextBlock
        {
            Text = c.LastAt.Length >= 16 ? c.LastAt.Substring(11, 5) : "",
            FontSize = 11, Foreground = new SolidColorBrush(Dim), HorizontalAlignment = HorizontalAlignment.Right
        });
        // 未读只算「比我读到的那条更新」的，重启后不会把历史重新算成未读
        var unread = UnreadOf(c.Id);
        if (unread > 0)
        {
            right.Children.Add(new Border
            {
                Background = new SolidColorBrush(Accent), Margin = new Thickness(0, 4, 0, 0),
                MinWidth = 22, Padding = new Thickness(6, 1, 6, 1),
                Child = new TextBlock { Text = unread.ToString(), FontSize = 11, Foreground = new SolidColorBrush(Colors.White) }
            });
        }
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        grid.Tapped += (_, _) =>
            Frame.Navigate(typeof(ChatPage), new ChatArgs(c.Id, c.Display, c.IsGroup, c.Bg));
        return grid;
    }

    int UnreadOf(int convId)
    {
        if (!_cache.TryGetValue(convId, out var list)) return 0;
        var seen = Storage.LastRead(convId);
        return list.Count(m => m.Id > seen && m.UserId != Api.MyId);
    }

    // ---------------- 公共频道 ----------------
    // ---------------- 论坛（和 Android 侧同一套接口，内容一致、风格是 WP 的）-----------
    string forumSort = "hot";

    async Task ShowForum()
    {
        HotBox.Children.Clear();
        var posts = await Api.ForumPosts(forumSort);
        if (posts.Count == 0)
        {
            HotBox.Children.Add(new TextBlock
            {
                Text = "论坛还没有帖子，或者网络不通",
                Foreground = new SolidColorBrush(Dim),
                FontSize = 15
            });
            return;
        }

        foreach (var p in posts)
        {
            var row = new StackPanel
            {
                Padding = new Thickness(0, 12, 0, 12),
                Spacing = 4,
                Background = new SolidColorBrush(Colors.Transparent)
            };
            row.Children.Add(new TextBlock
            {
                Text = p.Title,
                FontSize = 19,
                Foreground = new SolidColorBrush(Colors.White),
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2
            });
            var bits = new List<string>();
            if (!string.IsNullOrWhiteSpace(p.Board)) bits.Add(p.Board);
            bits.Add(string.IsNullOrWhiteSpace(p.Author) ? "匿名" : p.Author);
            bits.Add(WhenText(p.CreatedAt));
            if (p.Comments > 0) bits.Add(p.Comments + " 回复");
            if (p.Votes > 0) bits.Add(p.Votes + " 赞");
            row.Children.Add(new TextBlock
            {
                Text = string.Join("   ·   ", bits),
                FontSize = 12,
                Foreground = new SolidColorBrush(Subtle)
            });
            var captured = p;
            row.Tapped += async (_, _) => await OpenPost(captured);
            HotBox.Children.Add(row);
            HotBox.Children.Add(new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255))
            });
        }
    }

    static string WhenText(long ts)
    {
        if (ts <= 0) return "";
        var t = DateTimeOffset.FromUnixTimeSeconds(ts).ToLocalTime();
        return t.ToString("MM-dd HH:mm");
    }

    async Task OpenPost(Api.ForumPost p)
    {
        var comments = await Api.ForumComments(p.Id);
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = string.Join("   ·   ", new[] { p.Author, WhenText(p.CreatedAt) }.Where(x => !string.IsNullOrWhiteSpace(x))),
            FontSize = 12,
            Foreground = new SolidColorBrush(Subtle)
        });
        panel.Children.Add(new TextBlock
        {
            Text = p.Body,
            FontSize = 16,
            Foreground = new SolidColorBrush(Colors.White),
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = "回复 · " + comments.Count,
            FontSize = 13,
            Foreground = new SolidColorBrush(Subtle),
            Margin = new Thickness(0, 12, 0, 0)
        });
        if (comments.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "还没有回复。",
                FontSize = 14,
                Foreground = new SolidColorBrush(Dim)
            });
        }
        foreach (var c in comments)
        {
            panel.Children.Add(new TextBlock
            {
                Text = string.Join("   ·   ", new[] { c.Author, WhenText(c.CreatedAt) }.Where(x => !string.IsNullOrWhiteSpace(x))),
                FontSize = 12,
                Foreground = new SolidColorBrush(Subtle),
                Margin = new Thickness(0, 8, 0, 0)
            });
            panel.Children.Add(new TextBlock
            {
                Text = c.Body,
                FontSize = 15,
                Foreground = new SolidColorBrush(Colors.White),
                TextWrapping = TextWrapping.Wrap
            });
        }

        var dlg = new ContentDialog
        {
            Title = p.Title,
            Content = new ScrollViewer { Content = panel, MaxHeight = 520 },
            CloseButtonText = "关闭",
            XamlRoot = Content.XamlRoot
        };
        await dlg.ShowAsync();
    }

    async void ForumHot_Click(object sender, RoutedEventArgs e) { forumSort = "hot"; await ShowForum(); }
    async void ForumNew_Click(object sender, RoutedEventArgs e) { forumSort = "new"; await ShowForum(); }
    async void ForumRefresh_Click(object sender, RoutedEventArgs e) { await ShowForum(); }

    async void ForumCompose_Click(object sender, RoutedEventArgs e)
    {
        var title = new TextBox { PlaceholderText = "标题" };
        var body = new TextBox { PlaceholderText = "内容", AcceptsReturn = true, Height = 160, TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(title);
        panel.Children.Add(body);
        var dlg = new ContentDialog
        {
            Title = "发帖",
            Content = panel,
            PrimaryButtonText = "发布",
            CloseButtonText = "取消",
            XamlRoot = Content.XamlRoot
        };
        var ok = await dlg.ShowAsync();
        if (ok != ContentDialogResult.Primary) return;
        var err = await Api.ForumCreatePost(title.Text, body.Text);
        if (!string.IsNullOrEmpty(err))
        {
            var tip = new ContentDialog
            {
                Title = "发帖失败",
                Content = err,
                CloseButtonText = "好",
                XamlRoot = Content.XamlRoot
            };
            await tip.ShowAsync();
            return;
        }
        await ShowForum();
    }

    // ---------------- 联系人 ----------------
    async Task ShowPeople()
    {
        ReqBox.Children.Clear(); FriendBox.Children.Clear(); FoundBox.Children.Clear();

        // 申请和好友都要「点完立刻刷新」——之前同意之后不刷新，得重启才看到，这是那个 bug。
        var reqs = await Api.Requests();
        ReqHeader.Text = reqs.Count > 0 ? $"好友申请 · {reqs.Count}" : "好友申请";
        foreach (var r in reqs)
        {
            var row = BaseRow(r.Username, "#" + r.FromId, r.Note.Length > 0 ? "" : "");
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            var yes = new Button { Content = "同意", FontSize = 13 };
            var no = new Button { Content = "拒绝", FontSize = 13 };
            var id = r.Id;
            yes.Click += async (_, _) =>
            {
                await Api.Accept(id);
                await ShowPeople();          // 同意后立刻刷新，不用重启
                await ShowChats(true);       // 新会话必须立刻出现，绕过 3 秒节流
            };
            no.Click += async (_, _) => { await Api.Decline(id); await ShowPeople(); };
            btns.Children.Add(yes); btns.Children.Add(no);
            Grid.SetColumn(btns, 2); row.Children.Add(btns);
            ReqBox.Children.Add(row);
        }

        var friends = await Api.Friends();
        FriendHeader.Text = $"好友 · {friends.Count}";
        if (friends.Count == 0)
            ReqBox.Children.Add(new TextBlock
            {
                Text = "还没有好友。上面搜号码加一个。", Foreground = new SolidColorBrush(Dim), FontSize = 14
            });
        foreach (var f in friends)
        {
            var fid = f.Id;
            var row = BaseRow(f.Username, f.Number, f.Avatar);
            row.Tapped += async (_, _) =>
            {
                var r2 = await Api.StartDirect(fid);
                var cid = r2?["conv_id"]?.GetValue<int>() ?? 0;
                if (cid > 0) Frame.Navigate(typeof(ChatPage), new ChatArgs(cid, f.Username, false, ""));
            };
            FriendBox.Children.Add(row);
        }
    }

    /// <summary>建群：起个名字，勾几个好友，创建完直接进群。</summary>
    private async void NewGroup_Click(object sender, RoutedEventArgs e)
    {
        var friends = await Api.Friends();
        if (friends.Count == 0)
        {
            var empty = new ContentDialog
            {
                Title = "还没有好友", Content = "先在上面搜号码加个人。",
                CloseButtonText = "知道了", XamlRoot = XamlRoot
            };
            await empty.ShowAsync();
            return;
        }

        var panel = new StackPanel { Spacing = 6 };
        var nameBox = new TextBox { Header = "群名", PlaceholderText = "例如：一起摸鱼" };
        panel.Children.Add(nameBox);
        var boxes = new List<(int id, CheckBox box)>();
        foreach (var f in friends)
        {
            var cb = new CheckBox { Content = f.Username + "   #" + f.Id };
            boxes.Add((f.Id, cb));
            panel.Children.Add(cb);
        }

        var dlg = new ContentDialog
        {
            Title = "建群", PrimaryButtonText = "创建", CloseButtonText = "取消",
            Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
            XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;

        var title = nameBox.Text.Trim();
        var ids = new List<int>();
        foreach (var (id, box) in boxes) if (box.IsChecked == true) ids.Add(id);
        if (title.Length == 0 || ids.Count == 0) return;

        var r = await Api.CreateGroup(title, ids);
        var cid = r?["conv_id"]?.GetValue<int>() ?? 0;
        if (cid > 0) Frame.Navigate(typeof(ChatPage), new ChatArgs(cid, title, true, ""));
    }

    private async void Find_Click(object sender, RoutedEventArgs e)
    {
        FoundBox.Children.Clear();
        var q = FindBox.Text.Trim();
        if (q.Length == 0) return;
        var hits = await Api.Find(q.TrimStart('#'));
        if (hits.Count == 0)
        {
            FoundBox.Children.Add(new TextBlock
            {
                Text = "没找到。只有登录过 App 的人才会出现在这里。", Foreground = new SolidColorBrush(Dim), FontSize = 14
            });
            return;
        }
        foreach (var (f, rel) in hits)
        {
            var grid = BaseRow(f.Username, f.Number, f.Avatar);
            var row = grid;
            var fid = f.Id;
            if (rel == "none")
            {
                var add = new Button { Content = "加好友", FontSize = 13 };
                add.Click += async (_, _) =>
                {
                    await Api.AddFriend(fid);
                    Find_Click(sender, e);
                    await ShowPeople();
                };
                Grid.SetColumn(add, 2); grid.Children.Add(add);
            }
            else
            {
                var tag = new TextBlock
                {
                    Text = rel == "friend" ? "好友" : rel == "requested" ? "已申请" : "待你处理",
                    FontSize = 13, Foreground = new SolidColorBrush(Subtle), VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(tag, 2); grid.Children.Add(tag);
            }
            FoundBox.Children.Add(grid);
        }
    }

    // ---------------- 动态 ----------------
    async Task ShowFeed()
    {
        FeedBox.Children.Clear();
        var posts = await Api.Posts();
        if (posts.Count == 0)
        {
            FeedBox.Children.Add(new TextBlock { Text = "还没有动态", Foreground = new SolidColorBrush(Dim) });
            return;
        }
        foreach (var p in posts) FeedBox.Children.Add(CardFor(p));
    }

    UIElement CardFor(Post p)
    {
        var card = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            BorderThickness = new Thickness(1), Padding = new Thickness(14)
        };
        var box = new StackPanel { Spacing = 6 };
        box.Children.Add(new TextBlock { Text = p.Username, FontSize = 16, Foreground = new SolidColorBrush(Colors.White) });
        box.Children.Add(new TextBlock { Text = p.Time, FontSize = 11, Foreground = new SolidColorBrush(Dim) });
        if (!string.IsNullOrEmpty(p.Text))
            box.Children.Add(new TextBlock { Text = p.Text, FontSize = 15, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Colors.White) });
        if (!string.IsNullOrEmpty(p.ImagePath))
        {
            var img = new Image { Height = 200, HorizontalAlignment = HorizontalAlignment.Left };
            _ = ImageCache.FillAsync(img, Api.Absolute(p.ImagePath));   // 走磁盘缓存，别每次都重下
            box.Children.Add(img);
        }
        var foot = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(0, 6, 0, 0) };
        var like = new TextBlock
        {
            Text = "★ " + p.Likes, FontSize = 13,
            Foreground = new SolidColorBrush(p.Liked ? Accent : Subtle)
        };
        var pid = p.Id;
        like.Tapped += async (_, _) => { await Api.Like(pid); await ShowFeed(); };
        var cm = new TextBlock { Text = "评论", FontSize = 13, Foreground = new SolidColorBrush(Subtle) };
        cm.Tapped += async (_, _) =>
        {
            var dlg = new ContentDialog
            {
                Title = "评论", PrimaryButtonText = "发送", CloseButtonText = "取消",
                Content = new TextBox { Name = "cmt", AcceptsReturn = true, Height = 90 },
                XamlRoot = XamlRoot
            };
            if (await dlg.ShowAsync() == ContentDialogResult.Primary)
            {
                var tb = (TextBox)dlg.Content;
                if (tb.Text.Trim().Length > 0) { await Api.Comment(pid, tb.Text.Trim()); await ShowFeed(); }
            }
        };
        foot.Children.Add(like); foot.Children.Add(cm);
        box.Children.Add(foot);
        card.Child = box;
        // 点卡片进详情页（和 Android 一样）；点赞/评论各自有自己的点击区，不冲突
        card.Tapped += (_, _) => Frame.Navigate(typeof(PostPage), p.Id);
        return card;
    }

    private async void Compose_Click(object sender, RoutedEventArgs e)
    {
        var tb = new TextBox { AcceptsReturn = true, Height = 110, PlaceholderText = "说点什么…" };
        var pick = new Button { Content = "选张图" };
        Windows.Storage.StorageFile? file = null;
        pick.Click += async (_, _) =>
        {
            var f = await PickImage();
            if (f != null) { file = f; pick.Content = "已选：" + f.Name; }
        };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(tb); panel.Children.Add(pick);
        var dlg = new ContentDialog
        {
            Title = "发条动态", PrimaryButtonText = "发布", CloseButtonText = "取消",
            Content = panel, XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        var text = tb.Text.Trim();
        var path = "";
        if (file != null)
        {
            var up = await Api.Upload(file);
            path = up?.path ?? "";
        }
        if (text.Length == 0 && path.Length == 0) return;
        await Api.CreatePost(text, path);
        await ShowFeed();
    }

    static async Task<Windows.Storage.StorageFile?> PickImage()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".jpg"); picker.FileTypeFilter.Add(".png");
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        return await picker.PickSingleFileAsync();
    }

    /// <summary>启动时查一次。有新版本就引导用户跑 start-agent.cmd（拉源码重编 + 替换 + 重启）。</summary>
    internal async Task CheckUpdate(Api.BootData? boot = null)
    {
        // boot 已经把版本号带回来了，就别再单独问一次
        (int code, string name, string notes)? upd;
        if (boot is not null && boot.RelCode > 0)
        {
            upd = (boot.RelCode, boot.RelName, boot.RelNotes);
        }
        else
        {
            upd = await Api.CheckUpdateAsync();
            if (upd is null) return;
        }
        if (upd.Value.code <= UiSpec.VersionCode) return;

        var dlg = new ContentDialog
        {
            Title = "有新版本",
            Content = "当前 " + UiSpec.VersionCode + "，最新 " + upd.Value.code + "\n\n"
                    + (upd.Value.notes ?? "") + "\n\n"
                    + "升级方式：双击安装目录里的 start-agent.cmd。它会拉最新源码、重编、替换，完了自动重启。",
            PrimaryButtonText = "现在升级",
            CloseButtonText = "以后",
            XamlRoot = XamlRoot,
            CornerRadius = new CornerRadius(0),
            Background = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0))
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            var dir = System.IO.Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c start-agent.cmd")
            {
                WorkingDirectory = dir,
                UseShellExecute = true
            };
            System.Diagnostics.Process.Start(psi);
        }
        catch
        {
            var tip = new ContentDialog
            {
                Title = "打不开升级脚本",
                Content = "请手动双击安装目录里的 start-agent.cmd。",
                CloseButtonText = "知道了",
                XamlRoot = XamlRoot,
                CornerRadius = new CornerRadius(0)
            };
            await tip.ShowAsync();
        }
    }

    // ---- 底部 ApplicationBar ----
    private void AppBarNew_Click(object sender, RoutedEventArgs e) => Pages.SelectedIndex = 3;   // 去联系人挑人（+1 影子页）
    private void AppBarSearch_Click(object sender, RoutedEventArgs e)
    {
        Pages.SelectedIndex = 3;
        FindBox.Focus(FocusState.Programmatic);
    }
    private void AppBarSettings_Click(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(SettingsPage));
    private void AppBarMe_Click(object sender, RoutedEventArgs e) => Pages.SelectedIndex = 4;

    private void Profile_Click(object sender, RoutedEventArgs e) =>
        Frame.Navigate(typeof(ProfilePage));

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        Frame.Navigate(typeof(SettingsPage));

    private void Search_Click(object sender, RoutedEventArgs e)
        => Frame.Navigate(typeof(SearchPage));

    private void NewChat_Click(object sender, RoutedEventArgs e)
        => Frame.Navigate(typeof(NewChatPage));

    private void Requests_Click(object sender, RoutedEventArgs e)
        => Frame.Navigate(typeof(RequestsPage));

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        _ = Api.PostJson("auth.php?action=logout", new { });
        Frame.Navigate(typeof(LoginPage));
    }

    // ---------------- 轮询 ----------------
    async Task PollTick()
    {
        // 以前这里「不在聊天页就直接 return」，于是停在会话列表时永远看不到新消息，
        // 必须手滑一下切页才会刷新。列表页同样要轮询。
        var onChat = Frame.CurrentSourcePageType == typeof(ChatPage);
        var onList = Frame.CurrentSourcePageType == typeof(MainPage);
        if (!onChat && !onList) return;

        var msgs = await Api.Sync(Storage.SyncCursor);
        if (msgs is null || msgs.Count == 0) return;

        foreach (var m in msgs)
        {
            if (!_cache.TryGetValue(m.ConvId, out var l)) _cache[m.ConvId] = l = new List<Msg>();
            if (l.All(x => x.Id != m.Id)) l.Add(m);
        }
        Storage.SyncCursor = msgs.Max(m => m.Id);

        // 新消息进来就弹系统通知（免打扰的会话不弹）
        var lastMsg = msgs[msgs.Count - 1];
        var muted = Storage.Muted(lastMsg.ConvId);
        var showingThis = onChat && Frame.Content is ChatPage open && open.ConvId == lastMsg.ConvId;
        if (!muted && !showingThis)
        {
            var who = string.IsNullOrEmpty(lastMsg.Username) ? "新消息" : lastMsg.Username;
            var what = lastMsg.Kind == "text" ? lastMsg.Text
                     : lastMsg.Kind == "photo" ? "[图片]"
                     : lastMsg.Kind == "voice" ? "[语音]" : "[" + lastMsg.Kind + "]";
            Notifier.Show(who, what);
        }

        if (onChat)
        {
            // 消息已经在上面拉到了，直接灌给会话页 —— 以前这里调 Reload() 会再发一次 sync
            if (Frame.Content is ChatPage cp) cp.Absorb(msgs);
            return;
        }

        // 在会话列表的「最近」页：有新消息就重画一遍，预览行和未读角标跟着动。
        // 页序是 [影]最近 公共频道 联系人 动态 我[影]，所以真实「最近」是 SelectedIndex == 1。
        if (Pages.SelectedIndex == 1) await ShowChats(true);
    }

    // ---------------- 小部件 ----------------
    static UIElement Empty(string text) => new TextBlock
    {
        Text = text, Foreground = new SolidColorBrush(Dim), FontSize = 15,
        Margin = new Thickness(16, 30, 16, 0), TextWrapping = TextWrapping.Wrap
    };

    static Border AvatarFor(string name, string avatarPath)
    {
        var box = new Border
        {
            Width = 44, Height = 44, Background = new SolidColorBrush(Accent),
            VerticalAlignment = VerticalAlignment.Center
        };
        // 首字母先占位，图片从 AvatarCache（内存→磁盘→网络）回来后替换。
        // 以前这里是 new BitmapImage(uri)，等于每次启动、每次切页都把头像重下一遍。
        var initial = new TextBlock
        {
            Text = string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1).ToUpper(),
            FontSize = 17, Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        box.Child = initial;
        if (!string.IsNullOrEmpty(avatarPath))
        {
            _ = ImageCache.FillAsync(box, Api.Absolute(avatarPath));
        }
        return box;
    }

    static Grid BaseRow(string title, string sub, string avatarPath)
    {
        var grid = new Grid { Height = 56 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var av = AvatarFor(title, avatarPath);
        Grid.SetColumn(av, 0); grid.Children.Add(av);

        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        mid.Children.Add(new TextBlock { Text = title, FontSize = 17, Foreground = new SolidColorBrush(Colors.White) });
        mid.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = new SolidColorBrush(Subtle) });
        Grid.SetColumn(mid, 1); grid.Children.Add(mid);

        return grid;
    }
}

public sealed record ChatArgs(int ConvId, string Title, bool IsGroup, string Bg);
