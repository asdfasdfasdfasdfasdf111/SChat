using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Phone.Controls;
using Microsoft.Phone.Shell;

namespace SChat
{
    /// <summary>
    /// 主界面：Pivot 五段 —— 最近 / 公共频道 / 联系人 / 动态 / 我。
    ///
    /// 直译自安卓 `app/src/main/java/com/mango/chat/feature/chats/ChatsScreen.kt`：
    ///   ChatsScreen            → 构造函数（Pivot 五页 + 底部 AppBar + 顶部 overline）
    ///   RecentSection          → ReloadRecent / ConversationRow
    ///   PublicChannel          → ReloadHot / HotItemRow
    ///   PeopleSection          → ReloadPeople / PersonTile / PersonGrid
    ///   FeedSection + PostCard → ReloadFeed / PostCardUi / ShowComposer
    ///   MeSection              → ReloadMe
    ///   SkeletonRow / LoadFailed → LoadFailed（加载态改用 Metro.ProgressRing，见交付说明）
    ///
    /// 铁律（Metro-API.md，违反会退回）：
    ///   1. 构件只来自 Metro.*（原生 Pivot / ApplicationBar / Button / TextBlock / Border 做布局）；
    ///   2. 字号只用 Metro.TitleXl/Title/Headline/Body/Caption/Micro/Tiny，间距优先 Metro.PageMargin/Gap；
    ///   3. 列表一律 Ui.Swap 原子替换，控件每次 new；
    ///   4. 根容器顶部留 20px 让开状态栏；
    ///   5. 导航一律 Nav.To(new XxxPage())。
    /// </summary>
    public class ChatsPage : PhoneApplicationPage
    {
        // ==================================================================
        // 尺寸换算
        // ==================================================================
        // Metro-API.md：安卓 360dp ↔ WP8.1 逻辑宽 480，系数 ×4/3。
        // Metro 契约里没有常量的尺寸（头像 / 磁贴 / 行内留白）一律经 Px() 换算，
        // 这样页面上每个数字都能追回到安卓源码里的某个 dp 值，不留裸魔法数字。
        private static double Px(double dp) { return dp * 4.0 / 3.0; }

        private static readonly double AvatarConversation = Px(46);   // ConversationRow: ChatAvatar(46.dp)
        private static readonly double AvatarPost = Px(34);           // PostCard: Avatar(author, 34.dp)
        private static readonly double TilePeople = Px(88);           // PeopleSection: PersonTile(88.dp)
        private static readonly double TileRequest = Px(38);          // PeopleSection: 好友申请入口方块 38.dp

        // Metro 契约只给了 Bg/Card/Bubble/Accent/Fg/Dim/Danger/Success。
        // 菜单 / 发动态对话框的遮罩在契约里没有对应色，这里给一个具名常量，不写裸 ARGB。
        private static readonly Brush Scrim = new SolidColorBrush(Color.FromArgb(210, 0, 0, 0));

        // ==================================================================
        // 五个段各自的列表宿主：Ui.Swap 的原子替换目标（每段一个，互不干扰）
        // ==================================================================
        private readonly StackPanel _recentHost = new StackPanel();
        private readonly StackPanel _hotHost = new StackPanel();
        private readonly StackPanel _peopleHost = new StackPanel();
        private readonly StackPanel _feedHost = new StackPanel();
        private readonly StackPanel _meHost = new StackPanel();

        private readonly Pivot _pivot = new Pivot();

        // 前台新消息横幅宿主（Notify.BannerHost）
        private readonly StackPanel _bannerHost = new StackPanel { VerticalAlignment = VerticalAlignment.Top };

        // 菜单 / 发动态对话框的遮罩层（对应安卓 Dialog / MetroContextMenu 的 overlay）
        private readonly Grid _overlay = new Grid { Background = Scrim, Visibility = Visibility.Collapsed };

        // 「最近」段的固定状态行宿主（安卓 RecentSection 顶部那行「N 条未读 / N 个会话」）。
        // 状态行本身每次刷新都用 Ui.Swap 整体重建，不复用任何控件实例。
        private readonly StackPanel _recentHeadHost = new StackPanel();

        // 各段是否已经拿到过一次服务端数据（对应安卓 store.remote：首屏没回来时显示加载态，
        // 回来之后再进这一页就别再闪一次进度条）
        private bool _recentArrived;
        private bool _hotArrived;
        private bool _peopleArrived;
        private bool _feedArrived;

        // Pivot 构造期会触发 SelectionChanged，Loaded 之前不要去拉数据
        private bool _ready;

        public ChatsPage()
        {
            Background = Metro.Bg;

            // 根容器：顶部留 20px 让开状态栏（Metro-API.md 规则 5）
            var root = new Grid { Margin = new Thickness(0, 20, 0, 0) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                        // 0 横幅
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                        // 1 overline
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });    // 2 Pivot

            // 新消息横幅：Notify 会把横幅 Border 塞进来，2.6 秒后自己收走
            Grid.SetRow(_bannerHost, 0);
            root.Children.Add(_bannerHost);

            // 对应安卓 ChatsScreen 顶部的 "SChat" overline（13sp / letterSpacing 2sp）
            var brand = Metro.Overline("SChat");
            brand.Margin = new Thickness(Metro.PageMargin, 0, Metro.PageMargin, Px(4));
            Grid.SetRow(brand, 1);
            root.Children.Add(brand);

