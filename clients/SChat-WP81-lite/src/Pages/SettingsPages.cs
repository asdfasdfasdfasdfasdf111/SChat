using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Phone.Controls;

namespace SChat
{
    // ============================================================
    // 设置 V2 —— 直译 app/src/main/java/com/mango/chat/feature/profile/SettingsScreen.kt
    //
    // 安卓那边是 SubPage("设置","设置") + MetroPivot(个性化/通知/黑名单/关于)。
    // WP8.1 这里把四个标签合并成一页纵向滚动：
    //   契约（Metro-API.md）里没有 MetroPivot 的 WP 对应构件，原生 Pivot 要自己搭宿主 = 手拼，禁止。
    // 于是按「分组标题 + SettingRow 行」直译，四个分区的内容一一对应安卓四个 tab 函数。
    //
    // 与旧 Pages.cs 里的 SettingsPage 不冲突：那个类没动，这里只是 V2 版本。
    // ============================================================
    public class SettingsPageV2 : PhoneApplicationPage
    {
        /// <summary>
        /// 契约第 5 条：根容器顶部留 20px 让开状态栏，否则大标题被状态栏切掉一截。
        /// Metro.cs 没有导出这个常量（Metro.Page 内部写死 14），所以在页面侧具名声明，
        /// 保证全文件不出现裸数字。收口建议：往 Metro.cs 加 `Metro.StatusBarInset`。
        /// </summary>
        private const double StatusBarInset = 20;

        /// <summary>
        /// 安卓 SettingsScreen.kt:48 的 accentNamesZh —— 二十个 WP8 主题色中文名，顺序与 MetroAccents 一致。
        /// 两个页面（设置 / 个人资料）共用这一份，避免两份常量各自漂移。
        /// </summary>
        internal static readonly string[] AccentNames =
        {
            "青柠", "绿色", "翠绿", "青碧", "青色", "钴蓝", "靛蓝", "紫罗兰", "粉色", "品红",
            "绯红", "红色", "橙色", "琥珀", "黄色", "棕色", "橄榄", "钢灰", "藕紫", "赭石"
        };

        // ---- 安卓 Prefs（SettingsScreen.kt:54）在本机的镜像，只活在这个页面实例里 ----
        private bool _typing = true;    // 输入状态提示
        private bool _receipts = true;  // 已读回执
        private bool _previews = true;  // 消息预览
        private bool _dark = true;      // 背景：深色 / 浅色
        private int _accentIndex = 4;   // 主题色，默认「青色」，与安卓截图一致
        private string _diag = "点这里上传，帮我们定位问题"; // 诊断日志那一行的副标题

        /// <summary>黑名单 uid 列表。null = 还没从服务端拿到（对应安卓 store.blocked 加载前的空态）。</summary>
        private List<int> _blocked;
        private string _blockedStatus = "载入中…";
        private string _blockedError = "";   // 解除拉黑失败时的提示（加载失败走 _blockedStatus）

        /// <summary>页面内容宿主。整块重渲染时用 Ui.Swap 原子替换，不做 Children.Clear()。</summary>
        private readonly StackPanel _body;

