using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Phone.Controls;

namespace SChat
{
    /// <summary>
    /// 对话页 —— 照安卓 app/src/main/java/com/mango/chat/feature/chat/ChatScreen.kt（1494 行）直译。
    ///
    /// 结构对照（安卓 composable → 本文件方法）：
    ///   ChatScreen()                 → 构造函数（三行栅格：ChatHeader / 消息列表 / Composer）
    ///   ChatHeader()      :554-644   → BuildHeader()      顶栏：返回 + overline + 状态 + 大标题 + 头像
    ///   EmptyConversation():682-730  → EmptyState()       空会话 / 载入失败 + 重试
    ///   DaySeparator()               → DaySeparator()     「今天 ————」
    ///   SystemLine()      :732-743   → SystemLine()       系统消息（居中灰字）
    ///   MessageItem()     :762-965   → MessageItem()      一行 = 发送者名字 + 气泡 + 时间
    ///   MessageBubble()   :829-965   → Bubble()           直角气泡（对方 Metro.Bubble / 自己 Metro.Accent）
    ///   TypingBubble()    :1241-1259 → TypingBubble()     打字指示器
    ///   Composer()        :1261-1358 → BuildComposer()    输入栏：@ / + / 输入框 / 发送
    ///   SendButton()      :1447-1473 → Metro.Button（accent 方块 + 箭头）
    ///
    /// 硬性约定（见 ../Metro-API.md 与 ./README.md）：
    ///   · 只用 Metro.* 构件与原生控件，不手拼「看起来像」的控件；
    ///   · 字号/间距一律由 Metro.* 常量组合（见下面「尺寸推导」，页面里不出现裸数字）；
    ///   · 列表用 Ui.Swap 原子替换，绝不 Clear 后逐条加；
    ///   · 每次渲染都 new 控件，不复用实例；
    ///   · 顶部留 20px 让开状态栏；导航走 Nav.To / Nav.Back。
    /// </summary>
    public class ChatThreadPage : PhoneApplicationPage
    {
        // =====================================================================
        // 入口参数（与旧 ChatThreadPage.ConvId / CurrentPeer / CurrentTitle 同义，
        // 这样别的页面照老写法设完静态字段再 new 就能进来）
        // =====================================================================
        public static int ConvId;
        public static int PeerId;
        public static string ConvTitle = "";

        // =====================================================================
        // 尺寸推导：全部由 Metro.* 常量组合，页面里不写裸数字
        // （安卓 360dp ↔ WP8.1 480，×1.333；注释里标出对应的安卓 dp）
        // =====================================================================
        private const double StatusInset = 20;                            // Metro-API.md 规则 5：让开状态栏
        private const double SideNear = Metro.Gap;                        // 近侧留白 12dp（安卓 16dp）
        private const double SideFar = Metro.PageMargin * 2 + Metro.Gap;  // 远侧留白 60dp（安卓 56dp）
        private const double BubbleMax = Metro.PageMargin * 12;           // 气泡最大宽 288dp（安卓 292dp）
        private const double TightGap = Metro.Gap / 4;                    // 同人连发收紧到 3dp（安卓 3dp）
        private const double AvatarSize = Metro.PageMargin * 2;           // 头像 48dp（安卓 46dp）
        private const double HitSize = Metro.PageMargin * 2;              // 返回 / + / 发送 48dp（安卓 44/40/48dp）
        private const double MentionSize = Metro.PageMargin + Metro.Gap;  // 「@」36dp（安卓 34dp）
        private const double HeaderRow = Metro.PageMargin * 2;            // 顶栏首行 48dp（安卓 44dp）
        private const double RingWidth = BubbleMax / 2;                   // 打字条宽 144dp（安卓 dots 132dp）

        /// 轮询间隔。安卓靠 ChatStore 的推送，WP8.1 只有轮询（沿用旧 ChatPage 的 5 秒）。
        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

        // =====================================================================
        // 状态
        // =====================================================================
        private readonly StackPanel _list = new StackPanel();          // 消息行宿主（Ui.Swap 的目标）
        private readonly ScrollViewer _scroll;
        // 下面这些在 BuildHeader()/BuildComposer() 里创建（ctor 里调用），所以不能是 readonly
        private TextBlock _notice;                                     // 输入栏上方的提示（发送中 / 失败）
        private TextBlock _titleText;
        private TextBlock _overline;
        private TextBlock _status;
        private readonly StackPanel _avatarHost = new StackPanel();    // 头像宿主（换标题时整体重画）
        private Button _at;
        private Button _send;
        private Metro.TextBoxField _input;
        private readonly DispatcherTimer _timer = new DispatcherTimer();

        private readonly List<Row> _rows = new List<Row>();            // 已载入的消息（正序）
        private readonly HashSet<int> _seen = new HashSet<int>();      // 去重（轮询可能重复下发）
        private readonly HashSet<long> _recalled = new HashSet<long>();// 安卓 store.recalls

