using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SChat;

/// <summary>
/// 会话信息 / 群管理（对齐 Android 的 GroupInfoScreen）：
/// 改名、公告、成员列表、设/取消管理员、移出、加成员、退群、解散；
/// 单聊则是 备注名 / 拉黑 / 举报 / 删除好友。
/// </summary>
public sealed partial class GroupInfoPage : Page
{
    static readonly Windows.UI.Color Accent = Windows.UI.Color.FromArgb(255, 0x1B, 0xA1, 0xE2);
    static readonly Windows.UI.Color Dim = Windows.UI.Color.FromArgb(255, 0x6B, 0x6B, 0x6B);
    static readonly Windows.UI.Color Subtle = Windows.UI.Color.FromArgb(255, 0x9A, 0x9A, 0x9A);

    ChatArgs? _args;
    Api.ConvDetail? _detail;

    public GroupInfoPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Load();
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is ChatArgs a) _args = a;
    }

    int ConvId => _args?.ConvId ?? 0;
    bool IsGroup => _args?.IsGroup ?? false;

    void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(MainPage));
    }

    void Refresh_Click(object sender, RoutedEventArgs e) => _ = Load();

    async Task Load()
    {
        Hint.Text = "";
        _detail = await Api.ConvInfo(ConvId);
        HeadText.Text = IsGroup ? "群信息" : "会话信息";

        TitleBox.Text = _detail?.Title ?? _args?.Title ?? "";
        TitleBox.IsReadOnly = !IsGroup;
        AnnounceBox.Text = _detail?.Announcement ?? "";
        AnnouncePanel.Visibility = IsGroup ? Visibility.Visible : Visibility.Collapsed;
        MemberPanel.Visibility = IsGroup ? Visibility.Visible : Visibility.Collapsed;
        FriendPanel.Visibility = IsGroup ? Visibility.Collapsed : Visibility.Visible;
        LeaveBtn.Visibility = IsGroup ? Visibility.Visible : Visibility.Collapsed;
        DissolveBtn.Visibility = (_detail is not null && _detail.OwnerId == Api.MyId) ? Visibility.Visible : Visibility.Collapsed;

        MuteCheck.IsChecked = Storage.Muted(ConvId);
        PinCheck.IsChecked = Storage.Pinned(ConvId);
        var canManage = _detail is not null &&
                        (IsGroup && (_detail.OwnerId == Api.MyId || _detail.Members.Any(x => x.Id == Api.MyId && x.Admin)));
        MuteAllCheck.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;

        if (!IsGroup) return;

        MemberBox.Children.Clear();
        var members = _detail?.Members ?? new List<Api.Member>();
        MemberHeader.Text = "成员 · " + members.Count;
        foreach (var m in members)
        {
            var mm = m;
            var row = new Grid { Padding = new Thickness(6, 7, 6, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var av = new Border
            {
                Width = 34, Height = 34, Background = new SolidColorBrush(Accent), VerticalAlignment = VerticalAlignment.Center
            };
            av.Child = new TextBlock
            {
                Text = string.IsNullOrEmpty(mm.Name) ? "?" : mm.Name.Substring(0, 1).ToUpper(),
                FontSize = 14, Foreground = new SolidColorBrush(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            if (!string.IsNullOrEmpty(mm.Avatar)) _ = ImageCache.FillAsync(av, Api.Absolute(mm.Avatar));
            Grid.SetColumn(av, 0);
            row.Children.Add(av);

            var name = new TextBlock
            {
                Text = mm.Name + (mm.Id == Api.MyId ? "（我）" : "") + (mm.Admin ? " · 管理员" : "")
                      + (_detail is not null && _detail.OwnerId == mm.Id ? " · 群主" : ""),
                FontSize = 15, Foreground = new SolidColorBrush(Colors.White),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(name, 1);
            row.Children.Add(name);

            var border = new Border
            {
                Child = row,
                BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(25, 255, 255, 255)),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            border.Tapped += async (_, _) => await MemberMenu(mm);
            MemberBox.Children.Add(border);
        }
    }

    void Mute_Click(object sender, RoutedEventArgs e)
    {
        Storage.SetMuted(ConvId, MuteCheck.IsChecked == true);
        Hint.Text = MuteCheck.IsChecked == true ? "已免打扰" : "已取消免打扰";
    }

    void Pin_Click(object sender, RoutedEventArgs e)
    {
        Storage.SetPinned(ConvId, PinCheck.IsChecked == true);
        Hint.Text = PinCheck.IsChecked == true ? "已置顶" : "已取消置顶";
    }

    /// <summary>清空聊天记录：只删本机（和 Android 的「从这台设备上删除全部消息」一致）。</summary>
    async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ContentDialog
        {
            Title = "清空聊天记录？",
            Content = "只删这台电脑上的记录，对方不受影响，服务器上的消息也不会删。",
            PrimaryButtonText = "清空",
            CloseButtonText = "取消",
            XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        MessageStore.ClearConv(ConvId);
        Hint.Text = "已清空本机记录";
    }

    async void MuteAll_Click(object sender, RoutedEventArgs e)
    {
        var r = await Api.MuteAll(ConvId, MuteAllCheck.IsChecked == true);
        Hint.Text = ErrorOf(r) ?? (MuteAllCheck.IsChecked == true ? "已全员禁言" : "已解除全员禁言");
    }

    async Task MemberMenu(Api.Member m)
    {
        if (m.Id == Api.MyId) return;
        var isOwner = _detail is not null && _detail.OwnerId == Api.MyId;
        var dlg = new ContentDialog
        {
            Title = m.Name,
            CloseButtonText = "取消",
            XamlRoot = XamlRoot,
            Content = new TextBlock { Text = "选一个操作", Foreground = new SolidColorBrush(Subtle) }
        };
        var panel = new StackPanel { Spacing = 6 };
        Button Add(string text, Func<Task> act)
        {
            var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch };
            b.Click += async (_, _) => { dlg.Hide(); await act(); await Load(); };
            panel.Children.Add(b);
            return b;
        }
        if (isOwner) Add(m.Admin ? "取消管理员" : "设为管理员", () => Api.SetAdmin(ConvId, m.Id, !m.Admin));
        if (isOwner) Add("转让群主", () => Api.TransferOwner(ConvId, m.Id));
        Add("移出群聊", () => Api.Kick(ConvId, m.Id));
        dlg.Content = panel;
        await dlg.ShowAsync();
    }

    async void Rename_Click(object sender, RoutedEventArgs e)
    {
        var t = TitleBox.Text.Trim();
        if (t.Length == 0) { Hint.Text = "群名不能为空"; return; }
        var r = await Api.RenameConv(ConvId, t);
        Hint.Text = ErrorOf(r) ?? "已改名";
        if (r?["ok"] is not null && _args is not null) _args = _args with { Title = t };
    }

    async void Announce_Click(object sender, RoutedEventArgs e)
    {
        var r = await Api.Announce(ConvId, AnnounceBox.Text.Trim());
        Hint.Text = ErrorOf(r) ?? "公告已发布";
    }

    async void AddMember_Click(object sender, RoutedEventArgs e)
    {
        var friends = await Api.Friends();
        var have = _detail?.Members.Select(m => m.Id).ToHashSet() ?? new HashSet<int>();
        var pick = friends.Where(f => !have.Contains(f.Id)).ToList();
        if (pick.Count == 0) { Hint.Text = "没有可加的好友了"; return; }

        var list = new ListView { SelectionMode = ListViewSelectionMode.Multiple, Height = 260 };
        foreach (var f in pick) list.Items.Add(new TextBlock { Text = f.Username + "  #" + f.Id });
        var dlg = new ContentDialog
        {
            Title = "加成员", Content = list, PrimaryButtonText = "加入", CloseButtonText = "取消", XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        var ids = list.SelectedItems.Select(x => pick[list.Items.IndexOf(x)].Id).ToList();
        if (ids.Count == 0) return;
        var r = await Api.AddMembers(ConvId, ids);
        Hint.Text = ErrorOf(r) ?? ("已加入 " + ids.Count + " 人");
        await Load();
    }

    async void Remark_Click(object sender, RoutedEventArgs e)
    {
        var target = PeerId();
        if (target <= 0) { Hint.Text = "拿不到对方身份"; return; }
        var box = new TextBox { PlaceholderText = "备注名（最多 32 字）" };
        var dlg = new ContentDialog
        {
            Title = "备注名", Content = box, PrimaryButtonText = "保存", CloseButtonText = "取消", XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        var r = await Api.SetRemark(target, box.Text.Trim());
        Hint.Text = ErrorOf(r) ?? "备注已保存";
    }

    async void Block_Click(object sender, RoutedEventArgs e)
    {
        var target = PeerId();
        if (target <= 0) { Hint.Text = "拿不到对方身份"; return; }
        var r = await Api.Block(target, true);
        Hint.Text = ErrorOf(r) ?? "已拉黑（可在「我 → 黑名单」解除）";
    }

    async void Report_Click(object sender, RoutedEventArgs e)
    {
        var box = new TextBox { PlaceholderText = "举报理由", AcceptsReturn = true, Height = 80 };
        var dlg = new ContentDialog
        {
            Title = "举报", Content = box, PrimaryButtonText = "提交", CloseButtonText = "取消", XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        var kind = IsGroup ? "group" : "user";
        var target = IsGroup ? ConvId.ToString() : PeerId().ToString();
        var r = await Api.Report(kind, target, box.Text.Trim());
        Hint.Text = ErrorOf(r) ?? "已提交举报";
    }

    async void Unfriend_Click(object sender, RoutedEventArgs e)
    {
        var target = PeerId();
        if (target <= 0) { Hint.Text = "拿不到对方身份"; return; }
        var dlg = new ContentDialog
        {
            Title = "删除好友", Content = new TextBlock { Text = "确定删除这个好友？" },
            PrimaryButtonText = "删除", CloseButtonText = "取消", XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        var r = await Api.Unfriend(target);
        Hint.Text = ErrorOf(r) ?? "已删除好友";
    }

    async void Leave_Click(object sender, RoutedEventArgs e)
    {
        var r = await Api.LeaveGroup(ConvId);
        if (ErrorOf(r) is string err) { Hint.Text = err; return; }
        Frame.Navigate(typeof(MainPage));
    }

    async void Dissolve_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ContentDialog
        {
            Title = "解散群", Content = new TextBlock { Text = "解散后成员和会话都会被删除，不可恢复。" },
            PrimaryButtonText = "解散", CloseButtonText = "取消", XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        var r = await Api.Dissolve(ConvId);
        if (ErrorOf(r) is string err) { Hint.Text = err; return; }
        Frame.Navigate(typeof(MainPage));
    }

    /// <summary>单聊的对方 id：成员列表里除了我之外的那个。</summary>
    int PeerId()
    {
        var other = _detail?.Members.FirstOrDefault(m => m.Id != Api.MyId);
        return other?.Id ?? 0;
    }

    static string? ErrorOf(System.Text.Json.Nodes.JsonNode? r)
        => r?["error"]?.GetValue<string>();
}