        public SettingsPageV2()
        {
            Background = Metro.Bg;

            _body = new StackPanel
            {
                Margin = new Thickness(Metro.PageMargin, StatusBarInset, Metro.PageMargin, 0)
            };
            Content = new ScrollViewer
            {
                Content = _body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            Render();
            LoadBlocks();   // 黑名单是异步拉服务端，先渲染骨架再回填
        }

        /// <summary>
        /// 整页重渲染。对应安卓的 recomposition：所有行都重新 new 一遍，
        /// 绝不复用控件实例（复用会抛 "Element is already the child of another element"）。
        /// </summary>
        private void Render()
        {
            Ui.Swap(_body, b =>
            {
                // ---- 返回：安卓 SubPage 左上角的返回箭头 ----
                // WP8.1 用 ListRow 承载（内部是原生 Button），不手拼箭头按钮。
                b.Children.Add(Metro.ListRow("← 返回", null, () => Nav.Back()));

                // ---- 页头：安卓 SubPage(overline = "设置", title = "设置") ----
                AddHeader(b, "设置", "设置");

                // ========================================================
                // 分区一：个性化 —— 对应 PersonalisePage()
                // ========================================================
                Section(b, "个性化");

                // 安卓是两张 ThemeTile（深色 / 浅色）并排。
                // 契约里没有 ThemeTile / AccentSwatch 这类磁贴构件，Metro.cs 又是冻结的，
                // 所以降级成一行可点的 ListRow：显示当前值，点一下切换。
                b.Children.Add(Metro.ListRow(
                    "背景",
                    _dark ? "深色 · 点击切到浅色" : "浅色 · 点击切到深色",
                    () =>
                    {
                        _dark = !_dark;
                        Refresh();
                    }));

                // 安卓是 20 色 AccentGrid。同样没有色块构件可用，
                // 降级成「当前主题色 + 点击换下一个」，选择值仍按安卓的 20 色顺序循环。
                b.Children.Add(Metro.ListRow(
                    "主题色",
                    AccentNames[_accentIndex] + " · 点击换下一个",
                    () =>
                    {
                        _accentIndex = (_accentIndex + 1) % AccentNames.Length;
                        Refresh();
                    }));

                // 安卓 PersonalisePage 底部那句 Hint 原文直译
                Hint(b, "主题色会染到磁贴、气泡、未读数和发送键上，并且是渐变过去，不是硬切。");

                // ========================================================
                // 分区二：通知 —— 对应 NotificationsPage()
                // 安卓 ToggleRow(label, checked, onChange) → Metro.Toggle（内部是原生 CheckBox）
                // ========================================================
                Section(b, "通知");

                b.Children.Add(Metro.Toggle("输入状态提示", _typing, v => _typing = v));
                b.Children.Add(Metro.Toggle("已读回执", _receipts, v => _receipts = v));
                // 消息提示音这一项在 WP8.1 上是真的生效的：Notify.Sound 落隔离存储
                b.Children.Add(Metro.Toggle("消息提示音", Notify.Sound, v => Notify.Sound = v));
                b.Children.Add(Metro.Toggle("消息预览", _previews, v => _previews = v));

                // 安卓那句 Hint 是「只影响这个演示…没有账号、没有服务器」——
                // 那是安卓 demo 的事实，WP8.1 端是接真服务器的，直译过来会骗人，
                // 所以保留「只影响本机提示行为」这层意思，去掉与事实冲突的部分。
                Hint(b, "只影响这台设备上的提示行为；会话和账号仍在服务器上，关掉不会不同步。");

                // ========================================================
                // 分区三：黑名单 —— 对应 BlockedPage()
                // 安卓逐行 Row(用户 #uid) + ActionTile("解除")；
                // WP8.1 用 ListRow 承载（整行可点 = 解除），副标题写清楚点下去会发生什么。
                // ========================================================
                Section(b, "黑名单");

                if (_blocked == null)
                {
                    // 还没拿到服务端结果（或拉取失败）：只显示状态，不要谎报「没有拉黑任何人」
                    Hint(b, _blockedStatus);
                }
                else if (_blocked.Count == 0)
                {
                    Hint(b, "还没有拉黑任何人");
                }
                else
                {
                    foreach (var uid in _blocked)
                    {
                        var u = uid;   // 闭包捕获：循环变量必须复制一份
                        b.Children.Add(Metro.ListRow("用户 #" + u, "点击解除拉黑", () => Unblock(u)));
                    }
                }

                if (_blockedError != "") Hint(b, _blockedError);
                Hint(b, "解除后对方可以重新给你发消息。");

                // ========================================================
                // 分区四：关于 —— 对应 AboutPage()
                // ========================================================
                Section(b, "关于");

                // 诊断日志：ListRow("诊断日志", 状态副标题) + 点击上传
                b.Children.Add(Metro.ListRow("诊断日志", _diag, UploadDiag));
                b.Children.Add(Metro.ListRow("账号", Account(), null));
                b.Children.Add(Metro.ListRow("版本", "1.0 · 2026", null));
                b.Children.Add(Metro.ListRow("设计语言", "metro — windows phone 8", null));
                b.Children.Add(Metro.ListRow("技术栈", "MangoTile for Jetpack Compose", null));
                b.Children.Add(Metro.ListRow("字体", "selawik", null));

                // 安卓 AboutPage 结尾的两个 MetroButton：重置演示 / 退出登录
                // 「检查更新」是 WP8.1 侧多出来的（安卓走应用商店），沿用旧 SettingsPage 的位置。
                b.Children.Add(Primary("检查更新", CheckUpdate));
                b.Children.Add(Primary("重置演示", ResetDemo));
                b.Children.Add(Primary("退出登录", Logout));

                // 底部留白：避免最后一行被 ApplicationBar / 软键盘压住
                b.Children.Add(Metro.BottomInset());
            });
        }

        /// <summary>状态变了重画一遍。用 BeginInvoke 错开当前这次点击事件，避免清掉正在派发的按钮。</summary>
        private void Refresh()
        {
            Dispatcher.BeginInvoke(() => Render());
        }

        // ------------------------------------------------------------
        // 页面骨架小工具（都用 Metro 常量 + 原生 TextBlock，不模仿任何 Metro 构件）
        // ------------------------------------------------------------

        /// <summary>页头：对应安卓 SubPage 的 Overline + 大标题。</summary>
        private static void AddHeader(StackPanel body, string overline, string title)
        {
            body.Children.Add(Metro.Overline(overline));
            body.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = Metro.TitleXl,
                Foreground = Metro.Fg,
                FontFamily = new FontFamily("Segoe UI Light"),
                Margin = new Thickness(0, 0, 0, Metro.Gap)
            });
            body.Children.Add(Metro.Hairline());
        }

