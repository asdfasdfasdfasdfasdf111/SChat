using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Phone.Controls;

namespace SChat
{
    // ============================================================
    // 联系人四页 V2：新建聊天 / 建群 / 搜索 / 好友申请
    //
    // 安卓基准（逐函数对应，注释里标了安卓函数名）：
    //   NewChatPageV2     ← feature/contacts/NewChatScreen.kt
    //                       NewChatScreen / PersonRow / FoundRow / GroupRow
    //   CreateGroupPageV2 ← 同一 feature/contacts 的「新建群聊」（截图 docs/screens/20-create-group.png）
    //   SearchPageV2      ← feature/chats/SearchScreen.kt
    //                       SearchScreen / SearchHeader
    //   RequestsPageV2    ← feature/contacts/RequestsScreen.kt
    //
    // 硬性约定（Metro-API.md，违反会退回）：
    //   1. 构件只来自 Metro.*；原生 Button / TextBox / CheckBox / Pivot 可用，
    //      但不许用 StackPanel 手拼一个「看起来像」的控件；
    //   2. 字号 / 间距只用 Metro.* 常量；安卓源码里的 dp 一律经 ContactPagesKit.Dp()
    //      换算成 WP8.1 逻辑像素（360dp ↔ 480，×4/3），正文里不留裸尺寸数字；
    //   3. 列表渲染一律 Ui.Swap(host, build) 原子替换，绝不 Children.Clear() 后逐条加；
    //   4. 每次渲染都 new 控件，不复用实例（复用会抛
    //      "Element is already the child of another element"）；
    //   5. 根容器顶部留 20px 让开状态栏，否则大标题被状态栏裁掉；
    //   6. 导航一律 Nav.To(...) / Nav.Back()。
    // ============================================================

    /// <summary>
    /// 四页共用的小工具。
    ///
    /// 这里只做「布局」与「尺寸换算」：StackPanel / Grid / TextBlock 都是原生控件，
    /// 不模仿任何 Metro 构件（契约第 1 条：需要新构件就往 Metro.cs 里加，页面里不现场拼）。
    /// 所有 Metro 契约里没有的尺寸都在这里具名，页面正文因此不出现裸数字。
    /// </summary>
    internal static class ContactPagesKit
    {
        /// <summary>契约第 5 条：根容器顶部留 20px 让开状态栏。</summary>
        public const double StatusBarInset = 20;

        /// <summary>
        /// 安卓 dp → WP8.1 逻辑像素。Metro-API.md：安卓 360dp ↔ WP8.1 逻辑宽 480，系数 ×4/3。
        /// 页面里每个尺寸都能经这里追回到安卓源码里的某个 dp 值。
        /// </summary>
        public static double Dp(double dp) { return dp * 4.0 / 3.0; }

        // ---- 头像边长：逐个对应安卓源码里的 Avatar(...) 调用 ----
        /// <summary>NewChatScreen.kt:200 PersonRow → Avatar(contact, 40.dp)</summary>
        public static readonly double AvatarPerson = Dp(40);
        /// <summary>NewChatScreen.kt:249 FoundRow → Avatar(contact, 40.dp)</summary>
        public static readonly double AvatarFound = Dp(40);
        /// <summary>NewChatScreen.kt:277 GroupRow → ChatAvatar(chat, 44.dp)</summary>
        public static readonly double AvatarGroup = Dp(44);
        /// <summary>RequestsScreen.kt:44 → Avatar(request.contact, 44.dp)</summary>
        public static readonly double AvatarRequest = Dp(44);
        /// <summary>SearchScreen.kt:116 → Avatar(contact, 38.dp)</summary>
        public static readonly double AvatarSearch = Dp(38);

        /// <summary>NewChatScreen.kt:111 好友申请入口的「+」方块 30.dp。</summary>
        public static readonly double EntryTile = Dp(30);

        /// <summary>FoundRow 里「加好友」按钮的宽度：安卓 MetroButton 是内容宽度，WP 端给个固定宽。</summary>
        public static readonly double AddButtonWidth = Dp(96);

        /// <summary>NewChatScreen.kt:91 搜人前的 debounce（安卓 delay(280)）。</summary>
        public static readonly TimeSpan FindDelay = TimeSpan.FromMilliseconds(280);

        /// <summary>SearchScreen.kt:74 服务端搜消息前的 debounce（安卓 delay(300)）。</summary>
        public static readonly TimeSpan RemoteSearchDelay = TimeSpan.FromMilliseconds(300);

        /// <summary>SearchScreen.kt:67 只有两个字以上才去问服务器（remoteQuery.length &lt; 2 直接跳过）。</summary>
        public const int RemoteMinLength = 2;

        /// <summary>SearchScreen.kt:189 命中正文截断到 80 字（body.length &gt; 80）。</summary>
        public const int HitSnippetLength = 80;

        /// <summary>
        /// 页面骨架：三行网格 —— 0 固定头部（返回 / 大标题 / 输入框 / 状态），
        /// 1 可滚动列表宿主（Ui.Swap 的目标），2 固定底部（按钮 / 提示）。
        /// 对应安卓 SubPage(overline, title) { ... } 的 Column 结构。
        /// </summary>
        public static Grid Root(out StackPanel head, out StackPanel listHost, out StackPanel footer)
        {
            var root = new Grid { Margin = new Thickness(0, StatusBarInset, 0, 0) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            head = new StackPanel { Margin = new Thickness(Metro.PageMargin, 0, Metro.PageMargin, 0) };
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            listHost = new StackPanel();
            var scroll = new ScrollViewer
            {
                Content = listHost,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            footer = new StackPanel { Margin = new Thickness(Metro.PageMargin, 0, Metro.PageMargin, 0) };
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            return root;
        }

        /// <summary>返回行：安卓 SubPage 左上角的「← overline」。用 ListRow 承载（内部是原生 Button）。</summary>
        public static Button BackRow(string overline)
        {
            return Metro.ListRow("← 返回", overline, () => Nav.Back());
        }

        /// <summary>大标题：对应安卓 SubPage 的 Text(title, 52sp, fontFamily = MetroLight)。</summary>
        public static TextBlock Title(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = Metro.TitleXl,
                Foreground = Metro.Fg,
                FontFamily = new FontFamily("Segoe UI Light"),
                Margin = new Thickness(0, 0, 0, Metro.Gap)
            };
        }

        /// <summary>分组标题：对应安卓 SearchHeader(label, count) 里那个 15sp 的标签。</summary>
        public static TextBlock SectionLabel(string text)
        {
            var label = Metro.Overline(text);
            label.Margin = new Thickness(0, Metro.Gap, 0, 0);
            return label;
        }

        /// <summary>说明文字：对应安卓 Hint(text)。</summary>
        public static TextBlock Hint(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = Metro.Micro,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap)
            };
        }