            // 五段 Pivot：标题顺序 = 安卓 pivotTitles（最近 / 公共频道 / 联系人 / 动态 / 我）
            _pivot.Background = Metro.Bg;
            _pivot.Items.Add(Section("最近", RecentScaffold()));
            _pivot.Items.Add(Section("公共频道", Scrolled(null, _hotHost)));
            // 联系人段：安卓 `padding(start = 24.dp, end = 8.dp)`，这里给宿主整体留白
            _peopleHost.Margin = new Thickness(Metro.PageMargin, 0, Px(8), 0);
            _pivot.Items.Add(Section("联系人", Scrolled(null, _peopleHost)));
            _pivot.Items.Add(Section("动态", FeedScaffold()));
            _pivot.Items.Add(Section("我", Scrolled(null, _meHost)));
            _pivot.SelectionChanged += (s, e) => { if (_ready) ReloadCurrent(); };
            Grid.SetRow(_pivot, 2);
            root.Children.Add(_pivot);

            // 遮罩层放在最上面（盖住三段，但盖不住原生 ApplicationBar）。
            // 用页面内的一层 Grid 而不是 Popup —— Popup 的内容在无限宽高里测量，宽度会塌成 0。
            Grid.SetRowSpan(_overlay, 3);
            root.Children.Add(_overlay);
            _overlay.MouseLeftButtonUp += (s, e) => HideOverlay();   // 点空白处关闭

            // 底部原生 ApplicationBar：4 个按钮，与安卓 AppBar { AppBarButton(...) } 一一对应
            ApplicationBar = Metro.AppBar(
                new Metro.AppBarSpec("/Assets/appbar-new.png", "新消息", () => Nav.To(new NewChatPageV2())),
                new Metro.AppBarSpec("/Assets/appbar-search.png", "搜索", () => Nav.To(new SearchPageV2())),
                new Metro.AppBarSpec("/Assets/appbar-settings.png", "设置", () => Nav.To(new SettingsPageV2())),
                new Metro.AppBarSpec("/Assets/appbar-me.png", "我", () => { _pivot.SelectedIndex = 4; }));

            Content = root;

            Loaded += (s, e) =>
            {
                _ready = true;
                Notify.BannerHost = _bannerHost;   // 前台横幅挂到这里
                Notify.OpenConv = 0;               // 回到列表 = 不在任何会话里
                Notify.Start();                    // 开始轮询新消息
                ReloadCurrent();
            };
            Unloaded += (s, e) =>
            {
                _ready = false;
                Notify.Stop();
                Notify.BannerHost = null;
                HideOverlay();
            };
        }

        // ==================================================================
        // 段落骨架
        // ==================================================================

        /// 对应安卓 `MetroPivot(titles) { page -> ... }` 的一项。
        private static PivotItem Section(string header, UIElement content)
        {
            return new PivotItem { Header = header, Content = content };
        }

        /// 段落骨架：固定头部（可为 null）+ 可滚动的原子列表宿主。
        /// 对应安卓 `Column { 头部 Row; LazyColumn(Modifier.weight(1f)) }`。
        private static Grid Scrolled(FrameworkElement header, StackPanel host)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            if (header != null)
            {
                Grid.SetRow(header, 0);
                g.Children.Add(header);
            }