        private int _convId;
        private int _peerId;
        private string _title = "";
        private string _peerName = "";
        private bool _isGroup;
        private int _members;
        private int _lastId;            // 本会话最大 msg_id，增量同步的 since
        private string _loadError = ""; // 拉取失败原因（安卓 store.loadError）

        /// 当前打开的对话页：打字状态是静态的推送入口，需要能刷到实例上。
        private static ChatThreadPage _open;

        /// 安卓 store.typing[chatId]：convId → 正在输入的人名（"" = 不知道是谁）。
        private static readonly Dictionary<int, string> TypingMap = new Dictionary<int, string>();

        // =====================================================================
        // 构造：对应 ChatScreen() 的 Column { ChatHeader / LazyColumn / Composer }
        // =====================================================================
        public ChatThreadPage() : this(ConvId, ConvTitle, PeerId) { }

        public ChatThreadPage(int convId, string title, int peerId)
        {
            _convId = convId;
            _title = title == null ? "" : title;
            _peerId = peerId;
            Background = Metro.Bg;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                                  // 顶栏
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });             // 消息列表
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                                  // 输入栏

            // ---- 行 0：顶栏（安卓 ChatHeader）----
            var head = BuildHeader();
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            // ---- 行 1：消息列表（安卓 LazyColumn，contentPadding top 4 / bottom 10）----
            _scroll = new ScrollViewer
            {
                Content = _list,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Metro.Bg,
                Margin = new Thickness(0, Metro.Gap / 2, 0, Metro.Gap / 2)
            };
            Grid.SetRow(_scroll, 1);
            root.Children.Add(_scroll);

            // ---- 行 2：输入栏（安卓 Composer）----
            var composer = BuildComposer();
            Grid.SetRow(composer, 2);
            root.Children.Add(composer);

            Content = root;

            // 先画一帧空态，等网络回来再原子替换 —— 不让页面在等数据时是白的
            RenderThread();

            _timer.Interval = PollInterval;
            _timer.Tick += (s, e) => Poll(false);

            Loaded += (s, e) =>
            {
                _open = this;
                // 正在看这个会话，别再为它弹提醒（沿用旧 ChatPage 的约定）
                Notify.OpenConv = _convId;
                if (_convId <= 0 && _peerId > 0)
                {
                    StartDirect(_peerId);
                    return;
                }
                LoadChatMeta();
                Poll(true);
                _timer.Start();
            };

