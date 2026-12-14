// SChat W10M — 首页（五个 Pivot：最近 / 公共频道 / 联系人 / 动态 / 我）。
//
// 数据口径照旧 SChatUwp.cs 的 ChatListPage：
//   最近   ← boot.chats / chats
//   公共频道 ← hot
//   联系人  ← boot.friends + boot.requests
//   动态   ← posts
//   我     ← boot.me
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed class ChatRow
    {
        public int ConvId;
        public int PeerId;
        public string Kind = "direct";
        public string Title = "";
        public string Preview = "";
        public string TimeText = "";
        public string Initial = "?";
        public Brush AvatarBrush;
        public int Unread;
        public bool HasUnread { get { return Unread > 0; } }
        public string UnreadText { get { return Unread > 99 ? "99+" : Unread.ToString(); } }
        public bool Pinned;
        public bool Muted;
    }

    public sealed class HotRow
    {
        public string Title = "";
        public string Subtitle = "";
    }

    public sealed class FriendRow
    {
        public int UserId;
        public string Name = "";
        public string Subtitle = "";
        public string Initial = "?";
        public Brush AvatarBrush;
    }

    public sealed class PostRow
    {
        public string Author = "";
        public string Text = "";
        public string Meta = "";
    }

    public sealed partial class MainPage : Page
    {
        public ObservableCollection<ChatRow> Chats { get; } = new ObservableCollection<ChatRow>();
        public ObservableCollection<HotRow> Hot { get; } = new ObservableCollection<HotRow>();
        public ObservableCollection<FriendRow> Friends { get; } = new ObservableCollection<FriendRow>();
        public ObservableCollection<PostRow> Posts { get; } = new ObservableCollection<PostRow>();

        private DispatcherTimer _timer;
        private bool _busy;
        private long _since;
        private bool _hotLoaded;
        private bool _postsLoaded;
        private bool _friendsLoaded;

        public MainPage()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            try
            {
                object cv = Windows.Storage.ApplicationData.Current.LocalSettings.Values["notify_cursor"];
                _since = cv == null ? 0L : Convert.ToInt64(cv);
            }
            catch { _since = 0; }
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            Diag.Log("MainPage loaded");
            if (AppState.Me != null) RenderMe();
            await LoadAll();

            if (_timer == null)
            {
                _timer = new DispatcherTimer();
                _timer.Interval = TimeSpan.FromSeconds(5);
                _timer.Tick += OnTick;
            }
            _timer.Start();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_timer != null) _timer.Stop();
        }

        private async Task LoadAll()
        {
            _chatsStatus.Text = "载入中…";
            BootData b = await ScApi.Boot(_since);
            if (b == null)
            {
                _chatsStatus.Text = "载入失败：连不上服务器";
                return;
            }
            _chatsStatus.Text = "";

            if (b.Me != null) { AppState.Me = b.Me; RenderMe(); }
            AppState.Remarks.Clear();
            foreach (var kv in b.Remarks) AppState.Remarks[kv.Key] = kv.Value;
            AppState.Blocks.Clear();
            foreach (int id in b.Blocks) AppState.Blocks.Add(id);

            foreach (Msg m in b.Messages) if (m.msg_id > _since) _since = m.msg_id;
            SaveCursor();

            RenderChats(b.Chats);
            RenderFriends(b.Friends);
            RenderRequests(b.Requests);
            if (b.Release != null) await MaybePromptUpdate(b.Release);
        }

        private void SaveCursor()
        {
            try { Windows.Storage.ApplicationData.Current.LocalSettings.Values["notify_cursor"] = _since; } catch { }
        }

        // ── 最近 ────────────────────────────────────────────
        private void RenderChats(List<ChatItem> list)
        {
            try
            {
                var sorted = new List<ChatItem>(list);
                sorted.Sort(delegate(ChatItem a, ChatItem b2)
                {
                    if (a.pinned != b2.pinned) return a.pinned ? -1 : 1;
                    return string.CompareOrdinal(b2.last_at, a.last_at);
                });

                Chats.Clear();
                int unread = 0;
                foreach (ChatItem c in sorted)
                {
                    unread += c.unread;
                    Chats.Add(new ChatRow
                    {
                        ConvId = c.conv_id,
                        PeerId = c.peer_id,
                        Kind = c.kind,
                        Title = c.title,
                        Preview = c.last_text,
                        TimeText = c.last_at.Length >= 16 ? c.last_at.Substring(5, 11) : c.last_at,
                        Initial = c.Initial(),
                        AvatarBrush = Ui.AvatarBrush(c.title),
                        Unread = c.unread,
                        Pinned = c.pinned,
                        Muted = c.muted
                    });
                }
                _recentLeft.Text = unread > 0 ? ("未读 " + unread) : "";
                _recentRight.Text = sorted.Count + " 个会话";
            }
            catch (Exception ex) { Diag.Crash("RenderChats", ex); }
        }

        private async Task ReloadChats()
        {
            string body = await ScApi.Get("chats");
            if (string.IsNullOrEmpty(body)) return;
            try
            {
                var d = Json.ParseObject(body);
                var list = new List<ChatItem>();
                foreach (object o in Json.Arr(d, "chats"))
                {
                    var cd = o as Dictionary<string, object>;
                    if (cd != null) list.Add(ChatItem.FromJson(cd));
                }
                RenderChats(list);
            }
            catch (Exception ex) { Diag.Crash("ReloadChats", ex); }
        }

        private void OnChatClick(object sender, ItemClickEventArgs e)
        {
            var row = e.ClickedItem as ChatRow;
            if (row == null) return;
            Diag.Log("CHATTAP conv=" + row.ConvId + " peer=" + row.PeerId);
            if (row.ConvId <= 0 && row.PeerId > 0)
            {
                StartAndOpen(row.PeerId, row.Title);
                return;
            }
            Nav.To(typeof(ChatPage), new ChatPageArgs
            {
                ConvId = row.ConvId,
                PeerId = row.PeerId,
                Title = row.Title,
                Kind = row.Kind
            });
        }

        private async void StartAndOpen(int peerId, string title)
        {
            bool ok = await ScApi.Start(peerId);
            if (!ok) { _chatsStatus.Text = "打开会话失败"; return; }
            await ReloadChats();
            // 找到刚建的会话再进
            foreach (ChatRow r in Chats)
            {
                if (r.PeerId == peerId && r.ConvId > 0)
                {
                    Nav.To(typeof(ChatPage), new ChatPageArgs { ConvId = r.ConvId, PeerId = peerId, Title = r.Title, Kind = r.Kind });
                    return;
                }
            }
        }

        private void OnChatHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState != Windows.UI.Input.HoldingState.Started) return;
            var fe = sender as FrameworkElement;
            var row = fe == null ? null : fe.DataContext as ChatRow;
            if (row == null || row.ConvId <= 0) return;

            var flyout = new MenuFlyout();
            var pin = new MenuFlyoutItem { Text = row.Pinned ? "取消置顶" : "置顶" };
            pin.Click += async (s, a) => { await ScApi.Pin(row.ConvId, !row.Pinned); await ReloadChats(); };
            var read = new MenuFlyoutItem { Text = "标为已读" };
            read.Click += async (s, a) => { await ScApi.Read(row.ConvId); await ReloadChats(); };
            var mute = new MenuFlyoutItem { Text = row.Muted ? "取消静音" : "静音" };
            mute.Click += async (s, a) => { await ScApi.Mute(row.ConvId, !row.Muted); await ReloadChats(); };
            var del = new MenuFlyoutItem { Text = "删除" };
            del.Click += async (s, a) => { await ScApi.DeleteChat(row.ConvId); await ReloadChats(); };
            flyout.Items.Add(pin);
            flyout.Items.Add(read);
            flyout.Items.Add(mute);
            flyout.Items.Add(del);
            flyout.ShowAt(fe);
        }

        // ── 轮询 ────────────────────────────────────────────
        private async void OnTick(object sender, object e)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                PollData p = await ScApi.Poll(_since);
                if (p != null && p.Messages.Count > 0)
                {
                    bool grew = false;
                    foreach (Msg m in p.Messages) if (m.msg_id > _since) { _since = m.msg_id; grew = true; }
                    if (grew) { SaveCursor(); await ReloadChats(); }
                }
            }
            catch (Exception ex) { Diag.Crash("MainPage.OnTick", ex); }
            finally { _busy = false; }
        }

        // ── 公共频道 ────────────────────────────────────────
        private async void OnPivotChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_pivot == null) return;
            int idx = _pivot.SelectedIndex;
            if (idx == 1 && !_hotLoaded) { _hotLoaded = true; await LoadHot(); }
            else if (idx == 2 && !_friendsLoaded) { _friendsLoaded = true; await LoadFriends(); }
            else if (idx == 3 && !_postsLoaded) { _postsLoaded = true; await LoadPosts(); }
        }

        private async Task LoadHot()
        {
            _hotStatus.Text = "载入中…";
            string body = await ScApi.Get("hot");
            _hotStatus.Text = "";
            if (string.IsNullOrEmpty(body)) { _hotStatus.Text = "载入失败"; return; }
            try
            {
                var d = Json.ParseObject(body);
                var arr = Json.Arr(d, "hot");
                if (arr.Count == 0) arr = Json.Arr(d, "posts");
                Hot.Clear();
                foreach (object o in arr)
                {
                    var hd = o as Dictionary<string, object>;
                    if (hd == null) continue;
                    var h = HotItem.FromJson(hd);
                    Hot.Add(new HotRow
                    {
                        Title = h.title != "" ? h.title : ("话题 " + h.id),
                        Subtitle = (h.subtitle != "" ? h.subtitle : "匿名") + "   ·   ★ " + h.heat
                    });
                }
                if (Hot.Count == 0) _hotStatus.Text = "还没有热门帖子";
            }
            catch (Exception ex) { Diag.Crash("LoadHot", ex); _hotStatus.Text = "解析失败"; }
        }

        // ── 联系人 ──────────────────────────────────────────
        private async Task LoadFriends()
        {
            _peopleStatus.Text = "载入中…";
            string body = await ScApi.Get("friends");
            _peopleStatus.Text = "";
            if (string.IsNullOrEmpty(body)) { _peopleStatus.Text = "载入失败"; return; }
            try
            {
                var d = Json.ParseObject(body);
                var list = new List<Friend>();
                foreach (object o in Json.Arr(d, "friends"))
                {
                    var fd = o as Dictionary<string, object>;
                    if (fd != null) list.Add(Friend.FromJson(fd));
                }
                RenderFriends(list);
            }
            catch (Exception ex) { Diag.Crash("LoadFriends", ex); }
        }

        private void RenderFriends(List<Friend> list)
        {
            Friends.Clear();
            foreach (Friend f in list)
            {
                string name = f.DisplayName();
                Friends.Add(new FriendRow
                {
                    UserId = f.user_id,
                    Name = name,
                    Subtitle = f.username != "" ? ("@" + f.username) : "",
                    Initial = f.Initial(),
                    AvatarBrush = Ui.AvatarBrush(name)
                });
            }
            if (Friends.Count == 0) _peopleStatus.Text = "还没有好友";
        }

        private void RenderRequests(List<FriendRequest> list)
        {
            _requestHost.Children.Clear();
            if (list == null || list.Count == 0) return;
            foreach (FriendRequest r in list)
            {
                var panel = new Grid { Margin = new Thickness(0, 6, 0, 6) };
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var who = new StackPanel();
                who.Children.Add(new TextBlock { Text = r.from_name != "" ? r.from_name : ("用户 " + r.from_id), FontSize = 20, Foreground = (Brush)Application.Current.Resources["TextBrush"] });
                if (!string.IsNullOrEmpty(r.note))
                    who.Children.Add(new TextBlock { Text = r.note, FontSize = 15, Foreground = (Brush)Application.Current.Resources["DimBrush"], TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(who);

                int rid = r.id;
                var ok = new Button { Content = "接受", Margin = new Thickness(8, 0, 0, 0), MinWidth = 0 };
                ok.Click += async (s, a) => { await ScApi.Accept(rid); await RefreshAll(); };
                Grid.SetColumn(ok, 1);
                panel.Children.Add(ok);

                var no = new Button { Content = "拒绝", Margin = new Thickness(8, 0, 0, 0), MinWidth = 0 };
                no.Click += async (s, a) => { await ScApi.Decline(rid); await RefreshAll(); };
                Grid.SetColumn(no, 2);
                panel.Children.Add(no);

                _requestHost.Children.Add(panel);
            }
        }

        private async Task RefreshAll()
        {
            BootData b = await ScApi.Boot(_since);
            if (b == null) return;
            RenderFriends(b.Friends);
            RenderRequests(b.Requests);
            await ReloadChats();
        }

        private void OnFriendClick(object sender, ItemClickEventArgs e)
        {
            var row = e.ClickedItem as FriendRow;
            if (row == null) return;
            // 已有会话就直接进；没有就 start 建一个
            foreach (ChatRow r in Chats)
            {
                if (r.PeerId == row.UserId && r.ConvId > 0)
                {
                    Nav.To(typeof(ChatPage), new ChatPageArgs { ConvId = r.ConvId, PeerId = row.UserId, Title = r.Title, Kind = r.Kind });
                    return;
                }
            }
            StartAndOpen(row.UserId, row.Name);
        }

        // ── 动态 ────────────────────────────────────────────
        private async Task LoadPosts()
        {
            _feedStatus.Text = "载入中…";
            string body = await ScApi.Get("posts");
            _feedStatus.Text = "";
            if (string.IsNullOrEmpty(body)) { _feedStatus.Text = "载入失败"; return; }
            try
            {
                var d = Json.ParseObject(body);
                Posts.Clear();
                foreach (object o in Json.Arr(d, "posts"))
                {
                    var pd = o as Dictionary<string, object>;
                    if (pd == null) continue;
                    var p = Post.FromJson(pd);
                    Posts.Add(new PostRow
                    {
                        Author = p.author,
                        Text = p.text,
                        Meta = "👍 " + p.likes + "   💬 " + p.comments + "   " + (p.created_at.Length >= 16 ? p.created_at.Substring(5, 11) : p.created_at)
                    });
                }
                if (Posts.Count == 0) _feedStatus.Text = "还没有动态";
            }
            catch (Exception ex) { Diag.Crash("LoadPosts", ex); _feedStatus.Text = "解析失败"; }
        }

        private async void OnPost(object sender, RoutedEventArgs e)
        {
            string text = (_postBox.Text ?? "").Trim();
            if (text.Length == 0) return;
            bool ok = await ScApi.SimplePost("post", new Dictionary<string, object> { { "text", text }, { "image", "" } });
            if (ok) { _postBox.Text = ""; await LoadPosts(); }
            else _feedStatus.Text = "发布失败";
        }

        // ── 我 ──────────────────────────────────────────────
        private void RenderMe()
        {
            User me = AppState.Me;
            if (me == null) return;
            string name = me.username != "" ? me.username : ("用户 " + me.id);
            _meName.Text = name;
            _meInitial.Text = name.Substring(0, 1).ToUpperInvariant();
            _meAvatar.Background = Ui.AvatarBrush(name);
            _meSub.Text = "ID " + me.id;
        }

        private async void OnCheckUpdate(object sender, RoutedEventArgs e)
        {
            _meStatus.Text = "检查更新中…";
            UpdateInfo u = await ScApi.Version();
            if (u == null) { _meStatus.Text = "检查更新失败"; return; }
            _meStatus.Text = "";
            await MaybePromptUpdate(u, true);
        }

        private static int LocalCode
        {
            get
            {
                try
                {
                    var v = Windows.ApplicationModel.Package.Current.Id.Version;
                    return v.Major * 10000 + v.Minor * 100 + v.Build;
                }
                catch { return 0; }
            }
        }

        private async Task MaybePromptUpdate(UpdateInfo u, bool manual = false)
        {
            if (u == null || string.IsNullOrEmpty(u.url)) return;
            if (u.code <= LocalCode) { if (manual) _meStatus.Text = "已经是最新版本"; return; }
            if (!manual && u.code == AppState.SkippedUpdateCode) return;

            string notes = (u.notes ?? "").Trim();
            if (notes.Length > 120) notes = notes.Substring(0, 120) + "…";
            string text = "新版本：" + u.name + "（当前 " + LocalCode + "）\n" + notes + "\n\n确定=应用内更新，取消=浏览器下载";
            var d = new ContentDialog
            {
                Title = "发现新版本",
                Content = text,
                PrimaryButtonText = "更新",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            try
            {
                ContentDialogResult r = await d.ShowAsync();
                if (r != ContentDialogResult.Primary)
                {
                    AppState.SkippedUpdateCode = u.code;
                }
                else
                {
                    // 应用内更新：下载 appx 到 LocalFolder，再用 PackageManager 装。
                    await DownloadAndInstall(u);
                }
            }
            catch { }
        }

        private async Task DownloadAndInstall(UpdateInfo u)
        {
            try
            {
                string url = u.url;
                if (url.StartsWith("/")) url = ScApi.Base + url;
                if (url.IndexOf("sharecode=", StringComparison.OrdinalIgnoreCase) < 0)
                    url += (url.IndexOf('?') >= 0 ? "&" : "?") + "sharecode=" + ScApi.ShareCode;

                _meStatus.Text = "正在下载更新…";
                var http = new System.Net.Http.HttpClient();
                byte[] bytes = await http.GetByteArrayAsync(new Uri(url));
                var file = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFileAsync(
                    "SChatUpdate.appx", Windows.Storage.CreationCollisionOption.ReplaceExisting);
                await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
                _meStatus.Text = "下载完成，正在安装…";

                var pm = new Windows.Management.Deployment.PackageManager();
                var op = pm.AddPackageAsync(new Uri(file.Path), null,
                    Windows.Management.Deployment.DeploymentOptions.ForceApplicationShutdown);
                await op;
                _meStatus.Text = "更新完成";
            }
            catch (Exception ex)
            {
                Diag.Crash("DownloadAndInstall", ex);
                _meStatus.Text = "更新失败：" + ex.Message;
            }
        }

        private void OnLogout(object sender, RoutedEventArgs e)
        {
            AppState.Logout();
            Nav.Reset(typeof(LoginPage));
        }
    }

    /// <summary>ChatPage 的导航参数。</summary>
    public class ChatPageArgs
    {
        public int ConvId;
        public int PeerId;
        public string Title = "";
        public string Kind = "direct";
    }
}