        /// <summary>状态行（搜索中 / 失败原因）。空字符串时高度归零，不占位、不跳动。</summary>
        public static TextBlock StatusLine()
        {
            return new TextBlock
            {
                Text = "",
                FontSize = Metro.Micro,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 0)
            };
        }

        /// <summary>整行可点的方块图标（安卓 Box.size().background(accent)）：好友申请入口的「+」。</summary>
        public static Border AccentTile(string glyph, double size)
        {
            return new Border
            {
                Width = size,
                Height = size,
                Background = Metro.Accent,
                Child = new TextBlock
                {
                    Text = glyph,
                    FontSize = Metro.Body,
                    Foreground = Metro.Fg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }

        /// <summary>行尾箭头（安卓 Text("›")）。</summary>
        public static TextBlock Chevron()
        {
            return new TextBlock
            {
                Text = "›",
                FontSize = Metro.Body,
                Foreground = Metro.Dim,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// <summary>把一段字符串截到 n 个字符，超出补省略号（对应安卓 take(n) + "…"）。</summary>
        public static string Snippet(string text, int n)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Length <= n ? text : text.Substring(0, n) + "…";
        }
    }

    // ============================================================
    // 一、新建聊天
    // 安卓：feature/contacts/NewChatScreen.kt → NewChatScreen / PersonRow / FoundRow / GroupRow
    //
    // 安卓是 SubPage + 搜索框 + 好友申请入口 + MetroPivot(联系人 / 群聊)。
    // WP8.1 侧合成一条纵向列表：搜索为空时按「联系人 / 群聊」分区列，
    // 搜索非空时先列服务端搜到的人（带「加好友」），再列本地命中的人和群。
    // 「新建群聊」入口固定在底部，不随列表滚走。
    // ============================================================
    public class NewChatPageV2 : PhoneApplicationPage
    {
        private readonly StackPanel _listHost;
        private readonly StackPanel _entryHost = new StackPanel();   // 好友申请入口宿主（数据到了才填）
        private readonly TextBlock _status;
        private readonly Metro.TextBoxField _search;

        private readonly List<Friend> _contacts = new List<Friend>();
        private readonly List<ChatItem> _groups = new List<ChatItem>();
        private readonly List<FoundUser> _found = new List<FoundUser>();

        private int _requestCount;
        private bool _contactsArrived;
        private bool _searching;
        private bool _loaded;
        private string _query = "";
        private DispatcherTimer _findTimer;

        public NewChatPageV2()
        {
            Background = Metro.Bg;

            StackPanel head; StackPanel list; StackPanel footer;
            var root = ContactPagesKit.Root(out head, out list, out footer);
            _listHost = list;

            // ---- 页头：返回 + 大标题（安卓 SubPage("联系人", "新消息")）----
            head.Children.Add(ContactPagesKit.BackRow("联系人"));
            head.Children.Add(ContactPagesKit.Title("新消息"));

            // ---- 搜索框：安卓 MetroField(placeholder = "搜索联系人和群聊") ----
            _search = Metro.TextBox_("搜索联系人和群聊");
            head.Children.Add(_search.Root);
            _search.Text.TextChanged += (s, e) => OnQueryChanged();

            // ---- 状态行（搜索中 / 载入失败）----
            _status = ContactPagesKit.StatusLine();
            head.Children.Add(_status);

            // ---- 好友申请入口：安卓 store.requests 非空时显示「N 条好友申请」----
            head.Children.Add(_entryHost);

            // ---- 底部：「新建群聊」入口（安卓 MetroButton("新建群聊", filled = true)）----
            var newGroup = Metro.Button("新建群聊", () => Nav.To(new CreateGroupPageV2()));
            newGroup.Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap);
            footer.Children.Add(newGroup);

            Content = root;

            RenderList();          // 首帧先画加载态，别让用户看空白
            Loaded += (s, e) => { if (!_loaded) { _loaded = true; Reload(); } };
        }

        /// <summary>安卓 SubPage 的 onBack：WP8.1 侧接管硬件返回键（否则默认行为是退出 App）。</summary>
        protected override void OnBackKeyPress(CancelEventArgs e)
        {
            e.Cancel = true;
            Nav.Back();
        }

        // ------------------------------------------------------------
        // 数据：对应安卓的 store.ensureContacts() + store.requests + store.chats
        // ------------------------------------------------------------

        /// <summary>安卓 NewChatScreen 的 LaunchedEffect(Unit) { store.ensureContacts() }。</summary>
        private void Reload()
        {
            Api.Action("friends", body =>
            {
                var list = ParseFriends(body, "friends");
                Dispatcher.BeginInvoke(() =>
                {
                    _contacts.Clear();
                    _contacts.AddRange(list);
                    _contactsArrived = true;
                    _status.Text = "";
                    RenderList();
                });
            }, err => Dispatcher.BeginInvoke(() =>
            {
                _contactsArrived = true;
                _status.Text = "联系人载入失败：" + err;
                RenderList();
            }));

            // 群聊：安卓 store.chats.filter { it.isGroup }
            Api.Action("chats", body =>
            {
                var list = new List<ChatItem>();
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "chats"))
                    {
                        var c = o as Dictionary<string, object>;
                        if (c == null) continue;
                        var item = ChatItem.FromJson(c);
                        if (item.kind == "group" || item.kind == "channel") list.Add(item);
                    }
                }
                catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    _groups.Clear();
                    _groups.AddRange(list);
                    RenderList();
                });
            }, null);

            // 好友申请条数：安卓 store.requests.size
            Api.Action("requests", body =>
            {
                int n = 0;
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "requests");
                    if (arr.Count == 0) arr = Json.Arr(d, "pending");
                    n = arr.Count;
                }
                catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    _requestCount = n;
                    RenderEntry();
                });
            }, null);
        }

        /// <summary>解析 action=friends / action=users 的返回（两个版本键名不同，做兼容）。</summary>
        private static List<Friend> ParseFriends(string body, string primaryKey)
        {
            var list = new List<Friend>();
            try
            {
                var d = Json.ParseObject(body);
                var arr = Json.Arr(d, primaryKey);
                if (arr.Count == 0) arr = Json.Arr(d, "users");
                foreach (var o in arr)
                {
                    var c = o as Dictionary<string, object>;
                    if (c != null) list.Add(Friend.FromJson(c));
                }
            }
            catch { }
            return list;
        }

        /// <summary>好友申请入口：对应安卓 NewChatScreen.kt:103-124 那个「+ / N 条好友申请 / ›」行。</summary>
        private void RenderEntry()
        {
            Ui.Swap(_entryHost, host =>
            {
                if (_requestCount <= 0) return;   // 安卓：store.requests.isNotEmpty() 才显示
                var row = Metro.ListRow(
                    _requestCount + " 条好友申请",
                    null,
                    () => Nav.To(new RequestsPageV2()),
                    ContactPagesKit.Chevron(),
                    ContactPagesKit.AccentTile("+", ContactPagesKit.EntryTile));
                host.Children.Add(row);
            });
        }

        // ------------------------------------------------------------
        // 搜索：对应安卓 NewChatScreen 的 query / found / LaunchedEffect(query)
        // ------------------------------------------------------------

        /// <summary>
        /// 输入变化：先按本地过滤立刻出结果（安卓 people / groups 的 remember(query)），
        /// 再等一拍（安卓 delay(280)）去服务端搜人，免得一个字一个字敲就发一串请求。
        /// </summary>
        private void OnQueryChanged()
        {
            _query = _search.Value.Trim();

            if (_findTimer == null)
            {
                _findTimer = new DispatcherTimer { Interval = ContactPagesKit.FindDelay };
                _findTimer.Tick += (s, e) => { _findTimer.Stop(); DoFind(); };
            }
            _findTimer.Stop();

            if (_query.Length == 0)
            {
                _found.Clear();
                _searching = false;
                _status.Text = "";
                RenderList();
                return;
            }

            RenderList();          // 本地命中先上屏
            _searching = true;
            _findTimer.Start();    // 再等一拍问服务器
        }

        /// <summary>安卓 LaunchedEffect(query) { delay(280); found = ChatApi.find(query) }（action=find）。</summary>
        private void DoFind()
        {
            string q = _query;
            if (q.Length == 0) return;

            Api.Action("find&q=" + Uri.EscapeDataString(q), body =>
            {
                var list = new List<FoundUser>();
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "users");
                    if (arr.Count == 0) arr = Json.Arr(d, "found");
                    foreach (var o in arr)
                    {
                        var c = o as Dictionary<string, object>;
                        if (c != null) list.Add(FoundUser.From(c));
                    }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    if (_query != q) return;   // 回来晚了：用户已经改了关键字，丢掉这份结果
                    _found.Clear();
                    _found.AddRange(list);
                    _searching = false;
                    _status.Text = "";
                    RenderList();
                });
            }, err => Dispatcher.BeginInvoke(() =>
            {
                if (_query != q) return;
                _searching = false;
                _status.Text = "搜索失败：" + err;
                RenderList();
            }));
        }

        // ------------------------------------------------------------
        // 渲染：整块原子替换（Ui.Swap），每次 new 控件
        // ------------------------------------------------------------

        private void RenderList()
        {
            Ui.Swap(_listHost, host =>
            {
                // 首屏还没拿到联系人：进度条（安卓没有骨架屏，这里用原生 ProgressBar）
                if (!_contactsArrived)
                {
                    host.Children.Add(Metro.ProgressRing());
                    return;
                }

                if (_query.Length == 0)
                {
                    RenderBrowse(host);
                    return;
                }

                RenderHits(host);
            });
        }

        /// <summary>搜索为空时：联系人 + 群聊两个分区（安卓 MetroPivot 的两个 tab 合到一列里）。</summary>
        private void RenderBrowse(StackPanel host)
        {
            if (_contacts.Count > 0)
            {
                host.Children.Add(ContactPagesKit.SectionLabel("联系人 · " + _contacts.Count));
                for (int i = 0; i < _contacts.Count; i++)
                {
                    var f = _contacts[i];
                    host.Children.Add(PersonRow(f));
                }
            }

            if (_groups.Count > 0)
            {
                host.Children.Add(ContactPagesKit.SectionLabel("群聊 · " + _groups.Count));
                for (int i = 0; i < _groups.Count; i++) host.Children.Add(GroupRow(_groups[i]));
            }

            if (_contacts.Count == 0 && _groups.Count == 0)
                host.Children.Add(ContactPagesKit.Hint("还没有联系人。用上面的搜索框找人，或到「联系人」页刷新。"));

            host.Children.Add(Metro.BottomInset());
        }

        /// <summary>搜索非空时：服务端搜到的人 → 本地命中的人 → 命中的群（安卓三段并列）。</summary>
        private void RenderHits(StackPanel host)
        {
            bool any = false;

            if (_found.Count > 0)
            {
                host.Children.Add(ContactPagesKit.SectionLabel("找到的人 · " + _found.Count));
                for (int i = 0; i < _found.Count; i++) host.Children.Add(FoundRow(_found[i]));
                any = true;
            }

            // 本地命中的人：名字或用户名包含关键字（安卓 it.name.contains(query, true)）
            var people = new List<Friend>();
            for (int i = 0; i < _contacts.Count; i++)
            {
                var f = _contacts[i];
                if (Contains(f.DisplayName(), _query) || Contains(f.username, _query) || Contains(f.bio, _query))
                    people.Add(f);
            }
            if (people.Count > 0)
            {
                host.Children.Add(ContactPagesKit.SectionLabel("联系人 · " + people.Count));
                for (int i = 0; i < people.Count; i++) host.Children.Add(PersonRow(people[i]));
                any = true;
            }

            // 命中的群（安卓 it.title.contains(query, true)）
            var groups = new List<ChatItem>();
            for (int i = 0; i < _groups.Count; i++)
            {
                if (Contains(_groups[i].title, _query)) groups.Add(_groups[i]);
            }
            if (groups.Count > 0)
            {
                host.Children.Add(ContactPagesKit.SectionLabel("群聊 · " + groups.Count));
                for (int i = 0; i < groups.Count; i++) host.Children.Add(GroupRow(groups[i]));
                any = true;
            }

            if (!any)
            {
                host.Children.Add(ContactPagesKit.Hint(
                    _searching ? "正在搜索…" : "没有找到“" + _query + "”。"));
            }

            host.Children.Add(Metro.BottomInset());
        }

        /// <summary>安卓 NewChatScreen.kt:189 PersonRow(contact, onClick)。</summary>
        private static Button PersonRow(Friend f)
        {
            var avatar = Metro.Avatar(f.Initial(), ContactPagesKit.AvatarPerson, f.DisplayName());
            string sub = Subtitle(f);
            return Metro.ListRow(f.DisplayName(), sub, () => OpenDirect(f), null, avatar);
        }

        /// <summary>安卓 NewChatScreen.kt:232 FoundRow：服务端搜到的人 + 「加好友」/关系标签。</summary>
        private Button FoundRow(FoundUser u)
        {
            var avatar = Metro.Avatar(u.Initial(), ContactPagesKit.AvatarFound, u.Name);
            var who = new FoundUserCapture(u);

            // 关系已知：直接给文字（安卓 "friend" / "requested" / "incoming" 三种文案）
            if (u.Relation == "friend" || u.Relation == "requested" || u.Relation == "incoming")
            {
                var tag = new TextBlock
                {
                    Text = RelationText(u.Relation),
                    FontSize = Metro.Micro,
                    Foreground = u.Relation == "incoming" ? Metro.Accent : Metro.Dim,
                    VerticalAlignment = VerticalAlignment.Center
                };
                return Metro.ListRow(u.Name, "#" + u.Id, () => OpenPeer(u.Id, u.Name), tag, avatar);
            }

            // 还没关系：行尾一个「加好友」（安卓 MetroButton(if (busy) "…" else "加好友")）
            var add = Metro.Button(_addingId == u.Id ? "…" : "加好友", () => RequestFriend(who.User));
            add.Width = ContactPagesKit.AddButtonWidth;
            add.Height = Metro.PageMargin * 2;   // 48：与行内头像同高，不再撑高整行
            add.FontSize = Metro.Micro;
            return Metro.ListRow(u.Name, "#" + u.Id, () => OpenPeer(u.Id, u.Name), add, avatar);
        }

        /// <summary>安卓 NewChatScreen.kt:266 GroupRow(chat, onClick)。</summary>
        private static Button GroupRow(ChatItem c)
        {
            string title = string.IsNullOrEmpty(c.title) ? ("群聊 " + c.conv_id) : c.title;
            string sub = string.IsNullOrEmpty(c.last_text) ? "群聊" : c.last_text;
            var avatar = Metro.Avatar(title.Substring(0, 1), ContactPagesKit.AvatarGroup, title);
            return Metro.ListRow(title, sub, () => OpenGroup(c), ContactPagesKit.Chevron(), avatar);
        }

        // ------------------------------------------------------------
        // 动作
        // ------------------------------------------------------------

        /// <summary>加好友：安卓 ChatApi.requestFriend(f.id)（action=request，payload {to_id, note}）。</summary>
        private void RequestFriend(FoundUser u)
        {
            if (u == null) return;
            _addingId = u.Id;
            RenderList();

            string note = "你好，我是 " + (Api.Me != null && Api.Me.username != "" ? Api.Me.username : "SChat 用户");
            Api.ActionPost("request", new Dictionary<string, object>
            {
                { "to_id", u.Id },
                { "note", note }
            }, resp =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _addingId = 0;
                    // 重新问一次服务器：安卓加完好友后 found = ChatApi.find(query)
                    DoFind();
                });
            }, err => Dispatcher.BeginInvoke(() =>
            {
                _addingId = 0;
                _status.Text = "发送失败：" + err;
                RenderList();
            }));
        }

        /// <summary>打开单聊：安卓 store.openDirect(contact.id, onOpen)。</summary>
        private static void OpenDirect(Friend f)
        {
            OpenPeer(f.user_id, f.DisplayName());
        }

        /// <summary>WP8.1 端单聊入口：会话还没建（ConvId = 0），ChatThreadPage 会用 PeerId 去 action=start。</summary>
        private static void OpenPeer(int userId, string title)
        {
            ChatThreadPage.ConvId = 0;
            ChatThreadPage.PeerId = userId;
            ChatThreadPage.ConvTitle = title;
            Nav.To(new ChatThreadPage());
        }

        private static void OpenGroup(ChatItem c)
        {
            ChatThreadPage.ConvId = c.conv_id;
            ChatThreadPage.PeerId = 0;
            ChatThreadPage.ConvTitle = string.IsNullOrEmpty(c.title) ? ("群聊 " + c.conv_id) : c.title;
            Nav.To(new ChatThreadPage());
        }

        // ------------------------------------------------------------
        // 小工具
        // ------------------------------------------------------------

        private int _addingId;   // 正在发好友申请的那个 uid（安卓 FoundRow 的 busy）

        private static string Subtitle(Friend f)
        {
            string s = "#" + f.user_id;
            if (!string.IsNullOrEmpty(f.bio)) s += "   ·   " + f.bio;
            return s;
        }

        private static string RelationText(string relation)
        {
            if (relation == "friend") return "好友";
            if (relation == "requested") return "已申请";
            if (relation == "incoming") return "待你处理";
            return "";
        }

        private static bool Contains(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle)) return false;
            return haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>闭包捕获用的快照：循环变量 / 参数被改掉时仍能拿到当初那一份。</summary>
        private class FoundUserCapture
        {
            public readonly FoundUser User;
            public FoundUserCapture(FoundUser u) { User = u; }
        }

        /// <summary>action=find 的返回项：{id, username, avatar, relation}。</summary>
        private class FoundUser
        {
            public int Id;
            public string Name = "";
            public string Relation = "";

            public string Initial()
            {
                if (string.IsNullOrEmpty(Name)) return "?";
                return Name.Substring(0, 1).ToUpperInvariant();
            }

            public static FoundUser From(Dictionary<string, object> d)
            {
                var u = new FoundUser();
                u.Id = ChatItem.PickInt(d, "id", "user_id");
                u.Name = ChatItem.PickStr(d, "username", "name", "nickname");
                if (string.IsNullOrEmpty(u.Name)) u.Name = "用户 " + u.Id;
                u.Relation = ChatItem.PickStr(d, "relation");
                return u;
            }
        }
    }

    // ============================================================
    // 二、建群
    // 安卓：feature/contacts 的「新建群聊」（截图 docs/screens/20-create-group.png）
    //
    // 结构：群名输入框 + 「已选 N 人 / 你将担任群主」+ 成员多选列表 + 底部「创建群聊」。
    // 多选行：Metro.ListRow 承载（整行可点 = 切换选中），行尾用原生 CheckBox 显示状态；
    // CheckBox 设成不接收点击，避免「点勾选框」和「点整行」两条路径各切一次。
    // ============================================================
    public class CreateGroupPageV2 : PhoneApplicationPage
    {
        private readonly StackPanel _listHost;
        private readonly StackPanel _footerHost;
        private readonly TextBlock _picked;      // 「已选 N 人」
        private readonly TextBlock _status;
        private readonly Metro.TextBoxField _name;

        private readonly List<Friend> _members = new List<Friend>();
        private readonly List<int> _selected = new List<int>();

        private bool _membersArrived;
        private bool _loaded;
        private bool _creating;

        public CreateGroupPageV2()
        {
            Background = Metro.Bg;

            StackPanel head; StackPanel list; StackPanel footer;
            var root = ContactPagesKit.Root(out head, out list, out footer);
            _listHost = list;
            _footerHost = footer;

            // ---- 页头：安卓 SubPage("群聊", "新建群聊") ----
            head.Children.Add(ContactPagesKit.BackRow("群聊"));
            head.Children.Add(ContactPagesKit.Title("新建群聊"));

            // ---- 群名输入框：安卓 MetroField(placeholder = "group name") ----
            _name = Metro.TextBox_("群名称");
            head.Children.Add(_name.Root);
            _name.Text.TextChanged += (s, e) => RenderFooter();

            // ---- 「已选 N 人」+「你将担任群主」：安卓 0 selected / you will be the owner ----
            var counters = new Grid { Margin = new Thickness(0, 0, 0, Metro.Gap) };
            counters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            counters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _picked = new TextBlock
            {
                Text = PickedText(),
                FontSize = Metro.Caption,
                Foreground = Metro.Dim,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_picked, 0);
            counters.Children.Add(_picked);

            var owner = new TextBlock
            {
                Text = "你将担任群主",
                FontSize = Metro.Tiny,
                Foreground = Metro.Dim,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(owner, 1);
            counters.Children.Add(owner);
            head.Children.Add(counters);

            // ---- 状态行（创建中 / 失败原因）----
            _status = ContactPagesKit.StatusLine();
            head.Children.Add(_status);

            Content = root;

            RenderList();
            RenderFooter();
            Loaded += (s, e) => { if (!_loaded) { _loaded = true; LoadMembers(); } };
        }

        /// <summary>接管硬件返回键（否则默认行为是退出 App）。</summary>
        protected override void OnBackKeyPress(CancelEventArgs e)
        {
            e.Cancel = true;
            Nav.Back();
        }

        /// <summary>可选成员：action=friends（没有好友时退回 action=users 的目录）。</summary>
        private void LoadMembers()
        {
            Api.Action("friends", body =>
            {
                var list = new List<Friend>();
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "friends");
                    if (arr.Count == 0) arr = Json.Arr(d, "users");
                    foreach (var o in arr)
                    {
                        var c = o as Dictionary<string, object>;
                        if (c != null) list.Add(Friend.FromJson(c));
                    }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    _members.Clear();
                    _members.AddRange(list);
                    _membersArrived = true;
                    RenderList();
                    RenderFooter();
                });
            }, err => Dispatcher.BeginInvoke(() =>
            {
                _membersArrived = true;
                _status.Text = "联系人载入失败：" + err;
                RenderList();
            }));
        }

        // ------------------------------------------------------------
        // 渲染
        // ------------------------------------------------------------

        private void RenderList()
        {
            Ui.Swap(_listHost, host =>
            {
                if (!_membersArrived)
                {
                    host.Children.Add(Metro.ProgressRing());
                    return;
                }

                if (_members.Count == 0)
                {
                    host.Children.Add(ContactPagesKit.Hint("还没有好友可选。先去「新消息」里加好友。"));
                    return;
                }

                for (int i = 0; i < _members.Count; i++)
                {
                    var f = _members[i];
                    var box = Metro.Toggle("", IsSelected(f.user_id), null);
                // 行本身负责切换选中；勾选框只负责显示，所以关掉它的命中测试，
                // 免得「点勾选框」与「点整行」两条路径各切一次（安卓是整行 combinedClickable）。
                    box.IsHitTestVisible = false;
                    box.VerticalAlignment = VerticalAlignment.Center;

                    var avatar = Metro.Avatar(f.Initial(), ContactPagesKit.AvatarPerson, f.DisplayName());
                    host.Children.Add(Metro.ListRow(
                        f.DisplayName(),
                        string.IsNullOrEmpty(f.username) ? ("#" + f.user_id) : f.username,
                        () => ToggleMember(f.user_id),
                        box,
                        avatar));
                }

                host.Children.Add(Metro.BottomInset());
            });
        }

        /// <summary>底部：「创建群聊」按钮 + 提示。按钮每次 new（不用同一个实例反复挂载）。</summary>
        private void RenderFooter()
        {
            string title = _name == null ? "" : _name.Value.Trim();
            bool canCreate = title.Length > 0 && _selected.Count > 0 && !_creating;

            Ui.Swap(_footerHost, f =>
            {
                var create = Metro.Button(_creating ? "创建中…" : "创建群聊", CreateGroup, canCreate);
                create.Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap);
                f.Children.Add(create);

                // 安卓截图底部那句 hint：a name and at least one member
                f.Children.Add(ContactPagesKit.Hint("需要群名称和至少一位成员。"));
            });
        }

        // ------------------------------------------------------------
        // 动作
        // ------------------------------------------------------------

        private void ToggleMember(int userId)
        {
            if (_selected.Contains(userId)) _selected.Remove(userId);
            else _selected.Add(userId);

            _picked.Text = PickedText();

            // 错开当前这次点击事件再重建列表（否则清掉的是正在派发的那个按钮）
            Dispatcher.BeginInvoke(() =>
            {
                RenderList();
                RenderFooter();
            });
        }

        /// <summary>建群：安卓 ChatApi.createGroup(title, members)（action=group，payload {title, members:"1,2"}）。</summary>
        private void CreateGroup()
        {
            string title = _name.Value.Trim();
            if (title.Length == 0) { _status.Text = "先填群名称"; return; }
            if (_selected.Count == 0) { _status.Text = "至少选一个成员"; return; }

            var ids = new List<string>();
            for (int i = 0; i < _selected.Count; i++) ids.Add(_selected[i].ToString());

            _creating = true;
            _status.Text = "";
            RenderFooter();

            Api.ActionPost("group", new Dictionary<string, object>
            {
                { "title", title },
                { "members", string.Join(",", ids.ToArray()) }
            }, resp =>
            {
                int convId = 0;
                string error = "";
                try
                {
                    var d = Json.ParseObject(resp);
                    convId = Json.Int(d, "conv_id");
                    if (convId == 0) convId = Json.Int(d, "id");
                    error = Json.Str(d, "error");
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    _creating = false;

                    if (error != "")
                    {
                        _status.Text = "创建失败：" + error;
                        RenderFooter();
                        return;
                    }

                    if (convId <= 0)
                    {
                        // 服务端没给 conv_id：回会话列表，群已经在服务端建好了
                        Nav.Back();
                        return;
                    }

                    // 建完直接进新群（与安卓建群后 openConv 一致）
                    ChatThreadPage.ConvId = convId;
                    ChatThreadPage.PeerId = 0;
                    ChatThreadPage.ConvTitle = title;
                    Nav.To(new ChatThreadPage());
                });
            }, err => Dispatcher.BeginInvoke(() =>
            {
                _creating = false;
                _status.Text = "创建失败：" + err;
                RenderFooter();
            }));
        }

        // ------------------------------------------------------------

        private bool IsSelected(int userId) { return _selected.Contains(userId); }

        private string PickedText() { return "已选 " + _selected.Count + " 人"; }
    }

    // ============================================================
    // 三、搜索
    // 安卓：feature/chats/SearchScreen.kt → SearchScreen / SearchHeader
    //
    // 安卓是「本地 store.search(query)」+「服务端 store.remoteSearch(query)」两段拼一列。
    // WP8.1 端没有本地消息库（消息只在 ChatThreadPage 里按会话轮询），所以：
    //   · 联系人 / 群聊：用 action=friends、action=chats 拉到的目录在本地过滤；
    //   · 消息：两个字以上才去问 action=search（POST，安卓同款），先 debounce 300ms。
    // ============================================================
    public class SearchPageV2 : PhoneApplicationPage
    {
        private readonly StackPanel _listHost;
        private readonly TextBlock _status;
        private readonly Metro.TextBoxField _search;

        private readonly List<Friend> _contacts = new List<Friend>();
        private readonly List<ChatItem> _groups = new List<ChatItem>();
        private readonly List<MessageHit> _remoteHits = new List<MessageHit>();

        private string _query = "";
        private bool _remoteLoading;
        private bool _loaded;
        private DispatcherTimer _remoteTimer;

        public SearchPageV2()
        {
            Background = Metro.Bg;

            StackPanel head; StackPanel list; StackPanel footer;
            var root = ContactPagesKit.Root(out head, out list, out footer);
            _listHost = list;

            // ---- 页头：安卓 SubPage("搜索", "搜索") ----
            head.Children.Add(ContactPagesKit.BackRow("搜索"));
            head.Children.Add(ContactPagesKit.Title("搜索"));

            // ---- 搜索框：安卓 MetroField(placeholder = "联系人、群聊、消息") ----
            _search = Metro.TextBox_("联系人、群聊、消息");
            head.Children.Add(_search.Root);
            _search.Text.TextChanged += (s, e) => OnQueryChanged();

            _status = ContactPagesKit.StatusLine();
            head.Children.Add(_status);

            Content = root;

            RenderResults();
            Loaded += (s, e) => { if (!_loaded) { _loaded = true; Preload(); } };
        }

        /// <summary>接管硬件返回键（否则默认行为是退出 App）。</summary>
        protected override void OnBackKeyPress(CancelEventArgs e)
        {
            e.Cancel = true;
            Nav.Back();
        }

        /// <summary>安卓 SearchScreen 里 store.chats / store.contacts 的那份目录，进来先拉好。</summary>
        private void Preload()
        {
            Api.Action("friends", body =>
            {
                var list = new List<Friend>();
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "friends");
                    if (arr.Count == 0) arr = Json.Arr(d, "users");
                    foreach (var o in arr)
                    {
                        var c = o as Dictionary<string, object>;
                        if (c != null) list.Add(Friend.FromJson(c));
                    }
                }
                catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    _contacts.Clear();
                    _contacts.AddRange(list);
                    RenderResults();
                });
            }, null);

            Api.Action("chats", body =>
            {
                var list = new List<ChatItem>();
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "chats"))
                    {
                        var c = o as Dictionary<string, object>;
                        if (c == null) continue;
                        var item = ChatItem.FromJson(c);
                        if (item.kind == "group" || item.kind == "channel") list.Add(item);
                    }
                }
                catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    _groups.Clear();
                    _groups.AddRange(list);
                    RenderResults();
                });
            }, null);
        }

        // ------------------------------------------------------------
        // 搜索
        // ------------------------------------------------------------

        private void OnQueryChanged()
        {
            _query = _search.Value.Trim();

            if (_remoteTimer == null)
            {
                _remoteTimer = new DispatcherTimer { Interval = ContactPagesKit.RemoteSearchDelay };
                _remoteTimer.Tick += (s, e) => { _remoteTimer.Stop(); DoRemoteSearch(); };
            }
            _remoteTimer.Stop();

            if (_query.Length < ContactPagesKit.RemoteMinLength)
            {
                _remoteHits.Clear();
                _remoteLoading = false;
            }
            else
            {
                _remoteLoading = true;
                _remoteTimer.Start();
            }

            RenderResults();
        }

        /// <summary>安卓 LaunchedEffect(remoteQuery) { delay(300); remoteHits = store.remoteSearch(...) }。</summary>
        private void DoRemoteSearch()
        {
            string q = _query;
            if (q.Length < ContactPagesKit.RemoteMinLength) return;

            // 安卓 ChatApi.searchMessages：POST action=search，payload {q, conv?}
            Api.ActionPost("search", new Dictionary<string, object> { { "q", q } }, resp =>
            {
                var hits = new List<MessageHit>();
                try
                {
                    var d = Json.ParseObject(resp);
                    foreach (var o in Json.Arr(d, "hits"))
                    {
                        var m = o as Dictionary<string, object>;
                        if (m == null) continue;

                        int msgId = Json.Int(m, "msg_id");
                        if (msgId <= 0) continue;

                        var hit = new MessageHit();
                        hit.MsgId = msgId;
                        hit.ConvId = Json.Int(m, "conv");
                        string name = Json.Str(m, "name");
                        string body = Json.Str(m, "body");
                        hit.Title = (name == "" ? "" : name + ": ") +
                                    ContactPagesKit.Snippet(body, ContactPagesKit.HitSnippetLength);
                        hit.Subtitle = Json.Str(m, "ts");
                        hits.Add(hit);
                    }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    if (_query != q) return;   // 回来晚了，丢掉
                    _remoteHits.Clear();
                    _remoteHits.AddRange(hits);
                    _remoteLoading = false;
                    RenderResults();
                });
            }, err => Dispatcher.BeginInvoke(() =>
            {
                if (_query != q) return;
                _remoteLoading = false;
                _status.Text = "聊天记录搜索失败：" + err;
                RenderResults();
            }));
        }

        // ------------------------------------------------------------
        // 渲染
        // ------------------------------------------------------------

        private void RenderResults()
        {
            Ui.Swap(_listHost, host =>
            {
                // 安卓 query.isBlank() → Hint("输入人名、群名或消息里的词。")
                if (_query.Length == 0)
                {
                    host.Children.Add(ContactPagesKit.Hint("输入人名、群名或消息里的词。"));
                    return;
                }

                bool any = false;

                // ---- 联系人（安卓 SearchHeader("联系人", people.size)）----
                var people = new List<Friend>();
                for (int i = 0; i < _contacts.Count; i++)
                {
                    var f = _contacts[i];
                    if (Contains(f.DisplayName(), _query) || Contains(f.username, _query) || Contains(f.bio, _query))
                        people.Add(f);
                }
                if (people.Count > 0)
                {
                    host.Children.Add(ContactPagesKit.SectionLabel("联系人 · " + people.Count));
                    for (int i = 0; i < people.Count; i++) host.Children.Add(PersonRow(people[i]));
                    any = true;
                }

                // ---- 群聊（安卓 SearchHeader("群聊", groups.size)）----
                var groups = new List<ChatItem>();
                for (int i = 0; i < _groups.Count; i++)
                {
                    if (Contains(_groups[i].title, _query)) groups.Add(_groups[i]);
                }
                if (groups.Count > 0)
                {
                    host.Children.Add(ContactPagesKit.SectionLabel("群聊 · " + groups.Count));
                    for (int i = 0; i < groups.Count; i++) host.Children.Add(GroupRow(groups[i]));
                    any = true;
                }

                // ---- 服务端聊天记录（安卓 SearchHeader("聊天记录（服务器）", ...)）----
                if (_query.Length >= ContactPagesKit.RemoteMinLength)
                {
                    host.Children.Add(ContactPagesKit.SectionLabel("聊天记录（服务器）· " + _remoteHits.Count));

                    if (_remoteLoading)
                    {
                        host.Children.Add(Metro.ProgressRing());
                        host.Children.Add(ContactPagesKit.Hint("正在搜索聊天记录…"));
                    }
                    else if (_remoteHits.Count == 0)
                    {
                        host.Children.Add(ContactPagesKit.Hint("没有找到聊天记录"));
                    }
                    else
                    {
                        for (int i = 0; i < _remoteHits.Count; i++) host.Children.Add(HitRow(_remoteHits[i]));
                    }
                    any = true;
                }

                // 本地一条没有、服务器也还没问（不足两个字）：安卓 Hint("没有找到“q”。")
                if (!any)
                    host.Children.Add(ContactPagesKit.Hint("没有找到“" + _query + "”。"));

                host.Children.Add(Metro.BottomInset());
            });
        }

        /// <summary>安卓 SearchScreen.kt:108 联系人行：头像 + 名字 + 状态，点开单聊。</summary>
        private static Button PersonRow(Friend f)
        {
            var avatar = Metro.Avatar(f.Initial(), ContactPagesKit.AvatarSearch, f.DisplayName());
            string sub = string.IsNullOrEmpty(f.bio) ? ("#" + f.user_id) : f.bio;
            return Metro.ListRow(f.DisplayName(), sub, () =>
            {
                ChatThreadPage.ConvId = 0;
                ChatThreadPage.PeerId = f.user_id;
                ChatThreadPage.ConvTitle = f.DisplayName();
                Nav.To(new ChatThreadPage());
            }, null, avatar);
        }

        /// <summary>安卓 SearchScreen.kt:144 群聊行：头像 + 群名 + 人数，点进群。</summary>
        private static Button GroupRow(ChatItem c)
        {
            string title = string.IsNullOrEmpty(c.title) ? ("群聊 " + c.conv_id) : c.title;
            var avatar = Metro.Avatar(title.Substring(0, 1), ContactPagesKit.AvatarSearch, title);
            return Metro.ListRow(title, string.IsNullOrEmpty(c.last_text) ? "群聊" : c.last_text, () =>
            {
                ChatThreadPage.ConvId = c.conv_id;
                ChatThreadPage.PeerId = 0;
                ChatThreadPage.ConvTitle = title;
                Nav.To(new ChatThreadPage());
            }, ContactPagesKit.Chevron(), avatar);
        }

        /// <summary>安卓 SearchScreen.kt:220 服务端命中行：「谁: 正文片段」+ 时间，点进会话。</summary>
        private static Button HitRow(MessageHit hit)
        {
            return Metro.ListRow(hit.Title, hit.Subtitle, () =>
            {
                ChatThreadPage.ConvId = hit.ConvId;
                ChatThreadPage.PeerId = 0;
                ChatThreadPage.ConvTitle = "会话 " + hit.ConvId;
                Nav.To(new ChatThreadPage());
            }, ContactPagesKit.Chevron(), null);
        }

        // ------------------------------------------------------------

        private static bool Contains(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle)) return false;
            return haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>action=search 的一条命中：{msg_id, conv, body, name, ts}。</summary>
        private class MessageHit
        {
            public int MsgId;
            public int ConvId;
            public string Title = "";
            public string Subtitle = "";
        }
    }

    // ============================================================
    // 四、好友申请
    // 安卓：feature/contacts/RequestsScreen.kt → RequestsScreen
    //
    // 每块：头像 + 名字 + 验证语，下面一排「接受 / 拒绝」。
    // 安卓接受后 store.acceptRequest(index) + openDirect → WP8.1 侧同样接受完直接开聊。
    // ============================================================
    public class RequestsPageV2 : PhoneApplicationPage
    {
        private readonly StackPanel _listHost;
        private readonly TextBlock _status;
        private readonly List<FriendRequest> _requests = new List<FriendRequest>();

        private bool _arrived;
        private bool _loaded;

        public RequestsPageV2()
        {
            Background = Metro.Bg;

            StackPanel head; StackPanel list; StackPanel footer;
            var root = ContactPagesKit.Root(out head, out list, out footer);
            _listHost = list;

            // ---- 页头：安卓 SubPage("联系人", "好友申请") ----
            head.Children.Add(ContactPagesKit.BackRow("联系人"));
            head.Children.Add(ContactPagesKit.Title("好友申请"));

            _status = ContactPagesKit.StatusLine();
            head.Children.Add(_status);

            Content = root;

            RenderList();
            Loaded += (s, e) => { if (!_loaded) { _loaded = true; Reload(); } };
        }

        /// <summary>接管硬件返回键（否则默认行为是退出 App）。</summary>
        protected override void OnBackKeyPress(CancelEventArgs e)
        {
            e.Cancel = true;
            Nav.Back();
        }

        /// <summary>安卓 store.requests（action=requests）。</summary>
        private void Reload()
        {
            Api.Action("requests", body =>
            {
                var list = new List<FriendRequest>();
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "requests");
                    if (arr.Count == 0) arr = Json.Arr(d, "pending");
                    foreach (var o in arr)
                    {
                        var c = o as Dictionary<string, object>;
                        if (c != null) list.Add(FriendRequest.FromJson(c));
                    }
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    _requests.Clear();
                    _requests.AddRange(list);
                    _arrived = true;
                    _status.Text = "";
                    RenderList();
                });
            }, err => Dispatcher.BeginInvoke(() =>
            {
                _arrived = true;
                _status.Text = "载入失败：" + err;
                RenderList();
            }));
        }

        // ------------------------------------------------------------
        // 渲染
        // ------------------------------------------------------------

        private void RenderList()
        {
            Ui.Swap(_listHost, host =>
            {
                if (!_arrived)
                {
                    host.Children.Add(Metro.ProgressRing());
                    return;
                }

                // 安卓 RequestsScreen.kt:34 store.requests.isEmpty() → Hint("暂无好友申请。")
                if (_requests.Count == 0)
                {
                    host.Children.Add(ContactPagesKit.Hint("暂无好友申请。"));
                    return;
                }

                for (int i = 0; i < _requests.Count; i++) host.Children.Add(RequestBlock(_requests[i]));

                host.Children.Add(Metro.BottomInset());
            });
        }

        /// <summary>安卓 RequestsScreen.kt:42-72：一行信息 + 一排「接受 / 拒绝」。</summary>
        private StackPanel RequestBlock(FriendRequest r)
        {
            var block = new StackPanel { Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap) };

            // 头像 + 名字 + 验证语（安卓 Avatar(44.dp) + 两行文字）
            string name = string.IsNullOrEmpty(r.from_name) ? ("用户 #" + r.from_id) : r.from_name;
            string note = string.IsNullOrEmpty(r.note) ? "请求加你为好友" : r.note;
            var avatar = Metro.Avatar(Initial(name), ContactPagesKit.AvatarRequest, name);
            block.Children.Add(Metro.ListRow(name, note, null, null, avatar));

            // 「接受 / 拒绝」：两个等宽原生按钮（安卓 MetroButton(filled) + MetroButton(outline)）
            var actions = new Grid { Margin = new Thickness(0, Metro.Gap / 2, 0, 0) };
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var request = r;   // 闭包捕获：循环变量必须复制一份

            var accept = Metro.Button("接受", () => Accept(request));
            accept.Margin = new Thickness(0, 0, Metro.Gap / 2, 0);
            Grid.SetColumn(accept, 0);
            actions.Children.Add(accept);

            var decline = Metro.Button("拒绝", () => Decline(request));
            decline.Background = Metro.Card;   // 安卓拒绝是描边按钮，这里用卡片底区分
            decline.Margin = new Thickness(Metro.Gap / 2, 0, 0, 0);
            Grid.SetColumn(decline, 1);
            actions.Children.Add(decline);

            block.Children.Add(actions);
            block.Children.Add(Metro.Hairline());
            return block;
        }

        // ------------------------------------------------------------
        // 动作：安卓 acceptRequest / declineRequest（action=accept / action=decline）
        // ------------------------------------------------------------

        /// <summary>接受：加入通讯录后直接开聊（安卓 store.acceptRequest(index) + openDirect）。</summary>
        private void Accept(FriendRequest r)
        {
            _status.Text = "正在接受…";
            Api.ActionPost("accept", new Dictionary<string, object> { { "id", r.id } }, resp =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    string name = string.IsNullOrEmpty(r.from_name) ? ("用户 #" + r.from_id) : r.from_name;
                    ChatThreadPage.ConvId = 0;
                    ChatThreadPage.PeerId = r.from_id;
                    ChatThreadPage.ConvTitle = name;
                    Nav.To(new ChatThreadPage());
                });
            }, err => Dispatcher.BeginInvoke(() =>
            {
                _status.Text = "接受失败：" + err;
            }));
        }

        /// <summary>拒绝：安卓 store.declineRequest(index)。</summary>
        private void Decline(FriendRequest r)
        {
            _status.Text = "正在拒绝…";
            Api.ActionPost("decline", new Dictionary<string, object> { { "id", r.id } }, resp =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _status.Text = "";
                    Reload();
                });
            }, err => Dispatcher.BeginInvoke(() =>
            {
                _status.Text = "拒绝失败：" + err;
            }));
        }

        // ------------------------------------------------------------

        private static string Initial(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            return name.Substring(0, 1).ToUpperInvariant();
        }
    }
}
