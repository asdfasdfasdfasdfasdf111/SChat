// SChat W10M — 主页（五个 Pivot：最近 / 公共频道 / 联系人 / 动态 / 我）。
//
// 「最近」用列表就是 DeltaChatW10M 的那一张（ChatRow），点进去是它的 ChatPage；
// 公共频道 / 联系人 / 动态 / 我 这三个 tab 的数据从 SChat 网关（ScApi）来。
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using SChat.Core;
using SChat.Core.Model;
using SChat.W10M.Platform;
using Windows.UI;
using Windows.UI.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed class HotRow
    {
        public string Title = "";
        public string Subtitle = "";
    }

    public sealed class FeedRow
    {
        public string Author = "";
        public string Text = "";
        public string Meta = "";
    }

    public sealed partial class MainPage : Page
    {
        public ObservableCollection<ChatRow> Chats { get; } = new ObservableCollection<ChatRow>();
        public ObservableCollection<HotRow> Hot { get; } = new ObservableCollection<HotRow>();
        public ObservableCollection<FeedRow> Feed { get; } = new ObservableCollection<FeedRow>();

        DispatcherTimer _refresh;
        bool _hotLoaded, _feedLoaded, _peopleLoaded;

        public MainPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            App.ForegroundChatId = 0;
            Session.Event += OnEvent;
            ReloadChats();
            RefreshMe();
            Updater.CheckAndPromptAsync();
            _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _refresh.Tick += (s, a) => ReloadChats();
            _refresh.Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Session.Event -= OnEvent;
            if (_refresh != null) _refresh.Stop();
        }

        void OnEvent(DcEvent ev)
        {
            switch (ev.Id)
            {
                case DcEventId.MsgsChanged:
                case DcEventId.IncomingMsg:
                case DcEventId.MsgDelivered:
                case DcEventId.MsgFailed:
                case DcEventId.MsgRead:
                case DcEventId.MsgDeleted:
                case DcEventId.MsgsNoticed:
                case DcEventId.ChatModified:
                case DcEventId.ChatDeleted:
                case DcEventId.ChatlistChanged:
                case DcEventId.ChatlistItemChanged:
                case DcEventId.ContactsChanged:
                    ReloadChats();
                    if (_peopleLoaded) LoadPeople();
                    break;
                case DcEventId.Error:
                case DcEventId.Warning:
                    _status.Text = ev.Text;
                    break;
            }
        }

        // ── 最近 ────────────────────────────────────────────
        void ReloadChats()
        {
            var ctx = App.Context;
            List<ChatlistItem> items = ctx.GetChatlist(false, null);
            var existing = new Dictionary<uint, ChatRow>();
            foreach (var r in Chats) existing[r.ChatId] = r;
            var fresh = new List<ChatRow>();
            int unread = 0;
            foreach (var item in items)
            {
                ChatRow row;
                if (existing.TryGetValue(item.ChatId, out row)) row.Update(ctx, item);
                else row = ChatRow.From(ctx, item);
                fresh.Add(row);
                unread += item.FreshCount;
            }
            bool same = fresh.Count == Chats.Count;
            for (int i = 0; same && i < fresh.Count; i++) same = ReferenceEquals(fresh[i], Chats[i]);
            if (!same)
            {
                Chats.Clear();
                foreach (var r in fresh) Chats.Add(r);
            }
            _recentLeft.Text = unread > 0 ? ("未读 " + unread) : "";
            _recentRight.Text = Chats.Count + " 个会话";
            _chatsStatus.Text = Chats.Count == 0 ? Strings.Get("MainEmpty.Text") : "";
            Tiles.UpdateBadge();
        }

        void OnChatClick(object sender, ItemClickEventArgs e)
        {
            var row = e.ClickedItem as ChatRow;
            if (row != null) Frame.Navigate(typeof(ChatPage), row.ChatId);
        }

        void OnChatHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState != HoldingState.Started) return;
            ShowChatMenu(sender as FrameworkElement);
        }

        void OnChatRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            ShowChatMenu(sender as FrameworkElement);
        }

        void ShowChatMenu(FrameworkElement element)
        {
            var row = element == null ? null : element.DataContext as ChatRow;
            if (row == null) return;
            var ctx = App.Context;
            var chat = ctx.GetChat(row.ChatId);
            if (chat == null) return;
            var menu = new MenuFlyout();
            menu.Items.Add(Item(chat.Visibility == ChatVisibility.Pinned ? Strings.Get("MenuUnpin") : Strings.Get("MenuPin"),
                () => ctx.SetChatVisibility(chat.Id, chat.Visibility == ChatVisibility.Pinned ? ChatVisibility.Normal : ChatVisibility.Pinned)));
            menu.Items.Add(Item(chat.IsMuted ? Strings.Get("MenuUnmute") : Strings.Get("MenuMute"),
                () => ctx.SetChatMuted(chat.Id, !chat.IsMuted)));
            if (!row.IsGroup)
                menu.Items.Add(Item(row.IsBlocked ? Strings.Get("MenuUnblock") : Strings.Get("MenuBlock"),
                    () => { if (row.IsBlocked) ctx.UnblockChat(chat.Id); else ctx.BlockChat(chat.Id); }));
            menu.Items.Add(Item(Strings.Get("MenuDeleteChat"), async () =>
            {
                var dialog = new ContentDialog
                {
                    Title = Strings.Get("MenuDeleteChat"),
                    Content = Strings.Format("DeleteChatConfirm", row.Title),
                    PrimaryButtonText = Strings.Get("Delete"),
                    SecondaryButtonText = Strings.Get("Cancel"),
                };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary) ctx.DeleteChat(chat.Id);
            }));
            menu.ShowAt(element);
        }

        static MenuFlyoutItem Item(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (s, e) => action();
            return item;
        }

        // ── 切换 tab 时按需加载 ────────────────────────────
        void OnPivotChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_pivot == null) return;
            switch (_pivot.SelectedIndex)
            {
                case 1: if (!_hotLoaded) LoadHotAsync(); break;
                case 2: if (!_peopleLoaded) LoadPeople(); break;
                case 3: if (!_feedLoaded) LoadFeedAsync(); break;
                case 4: RefreshMe(); break;
            }
        }

        async void LoadHotAsync()
        {
            _hotLoaded = true;
            _hotStatus.Text = "载入中…";
            List<ScHotItem> list = await ScApi.HotAsync();
            Hot.Clear();
            foreach (ScHotItem h in list)
            {
                string sub = h.Subtitle == "" ? "匿名" : h.Subtitle;
                if (h.Heat > 0) sub += "   ·   ★ " + h.Heat;
                Hot.Add(new HotRow { Title = h.Title == "" ? ("话题 " + h.Id) : h.Title, Subtitle = sub });
            }
            _hotStatus.Text = Hot.Count == 0 ? "还没有热门帖子" : "";
        }

        // 联系人页（9.9.7 的样子）：一条「好友申请 / 加好友」入口 + 「好友 · N」+ 三列大头像（86）。
        // 数据走新后端（DcContext.GetContacts / GetContact），点击是最简单的：拿会话 → 进聊天页。
        void LoadPeople()
        {
            _peopleLoaded = true;
            var ctx = App.Context;
            var ids = ctx.GetContacts(null);
            _peopleCount.Text = "好友 · " + ids.Count;
            _peopleGrid.Children.Clear();

            Grid row = null;
            for (int i = 0; i < ids.Count; i++)
            {
                if (i % 3 == 0)
                {
                    row = new Grid { Margin = new Thickness(24, 0, 24, 0) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    _peopleGrid.Children.Add(row);
                }
                var c = ctx.GetContact(ids[i]);
                if (c == null) continue;
                string name = c.DisplayName ?? "";
                var cell = new Button
                {
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                var box = new StackPanel { Margin = new Thickness(6, 8, 6, 8) };
                box.Children.Add(AvatarBlock(name, 86));
                box.Children.Add(new TextBlock
                {
                    Text = name,
                    FontSize = 17,
                    Foreground = (Brush)Application.Current.Resources["TextBrush"],
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxHeight = 24,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                cell.Content = box;
                uint peer = ids[i];
                cell.Click += (s, e) => OpenChatWith(peer);
                Grid.SetColumn(cell, i % 3);
                if (row != null) row.Children.Add(cell);
                if (row != null && i % 3 == 2) row = null;
            }
            _peopleStatus.Text = ids.Count == 0 ? "还没有好友" : "";
        }

        static Border AvatarBlock(string name, double size)
        {
            string initial = Avatars.InitialOf(name);
            var b = new Border
            {
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush(AvatarColor(initial))
            };
            b.Child = new TextBlock
            {
                Text = initial,
                FontSize = size * 0.36,
                Foreground = new SolidColorBrush(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            return b;
        }

        // 旧 SChat 的 12 色头像盘 + Java String.hashCode（和 9.9.7 一致）
        static readonly Color[] AvatarPalette =
        {
            Color.FromArgb(255, 0, 171, 169), Color.FromArgb(255, 96, 169, 23),
            Color.FromArgb(255, 170, 0, 255), Color.FromArgb(255, 250, 104, 0),
            Color.FromArgb(255, 0, 138, 0), Color.FromArgb(255, 216, 0, 115),
            Color.FromArgb(255, 0, 80, 239), Color.FromArgb(255, 106, 0, 255),
            Color.FromArgb(255, 229, 20, 0), Color.FromArgb(255, 240, 163, 10),
            Color.FromArgb(255, 244, 114, 208), Color.FromArgb(255, 100, 118, 135)
        };

        static Color AvatarColor(string initial)
        {
            int h = 0;
            foreach (char ch in initial ?? "?") h = h * 31 + ch;
            return AvatarPalette[(h & 0x7FFFFFFF) % AvatarPalette.Length];
        }

        void OnPeopleRequests(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(NewChatPage)); }

        // 最简单的点击：有会话就用，没有就 start 建一个，然后进聊天页。
        void OpenChatWith(uint userId)
        {
            uint chatId = App.Context.GetChatIdByContactId(userId);
            if (chatId == 0) chatId = App.Context.CreateChatByContactId(userId);
            if (chatId != 0) Frame.Navigate(typeof(ChatPage), chatId);
            else _peopleStatus.Text = "打不开这个会话";
        }

        async void LoadFeedAsync()
        {
            _feedLoaded = true;
            _feedStatus.Text = "载入中…";
            List<ScPostItem> list = await ScApi.PostsAsync();
            Feed.Clear();
            foreach (ScPostItem p in list)
            {
                string when = p.CreatedAt.Length >= 16 ? p.CreatedAt.Substring(5, 11) : p.CreatedAt;
                Feed.Add(new FeedRow
                {
                    Author = p.Author == "" ? "匿名" : p.Author,
                    Text = p.Text,
                    Meta = when + "   ♥ " + p.Likes + "   " + p.Comments + " 评论"
                });
            }
            _feedStatus.Text = Feed.Count == 0 ? "还没有动态" : "";
        }

        async void OnPost(object sender, RoutedEventArgs e)
        {
            string text = (_postBox.Text ?? "").Trim();
            if (text.Length == 0) return;
            _postBox.Text = "";
            _feedStatus.Text = "发布中…";
            bool ok = await ScApi.PostSendAsync(text);
            _feedStatus.Text = ok ? "" : "发布失败";
            if (ok) LoadFeedAsync();
        }

        // ── 我 ─────────────────────────────────────────────
        void RefreshMe()
        {
            var ctx = App.Context;
            string name = ctx.SelfAddr;
            _meName.Text = name == "" ? "SChat" : name;
            _meSub.Text = "已登录";
            _meInitial.Text = name == "" ? "?" : name.Substring(0, 1).ToUpperInvariant();
            _meAvatar.Background = Avatars.BrushFor(name);
        }

        async void OnCheckUpdate(object sender, RoutedEventArgs e)
        {
            var info = await Updater.CheckAsync();
            if (info == null) { _meStatus.Text = "检查更新失败"; return; }
            if (!Updater.IsNewer(info)) { _meStatus.Text = "已经是最新版本 " + Updater.AppVersionText(); return; }
            _meStatus.Text = "";
            await Updater.PromptAsync(info);
        }

        async void OnLogout(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = "退出登录",
                Content = "退出后要重新填账号密码登录。",
                PrimaryButtonText = "退出",
                SecondaryButtonText = "取消",
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            App.Context.StopIo();
            App.Context.DeleteAllData();
            Frame.Navigate(typeof(LoginPage));
            Frame.BackStack.Clear();
            App.UpdateBackButton(Frame);
        }

        // ── 底部 AppBar ────────────────────────────────────
        void OnNewChat(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(NewChatPage)); }
        void OnQr(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(QrPage)); }
        void OnSettings(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SettingsPage)); }
        void OnSearch(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(NewChatPage)); }
        void OnMe(object sender, RoutedEventArgs e) { try { _pivot.SelectedIndex = 4; } catch (Exception) { } }

        void OnRefresh(object sender, RoutedEventArgs e)
        {
            App.Context.StartIo();
            App.Context.Interrupt();
            _status.Text = Strings.Get("Refreshing");
        }
    }
}
