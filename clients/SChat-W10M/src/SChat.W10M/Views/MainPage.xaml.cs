// SChat W10M — 主页：五页 Pivot（最近 / 公共频道 / 联系人 / 动态 / 我）+ 底部应用栏。
// 数据全部走 DcContext（SChat.Core，DeltaChat 那套形状的适配层）。
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
    public sealed class ChatRowVm
    {
        public uint ChatId;
        public string Title = "";
        public string Preview = "";
        public string TimeText = "";
        public string Initial = "?";
        public string UnreadText = "";
        public Brush AvatarBrush;
        public bool HasUnread { get { return UnreadText != ""; } }
    }

    public sealed class PeopleVm
    {
        public uint Id;
        public string Name = "";
        public string Subtitle = "";
        public string Initial = "?";
        public Brush AvatarBrush;
    }

    public sealed class FeedVm
    {
        public int Id;
        public string Author = "";
        public string Text = "";
        public string Meta = "";
        public string LikeText = "";
        public string ReplyText = "";
    }

    public sealed partial class MainPage : Page
    {
        public ObservableCollection<ChatRowVm> Chats { get; } = new ObservableCollection<ChatRowVm>();
        public ObservableCollection<PeopleVm> People { get; } = new ObservableCollection<PeopleVm>();
        public ObservableCollection<FeedVm> Feed { get; } = new ObservableCollection<FeedVm>();

        DispatcherTimer _refresh;
        bool _peopleLoaded, _feedLoaded;

        public MainPage() { InitializeComponent(); }

        DispatcherTimer _bootTimer;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            try
            {
                App.ForegroundChatId = 0;
                Session.Event += OnEvent;
                ReloadChats();
                RefreshMe();
            }
            catch (Exception ex) { App.LogCrash("MainPage.OnNavigatedTo", ex); _status.Text = ex.Message; }
            _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _refresh.Tick += (s, a) => ReloadChats();
            _refresh.Start();
            // 更新检查延后 1.5 秒：先把首页画出来，再去问版本
            _bootTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _bootTimer.Tick += (s, a) => { _bootTimer.Stop(); Updater.CheckAndPromptAsync(); };
            _bootTimer.Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Session.Event -= OnEvent;
            if (_refresh != null) _refresh.Stop();
            if (_bootTimer != null) { _bootTimer.Stop(); _bootTimer = null; }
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
                case DcEventId.ChatModified:
                case DcEventId.ChatDeleted:
                case DcEventId.ChatlistChanged:
                case DcEventId.ChatlistItemChanged:
                    ReloadChats();
                    break;
                case DcEventId.ContactsChanged:
                    ReloadChats();
                    if (_peopleLoaded) LoadPeople();
                    break;
                case DcEventId.Error:
                case DcEventId.Warning:
                    _status.Text = ev.Text ?? "";
                    break;
            }
        }

        static string ShortTime(DateTime t)
        {
            if (t == DateTime.MinValue) return "";
            DateTime now = DateTime.Now;
            if (t.Date == now.Date) return t.ToString("HH:mm");
            if (t.Year == now.Year) return t.ToString("MM-dd");
            return t.ToString("yyyy-MM-dd");
        }

        // ── 最近 ────────────────────────────────────────────
        string _chatSig = "";

        void ReloadChats()
        {
            var ctx = App.Context;
            List<ChatlistItem> items = ctx.GetChatlist(false, null);

            var rows = new List<ChatRowVm>();
            var sig = new System.Text.StringBuilder();
            int unread = 0;
            foreach (ChatlistItem it in items)
            {
                // 不是好友的单聊不列出来（群聊照列）
                if (!it.Chat.IsGroup)
                {
                    uint peer = 0;
                    foreach (uint mid in it.Chat.Members) if (mid != ContactId.Self) { peer = mid; break; }
                    if (peer != 0 && !ctx.IsFriend(peer)) continue;
                }
                unread += it.FreshCount;
                Msg m = it.LastMsg;
                string title = ctx.GetChatName(it.ChatId);
                string preview = "";
                DateTime when = it.Chat.Created;
                if (m != null)
                {
                    preview = m.Text ?? "";
                    if (preview == "") preview = m.HasFile ? "[附件]" : "";
                    when = m.Timestamp;
                }
                int n = it.FreshCount;
                string unreadText = n > 0 ? (n > 99 ? "99+" : n.ToString()) : "";
                sig.Append(it.ChatId).Append(':').Append(title).Append(':').Append(preview)
                   .Append(':').Append(ShortTime(when)).Append(':').Append(unreadText).Append(';');
                rows.Add(new ChatRowVm
                {
                    ChatId = it.ChatId,
                    Title = title,
                    Preview = preview,
                    TimeText = ShortTime(when),
                    Initial = Avatars.InitialOf(title),
                    AvatarBrush = Avatars.BrushFor(title),
                    UnreadText = unreadText
                });
            }
            // 内容没变就不重建列表（30 秒定时器不白闪一次）
            if (sig.ToString() != _chatSig)
            {
                _chatSig = sig.ToString();
                Chats.Clear();
                foreach (ChatRowVm r in rows) Chats.Add(r);
            }
            _recentLine.Text = rows.Count == 0 ? "" : (unread > 0 ? (unread + " 条未读 · ") : "") + rows.Count + " 个会话";
            _chatsStatus.Text = rows.Count == 0 ? "还没有会话" : "";
            Tiles.UpdateBadge();
        }

        void OnChatClick(object sender, ItemClickEventArgs e)
        {
            var row = e.ClickedItem as ChatRowVm;
            if (row != null) Frame.Navigate(typeof(ChatPage), row.ChatId);
        }

        void OnChatHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState != HoldingState.Started) return;
            var el = sender as FrameworkElement;
            var row = el == null ? null : el.DataContext as ChatRowVm;
            if (row == null) return;
            var ctx = App.Context;
            var chat = ctx.GetChat(row.ChatId);
            if (chat == null) return;
            var menu = new MenuFlyout();
            menu.Items.Add(MenuItem(chat.Visibility == ChatVisibility.Pinned ? "取消置顶" : "置顶",
                () => { ctx.SetChatVisibility(chat.Id, chat.Visibility == ChatVisibility.Pinned ? ChatVisibility.Normal : ChatVisibility.Pinned); ReloadChats(); }));
            menu.Items.Add(MenuItem(chat.IsMuted ? "取消静音" : "静音",
                () => { ctx.SetChatMuted(chat.Id, !chat.IsMuted); ReloadChats(); }));
            menu.Items.Add(MenuItem("删除会话", () => { ctx.DeleteChat(chat.Id); ReloadChats(); }));
            menu.ShowAt(el);
        }

        static MenuFlyoutItem MenuItem(string text, Action action)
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
                case 1: if (!_peopleLoaded) LoadPeople(); break;
                case 2: if (!_feedLoaded) LoadFeedAsync(); break;
                case 3: RefreshMe(); break;
            }
        }

        async void LoadPeople()
        {
            _peopleLoaded = true;
            var ctx = App.Context;
            People.Clear();
            foreach (uint id in ctx.GetContacts(null))
            {
                Contact c = ctx.GetContact(id);
                if (c == null) continue;
                string name = c.DisplayName;
                People.Add(new PeopleVm
                {
                    Id = id,
                    Name = name,
                    Subtitle = c.Addr,
                    Initial = Avatars.InitialOf(name),
                    AvatarBrush = Avatars.BrushFor(name)
                });
            }
            _peopleStatus.Text = People.Count == 0 ? "还没有好友" : "";
            try
            {
                var reqs = await ScApi.RequestsAsync();
                _reqBtn.Visibility = reqs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                _reqText.Text = reqs.Count + " 条好友申请";
            }
            catch (Exception) { }
        }

        void OnRequests(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(RequestsPage)); }

        void OnAddFriend(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(NewChatPage), "add"); }

        void OnFriendClick(object sender, ItemClickEventArgs e)
        {
            var row = e.ClickedItem as PeopleVm;
            if (row == null) return;
            OpenChatWith(row.Id);
        }

        // 最简单的点击：有会话就进；没有就 start 建一个再进。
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
                Feed.Add(new FeedVm
                {
                    Id = p.Id,
                    Author = string.IsNullOrEmpty(p.Author) ? "匿名" : p.Author,
                    Text = p.Text,
                    Meta = ShortTime(ParseTime(p.CreatedAt)),
                    LikeText = (p.Liked ? "♥ 已赞 " : "♡ 赞 ") + p.Likes,
                    ReplyText = "💬 回复 " + p.Comments
                });
            }
            _feedStatus.Text = Feed.Count == 0 ? "还没有动态" : "";
        }

        static DateTime ParseTime(string s)
        {
            DateTime dt;
            if (!string.IsNullOrEmpty(s) && DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm:ss",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out dt)) return dt;
            return DateTime.MinValue;
        }

        static int TagInt(object tag)
        {
            if (tag is int) return (int)tag;
            int v;
            return int.TryParse(Convert.ToString(tag), out v) ? v : 0;
        }

        async void OnLikePost(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null) return;
            int id = TagInt(btn.Tag);
            if (id <= 0) return;
            btn.IsEnabled = false;
            bool ok = await ScApi.LikeAsync(id);
            if (!ok) _feedStatus.Text = "点赞失败";
            LoadFeedAsync();
        }

        void OnOpenPost(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null) return;
            int id = TagInt(btn.Tag);
            if (id > 0) Frame.Navigate(typeof(CommentsPage), id);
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
            string name = App.Context.SelfAddr;
            _meName.Text = string.IsNullOrEmpty(name) ? "SChat" : name;
            _meSub.Text = "SChat 账号";
            _meVer.Text = "UWP " + Updater.AppVersionText();
            _meInitial.Text = string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1).ToUpperInvariant();
            _meAvatar.Background = Avatars.MeBrush;   // 我页固定 WP 天蓝（别人用 12 色盘）
        }

        async void OnCheckUpdate(object sender, RoutedEventArgs e)
        {
            _meStatus.Text = "检查更新…";
            var info = await Updater.CheckAsync();
            if (info == null) { _meStatus.Text = "检查更新失败"; return; }
            if (!Updater.IsNewer(info)) { _meStatus.Text = "已经是最新版本 " + Updater.AppVersionText(); return; }
            _meStatus.Text = "";
            await Updater.PromptAsync(info);
        }

        void OnAbout(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(AboutPage)); }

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

        // ── 底部应用栏 ─────────────────────────────────────
        void OnNewChat(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(NewChatPage)); }
        void OnSearch(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(NewChatPage)); }
        void OnSettings(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SettingsPage)); }
        void OnMe(object sender, RoutedEventArgs e) { try { _pivot.SelectedIndex = 3; } catch (Exception) { } }
    }
}