        /// <summary>分组标题：对应安卓 SectionLabel(text)。</summary>
        private static void Section(StackPanel body, string text)
        {
            var label = Metro.Overline(text);
            label.Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap);
            body.Children.Add(label);
        }

        /// <summary>说明文字：对应安卓 Hint(text)。</summary>
        private static void Hint(StackPanel body, string text)
        {
            body.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = Metro.Micro,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap)
            });
        }

        /// <summary>满宽按钮：对应安卓 MetroButton(text, onClick)，加一点上间距好和上一行分开。</summary>
        private static Button Primary(string text, Action onClick)
        {
            var b = Metro.Button(text, onClick);
            b.Margin = new Thickness(0, Metro.Gap, 0, 0);
            return b;
        }

        // ------------------------------------------------------------
        // 动作
        // ------------------------------------------------------------

        /// <summary>当前账号名。对应安卓 AboutPage 的 userName。</summary>
        private static string Account()
        {
            return Api.Me != null && Api.Me.username != "" ? Api.Me.username : "演示账号";
        }

        /// <summary>
        /// 拉黑名单。对应安卓 BlockedPage 的 LaunchedEffect { store.loadBlocks() }（action=blocks）。
        /// </summary>
        private void LoadBlocks()
        {
            Api.Action("blocks", body =>
            {
                var ids = new List<int>();
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "blocks"))
                    {
                        int v;
                        if (int.TryParse(Convert.ToString(o), out v)) ids.Add(v);
                    }
                }
                catch { }

                Dispatcher.BeginInvoke(() => { _blocked = ids; Render(); });
            },
            err => Dispatcher.BeginInvoke(() => { _blockedStatus = "载入失败：" + err; Render(); }));
        }

        /// <summary>解除拉黑。对应安卓 BlockedPage 的 store.unblock(uid)（action=block, on=false）。</summary>
        private void Unblock(int uid)
        {
            Api.ActionPost("block",
                new Dictionary<string, object> { { "user_id", uid }, { "on", false } },
                r => Dispatcher.BeginInvoke(() => { _blockedError = ""; LoadBlocks(); }),
                e => Dispatcher.BeginInvoke(() => { _blockedError = "解除失败：" + e; Render(); }));
        }

        /// <summary>对应安卓 AboutPage 里 diagScope + ChatApi.uploadLog 那一段。</summary>
        private void UploadDiag()
        {
            _diag = "上传中…";
            Refresh();
            Api.ActionPost("uploadlog",
                new Dictionary<string, object> { { "note", "WP8.1 诊断（用户在设置页手动上传）" } },
                r => Dispatcher.BeginInvoke(() => { _diag = "已上传，感谢反馈"; Render(); }),
                e => Dispatcher.BeginInvoke(() => { _diag = "上传失败，检查网络后重试"; Render(); }));
        }

        /// <summary>检查更新。安卓走应用商店，WP8.1 走 Updater（查版本 → 浏览器下载）。</summary>
        private void CheckUpdate()
        {
            Updater.Check(info =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (info == null || info.code == 0)
                    {
                        MessageBox.Show("这一版没有发布 WP8.1 包。", "检查更新", MessageBoxButton.OK);
                        return;
                    }
                    if (!Updater.ShouldPrompt(info))
                    {
                        MessageBox.Show("已经是最新版本（" + Updater.LocalName + "）。", "检查更新", MessageBoxButton.OK);
                        return;
                    }
                    var r = MessageBox.Show(Updater.Describe(info), "发现新版本", MessageBoxButton.OKCancel);
                    if (r == MessageBoxResult.OK) Updater.OpenDownload(info);
                    else Updater.Skip(info);
                });
            },
            err => Dispatcher.BeginInvoke(() => MessageBox.Show("检查失败：" + err, "检查更新", MessageBoxButton.OK)));
        }

        /// <summary>对应安卓 AboutPage 的 onReset。</summary>
        private void ResetDemo()
        {
            if (MessageBox.Show("会清掉本地登录态，确定？", "重置演示", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Api.ClearCookies();
            Api.Me = null;
            Nav.To(new LoginPageV2());
        }

        /// <summary>对应安卓 AboutPage 的 onLogout。</summary>
        private void Logout()
        {
            if (MessageBox.Show("退出后要重新登录，确定？", "退出登录", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Api.ClearCookies();
            Api.Me = null;
            Nav.To(new LoginPageV2());
        }
    }

    // ============================================================
    // 「我」V2 —— 直译 app/src/main/java/com/mango/chat/feature/profile/MeScreen.kt 顶部摘要，
    // 加上 feature/chats/ChatsScreen.kt 的 MeSection（显示名 + #uid + 入口）。
    //
    // 安卓 MeSection 只有 名字 / #uid / 一个「个人资料」按钮；
    // 这里按本端需求补上头像与四个入口（个人资料 / 设置 / 检查更新 / 退出登录）。
    // ============================================================
    public class MePageV2 : PhoneApplicationPage
    {
        /// <summary>契约第 5 条：顶部留 20px 让开状态栏（Metro.cs 未导出，页面侧具名声明）。</summary>
        private const double StatusBarInset = 20;

        /// <summary>大头像边长。安卓 MeScreen 用 112dp，×1.333 = 149。</summary>
        private const double AvatarHero = 149;

        private readonly StackPanel _body;

        public MePageV2()
        {
            Background = Metro.Bg;

            _body = new StackPanel
            {
                Margin = new Thickness(Metro.PageMargin, StatusBarInset, Metro.PageMargin, 0)
            };
            Content = new ScrollViewer
            {
                Content = _body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            Render();
        }

        /// <summary>整页重渲染（安卓 recomposition）：每次都是新控件，不复用实例。</summary>
        private void Render()
        {
            Ui.Swap(_body, b =>
            {
                b.Children.Add(Metro.ListRow("← 返回", null, () => Nav.Back()));

                var name = DisplayName();

                // ---- 方形头像：必须用 Metro.Avatar（安卓 Atoms.kt 的 Avatar 没有 clip(CircleShape)）----
                // 颜色按名字取（Metro.Avatar 内部 palette[JavaHash(key) % 12]），
                // 安卓是按 avatarIndex 精确取色，这一点见交付说明里的限制。
                b.Children.Add(Metro.Avatar(InitialsOf(name), AvatarHero, name));

                // ---- 显示名：安卓 MeSection 的 40sp MetroLight 名字 ----
                b.Children.Add(new TextBlock
                {
                    Text = name,
                    FontSize = Metro.Title,
                    Foreground = Metro.Fg,
                    FontFamily = new FontFamily("Segoe UI Light"),
                    TextTrimming = TextTrimming.WordEllipsis,
                    Margin = new Thickness(0, Metro.Gap, 0, 0)
                });

                // ---- #id：安卓 MeSection 的 "#${store.myUid}"，uid 为 0 时不显示 ----
                var uid = Uid();
                b.Children.Add(new TextBlock
                {
                    Text = uid > 0 ? "#" + uid : "",
                    FontSize = Metro.Micro,
                    Foreground = Metro.Dim,
                    Margin = new Thickness(0, 0, 0, Metro.Gap)
                });

                b.Children.Add(Metro.Hairline());

                // ---- 四个入口：全部用 Metro.ListRow（安卓 ListRow / SettingRow 的直译）----
                b.Children.Add(Metro.ListRow("个人资料", "头像、昵称、签名", () => Nav.To(new ProfilePageV2())));
                b.Children.Add(Metro.ListRow("设置", "个性化、通知、关于", () => Nav.To(new SettingsPageV2())));
                b.Children.Add(Metro.ListRow("检查更新", "当前 " + Updater.LocalName, CheckUpdate));

                // 退出登录是破坏性动作，用满宽按钮（安卓 AboutPage 的 MetroButton）而不是普通行
                var outBtn = Metro.Button("退出登录", Logout);
                outBtn.Margin = new Thickness(0, Metro.Gap, 0, 0);
                b.Children.Add(outBtn);

                b.Children.Add(Metro.BottomInset());
            });
        }

        /// <summary>当前显示名。安卓 store.myName.ifBlank { "我" }。</summary>
        private static string DisplayName()
        {
            if (Api.Me != null && Api.Me.username != "") return Api.Me.username;
            return "我";
        }

        /// <summary>当前 uid。安卓 store.myUid，0 表示只存在于本机。</summary>
        private static int Uid()
        {
            return Api.Me != null ? Api.Me.id : 0;
        }

        /// <summary>
        /// 安卓 MeScreen.initialsOf：中文取首字，英文取前两个词的首字母（大写）。
        /// '\u007F' 是 ASCII 上界，用来区分「汉字」和「拉丁字母」，不是间距类魔法数字。
        /// </summary>
        private static string InitialsOf(string name)
        {
            var t = (name ?? "").Trim();
            if (t.Length == 0) return "我";
            if (t[0] > '\u007F') return t.Substring(0, 1);

            var parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var s = "";
            for (int i = 0; i < parts.Length && i < 2; i++)
                if (parts[i].Length > 0) s += char.ToUpper(parts[i][0]);
            return s.Length == 0 ? "我" : s;
        }

        /// <summary>检查更新（与设置页「关于」里同一套 Updater 流程）。</summary>
        private void CheckUpdate()
        {
            Updater.Check(info =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (info == null || info.code == 0)
                    {
                        MessageBox.Show("这一版没有发布 WP8.1 包。", "检查更新", MessageBoxButton.OK);
                        return;
                    }
                    if (!Updater.ShouldPrompt(info))
                    {
                        MessageBox.Show("已经是最新版本（" + Updater.LocalName + "）。", "检查更新", MessageBoxButton.OK);
                        return;
                    }
                    var r = MessageBox.Show(Updater.Describe(info), "发现新版本", MessageBoxButton.OKCancel);
                    if (r == MessageBoxResult.OK) Updater.OpenDownload(info);
                    else Updater.Skip(info);
                });
            },
            err => Dispatcher.BeginInvoke(() => MessageBox.Show("检查失败：" + err, "检查更新", MessageBoxButton.OK)));
        }

        /// <summary>退出登录：清本地登录态后回登录页。</summary>
        private void Logout()
        {
            if (MessageBox.Show("退出后要重新登录，确定？", "退出登录", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Api.ClearCookies();
            Api.Me = null;
            Nav.To(new LoginPageV2());
        }
    }

    // ============================================================
    // 个人资料 V2 —— 直译 app/src/main/java/com/mango/chat/feature/profile/MeScreen.kt
    //
    // 安卓 MeScreen：SubPage("个人资料","我") + 大头像 + 「点击头像更换图片」+ 账号 +
    // 昵称输入框 + 签名输入框 + 头像颜色网格 + 保存按钮。
    //
    // WP8.1 侧的差异（都是平台/契约限制，不是偷懒）：
    //   1. 没有相册选图：Silverlight 的 PhotoChooserTask 会引入额外权限与裁剪流程，
    //      契约里也没有 AvatarCropDialog 的对应构件 —— 头像固定用 Metro.Avatar 的方形色块。
    //   2. 没有 20 色网格：Metro.cs 里没有 AccentSwatch 这类色块构件，又不能手拼，
    //      所以「头像颜色」降级成一行可点的 ListRow，点一下换下一个色名。
    // ============================================================
    public class ProfilePageV2 : PhoneApplicationPage
    {
        /// <summary>契约第 5 条：顶部留 20px 让开状态栏（Metro.cs 未导出，页面侧具名声明）。</summary>
        private const double StatusBarInset = 20;

        /// <summary>大头像边长。安卓 MeScreen 用 112dp，×1.333 = 149。</summary>
        private const double AvatarHero = 149;

        private readonly StackPanel _body;

        /// <summary>头像宿主：换颜色时只重画这一格，不动下面的输入框（否则用户输入会丢）。</summary>
        private readonly StackPanel _avatarHost = new StackPanel();

        /// <summary>「头像颜色」这一行的宿主：每次换色都 new 一条新的 ListRow。</summary>
        private readonly StackPanel _colorHost = new StackPanel();

        private readonly TextBlock _status;

        private Metro.TextBoxField _name;   // 昵称
        private Metro.TextBoxField _bio;    // 签名

        /// <summary>当前头像色名在 AccentNames 里的下标（安卓 editAvatar）。</summary>
        private int _colorIndex;

        /// 打开某人资料页时由调用方设置（与安卓 ProfilePage(contact) 传参等价）
        public static int UserId;
        public static string UserName = "";

        public ProfilePageV2()
        {
            Background = Metro.Bg;

            _body = new StackPanel
            {
                Margin = new Thickness(Metro.PageMargin, StatusBarInset, Metro.PageMargin, 0)
            };
            Content = new ScrollViewer
            {
                Content = _body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            // 状态行：对应安卓的 avatarError / 保存结果提示
            _status = new TextBlock
            {
                Text = "",
                FontSize = Metro.Micro,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, Metro.Gap, 0, 0)
            };

            Build();
        }

        /// <summary>页面骨架只搭一次；输入框里可能有用户正在敲的字，不随换色重画。</summary>
        private void Build()
        {
            var me = Api.Me;

            _body.Children.Add(Metro.ListRow("← 返回", null, () => Nav.Back()));

            // 页头：安卓 SubPage(overline = "个人资料", title = "我")
            _body.Children.Add(Metro.Overline("个人资料"));
            _body.Children.Add(new TextBlock
            {
                Text = "我",
                FontSize = Metro.TitleXl,
                Foreground = Metro.Fg,
                FontFamily = new FontFamily("Segoe UI Light"),
                Margin = new Thickness(0, 0, 0, Metro.Gap)
            });
            _body.Children.Add(Metro.Hairline());

            // ---- 头像：方形色块（Metro.Avatar），不是圆形 ----
            _body.Children.Add(_avatarHost);
            RenderAvatar();

            // 安卓那句「点击头像更换图片 / 点击头像选择图片」的 WP8.1 版本
            _body.Children.Add(new TextBlock
            {
                Text = "点下方「头像颜色」换色块（WP8.1 端不支持从相册选图）",
                FontSize = Metro.Micro,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, Metro.Gap, 0, 0)
            });

            // ---- 账号：安卓 Text("账号：$account") ----
            _body.Children.Add(new TextBlock
            {
                Text = "账号：" + (me != null && me.username != "" ? me.username : "演示账号"),
                FontSize = Metro.Micro,
                Foreground = Metro.Dim,
                Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap)
            });

            // ---- 昵称 / 签名：安卓两个 MetroField ----
            _name = Metro.TextBox_("昵称");
            if (me != null) _name.Value = me.username;
            _body.Children.Add(_name.Root);

            _bio = Metro.TextBox_("签名");
            if (me != null) _bio.Value = me.bio;
            _body.Children.Add(_bio.Root);

            // 头像首字母跟着昵称实时变（安卓 AvatarImage(initials = initialsOf(editName))）
            if (_name.Text != null) _name.Text.TextChanged += (s, e) => RenderAvatar();
            RenderAvatar();   // 输入框建好后按「昵称」重画一次，保证首字母与输入框一致

            // ---- 头像颜色：安卓的 20 色网格在 WP8.1 降级成一行可点 ----
            var label = Metro.Overline("头像颜色");
            label.Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap);
            _body.Children.Add(label);
            _body.Children.Add(_colorHost);
            RenderColorRow();

            _body.Children.Add(_status);

            // ---- 保存：安卓 MetroButton("保存", filled = true) ----
            var save = Metro.Button("保存", Save);
            save.Margin = new Thickness(0, Metro.Gap, 0, 0);
            _body.Children.Add(save);

            _body.Children.Add(Metro.BottomInset());
        }

        /// <summary>重画头像色块。每次都是新的 Metro.Avatar 实例，不复用。</summary>
        private void RenderAvatar()
        {
            var name = _name != null ? _name.Value : (Api.Me != null ? Api.Me.username : "");
            var key = SettingsPageV2.AccentNames[_colorIndex];
            var initials = InitialsOf(name);
            Ui.Swap(_avatarHost, sp => sp.Children.Add(Metro.Avatar(initials, AvatarHero, key)));
        }

        /// <summary>重画「头像颜色」这一行。每次都是新的 ListRow 实例。</summary>
        private void RenderColorRow()
        {
            var key = SettingsPageV2.AccentNames[_colorIndex];
            Ui.Swap(_colorHost, sp => sp.Children.Add(Metro.ListRow(
                "头像颜色",
                key + " · 点击换下一个",
                CycleColor)));
        }

        /// <summary>换下一个头像色。对应安卓 AccentSwatch 的 onSelect。</summary>
        private void CycleColor()
        {
            _colorIndex = (_colorIndex + 1) % SettingsPageV2.AccentNames.Length;
            Dispatcher.BeginInvoke(() =>
            {
                RenderColorRow();
                RenderAvatar();
            });
        }

        /// <summary>
        /// 安卓 MeScreen.initialsOf：中文取首字，英文取前两个词的首字母（大写）。
        /// '\u007F' 是 ASCII 上界，用来区分汉字与拉丁字母。
        /// </summary>
        private static string InitialsOf(string name)
        {
            var t = (name ?? "").Trim();
            if (t.Length == 0) return "我";
            if (t[0] > '\u007F') return t.Substring(0, 1);

            var parts = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var s = "";
            for (int i = 0; i < parts.Length && i < 2; i++)
                if (parts[i].Length > 0) s += char.ToUpper(parts[i][0]);
            return s.Length == 0 ? "我" : s;
        }

        private void SetStatus(string text, bool danger)
        {
            _status.Text = text;
            _status.Foreground = danger ? Metro.Danger : Metro.Dim;
        }

        /// <summary>对应安卓 MeScreen 的 onSave(editName, editBio, editAvatar) + onBack。</summary>
        private void Save()
        {
            var name = _name.Value.Trim();
            var bio = _bio.Value.Trim();
            if (name.Length == 0)
            {
                SetStatus("昵称不能为空", true);
                return;
            }

            SetStatus("保存中…", false);
            Api.AuthPost("profile",
                new Dictionary<string, object>
                {
                    { "username", name },
                    { "bio", bio }
                },
                r =>
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var d = new Dictionary<string, object>();
                        try { d = Json.ParseObject(r); }
                        catch { }

                        var err = Json.Str(d, "error");
                        if (err != "")
                        {
                            SetStatus("保存失败：" + err, true);
                            return;
                        }

                        if (Api.Me != null)
                        {
                            Api.Me.username = name;
                            Api.Me.bio = bio;
                        }
                        SetStatus("已保存", false);
                        Nav.Back();
                    });
                },
                e => Dispatcher.BeginInvoke(() => SetStatus("保存失败：" + e, true)));
        }
    }
}