            var sv = new ScrollViewer
            {
                Content = host,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);
            return g;
        }

        /// 最近段：固定状态行 + 会话列表（安卓 RecentSection 的 Column 结构）。
        private Grid RecentScaffold()
        {
            var head = new StackPanel { Margin = new Thickness(Metro.PageMargin, 0, Metro.PageMargin, Px(6)) };
            head.Children.Add(_recentHeadHost);
            return Scrolled(head, _recentHost);
        }

        /// 状态行：左「N 条未读 / 全部已读 / 正在加载…」+ 右「N 个会话」。
        /// 每次刷新都新建两个 TextBlock（规则：不复用控件实例）。
        private void RenderRecentHead(string left, Brush leftColor, string right)
        {
            Ui.Swap(_recentHeadHost, host =>
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var l = new TextBlock { Text = left, FontSize = Metro.Micro, Foreground = leftColor };
                var r = new TextBlock
                {
                    Text = right, FontSize = Metro.Micro, Foreground = Metro.Dim,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                Grid.SetColumn(l, 0); g.Children.Add(l);
                Grid.SetColumn(r, 1); g.Children.Add(r);
                host.Children.Add(g);
            });
        }

        /// 动态段：固定头部「朋友的动态 + 发条动态」。
        /// 安卓注释写得很清楚：发条动态必须固定在顶部，挂在列表末尾的话动态一多就永远划不到。
        private Grid FeedScaffold()
        {
            var head = new Grid { Margin = new Thickness(Metro.PageMargin, 0, Metro.PageMargin, Px(6)) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = "朋友的动态",
                FontSize = Metro.Micro,
                Foreground = Metro.Dim,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(label, 0);
            head.Children.Add(label);

            var compose = Metro.Button("发条动态", ShowComposer);
            compose.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(compose, 1);
            head.Children.Add(compose);

            return Scrolled(head, _feedHost);
        }

        /// 当前 Pivot 页 → 对应段的刷新（安卓每段的 LaunchedEffect(Unit)）
        private void ReloadCurrent()
        {
            switch (_pivot.SelectedIndex)
            {
                case 0: ReloadRecent(); break;
                case 1: ReloadHot(); break;
                case 2: ReloadPeople(); break;
                case 3: ReloadFeed(); break;
                default: ReloadMe(); break;
            }
        }

        // ==================================================================
        // 最近（安卓 RecentSection + ConversationRow）
        // ==================================================================

        /// 对应安卓 RecentSection：
        /// 顶部一行「N 条未读 / 全部已读」+ 右侧「N 个会话」，下面是会话列表，置顶排前面。
        private void ReloadRecent()
        {
            if (!_recentArrived)
            {
                // 首屏还没拿到数据：不要显示「全部已读 / 0 个会话」，那看起来像「你没有会话」
                RenderRecentHead("正在加载…", Metro.Dim, "");
                Ui.Swap(_recentHost, host => host.Children.Add(Metro.ProgressRing()));
            }

            Api.LoadRemarks();   // 备注名（安卓 remarks）
            Api.Action("chats", body =>
            {
                var list = new List<ChatItem>();
                string err = null;
                try
                {
                    var d = Json.ParseObject(body);
                    err = Json.Str(d, "error");
                    foreach (var o in Json.Arr(d, "chats"))
                    {
                        var c = o as Dictionary<string, object>;
                        if (c != null) list.Add(ChatItem.FromJson(c));
                    }
                }
                catch (Exception ex) { err = ex.Message; }

                Dispatcher.BeginInvoke(() =>
                {
                    _recentArrived = true;

                    int unread = 0;
                    for (int i = 0; i < list.Count; i++) unread += list[i].unread;

                    // 状态行文案与颜色（安卓 266-284）：加载中 / N 条未读（accent）/ 全部已读（subtle）
                    RenderRecentHead(unread > 0 ? unread + " 条未读" : "全部已读",
                        unread > 0 ? Metro.Accent : Metro.Dim,
                        list.Count + " 个会话");

                    // 原子替换：先在新 StackPanel 里搭好，最后一次性换上去（中途异常不会黑屏）
                    Ui.Swap(_recentHost, host =>
                    {
                        if (err != null && list.Count == 0)
                        {
                            host.Children.Add(LoadFailed(err, ReloadRecent));
                            return;
                        }
                        if (list.Count == 0)
                        {
                            host.Children.Add(EmptyHint("还没有会话"));
                            return;
                        }

                        // 置顶排前：稳定排序 —— 同一桶内仍按服务端给的顺序
                        // （安卓 sortedByDescending 是稳定排序，List.Sort 不是，所以这里分两趟）
                        for (int i = 0; i < list.Count; i++)
                            if (list[i].pinned) host.Children.Add(ConversationRow(list[i]));
                        for (int i = 0; i < list.Count; i++)
                            if (!list[i].pinned) host.Children.Add(ConversationRow(list[i]));

                        host.Children.Add(Metro.BottomInset(Px(8)));
                    });
                });
            }, err2 => Dispatcher.BeginInvoke(() =>
            {
                _recentArrived = true;
                RenderRecentHead("载入失败", Metro.Danger, "");
                Ui.Swap(_recentHost, host => host.Children.Add(LoadFailed(err2, ReloadRecent)));
            }));
        }

        /// 对应安卓 ConversationRow：
        /// 46dp 方形头像 + 标题 23sp + 预览 14sp + 右侧时间 12sp / 未读角标 /「N 人」。
        /// 轻点进会话，长按弹菜单（置顶 / 标为已读 / 静音 / 删除）。
        private UIElement ConversationRow(ChatItem chat)
        {
            var row = new Grid { Margin = new Thickness(Metro.PageMargin, Px(9), Metro.PageMargin, Px(9)) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 头像：Metro.Avatar 是方形色块（安卓 ChatAvatar 同源，没有 clip(CircleShape)）。
            // 色键用标题，保证同一个会话在两端取到同一种颜色。
            var avatar = Metro.Avatar(chat.Initial(), AvatarConversation, chat.title);
            avatar.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(avatar, 0);
            row.Children.Add(avatar);

            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Px(13), 0, 0, 0) };
            col.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(chat.title) ? ("会话 " + chat.conv_id) : chat.title,
                FontSize = Metro.Headline,          // 23sp
                Foreground = Metro.Fg,
                TextTrimming = TextTrimming.WordEllipsis
            });
            col.Children.Add(new TextBlock
            {
                Text = chat.last_text,              // 14sp
                FontSize = Metro.Caption,
                Foreground = Metro.Dim,
                TextTrimming = TextTrimming.WordEllipsis
            });
            Grid.SetColumn(col, 1);
            row.Children.Add(col);

            var right = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(Px(10), 0, 0, 0)
            };
            right.Children.Add(new TextBlock
            {
                Text = ShortTime(chat.last_at),     // 12sp
                FontSize = Metro.Tiny,
                Foreground = Metro.Dim,
                HorizontalAlignment = HorizontalAlignment.Right
            });
            if (chat.unread > 0)
            {
                var badge = Metro.UnreadBadge(chat.unread, chat.muted);
                badge.HorizontalAlignment = HorizontalAlignment.Right;
                badge.Margin = new Thickness(0, Px(4), 0, 0);
                right.Children.Add(badge);
            }
            else if (chat.kind == "group")
            {
                // 安卓这里是「N 人」= memberIds.size + 1；WP 的 ChatItem 没有成员列表，
                // 只能标「群聊」—— 见交付说明里的数据缺口。
                right.Children.Add(new TextBlock
                {
                    Text = "群聊",
                    FontSize = Metro.Tiny,
                    Foreground = Metro.Dim,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, Px(3), 0, 0)
                });
            }
            Grid.SetColumn(right, 2);
            row.Children.Add(right);

            int convId = chat.conv_id;
            string title = chat.title;
            int peer = chat.peer_id;
            bool pinned = chat.pinned;
            bool muted = chat.muted;
            int unread = chat.unread;

            Action open = () =>
            {
                ChatThreadPage.ConvId = convId;
                ChatThreadPage.PeerId = peer;
                ChatThreadPage.ConvTitle = string.IsNullOrEmpty(title) ? ("会话 " + convId) : title;
                Nav.To(new ChatThreadPage());
            };
            Action menu = () => ShowConversationMenu(convId, title, pinned, muted, unread);

            return PressRow(row, open, menu);
        }

        /// 对应安卓 ConversationRow 里的 MetroContextMenu 四项：
        /// 置顶/取消置顶 · 标为已读 · 静音/取消静音 · 删除。
        /// 安卓用 disabledItems 把「标为已读」置灰；Metro.ListRow 没有 disabled 态，
        /// 这里在无未读时直接不列这一项（点进去也没有意义）。
        private void ShowConversationMenu(int convId, string title, bool pinned, bool muted, int unread)
        {
            var labels = new List<string>();
            var actions = new List<Action>();

            labels.Add(pinned ? "取消置顶" : "置顶");
            actions.Add(() => DoConversationAction("pin", convId, !pinned));

            if (unread > 0)
            {
                labels.Add("标为已读");
                actions.Add(() => DoConversationAction("read", convId, true));
            }

            labels.Add(muted ? "取消静音" : "静音");
            actions.Add(() => DoConversationAction("mute", convId, !muted));

            labels.Add("删除");
            actions.Add(() => DeleteConversation(convId, title));

            ShowMenu(labels.ToArray(), idx => actions[idx]());
        }

        /// 会话行菜单动作：置顶 / 已读 / 静音（安卓 store.togglePin / markRead / toggleMute）
        private void DoConversationAction(string kind, int convId, bool on)
        {
            Api.ActionPost(kind, new Dictionary<string, object> { { "conv_id", convId }, { "on", on } },
                r => Dispatcher.BeginInvoke(() => ReloadRecent()), null);
        }

        private void DeleteConversation(int convId, string title)
        {
            if (MessageBox.Show("删除后聊天记录不再显示，确定？",
                    string.IsNullOrEmpty(title) ? "删除会话" : title,
                    MessageBoxButton.OKCancel) != MessageBoxResult.OK)
                return;
            Api.ActionPost("deletechat", new Dictionary<string, object> { { "conv_id", convId } },
                r => Dispatcher.BeginInvoke(() => ReloadRecent()), null);
        }

        // ==================================================================
        // 公共频道（安卓 PublicChannel）
        // ==================================================================

        /// 对应安卓 PublicChannel：论坛热门帖子，一列排下来，不做任何分类。
        /// 安卓以前 ACTION_VIEW 甩系统浏览器，现在开 App 自己的 ForumScreen —— 这里对应 ForumPage。
        private void ReloadHot()
        {
            if (!_hotArrived) Ui.Swap(_hotHost, host => host.Children.Add(Metro.ProgressRing()));

            Api.Action("hot", body =>
            {
                var list = new List<HotRow>();
                string err = null;
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "hot");
                    if (arr.Count == 0) arr = Json.Arr(d, "posts");   // 后端两个版本用过不同键
                    foreach (var o in arr)
                    {
                        var c = o as Dictionary<string, object>;
                        if (c != null) list.Add(HotRow.FromJson(c));
                    }
                }
                catch (Exception ex) { err = ex.Message; }

                Dispatcher.BeginInvoke(() =>
                {
                    _hotArrived = true;
                    Ui.Swap(_hotHost, host =>
                    {
                        if (list.Count == 0)
                        {
                            // 安卓空态：「还没有热门帖子」（15sp，dim，居中）
                            host.Children.Add(EmptyHint(err != null ? "载入失败：" + err : "还没有热门帖子"));
                            return;
                        }
                        for (int i = 0; i < list.Count; i++)
                        {
                            host.Children.Add(HotItemRow(list[i]));
                            host.Children.Add(Metro.Hairline());   // 安卓每条后面跟一条 Hairline
                        }
                        host.Children.Add(Metro.BottomInset(Px(8)));
                    });
                });
            }, err2 => Dispatcher.BeginInvoke(() =>
            {
                _hotArrived = true;
                Ui.Swap(_hotHost, host => host.Children.Add(EmptyHint("载入失败：" + err2)));
            }));
        }

        /// 一条热门帖子：标题（19sp，最多两行）+「作者 · ★ 票数 · N 条评论」（12sp）。
        private static UIElement HotItemRow(HotRow h)
        {
            var stack = new StackPanel { Margin = new Thickness(Metro.PageMargin, Px(13), Metro.PageMargin, Px(13)) };
            stack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(h.title) ? ("话题 " + h.id) : h.title,
                FontSize = Metro.Body,          // 19sp
                Foreground = Metro.Fg,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.WordEllipsis,
                MaxHeight = Px(46)              // 安卓 maxLines = 2
            });
            stack.Children.Add(new TextBlock
            {
                Text = (string.IsNullOrEmpty(h.author) ? "匿名" : h.author)
                       + "   ·   ★ " + h.votes
                       + "   ·   " + h.comments + " 条评论",
                FontSize = Metro.Tiny,          // 12sp
                Foreground = Metro.Dim,
                TextTrimming = TextTrimming.WordEllipsis,
                Margin = new Thickness(0, Px(5), 0, 0)
            });
            return PressRow(stack, () => Nav.To(new ForumPageV2()), null);
        }

        // ==================================================================
        // 联系人（安卓 PeopleSection）
        // ==================================================================

        /// 对应安卓 PeopleSection：
        /// 好友申请入口 + 在线 + 好友 + 聊过但还没加好友 + 「新消息」按钮 + 提示。
        /// 安卓首屏不等联系人目录（省一个往返），进这页才拉 —— 这里同样只在进页时拉。
        private void ReloadPeople()
        {
            if (!_peopleArrived) Ui.Swap(_peopleHost, host => host.Children.Add(Metro.ProgressRing()));

            // 安卓的 store.requests 由 boot 带回；WP 侧没有 boot 缓存，进这一页单独拉一次。
            Api.Action("requests", body =>
            {
                int pending = 0;
                try { pending = Json.Arr(Json.ParseObject(body), "requests").Count; }
                catch { }
                LoadPeople(pending);
            }, err => LoadPeople(0));
        }

        private void LoadPeople(int pendingRequests)
        {
            Api.Action("friends", body =>
            {
                var all = new List<Person>();
                string err = null;
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "friends");
                    if (arr.Count == 0) arr = Json.Arr(d, "users");   // 后端两个版本用过不同键
                    foreach (var o in arr)
                    {
                        var c = o as Dictionary<string, object>;
                        if (c == null) continue;
                        var p = new Person();
                        p.who = Friend.FromJson(c);                       // 名字 / 备注名沿用 Friend 的解析
                        p.online = Json.Bool(c, "online") || Json.Bool(c, "is_online");
                        // 缺字段时按「是好友」处理：action=friends 本来就只返回好友
                        p.isFriend = !c.ContainsKey("is_friend") || Json.Bool(c, "is_friend");
                        all.Add(p);
                    }
                }
                catch (Exception ex) { err = ex.Message; }

                Dispatcher.BeginInvoke(() =>
                {
                    _peopleArrived = true;
                    Ui.Swap(_peopleHost, host =>
                    {
                        if (all.Count == 0 && err != null)
                        {
                            host.Children.Add(LoadFailed(err, ReloadPeople));
                            return;
                        }

                        // —— 好友申请入口（安卓 479-506）——
                        if (pendingRequests > 0)
                        {
                            var plus = new Border
                            {
                                Width = TileRequest, Height = TileRequest, Background = Metro.Accent,
                                Child = new TextBlock
                                {
                                    Text = "+", FontSize = Metro.Body, Foreground = Metro.Fg,
                                    HorizontalAlignment = HorizontalAlignment.Center,
                                    VerticalAlignment = VerticalAlignment.Center
                                }
                            };
                            var chev = new TextBlock
                            {
                                Text = "›", FontSize = Metro.Headline, Foreground = Metro.Dim,
                                VerticalAlignment = VerticalAlignment.Center
                            };
                            // Metro.ListRow(title, subtitle, onClick, trailing, leading) —— 原生列表行
                            var entry = Metro.ListRow("好友申请", pendingRequests + " 条待处理",
                                () => Nav.To(new RequestsPageV2()), chev, plus);
                            entry.Margin = new Thickness(0, 0, 0, Metro.Gap);
                            host.Children.Add(entry);
                        }

                        // —— 在线：最多 3 个（安卓 online.take(3)）——
                        var online = new List<Person>();
                        for (int i = 0; i < all.Count; i++) if (all[i].online) online.Add(all[i]);
                        if (online.Count > 0)
                        {
                            host.Children.Add(SectionLabel("在线"));
                            host.Children.Add(PersonGrid(online.GetRange(0, Math.Min(3, online.Count))));
                            host.Children.Add(Space(Px(22)));
                        }

                        // —— 好友 / 聊过但还没加好友，分开列（安卓 526-568）——
                        // 以前不区分，用户会以为「全站所有人都是我好友」。
                        var friends = new List<Person>();
                        var others = new List<Person>();
                        for (int i = 0; i < all.Count; i++)
                        {
                            if (all[i].isFriend) friends.Add(all[i]); else others.Add(all[i]);
                        }

                        if (friends.Count > 0)
                        {
                            host.Children.Add(SectionLabel("好友 · " + friends.Count));
                            for (int i = 0; i < friends.Count; i += 3)
                                host.Children.Add(PersonGrid(friends.GetRange(i, Math.Min(3, friends.Count - i))));
                        }
                        if (others.Count > 0)
                        {
                            host.Children.Add(SectionLabel("聊过但还没加好友 · " + others.Count));
                            for (int i = 0; i < others.Count; i += 3)
                                host.Children.Add(PersonGrid(others.GetRange(i, Math.Min(3, others.Count - i))));
                        }

                        if (friends.Count == 0 && others.Count == 0)
                            host.Children.Add(Hint("还没有联系人。点下面的「新消息」搜索用户，发好友申请。"));

                        // —— 底部按钮与提示（安卓 574-578）——
                        var newChat = Metro.Button("新消息", () => Nav.To(new NewChatPageV2()));
                        newChat.Margin = new Thickness(0, Px(10), 0, Px(4));
                        host.Children.Add(newChat);
                        host.Children.Add(Hint("点探进来的标题也能进入——下一段永远是一种走法。"));
                        host.Children.Add(Metro.BottomInset(Px(8)));
                    });
                });
            }, err2 => Dispatcher.BeginInvoke(() =>
            {
                _peopleArrived = true;
                Ui.Swap(_peopleHost, host => host.Children.Add(LoadFailed(err2, ReloadPeople)));
            }));
        }

        /// 3 列磁贴网格（安卓 `Row(horizontalArrangement = spacedBy(8.dp))` + PersonTile(88.dp)，
        /// 不足 3 个时右侧留空）。WP8.1 没有 WrapPanel，用 Grid 的等分列排。
        private static UIElement PersonGrid(List<Person> people)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, Metro.Gap) };
            for (int i = 0; i < 3; i++)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (int i = 0; i < people.Count && i < 3; i++)
            {
                var cell = PersonTile(people[i]);
                cell.Margin = new Thickness(0, 0, Px(8), 0);   // 安卓 spacedBy(8.dp)
                Grid.SetColumn(cell, i);
                g.Children.Add(cell);
            }
            return g;
        }

        /// 对应安卓 PersonTile(88.dp)：方形头像 + 名字（13sp），整体可点。
        private static Button PersonTile(Person p)
        {
            var stack = new StackPanel();
            var avatar = Metro.Avatar(p.Initial(), TilePeople, p.Name());
            avatar.HorizontalAlignment = HorizontalAlignment.Left;
            stack.Children.Add(avatar);
            stack.Children.Add(new TextBlock
            {
                Text = p.Name(),
                FontSize = Metro.Micro,          // 13sp
                Foreground = Metro.Fg,
                TextTrimming = TextTrimming.WordEllipsis,
                MaxWidth = TilePeople,
                Margin = new Thickness(0, Px(5), 0, 0)
            });
            return PressRow(stack, () => OpenDirect(p), null);
        }

        /// 对应安卓 `store.openDirect(contact.id, onOpen)`：
        /// 还没有会话就先开单聊（ChatPage 在 conv_id <= 0 时会拿 peer 去 action=start）。
        private static void OpenDirect(Person p)
        {
            ChatThreadPage.ConvId = 0;
            ChatThreadPage.PeerId = p.who.user_id;
            ChatThreadPage.ConvTitle = p.Name();
            ProfilePageV2.UserId = p.who.user_id;
            ProfilePageV2.UserName = p.Name();
            Nav.To(new ChatThreadPage());
        }

        // ==================================================================
        // 动态（安卓 FeedSection + PostCard + PostComposer）
        // ==================================================================

        /// 对应安卓 FeedSection：固定头部 + 动态列表；进这一页就从服务端拉一次。
        private void ReloadFeed()
        {
            if (!_feedArrived) Ui.Swap(_feedHost, host => host.Children.Add(Metro.ProgressRing()));

            Api.Action("posts", body =>
            {
                var list = new List<Post>();
                string err = null;
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "posts"))
                    {
                        var c = o as Dictionary<string, object>;
                        if (c != null) list.Add(Post.FromJson(c));
                    }
                }
                catch (Exception ex) { err = ex.Message; }

                Dispatcher.BeginInvoke(() =>
                {
                    _feedArrived = true;
                    Ui.Swap(_feedHost, host =>
                    {
                        if (list.Count == 0 && err != null)
                        {
                            host.Children.Add(LoadFailed(err, ReloadFeed));
                            return;
                        }
                        if (list.Count == 0)
                        {
                            // 安卓空态：两行文案，15sp / lineHeight 22sp
                            host.Children.Add(new TextBlock
                            {
                                Text = "还没有动态。\n点上面的「发条动态」，发一条试试。",
                                FontSize = Metro.Caption,
                                Foreground = Metro.Dim,
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(Metro.PageMargin, Px(28), Metro.PageMargin, 0)
                            });
                            return;
                        }
                        for (int i = 0; i < list.Count; i++) host.Children.Add(PostCardUi(list[i]));
                        host.Children.Add(Metro.BottomInset(Px(8)));
                    });
                });
            }, err2 => Dispatcher.BeginInvoke(() =>
            {
                _feedArrived = true;
                Ui.Swap(_feedHost, host => host.Children.Add(LoadFailed(err2, ReloadFeed)));
            }));
        }

        /// 对应安卓 PostCard：34dp 头像 + 作者 / 时间 + 正文 + 点赞·评论行 + hairline。
        /// 安卓的配图与纯色块（post.imagePath / post.tint）在 WP8.1 端没有图片加载链路，这里不画。
        private UIElement PostCardUi(Post post)
        {
            var card = new StackPanel { Margin = new Thickness(Metro.PageMargin, Metro.Gap, Metro.PageMargin, 0) };

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var avatar = Metro.Avatar(InitialOf(post.author), AvatarPost, post.author);
            avatar.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(avatar, 0);
            head.Children.Add(avatar);

            var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Px(10), 0, 0, 0) };
            who.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(post.author) ? "匿名" : post.author,   // 17sp
                FontSize = Metro.Body,
                Foreground = Metro.Fg,
                TextTrimming = TextTrimming.WordEllipsis
            });
            who.Children.Add(new TextBlock
            {
                Text = ShortTime(post.created_at),                                  // 11sp
                FontSize = Metro.Tiny,
                Foreground = Metro.Dim
            });
            Grid.SetColumn(who, 1);
            head.Children.Add(who);

            var body = new TextBlock
            {
                Text = post.text,                                                   // 15sp
                FontSize = Metro.Caption,
                Foreground = Metro.Fg,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, Px(8), 0, 0)
            };

            // 整张卡片可点进详情（安卓 clickable(onOpen)）。点赞行放在这个按钮外面：
            // Silverlight 里 Button 套 Button，内层的点击会被外层吃掉，所以不嵌套。
            var tappable = new StackPanel();
            tappable.Children.Add(head);
            tappable.Children.Add(body);
            card.Children.Add(PressRow(tappable, () =>
            {
                PostPageV2.PostId = post.post_id;
                Nav.To(new PostPageV2());
            }, null));

            // —— 点赞 / 评论行（安卓 760-779）——
            var actions = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                Margin = new Thickness(0, Px(9), 0, Px(6))
            };

            int postId = post.post_id;
            var like = new Button
            {
                Content = new TextBlock
                {
                    Text = post.liked ? "★" : "☆",
                    FontSize = Metro.Caption,
                    Foreground = post.liked ? Metro.Accent : Metro.Dim
                },
                Background = Metro.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0)
            };
            like.Click += (s, e) => ToggleLike(postId);
            actions.Children.Add(like);

            actions.Children.Add(MetaText(post.likes.ToString(), Px(4)));
            actions.Children.Add(MetaText("评论", Px(18)));
            actions.Children.Add(MetaText(post.comments.ToString(), Px(5)));

            card.Children.Add(actions);
            card.Children.Add(Metro.Hairline());
            return card;
        }

        /// 安卓 store.toggleLike(post.id) → action=like
        private void ToggleLike(int postId)
        {
            Api.ActionPost("like", new Dictionary<string, object> { { "post_id", postId } },
                r => Dispatcher.BeginInvoke(() => ReloadFeed()), null);
        }

        /// 对应安卓 PostComposer（Dialog）：顶部 accent 条 + 标题 + 输入框 + 取消 / 发布。
        /// WP8.1 侧不做「选图 → 裁剪 → 上传」这条链（PhotoChooserTask 在本页没有依赖），只发文字。
        private void ShowComposer()
        {
            var panel = new StackPanel
            {
                Background = Metro.Bg,
                Margin = new Thickness(Metro.PageMargin, 0, Metro.PageMargin, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            panel.MouseLeftButtonUp += (s, e) => e.Handled = true;   // 点面板本身不算「点空白」

            panel.Children.Add(new Border { Height = Px(4), Background = Metro.Accent });   // 安卓顶部 4dp accent 条

            var inner = new StackPanel { Margin = new Thickness(Metro.PageMargin) };
            inner.Children.Add(new TextBlock
            {
                Text = "发条动态",                   // 26sp
                FontSize = Metro.Headline,
                Foreground = Metro.Fg,
                FontFamily = new FontFamily("Segoe UI Light"),
                Margin = new Thickness(0, 0, 0, Metro.Gap)
            });

            var field = Metro.TextBox_("说点什么…");
            inner.Children.Add(field.Root);

            var status = new TextBlock { FontSize = Metro.Micro, Foreground = Metro.Danger };
            inner.Children.Add(status);

            var buttons = new Grid { Margin = new Thickness(0, Metro.Gap, 0, 0) };
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var cancel = Metro.Button("取消", HideOverlay);
            cancel.Background = Metro.Card;                     // 安卓 filled = false 的那个按钮
            cancel.Margin = new Thickness(0, 0, Metro.Gap / 2, 0);
            Grid.SetColumn(cancel, 0);
            buttons.Children.Add(cancel);

            var publish = Metro.Button("发布", () =>
            {
                string text = field.Value.Trim();
                if (text.Length == 0) { status.Text = "说点什么再发"; return; }
                status.Text = "发布中…";
                Api.ActionPost("posts", new Dictionary<string, object> { { "text", text } }, r =>
                {
                    Dispatcher.BeginInvoke(() => { HideOverlay(); ReloadFeed(); });
                }, e2 => Dispatcher.BeginInvoke(() => status.Text = "发布失败：" + e2));
            });
            publish.Margin = new Thickness(Metro.Gap / 2, 0, 0, 0);
            Grid.SetColumn(publish, 1);
            buttons.Children.Add(publish);

            inner.Children.Add(buttons);
            panel.Children.Add(inner);
            ShowOverlay(panel);
        }

        // ==================================================================
        // 我（安卓 MeSection）
        // ==================================================================

        /// 对应安卓 MeSection：昵称（40sp）+ #uid（13sp）+「个人资料」按钮。
        private void ReloadMe()
        {
            Ui.Swap(_meHost, host =>
            {
                var me = Api.Me;

                host.Children.Add(new TextBlock
                {
                    Text = me != null && me.username != "" ? me.username : "我",   // 40sp
                    FontSize = Metro.Title,
                    Foreground = Metro.Fg,
                    FontFamily = new FontFamily("Segoe UI Light"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(Metro.PageMargin, Px(8), Metro.PageMargin, 0)
                });

                host.Children.Add(new TextBlock
                {
                    Text = me != null && me.id > 0 ? "#" + me.id : "",             // 13sp
                    FontSize = Metro.Micro,
                    Foreground = Metro.Dim,
                    Margin = new Thickness(Metro.PageMargin, Px(4), Metro.PageMargin, 0)
                });

                var profile = Metro.Button("个人资料", () => Nav.To(new MePageV2()));
                profile.Margin = new Thickness(Metro.PageMargin, Metro.PageMargin, Metro.PageMargin, 0);
                host.Children.Add(profile);

                host.Children.Add(Metro.BottomInset(Px(8)));
            });
        }

        // ==================================================================
        // 私有通用构件（Metro 契约里没有的，只在这里用原生基础控件补）
        // ==================================================================

        /// 对应安卓 `Modifier.combinedClickable(onClick, onLongClick)`：
        /// 原生 Button 承载内容；按住 550ms 触发长按（与 Ui.HoldRow 同一套手势判定）。
        private static Button PressRow(UIElement content, Action onTap, Action onHold)
        {
            var b = new Button
            {
                Content = content,
                Background = Metro.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            if (onHold == null)
            {
                if (onTap != null) b.Click += (s, e) => onTap();
                return b;
            }

            bool held = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                held = true;
                onHold();
            };

            b.AddHandler(UIElement.ManipulationStartedEvent,
                new EventHandler<System.Windows.Input.ManipulationStartedEventArgs>(
                    (s, e) => { held = false; timer.Start(); }), true);
            b.AddHandler(UIElement.ManipulationCompletedEvent,
                new EventHandler<System.Windows.Input.ManipulationCompletedEventArgs>(
                    (s, e) => { timer.Stop(); }), true);
            b.AddHandler(UIElement.ManipulationDeltaEvent,
                new EventHandler<System.Windows.Input.ManipulationDeltaEventArgs>(
                    (s, e) => { timer.Stop(); }), true);

            b.Click += (s, e) =>
            {
                timer.Stop();
                if (held) { held = false; return; }   // 长按已经处理过，别再当成轻点
                if (onTap != null) onTap();
            };
            return b;
        }

        /// 对应安卓 MetroContextMenu：一列菜单项，点空白关闭。
        /// WP8.1 引用库里没有 ContextMenu，用遮罩层 + Metro.ListRow 拼（基础控件仍是原生的）。
        private void ShowMenu(string[] items, Action<int> onSelect)
        {
            var panel = new StackPanel
            {
                Background = Metro.Card,
                Margin = new Thickness(Metro.PageMargin * 2, 0, Metro.PageMargin * 2, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            panel.MouseLeftButtonUp += (s, e) => e.Handled = true;

            for (int i = 0; i < items.Length; i++)
            {
                int idx = i;
                panel.Children.Add(Metro.ListRow(items[i], null, () =>
                {
                    HideOverlay();
                    onSelect(idx);
                }));
                if (i < items.Length - 1) panel.Children.Add(Metro.Hairline());
            }
            ShowOverlay(panel);
        }

        private void ShowOverlay(UIElement content)
        {
            _overlay.Children.Clear();
            _overlay.Children.Add(content);
            _overlay.Visibility = Visibility.Visible;
        }

        private void HideOverlay()
        {
            // 注意：这里清空的是「遮罩层」本身（菜单 / 对话框），不是列表 ——
            // 五个列表一律走 Ui.Swap，页面里没有一处 host.Children.Clear() 再逐条加。
            _overlay.Children.Clear();
            _overlay.Visibility = Visibility.Collapsed;
        }

        /// 对应安卓 LoadFailed：居中「载入失败」+ 原因 + 重试。
        private static UIElement LoadFailed(string error, Action retry)
        {
            var box = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(Metro.PageMargin, Metro.PageMargin, Metro.PageMargin, 0)
            };
            box.Children.Add(new TextBlock
            {
                Text = "载入失败",              // 23sp
                FontSize = Metro.Headline,
                Foreground = Metro.Dim,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            box.Children.Add(new TextBlock
            {
                Text = error,                   // 13sp
                FontSize = Metro.Micro,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, Px(4), 0, Px(14))
            });
            var retryButton = Metro.Button("重试", retry);
            retryButton.HorizontalAlignment = HorizontalAlignment.Center;
            box.Children.Add(retryButton);
            return box;
        }

        /// 空态一行灰字（安卓 PublicChannel 的 Box(fillMaxSize, center) + 15sp）
        private static UIElement EmptyHint(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = Metro.Caption,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(Metro.PageMargin, Px(28), Metro.PageMargin, 0)
            };
        }

        /// 小提示（安卓 ui/Hint）
        private static UIElement Hint(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = Metro.Micro,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, Px(6), 0, Px(6))
            };
        }

        /// 分区标题（安卓 Text(..., letterSpacing = 2.sp) 的 MetroSemilight 小标题）
        private static TextBlock SectionLabel(string text)
        {
            var t = Metro.Overline(text);
            t.Margin = new Thickness(0, 0, 0, Px(10));
            return t;
        }

        /// 纵向留白（安卓 Spacer(Modifier.height(...))）
        private static FrameworkElement Space(double height)
        {
            return new Border { Height = height };
        }

        /// 点赞行里的计数 / 标签
        private static TextBlock MetaText(string text, double leftMargin)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = Metro.Tiny,          // 12sp
                Foreground = Metro.Dim,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(leftMargin, 0, 0, 0)
            };
        }

        /// 时间列：安卓直接拿服务端给的 chat.time（「09:15」/「yesterday」）。
        /// WP 侧服务端只给 'YYYY-MM-DD HH:MM:SS'，这里按字符串裁：当天显示 HH:MM，其余显示 MM-DD。
        private static string ShortTime(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length < 16) return s;
            string day = s.Substring(0, 10);
            return day == DateTime.Now.ToString("yyyy-MM-dd") ? s.Substring(11, 5) : s.Substring(5, 5);
        }

        private static string InitialOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            string t = name.Trim();
            return t.Length == 0 ? "?" : t.Substring(0, 1).ToUpperInvariant();
        }

        // ==================================================================
        // 数据补充（Models.cs 冻结，不能改，所以在页面里按 JSON 字段兜底）
        // ==================================================================

        /// 联系人行数据。安卓 Contact 有 online / isFriend 两个标记，WP 的 Friend 模型没有，
        /// 这里按 JSON 字段兜底解析；名字 / 备注名继续交给 Friend.FromJson。
        private class Person
        {
            public Friend who;
            public bool online;
            public bool isFriend;

            public string Name() { return who.DisplayName(); }
            public string Initial() { return who.Initial(); }
        }

        /// 公共频道条目。安卓 PublicChannel 用的是 Post（title / author / votes / comments），
        /// WP 的 HotItem 只有 title / subtitle / heat，这里按字段名兜底解析，两版后端都能吃。
        private class HotRow
        {
            public int id;
            public string title = "";
            public string author = "";
            public int votes;
            public int comments;

            public static HotRow FromJson(Dictionary<string, object> d)
            {
                var h = new HotRow();
                h.id = ChatItem.PickInt(d, "id", "post_id", "channel_id");
                h.title = ChatItem.PickStr(d, "title", "name");
                h.author = ChatItem.PickStr(d, "author", "username", "nickname", "name", "subtitle");
                h.votes = ChatItem.PickInt(d, "votes", "heat", "hot", "likes");
                h.comments = ChatItem.PickInt(d, "comments", "comment_count", "replies");
                return h;
            }
        }
    }
}