            Unloaded += (s, e) =>
            {
                _timer.Stop();
                if (ReferenceEquals(_open, this)) _open = null;
                Notify.OpenConv = 0;
            };
        }

        // =====================================================================
        // 顶栏 —— 安卓 ChatHeader()：返回 + Overline + 状态（正在输入…/N 人）+ 大标题 + 头像
        // =====================================================================
        private FrameworkElement BuildHeader()
        {
            var head = new StackPanel
            {
                // 顶部 StatusInset 让开状态栏（Metro-API.md 规则 5，安卓是 padding top = 52dp）
                Margin = new Thickness(Metro.Gap, StatusInset, Metro.PageMargin, 0)
            };

            // 第一行：← + 「消息 / 群聊」+ 状态（安卓 ChatHeader:577-592）
            var top = new Grid { Height = HeaderRow };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 返回：原生 Button（Metro 里没有图标按钮构件，Button 就是最原生的可点控件）
            var back = new Button
            {
                Content = "\u2190", FontSize = Metro.Headline, Foreground = Metro.Fg,
                Background = Metro.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(0), Width = HitSize, Height = HitSize
            };
            back.Click += (s, e) => Nav.Back();
            Grid.SetColumn(back, 0);
            top.Children.Add(back);

            // 安卓 Overline(群聊 / 消息, color = subtle)
            _overline = Metro.Overline("消息");
            _overline.Foreground = Metro.Dim;
            _overline.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_overline, 1);
            top.Children.Add(_overline);

            // 状态位：打字时 accent「正在输入…」，群聊「N 人」；单聊的在线状态本端拿不到（见类末尾清单）
            _status = new TextBlock
            {
                Text = "", FontSize = Metro.Micro, Foreground = Metro.Dim,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(Metro.Gap, 0, 0, 0)
            };
            Grid.SetColumn(_status, 2);
            top.Children.Add(_status);
            head.Children.Add(top);

            // 第二行：大标题（安卓 fontSize 46sp → 用 Metro.TitleXl）+ 方形头像（安卓 ChatAvatar 46dp）
            var nameRow = new Grid { Margin = new Thickness(Metro.Gap, 0, 0, Metro.Gap) };
            nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _titleText = new TextBlock
            {
                Text = _title, FontSize = Metro.TitleXl, Foreground = Metro.Fg,
                FontFamily = new FontFamily("Segoe UI Light"),
                TextTrimming = TextTrimming.WordEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            // 安卓：点标题 → 群聊进群信息，单聊进联系人资料（ChatHeader:612-616）
            _titleText.MouseLeftButtonUp += (s, e) => OpenInfo();
            Grid.SetColumn(_titleText, 0);
            nameRow.Children.Add(_titleText);

            _avatarHost.VerticalAlignment = VerticalAlignment.Center;
            Ui.Swap(_avatarHost, host => host.Children.Add(Metro.Avatar(Initial(), AvatarSize)));
            // 安卓头像本身也是入口（ChatHeader:629-639）
            _avatarHost.MouseLeftButtonUp += (s, e) => OpenInfo();
            Grid.SetColumn(_avatarHost, 1);
            nameRow.Children.Add(_avatarHost);
            head.Children.Add(nameRow);

            // 分隔线（安卓 ChatHeader:642 Hairline）
            var hair = Metro.Hairline();
            hair.Margin = new Thickness(0, Metro.Gap / 2, 0, 0);
            head.Children.Add(hair);

            return head;
        }

        /// 安卓 ChatHeader 的 MetroSwap(status)：状态随打字 / 成员数变化，只改文本不重建整栏。
        private void RenderStatus()
        {
            string typing = TypingSender(_convId);
            if (typing != null)
            {
                _status.Text = _isGroup && typing.Length > 0 ? typing + " 正在输入…" : "正在输入…";
                _status.Foreground = Metro.Accent;   // 安卓：typing 时用 accent
            }
            else if (_isGroup && _members > 0)
            {
                _status.Text = _members + " 人";
                _status.Foreground = Metro.Dim;
            }
            else
            {
                _status.Text = "";
            }
        }

        // =====================================================================
        // 输入栏 —— 安卓 Composer()：Hairline + Row{ @ / + / 输入框 / 发送 }
        // =====================================================================
        private FrameworkElement BuildComposer()
        {
            var bar = new StackPanel();
            bar.Children.Add(Metro.Hairline());

            // 提示行：安卓把「上传中 N%」「发送失败」画在气泡下面（MessageBubble:936-952）；
            // WP8.1 没有逐条消息的投递状态，统一放在输入栏上方一行。
            _notice = new TextBlock
            {
                Text = "", FontSize = Metro.Tiny, Foreground = Metro.Dim,
                Visibility = Visibility.Collapsed,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(Metro.PageMargin, Metro.Gap / 2, Metro.PageMargin, 0)
            };
            bar.Children.Add(_notice);

            var row = new Grid
            {
                // 安卓 Row padding(horizontal 12dp, vertical 10dp)
                Margin = new Thickness(Metro.Gap, Metro.Gap, Metro.Gap, Metro.Gap)
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                              // @
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                              // +
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });         // 输入框
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                              // 发送

            // 「@」：安卓只在群聊里给 onMention（Composer:1289-1296）
            _at = new Button
            {
                Content = "@", FontSize = Metro.Body, Foreground = Metro.Accent,
                Background = Metro.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(0), Width = MentionSize, Height = MentionSize,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            _at.Click += (s, e) => Mention();
            Grid.SetColumn(_at, 0);
            row.Children.Add(_at);

            // 「+」附件：安卓 Composer:1297-1304 的 attach → MetroListBox{图片/文件/语音}。
            // WP8.1 只有 PhotoChooserTask（没有通用文件选择器、没有录音 API），所以直接进相册。
            var plus = new Button
            {
                Content = "+", FontSize = Metro.Headline, Foreground = Metro.Accent,
                Background = Metro.Transparent, BorderThickness = new Thickness(0),
                Padding = new Thickness(0), Width = HitSize, Height = HitSize,
                VerticalAlignment = VerticalAlignment.Center
            };
            plus.Click += (s, e) => Attach();
            Grid.SetColumn(plus, 1);
            row.Children.Add(plus);

            // 输入框：Metro.TextBox_ 已处理 placeholder + 透明底模板 + 2px 直角边框（Metro.cs:139-207）
            _input = Metro.TextBox_("输入消息");
            // TextBoxField 默认带底部 Gap（那是给竖排表单用的），放进横向输入栏要清零，否则整行被撑高
            _input.Root.Margin = new Thickness(0);
            _input.Root.VerticalAlignment = VerticalAlignment.Center;
            // 安卓 KeyboardActions(onSend) / ImeAction.Send：回车即发
            _input.Text.KeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; DoSend(); }
            };
            // 安卓 onFocusChanged（Composer:1323-1326）：聚焦时边框转 accent，同时滚到底
            _input.Text.GotFocus += (s, e) =>
            {
                _input.Root.BorderBrush = Metro.Accent;
                ScrollToBottom();
            };
            _input.Text.LostFocus += (s, e) => _input.Root.BorderBrush = Metro.Dim;
            Grid.SetColumn(_input.Root, 2);
            row.Children.Add(_input.Root);

            // 发送：安卓 SendButton（accent 方块 + 箭头，draft 空时禁用，Composer:1344）
            _send = Metro.Button("\u2192", DoSend, false);
            _send.FontSize = Metro.Headline;
            _send.Width = HitSize;
            _send.Height = HitSize;
            _send.HorizontalAlignment = HorizontalAlignment.Right;
            _send.VerticalAlignment = VerticalAlignment.Center;
            _send.Margin = new Thickness(Metro.Gap, 0, 0, 0);
            Grid.SetColumn(_send, 3);
            row.Children.Add(_send);

            // 草稿空/非空切换发送按钮的可用态（安卓 SendButton:1448-1456 的 enabled + 背景色）
            _input.Text.TextChanged += (s, e) =>
            {
                bool on = _input.Value.Trim().Length > 0;
                _send.IsEnabled = on;
                _send.Background = on ? Metro.Accent : Metro.Card;
            };

            bar.Children.Add(row);
            return bar;
        }

        // =====================================================================
        // 消息列表 —— 安卓 LazyColumn + MessageItem / DaySeparator / SystemLine
        // 整屏用 Ui.Swap 原子替换（Metro-API.md 规则 3）
        // =====================================================================
        private void RenderThread()
        {
            Ui.Swap(_list, host =>
            {
                if (_rows.Count == 0 && TypingSender(_convId) == null)
                {
                    host.Children.Add(EmptyState());
                    return;
                }

                string day = null;
                Row prev = null;
                foreach (var r in _rows)
                {
                    string d = DayLabel(r.m.created_at);
                    if (d != "" && d != day) { day = d; host.Children.Add(DaySeparator(d)); }

                    if (r.m.kind == "system")
                    {
                        host.Children.Add(SystemLine(r));
                    }
                    else
                    {
                        // 安卓 MessageBubble:854：同一个人连发时上方间距收紧
                        bool grouped = prev != null && prev.m.kind != "system" && prev.m.from_id == r.m.from_id;
                        host.Children.Add(MessageItem(r, grouped));
                    }
                    prev = r;
                }

                // 安卓 LazyColumn 末尾的 typing item（ChatScreen:391-393）
                if (TypingSender(_convId) != null) host.Children.Add(TypingBubble());
            });
        }

        /// 安卓 MessageItem()：一行 = 发送者名字 + 气泡 + 时间，自己靠右、对方靠左。
        private FrameworkElement MessageItem(Row r, bool grouped)
        {
            Msg m = r.m;
            bool mine = m.Mine();

            var col = new StackPanel
            {
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = new Thickness(
                    mine ? SideFar : SideNear,
                    grouped ? TightGap : Metro.Gap,
                    mine ? SideNear : SideFar,
                    0)
            };

            // 发送者名字：安卓 MessageBubble:845 是 isGroup && !fromMe && !grouped，
            // 这里按本页要求「每条消息都带发送者名字」放宽成「群聊里对方每条都画名字」。
            if (_isGroup && !mine)
            {
                col.Children.Add(new TextBlock
                {
                    Text = SenderName(m),
                    FontSize = Metro.Tiny,
                    Foreground = Metro.Dim,
                    Margin = new Thickness(Metro.FieldPaddingH, 0, 0, TightGap)
                });
            }

            col.Children.Add(Bubble(r, mine));
            col.Children.Add(TimeLine(m, mine));
            return col;
        }

        /// 安卓 MessageBubble()：直角气泡（对方 Metro.Bubble / 自己 Metro.Accent）+ 引用块 + 正文。
        private FrameworkElement Bubble(Row r, bool mine)
        {
            Msg m = r.m;
            var body = new StackPanel();

            // 引用回复（安卓 MessageBubble:905-928；服务端 sync 会带 quote_text / quote_who）
            if (r.quoteId > 0 && r.quoteText != "")
            {
                body.Children.Add(new TextBlock
                {
                    Text = "回复 " + (r.quoteWho == "" ? "对方" : r.quoteWho),
                    FontSize = Metro.Tiny,
                    Foreground = mine ? Metro.Fg : Metro.Accent,
                    Margin = new Thickness(0, 0, 0, TightGap)
                });
                body.Children.Add(new TextBlock
                {
                    Text = Truncate(r.quoteText, 40),
                    FontSize = Metro.Tiny,
                    Foreground = mine ? Metro.Fg : Metro.Dim,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, TightGap)
                });
            }

            // 撤回（安卓 store.recall 把正文换成「你撤回了一条消息」）
            bool recalled = _recalled.Contains(m.msg_id);
            body.Children.Add(new TextBlock
            {
                Text = recalled ? "已撤回" : m.DisplayText(),
                FontSize = Metro.Body,
                Foreground = recalled ? Metro.Dim : Metro.Fg,
                TextWrapping = TextWrapping.Wrap
            });

            return new Border
            {
                // 对方气泡 = Metro.Bubble（#262628）；自己 = Metro.Accent（安卓 colors.accent）
                Background = mine ? Metro.Accent : Metro.Bubble,
                // 直角：安卓是 RoundedCornerShape(2.dp)，视觉上就是直角，这里按契约做 0 圆角
                CornerRadius = new CornerRadius(0),
                MaxWidth = BubbleMax,
                // 安卓气泡内边距 13dp / 9dp → 用 Metro 的 12dp / 12dp 档位
                Padding = new Thickness(Metro.FieldPaddingH, Metro.Gap, Metro.FieldPaddingH, Metro.Gap),
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Child = body
            };
        }

        /// 气泡下方的时间（安卓 MessageBubble:929-935，10sp → Metro.Tiny）。
        private FrameworkElement TimeLine(Msg m, bool mine)
        {
            return new TextBlock
            {
                Text = Clock(m.created_at),
                FontSize = Metro.Tiny,
                Foreground = Metro.Dim,
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = new Thickness(0, TightGap, 0, 0)
            };
        }

        /// 安卓 DaySeparator(label)：「今天」+ 一条 hairline。
        private FrameworkElement DaySeparator(string label)
        {
            var g = new Grid { Margin = new Thickness(SideNear, Metro.Gap, SideNear, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var text = new TextBlock
            {
                Text = label, FontSize = Metro.Tiny, Foreground = Metro.Dim,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(text, 0);
            g.Children.Add(text);

            var line = Metro.Hairline();
            line.VerticalAlignment = VerticalAlignment.Center;
            line.Margin = new Thickness(Metro.Gap, 0, 0, 0);
            Grid.SetColumn(line, 1);
            g.Children.Add(line);
            return g;
        }

        /// 安卓 SystemLine()：整行居中的小灰字。
        private FrameworkElement SystemLine(Row r)
        {
            return new TextBlock
            {
                Text = r.m.text,
                FontSize = Metro.Tiny,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(Metro.PageMargin, Metro.Gap, Metro.PageMargin, 0)
            };
        }

        /// 安卓 TypingBubble()：对方气泡里滚动的点。
        /// Metro.cs 没有 MetroProgressDots，这里用 Metro.ProgressRing()（原生不确定进度条）——
        /// 同一个语义（「还在进行中」）的 WP 原生表达，而不是手拼一排假点。
        private FrameworkElement TypingBubble()
        {
            var body = new StackPanel();
            string who = TypingSender(_convId);
            if (_isGroup && who != null && who.Length > 0)
            {
                body.Children.Add(new TextBlock
                {
                    Text = who, FontSize = Metro.Tiny, Foreground = Metro.Dim,
                    Margin = new Thickness(Metro.FieldPaddingH, 0, 0, TightGap)
                });
            }

            var ring = Metro.ProgressRing();
            ring.Width = RingWidth;
            ring.VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(ring);

            var bubble = new Border
            {
                Background = Metro.Bubble,                 // 安卓 incomingBubble()
                CornerRadius = new CornerRadius(0),        // 直角
                MaxWidth = BubbleMax,
                Padding = new Thickness(Metro.FieldPaddingH, Metro.Gap, Metro.FieldPaddingH, Metro.Gap),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = body
            };

            var wrap = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(SideNear, Metro.Gap, SideFar, 0)
            };
            wrap.Children.Add(bubble);
            return wrap;
        }

        /// 安卓 EmptyConversation()：没有消息 ≠ 载入失败（这个区分是踩过坑的）。
        private FrameworkElement EmptyState()
        {
            var sp = new StackPanel
            {
                Margin = new Thickness(Metro.PageMargin, Metro.PageMargin * 4, Metro.PageMargin, 0)
            };

            if (_loadError == "")
            {
                sp.Children.Add(new TextBlock
                {
                    Text = "还没有消息", FontSize = Metro.Headline, Foreground = Metro.Dim,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                sp.Children.Add(new TextBlock
                {
                    Text = _isGroup ? "跟大家打个招呼" : "跟 " + _title + " 打个招呼",
                    FontSize = Metro.Caption, Foreground = Metro.Dim,
                    TextWrapping = TextWrapping.Wrap,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, Metro.Gap / 2, 0, 0)
                });
                return sp;
            }

            sp.Children.Add(new TextBlock
            {
                Text = "载入失败", FontSize = Metro.Headline, Foreground = Metro.Dim,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = _loadError, FontSize = Metro.Tiny, Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, Metro.Gap / 2, 0, 0)
            });
            var retry = Metro.Button("重试", () => Poll(true));
            retry.Margin = new Thickness(0, Metro.Gap, 0, 0);
            sp.Children.Add(retry);
            return sp;
        }

        // =====================================================================
        // 数据：同步 / 发送 / 撤回 / 附件 / 会话元信息
        // =====================================================================

        /// 拉消息。安卓 ChatStore.sync(chatId, since) → action=sync&conv=<id>&since=<n>。
        /// 注意：Api.cs 的 Api.Sync(since) 封装不带 conv（会跨会话取 500 条），
        /// 所以这里直接用 Api.Action 拼同一个端点，字段解析仍复用 Msg.FromJson。
        private void Poll(bool initial)
        {
            if (_convId <= 0) return;
            if (initial)
            {
                _rows.Clear();
                _seen.Clear();
                _recalled.Clear();
                _lastId = 0;
            }

            string action = "sync&conv=" + _convId + "&since=" + (initial ? 0 : _lastId);
            Api.Action(action, body =>
            {
                var batch = new List<Row>();
                string error = "";
                try
                {
                    var d = Json.ParseObject(body);
                    error = Json.Str(d, "error");
                    foreach (var o in Json.Arr(d, "messages"))
                    {
                        var mo = o as Dictionary<string, object>;
                        if (mo != null) batch.Add(Row.FromJson(mo));
                    }
                }
                catch (Exception ex) { error = ex.Message; }

                Dispatcher.BeginInvoke(() =>
                {
                    if (error != "")
                    {
                        _loadError = error;
                        RenderThread();
                        return;
                    }
                    _loadError = "";

                    bool appended = false;
                    foreach (var r in batch)
                    {
                        if (r.m.conv_id > 0 && r.m.conv_id != _convId) continue;
                        if (!_seen.Add(r.m.msg_id)) continue;
                        _rows.Add(r);
                        if (r.m.msg_id > _lastId) _lastId = r.m.msg_id;
                        appended = true;
                    }
                    if (appended) _rows.Sort((a, b) => a.m.msg_id.CompareTo(b.m.msg_id));

                    // 撤回列表：安卓 store.recalls（Api.Recalls 已封装好）
                    Api.Recalls(_convId, ids =>
                    {
                        if (ids == null || ids.Count == 0) return;
                        Dispatcher.BeginInvoke(() =>
                        {
                            bool changed = false;
                            foreach (var id in ids) { if (_recalled.Add(id)) changed = true; }
                            if (changed) RenderThread();
                        });
                    }, null);

                    RenderThread();
                    // 安卓的 stickToBottom：新消息 / 首次进会话 / 自己刚发 → 滚到底
                    if (appended || initial) ScrollToBottom();
                });
            },
            err =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _loadError = err;
                    RenderThread();
                });
            });
        }

        /// 会话元信息：标题、群/单聊、成员数（安卓 chat.title / chat.memberIds.size + 1）。
        /// 数据源是 action=chats（后端 chat_chats_payload 会带 members 数组）。
        private void LoadChatMeta()
        {
            if (_convId <= 0) return;
            Api.Action("chats", body =>
            {
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "chats"))
                    {
                        var c = o as Dictionary<string, object>;
                        if (c == null) continue;
                        if (ChatItem.PickInt(c, "conv_id", "id") != _convId) continue;

                        string kind = ChatItem.PickStr(c, "kind", "type");
                        string title = ChatItem.PickStr(c, "title", "name");
                        string peerName = ChatItem.PickStr(c, "peer_name");
                        int peer = ChatItem.PickInt(c, "peer_id", "user_id");
                        int members = Json.Arr(c, "members").Count;
                        Dispatcher.BeginInvoke(() => ApplyChatMeta(kind, title, peer, peerName, members));
                        return;
                    }
                }
                catch { }
            }, null);
        }

        private void ApplyChatMeta(string kind, string title, int peer, string peerName, int members)
        {
            _isGroup = kind == "group" || kind == "channel";
            if (title != "") _title = title;
            if (peer > 0) { _peerId = peer; PeerId = peer; }
            if (peerName != "") _peerName = peerName;
            _members = members;

            _titleText.Text = _title;
            _overline.Text = _isGroup ? "群聊" : "消息";
            _at.Visibility = _isGroup ? Visibility.Visible : Visibility.Collapsed;
            // 头像整体重画（每次 new，不复用旧实例）
            Ui.Swap(_avatarHost, host => host.Children.Add(Metro.Avatar(Initial(), AvatarSize)));
            RenderStatus();
        }

        /// 从联系人点进来时还没有会话，先开单聊（沿用旧 ChatPage 的 action=start）。
        private void StartDirect(int userId)
        {
            Notice("正在打开会话…");
            Api.ActionPost("start", new Dictionary<string, object> { { "user_id", userId } }, body =>
            {
                int id = 0;
                try
                {
                    var d = Json.ParseObject(body);
                    id = Json.Int(d, "conv_id");
                    if (id == 0) id = Json.Int(d, "id");
                }
                catch { }

                Dispatcher.BeginInvoke(() =>
                {
                    if (id <= 0) { Notice("打不开这个会话"); return; }
                    _convId = id;
                    ConvId = id;
                    Notify.OpenConv = id;
                    Notice("");
                    LoadChatMeta();
                    Poll(true);
                    _timer.Start();
                });
            },
            err => Dispatcher.BeginInvoke(() => Notice("打开失败：" + err)));
        }

        /// 安卓 sendNow()：草稿非空就发，发完清空。
        private void DoSend()
        {
            string text = _input.Value.Trim();
            if (text.Length == 0) return;
            if (_convId <= 0) { Notice("会话还没打开"); return; }

            _input.Value = "";
            Notice("发送中…");
            Api.ActionPost("send", new Dictionary<string, object>
            {
                { "conv_id", _convId },
                { "kind", "text" },
                { "text", text },
                { "client_id", Guid.NewGuid().ToString() }
            },
            body =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    string error = "";
                    try { error = Json.Str(Json.ParseObject(body), "error"); } catch { }
                    if (error != "")
                    {
                        _input.Value = text;          // 发失败把字还给用户，别让他重打
                        Notice("发送失败：" + error);
                        return;
                    }
                    Notice("");
                    Poll(false);
                });
            },
            err =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _input.Value = text;
                    Notice("发送失败：" + err);
                });
            });
        }

        /// 安卓 Composer 的「+」→ 图片：PhotoChooserTask → multipart 上传 → 发 photo 消息。
        /// （安卓还有「文件」「语音」两个附件；WP8.1 没有通用文件选择器与录音 API，见类末尾清单。）
        private void Attach()
        {
            if (_convId <= 0) { Notice("会话还没打开"); return; }
            try
            {
                var picker = new Microsoft.Phone.Tasks.PhotoChooserTask();
                picker.ShowCamera = true;
                picker.Completed += (s, e) =>
                {
                    if (e.TaskResult != Microsoft.Phone.Tasks.TaskResult.OK || e.ChosenPhoto == null) return;
                    Notice("上传中…");
                    var ms = new System.IO.MemoryStream();
                    e.ChosenPhoto.CopyTo(ms);
                    byte[] data = ms.ToArray();
                    Api.UploadAttachment(data, "photo.jpg", (path, size) =>
                    {
                        if (string.IsNullOrEmpty(path))
                        {
                            Dispatcher.BeginInvoke(() => Notice("上传失败"));
                            return;
                        }
                        Api.SendMedia(_convId, "photo", path, "photo.jpg", size > 0 ? size : data.Length,
                            r => Dispatcher.BeginInvoke(() => { Notice(""); Poll(false); }),
                            err => Dispatcher.BeginInvoke(() => Notice("发送失败：" + err)));
                    },
                    err => Dispatcher.BeginInvoke(() => Notice("上传失败：" + err)));
                };
                picker.Show();
            }
            catch (Exception ex) { Notice("打不开选图器：" + ex.Message); }
        }

        /// 安卓 onMention：弹 MetroListBox 选成员再插「@名字 」。WP8.1 没有 MetroListBox 构件，
        /// 这里退化成插入「@」并把焦点给输入框（见类末尾「无法 1:1 移植」清单）。
        private void Mention()
        {
            _input.Value = _input.Value + "@";
            try { _input.Text.Focus(); } catch { }
        }

        /// 安卓 ChatHeader:612-636 的点击：群聊 → 群信息页，单聊 → 联系人资料页。
        /// WP 端：群聊进 Pages/ContentPages.cs 的 GroupInfoPageV2（静态 ConvId 入口），
        /// 单聊进 ProfilePage（静态 UserId / UserName 入口，和旧 ChatPage 的用法一致）。
        private void OpenInfo()
        {
            if (_convId <= 0) return;
            if (_isGroup)
            {
                GroupInfoPageV2.ConvId = _convId;
                Nav.To(new GroupInfoPageV2());
                return;
            }
            ProfilePage.UserId = _peerId;
            ProfilePage.UserName = _peerName != "" ? _peerName : _title;
            Nav.To(new ProfilePage());
        }

        // =====================================================================
        // 打字指示器入口
        // =====================================================================

        /// <summary>
        /// 对方开始 / 停止输入（安卓 store.typing[chatId]）。
        ///
        /// 本端没有输入状态通道：touch.php 只有 sync 回消息，没有 typing 动作；
        /// 安卓那份 StoreState.typing 在现网代码里也只被读、从未被写入。
        /// 所以这里留一个公开入口：将来接上推送（或本端回声）时调一次，
        /// 顶栏状态与列表末尾的气泡会立刻更新。
        /// </summary>
        /// <param name="convId">会话 id</param>
        /// <param name="senderName">正在输入的人名；传 null 表示停止</param>
        public static void SetPeerTyping(int convId, string senderName)
        {
            if (senderName == null) TypingMap.Remove(convId);
            else TypingMap[convId] = senderName;

            var page = _open;
            if (page == null || page._convId != convId) return;
            page.Dispatcher.BeginInvoke(() =>
            {
                page.RenderStatus();
                page.RenderThread();
                page.ScrollToBottom();
            });
        }

        /// 正在输入的人名；没人在输入返回 null（注意："" 表示在输入但不知道是谁）。
        private static string TypingSender(int convId)
        {
            string name;
            if (TypingMap.TryGetValue(convId, out name)) return name == null ? "" : name;
            return null;
        }

        // =====================================================================
        // 小工具
        // =====================================================================

        private void Notice(string text)
        {
            _notice.Text = text == null ? "" : text;
            _notice.Visibility = _notice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        /// 安卓 LazyColumn 的「滚到底」：等布局跑完再滚，否则滚的是旧高度。
        private void ScrollToBottom()
        {
            _scroll.Dispatcher.BeginInvoke(() =>
            {
                try { _scroll.ScrollToVerticalOffset(double.MaxValue); } catch { }
            });
        }

        private string Initial()
        {
            string s = _title.Trim();
            if (s.Length == 0) s = _peerName.Trim();
            return s.Length == 0 ? "?" : s.Substring(0, 1).ToUpperInvariant();
        }

        private string SenderName(Msg m)
        {
            if (m.from_name != "") return m.from_name;
            if (Api.Remarks.ContainsKey(m.from_id)) return Api.Remarks[m.from_id];
            return "用户" + m.from_id;
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        /// 消息日期分组（安卓 Message.day）。
        private static string DayLabel(string createdAt)
        {
            DateTime t;
            if (!ParseTime(createdAt, out t)) return "";
            DateTime today = DateTime.Now.Date;
            if (t.Date == today) return "今天";
            if (t.Date == today.AddDays(-1)) return "昨天";
            return t.Month + "月" + t.Day + "日";
        }

        /// 气泡下方的时间（安卓 Message.time，HH:mm）。
        private static string Clock(string createdAt)
        {
            DateTime t;
            if (ParseTime(createdAt, out t)) return t.ToString("HH:mm");
            if (!string.IsNullOrEmpty(createdAt) && createdAt.Length >= 16) return createdAt.Substring(11, 5);
            return "";
        }

        private static bool ParseTime(string s, out DateTime t)
        {
            t = DateTime.MinValue;
            if (string.IsNullOrEmpty(s)) return false;
            string v = s.Replace('T', ' ').Trim();
            if (DateTime.TryParseExact(v, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out t)) return true;
            if (DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return true;
            return DateTime.TryParse(v, out t);
        }

        // =====================================================================
        // 无法 1:1 移植的地方（都摊在这里，不藏在代码里假装有）
        // =====================================================================
        // 1. 打字指示器：Metro.cs 没有 MetroProgressDots，用 Metro.ProgressRing()
        //    （原生不确定 ProgressBar）表达同一语义；服务端也没有 typing 通道
        //    （touch.php 无该动作，安卓 StoreState.typing 现网也从未被写入），
        //    所以默认不显示 —— 接上推送后调 ChatThreadPage.SetPeerTyping(convId, 名字) 即生效。
        // 2. 单聊的「在线状态 / 签名」：安卓读 chat.contact(id).status，服务端 chats 不返回该字段，
        //    本端状态行只画群聊「N 人」与「正在输入…」，不编造在线态。
        // 3. 群公告条 AnnouncementStrip()：需要 accent 12% 透明底色，Metro 没有这个 token，未实现。
        // 4. 附件三档（图片 / 文件 / 语音）：WP8.1 只有 PhotoChooserTask，没有通用文件选择器，
        //    也没有可用的录音 API，所以「+」只进相册。
        // 5. 「@」提醒：安卓弹 MetroListBox 选成员，Metro.cs 无该构件，退化为插入「@」。
        // 6. 逐条消息的投递状态（上传进度 / 已读 / 已送达 / 失败重试）：服务端不给 receipts，
        //    统一收敛成输入栏上方那一行提示（Notice）。
        // 7. 图片 / 文件 / 语音气泡的媒体体：WP8.1 端不做图片解码与文件下载，
        //    正文沿用 Msg.DisplayText() 的占位标签（[图片] / 📎 文件名 / 🎤 语音）。
        // 8. 会话背景色（安卓 chat.bg）：需要服务端背景图与 6 档预设色，本页未接（保持 Metro.Bg）。
        // 9. 顶栏「在线小圆点」（安卓 OnlineDot）：Metro 没有 dot 构件，且服务端不给在线状态，
        //    按「不许手拼看起来像的控件」这条规矩，本页不画这个点。
        // =====================================================================

        /// <summary>
        /// 一条消息 + Msg 模型没解析的引用字段。
        /// （Models.cs 的 Msg.FromJson 不认 quote_id / quote_text / quote_who，
        ///   而服务端 sync 会下发这三个键，所以在这里补一层，正文解析仍复用 Msg.FromJson。）
        /// </summary>
        private sealed class Row
        {
            public Msg m;
            public int quoteId;
            public string quoteWho = "";
            public string quoteText = "";

            public static Row FromJson(Dictionary<string, object> d)
            {
                var r = new Row();
                r.m = Msg.FromJson(d);
                r.quoteId = Json.Int(d, "quote_id");
                r.quoteWho = Json.Str(d, "quote_who");
                r.quoteText = Json.Str(d, "quote_text");
                return r;
            }
        }
    }
}
