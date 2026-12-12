using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Phone.Controls;

namespace SChat
{
    // ============================================================================
    // 三页内容页 V2：群信息 / 发动态 / 论坛
    //
    // 直译自安卓：
    //   群信息   GroupInfoPageV2  ← app/src/main/java/com/mango/chat/feature/chat/GroupInfoScreen.kt
    //   发动态   PostPageV2       ← feature/feed/*（截图 docs/screens/25-post.png 的输入+发布）
    //   论坛     ForumPageV2      ← feature/forum/ForumScreen.kt
    //
    // 铁律（Metro-API.md，违反会退回）：
    //   1. 构件只来自 Metro.*；StackPanel / Grid / Border 只做「布局」，不拿它拼一个假控件；
    //   2. 不写魔法数字：字号只用 Metro.TitleXl/Title/Headline/Body/Caption/Micro/Tiny，
    //      间距只用 Metro.PageMargin/Gap/ButtonHeight/FieldPaddingV/FieldPaddingH；
    //      契约里没有的尺寸（头像、磁贴、行高）一律经 ContentKit.Px(安卓dp) 换算并注释；
    //   3. 列表一律 Ui.Swap 原子替换，绝不 Children.Clear() 后逐条加；
    //   4. 每次渲染都 new 控件，不复用实例（否则第二次挂载抛 "already the child"）；
    //   5. 根容器顶部留 20px 让开状态栏；
    //   6. 导航只走 Nav.To(new XxxPage()) / Nav.Back()。
    // ============================================================================

    /// <summary>
    /// 三页共用的小工具：尺寸换算 / 头像首字母 / 时间格式 / 提示行 / 弹层。
    /// 只放「页面级」的胶水，真正的构件全部来自 <see cref="Metro"/>。
    /// </summary>
    internal static class ContentKit
    {
        /// <summary>
        /// Metro-API.md 规则 5：根容器顶部留 20px 让开状态栏，否则大标题被裁。
        /// Metro.cs 没有导出这个常量（Metro.Page 内部写死 14），只能在页面侧具名声明。
        /// 收口建议：往 Metro.cs 加 <c>Metro.StatusBarInset</c>，三页一起换掉。
        /// </summary>
        internal const double StatusBarInset = 20;

        /// <summary>Metro-API.md：安卓 360dp ↔ WP8.1 逻辑宽 480，系数 4/3。</summary>
        internal static double Px(double dp) { return dp * 4.0 / 3.0; }

        /// <summary>弹层遮罩。契约里没有「遮罩」色，具名声明，不写裸 ARGB。</summary>
        internal static readonly Brush Scrim = new SolidColorBrush(Color.FromArgb(210, 0, 0, 0));

        /// <summary>
        /// 安卓 Avatar(initials)：英文取词首两字母（Maya Chen → MC），
        /// 中文单名取前两字（工作室 → 工作），空名给 ?。
        /// </summary>
        internal static string Initials(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            var parts = name.Trim().Split(new char[] { ' ', '_', '-', '\u00B7' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            if (parts.Length == 1)
            {
                var one = parts[0];
                return (one.Length <= 2 ? one : one.Substring(0, 2)).ToUpperInvariant();
            }
            return (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpperInvariant();
        }

        /// <summary>
        /// 安卓 ForumScreen.whenText(ts)：unix 秒 → "MM-dd HH:mm"（SimpleDateFormat 同口径）。
        /// </summary>
        internal static string Clock(long ts)
        {
            if (ts <= 0) return "";
            try
            {
                var t = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(ts).ToLocalTime();
                return t.ToString("MM-dd HH:mm");
            }
            catch { return ""; }
        }

        /// <summary>
        /// 后端 created_at 是 "yyyy-MM-dd HH:mm:ss"，取 "MM-dd HH:mm"（与旧实现、安卓同口径）。
        /// </summary>
        internal static string ShortTime(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length >= 16 ? s.Substring(5, 11) : s;
        }

        /// <summary>对应安卓 Hint(text)：小号 dim 提示行（空态 / 错误 / 加载中都用它）。</summary>
        internal static TextBlock Hint(string text)
        {
            return new TextBlock
            {
                Text = text == null ? "" : text,
                FontSize = Metro.Caption,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, Metro.Gap / 2, 0, Metro.Gap / 2)
            };
        }

        /// <summary>对应安卓 SectionLabel(text)：accent 小标签，区块之间用。</summary>
        internal static TextBlock SectionLabel(string text)
        {
            var t = Metro.Overline(text);
            t.Foreground = Metro.Accent;
            t.Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap / 4);
            return t;
        }

        /// <summary>
        /// 弹层卡片：对应安卓 InputDialog / MetroListBox 的对话框底。
        /// 只有 Border 做底 + 居中留白，里面的每一行仍然是 Metro.ListRow / Metro.Button。
        /// </summary>
        internal static Border Sheet(FrameworkElement content)
        {
            return new Border
            {
                Background = Metro.Card,
                Padding = new Thickness(Metro.PageMargin, Metro.Gap, Metro.PageMargin, Metro.PageMargin),
                Margin = new Thickness(Metro.PageMargin, Px(80), Metro.PageMargin, Px(80)),
                VerticalAlignment = VerticalAlignment.Center,
                Child = content
            };
        }

        /// <summary>整块可点：用原生 Button 承载任意内容（对应安卓 Modifier.clickable）。</summary>
        internal static Button Tap(UIElement content, Action onTap)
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
            if (onTap != null) b.Click += (s, e) => onTap();
            return b;
        }
    }

    // ============================================================================
    // 一、群信息
    //
    // 安卓 GroupInfoScreen.kt 的直译映射：
    //   GroupInfoScreen()           :64-253   → 构造函数 + Render()
    //   彩色头部 300dp 区块          :92-135   → Header()（WP 侧用 Metro.Avatar + 大标题，不手拼色块）
    //   群公告区块                   :137-154  → Announcement()
    //   GroupToggleRow()            :380-397  → MuteAllRow()（Metro.Toggle）
    //   成员区 + MemberRow()         :160-192  → MemberGrid() / MemberTile()（按本任务要求做成网格）
    //   群文件区块                   :197-220  → 本端不移植，见类末尾说明
    //   ListRow(群名称/转让群主/清空) :225-229  → Actions()
    //   AppBar(编辑/添加/解散)        :233-252  → Actions() 里的操作行（本端没有对应 AppBar 图标资源）
    //   各个对话框                    :257-375  → Rename() / EditAnnounce() / Invite() / Transfer() / Leave()
    // ============================================================================
    public class GroupInfoPageV2 : PhoneApplicationPage
    {
        /// <summary>入口参数：要展示的群会话 id（沿用旧 GroupInfoPage.ConvId 的写法）。</summary>
        public static int ConvId;

        // ---- 页面宿主 -----------------------------------------------------------
        /// <summary>整页内容宿主。每次状态变化都 Ui.Swap 原子重建（规则 3）。</summary>
        private readonly StackPanel _body = new StackPanel();
        /// <summary>弹层宿主（对话框）。和正文分开，重建正文不会打断输入中的弹层。</summary>
        private readonly Grid _overlay = new Grid
        {
            Background = ContentKit.Scrim,
            Visibility = Visibility.Collapsed
        };

        // ---- 服务端数据（action=chats 里挑出 ConvId 那一条）----------------------
        private string _title = "";
        private string _announcement = "";
        private int _ownerId;
        private bool _muteAll;
        private bool _loaded;
        private string _status = "载入中…";
        /// <summary>成员（服务端顺序：joined_at ASC）。</summary>
        private readonly List<GroupMember> _members = new List<GroupMember>();

        /// <summary>安卓 store.canManage(chat)：群主或管理员。</summary>
        private bool _manage;
        /// <summary>安卓 store.isOwner(chat)。</summary>
        private bool _isOwner;

        private const int GridColumns = 4;   // 成员网格一行四个（安卓 MemberRow 是列表行，这里按任务要求改成网格）

        /// <summary>群成员（对应安卓 core.Contact 在本页用到的字段）。</summary>
        private sealed class GroupMember
        {
            public int Id;
            public string Name = "";
            public bool Admin;
        }

        // =====================================================================
        // 构造：对应 GroupInfoScreen() 的 Box { Column(滚动) / AppBar }
        // =====================================================================
        public GroupInfoPageV2()
        {
            Background = Metro.Bg;

            _body.Margin = new Thickness(Metro.PageMargin, ContentKit.StatusBarInset, Metro.PageMargin, 0);

            var root = new Grid();
            root.Children.Add(new ScrollViewer
            {
                Content = _body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            // 弹层放在滚动层上面（后加 = 更上层）
            root.Children.Add(_overlay);
            Content = root;

            Render();
            Loaded += (s, e) => Load();
        }

        // =====================================================================
        // 渲染（对应 GroupInfoScreen 的整棵 Column）
        // =====================================================================
        private void Render()
        {
            Ui.Swap(_body, host =>
            {
                // ---- 返回：安卓顶部 BackArrow（:96-100）----
                host.Children.Add(Metro.ListRow("\u2190 返回", null, () => Nav.Back()));

                // ---- 头部：安卓彩色区块（:92-135）。WP 侧不手拼色块，用方形头像 + 大标题 ----
                host.Children.Add(Header());

                // ---- 状态行：失败/成功提示（安卓用 Toast/对话框，WP 侧一行 dim 提示最省事）----
                if (!string.IsNullOrEmpty(_status)) host.Children.Add(ContentKit.Hint(_status));

                // ---- 群公告（:137-154）----
                Announcement(host);

                // ---- 全员禁言开关（:156-158 GroupToggleRow，对应 action=muteall）----
                if (_manage) host.Children.Add(MuteAllRow());

                // ---- 成员（:160-192）----
                host.Children.Add(ContentKit.SectionLabel("成员 \u00B7 " + _members.Count));
                host.Children.Add(_members.Count == 0
                    ? (UIElement)ContentKit.Hint(_loaded ? "还没有成员。" : "载入中…")
                    : MemberGrid());

                // ---- 操作行（:225-229 的三个 ListRow + :241-251 的 AppBar）----
                Actions(host);

                host.Children.Add(Metro.BottomInset());
            });
        }

        /// <summary>头部：方形群头像 + 「群聊」overline + 群名 + 「N 人 · 群主 xxx」。对应安卓 :108-134。</summary>
        private UIElement Header()
        {
            var head = new Grid { Margin = new Thickness(0, Metro.Gap, 0, Metro.Gap) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var avatar = Metro.Avatar(ContentKit.Initials(_title), ContentKit.Px(64), _title); // 安卓头部 300dp 色块 → 64dp 方形头像
            avatar.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(avatar, 0);
            head.Children.Add(avatar);

            var col = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(Metro.Gap, 0, 0, 0)
            };
            col.Children.Add(Metro.Overline("群聊"));                                     // 安卓 :113-119 12sp 字距 2sp
            col.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(_title) ? "群聊" : _title,                     // 安卓 :120-127 44sp
                FontSize = Metro.Title,                                                    // 36sp ≈ 44sp×1.333 取契约最近档
                Foreground = Metro.Fg,
                FontFamily = new FontFamily("Segoe UI Light"),
                TextWrapping = TextWrapping.Wrap
            });
            col.Children.Add(new TextBlock
            {
                Text = MemberSummary(),                                                    // 安卓 :128-133「N 人 · 创建日期」
                FontSize = Metro.Caption,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(col, 1);
            head.Children.Add(col);
            return head;
        }

        /// <summary>「N 人 · 群主 xxx」。服务端 chats 不返回 created_at，所以用群主代替安卓的创建日期。</summary>
        private string MemberSummary()
        {
            string s = _members.Count + " 人";
            for (int i = 0; i < _members.Count; i++)
            {
                if (_members[i].Id == _ownerId)
                {
                    s += " \u00B7 群主 " + (_members[i].Id == MyId() ? "我" : _members[i].Name);
                    break;
                }
            }
            return s;
        }

        /// <summary>群公告区块。对应安卓 :137-154：accent 小标签 + 正文，空时 dim 占位。</summary>
        private void Announcement(StackPanel host)
        {
            host.Children.Add(ContentKit.SectionLabel("群公告"));
            bool blank = string.IsNullOrEmpty(_announcement);
            host.Children.Add(new TextBlock
            {
                Text = blank ? "还没有群公告。" : _announcement,
                FontSize = Metro.Caption,                       // 安卓 16sp → 契约 Caption(20)
                Foreground = blank ? Metro.Dim : Metro.Fg,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, Metro.Gap)
            });
            if (_manage)
                host.Children.Add(Metro.ListRow("编辑群公告", "对所有人可见的一句话", EditAnnounce));
            host.Children.Add(Metro.Hairline());
        }

        /// <summary>
        /// 全员禁言。对应安卓 GroupToggleRow("全员禁言", chat.muteAll)（:156-158）。
        /// 安卓那个 helper 会显示「开 / 关」状态文字，Metro.Toggle 的 label 是固定的，
        /// 所以状态写进 label（开 / 关），行为不变。
        /// </summary>
        private UIElement MuteAllRow()
        {
            return Metro.Toggle("全员禁言 \u00B7 " + (_muteAll ? "开" : "关"), _muteAll, ToggleMuteAll);
        }

        /// <summary>成员网格：每格 = 方形头像 + 名字 +（群主/管理员）角色。对应安卓 MemberRow（:399-438）。</summary>
        private UIElement MemberGrid()
        {
            var grid = new Grid();
            for (int c = 0; c < GridColumns; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            int row = -1;
            for (int i = 0; i < _members.Count; i++)
            {
                int col = i % GridColumns;
                if (col == 0)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    row++;
                }
                var tile = MemberTile(_members[i]);
                Grid.SetRow(tile, row);
                Grid.SetColumn(tile, col);
                grid.Children.Add(tile);
            }
            return grid;
        }

        /// <summary>一格成员：头像 + 名字 + 角色，整格可点（对应安卓 MemberRow 的 clickable）。</summary>
        private FrameworkElement MemberTile(GroupMember m)
        {
            var cell = new StackPanel { Margin = new Thickness(0, Metro.Gap / 2, 0, Metro.Gap / 2) };

            var avatar = Metro.Avatar(ContentKit.Initials(m.Name), ContentKit.Px(48), m.Name);  // 安卓 38dp 方块
            avatar.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Children.Add(avatar);

            cell.Children.Add(new TextBlock
            {
                Text = m.Id == MyId() ? "我" : m.Name,
                FontSize = Metro.Tiny,
                Foreground = Metro.Fg,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.WordEllipsis,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, Metro.Gap / 4, 0, 0)
            });

            string role = RoleOf(m);
            if (role.Length > 0)
            {
                cell.Children.Add(new TextBlock
                {
                    Text = role,
                    FontSize = Metro.Tiny,
                    Foreground = role == "群主" ? Metro.Accent : Metro.Dim,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Stretch
                });
            }

            return ContentKit.Tap(cell, () => ShowMemberActions(m));
        }

        /// <summary>操作行：群名称 / 邀请成员 / 转让群主 / 退出或解散。对应安卓 :225-229 与 :241-251。</summary>
        private void Actions(StackPanel host)
        {
            host.Children.Add(Metro.Hairline());
            host.Children.Add(Metro.ListRow("群名称", string.IsNullOrEmpty(_title) ? "未命名" : _title, Rename));
            if (_manage)
                host.Children.Add(Metro.ListRow("邀请成员", "从好友里挑人加进这个群", Invite));
            if (_isOwner)
                host.Children.Add(Metro.ListRow("转让群主", "把群主交给其他人", Transfer));
            host.Children.Add(new Border { Height = Metro.Gap });
            host.Children.Add(Metro.Button(_isOwner ? "解散群聊" : "退出群聊", Leave));
        }

        // =====================================================================
        // 数据：action=chats → 挑出本群
        // =====================================================================
        private void Load()
        {
            if (ConvId <= 0)
            {
                _loaded = true;
                _status = "没有指定群聊。";
                Render();
                return;
            }

            Api.Action("chats", body =>
            {
                var members = new List<GroupMember>();
                string title = "", announce = "", err = null;
                int owner = 0;
                bool muteAll = false, found = false;

                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "chats"))
                    {
                        var c = o as Dictionary<string, object>;
                        if (c == null) continue;
                        if (ChatItem.PickInt(c, "conv_id", "id") != ConvId) continue;

                        found = true;
                        title = ChatItem.PickStr(c, "title", "name");
                        announce = Json.Str(c, "announcement");
                        owner = Json.Int(c, "owner_id");
                        muteAll = Json.Bool(c, "mute_all");

                        foreach (var mo in Json.Arr(c, "members"))
                        {
                            var m = mo as Dictionary<string, object>;
                            if (m == null) continue;
                            members.Add(new GroupMember
                            {
                                Id = Json.Int(m, "id"),
                                Name = Json.Str(m, "username"),
                                Admin = Json.Bool(m, "admin")
                            });
                        }
                        break;
                    }
                }
                catch (Exception ex) { err = ex.Message; }

                Dispatcher.BeginInvoke(() =>
                {
                    _loaded = true;
                    if (err != null)
                    {
                        _status = "载入失败：" + err;
                        Render();
                        return;
                    }
                    if (!found)
                    {
                        _status = "这个群已经不存在了。";
                        Render();
                        return;
                    }

                    _title = title;
                    _announcement = announce;
                    _ownerId = owner;
                    _muteAll = muteAll;
                    _members.Clear();
                    _members.AddRange(members);

                    _isOwner = owner > 0 && owner == MyId();
                    _manage = _isOwner || IsAdmin(members);
                    _status = "";
                    Render();
                });
            }, fail =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _loaded = true;
                    _status = "载入失败：" + fail;
                    Render();
                });
            });
        }

        private static int MyId()
        {
            return Api.Me != null ? Api.Me.id : 0;
        }

        private bool IsAdmin(List<GroupMember> members)
        {
            int me = MyId();
            if (me <= 0) return false;
            for (int i = 0; i < members.Count; i++)
                if (members[i].Id == me && members[i].Admin) return true;
            return false;
        }

        /// <summary>这个人是否已经在群里（邀请候选要排除掉）。</summary>
        private bool InGroup(int userId)
        {
            for (int i = 0; i < _members.Count; i++)
                if (_members[i].Id == userId) return true;
            return false;
        }

        private string RoleOf(GroupMember m)
        {
            if (m.Id == _ownerId) return "群主";
            return m.Admin ? "管理员" : "";
        }

        // =====================================================================
        // 动作
        // =====================================================================

        /// <summary>全员禁言（安卓 store.toggleMuteAll → action=muteall）。</summary>
        private void ToggleMuteAll(bool on)
        {
            Api.ActionPost("muteall", new Dictionary<string, object>
            {
                { "conv_id", ConvId }, { "on", on }
            },
            r => Dispatcher.BeginInvoke(() =>
            {
                _muteAll = on;
                _status = on ? "已开启全员禁言" : "已关闭全员禁言";
                Render();
            }),
            err => Dispatcher.BeginInvoke(() =>
            {
                _status = "设置失败：" + err;
                Render();
            }));
        }

        /// <summary>改群名。对应安卓 InputDialog(群名称) → store.renameChat → action=rename（:257-267）。</summary>
        private void Rename()
        {
            if (!_manage) { _status = "只有群主或管理员能改群名。"; Render(); return; }

            var f = Metro.TextBox_("群名称");
            f.Value = _title;

            var panel = new StackPanel();
            panel.Children.Add(SheetTitle("群名称"));
            panel.Children.Add(f.Root);
            panel.Children.Add(Metro.Button("保存", () =>
            {
                string t = (f.Value == null ? "" : f.Value).Trim();
                if (t.Length == 0) { HideOverlay(); _status = "群名不能为空。"; Render(); return; }
                HideOverlay();
                Api.ActionPost("rename", new Dictionary<string, object>
                {
                    { "conv_id", ConvId }, { "title", t }
                },
                r => Dispatcher.BeginInvoke(() => { _title = t; _status = "群名已更新。"; Render(); }),
                err => Dispatcher.BeginInvoke(() => { _status = "改名失败：" + err; Render(); }));
            }));
            panel.Children.Add(Metro.ListRow("取消", null, HideOverlay));
            ShowOverlay(ContentKit.Sheet(panel));
        }

        /// <summary>编辑群公告。对应安卓 InputDialog(群公告) → action=announce（:269-280）。</summary>
        private void EditAnnounce()
        {
            if (!_manage) { _status = "只有群主或管理员能改公告。"; Render(); return; }

            var f = Metro.TextBox_("对所有人说点什么");
            f.Value = _announcement;
            f.Text.AcceptsReturn = true;                      // 规则 7：多行输入
            f.Text.TextWrapping = TextWrapping.Wrap;
            f.Text.Height = ContentKit.Px(150);               // 安卓 MetroField 多行约 150dp
            f.Text.VerticalContentAlignment = VerticalAlignment.Top;

            var panel = new StackPanel();
            panel.Children.Add(SheetTitle("群公告"));
            panel.Children.Add(f.Root);
            panel.Children.Add(Metro.Button("发布", () =>
            {
                string t = f.Value == null ? "" : f.Value.Trim();
                HideOverlay();
                Api.ActionPost("announce", new Dictionary<string, object>
                {
                    { "conv_id", ConvId }, { "text", t }
                },
                r => Dispatcher.BeginInvoke(() => { _announcement = t; _status = "公告已更新。"; Render(); }),
                err => Dispatcher.BeginInvoke(() => { _status = "发布失败：" + err; Render(); }));
            }));
            panel.Children.Add(Metro.ListRow("取消", null, HideOverlay));
            ShowOverlay(ContentKit.Sheet(panel));
        }

        /// <summary>
        /// 邀请成员。对应安卓 MetroListBox(添加成员)（:282-292）→ store.addMembers → action=addmembers。
        /// 候选 = 好友里还不在群里的。
        /// </summary>
        private void Invite()
        {
            if (!_manage) { _status = "只有群主或管理员能加人。"; Render(); return; }

            Api.Action("friends", body =>
            {
                var list = new List<GroupMember>();
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "friends"))
                    {
                        var f = o as Dictionary<string, object>;
                        if (f == null) continue;
                        int id = Json.Int(f, "id");
                        if (id <= 0 || InGroup(id)) continue;
                        list.Add(new GroupMember { Id = id, Name = Json.Str(f, "username") });
                    }
                }
                catch { }

                Dispatcher.BeginInvoke(() => ShowInviteSheet(list));
            }, err =>
            {
                Dispatcher.BeginInvoke(() => { _status = "好友列表载入失败：" + err; Render(); });
            });
        }

        private void ShowInviteSheet(List<GroupMember> candidates)
        {
            var panel = new StackPanel();
            panel.Children.Add(SheetTitle("邀请成员"));

            var rows = new StackPanel();
            if (candidates.Count == 0)
                rows.Children.Add(ContentKit.Hint("好友都已经在群里了。"));
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                rows.Children.Add(Metro.ListRow(c.Name, "点一下加进群", () => AddMember(c)));
                rows.Children.Add(Metro.Hairline());
            }

            panel.Children.Add(new ScrollViewer
            {
                Content = rows,
                MaxHeight = ContentKit.Px(300),               // 约 3/4 屏，避免弹层顶到状态栏
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            panel.Children.Add(Metro.Button("关闭", HideOverlay));
            ShowOverlay(ContentKit.Sheet(panel));
        }

        private void AddMember(GroupMember c)
        {
            HideOverlay();
            Api.ActionPost("addmembers", new Dictionary<string, object>
            {
                { "conv_id", ConvId }, { "members", c.Id.ToString() }
            },
            r => Dispatcher.BeginInvoke(() => { _status = "已邀请 " + c.Name + "。"; Load(); }),
            err => Dispatcher.BeginInvoke(() => { _status = "邀请失败：" + err; Render(); }));
        }

        /// <summary>转让群主。对应安卓 MetroListBox(把群主转让给) → action=transfer（:294-303）。</summary>
        private void Transfer()
        {
            if (!_isOwner) return;

            var panel = new StackPanel();
            panel.Children.Add(SheetTitle("把群主转让给"));

            var rows = new StackPanel();
            int me = MyId();
            for (int i = 0; i < _members.Count; i++)
            {
                var m = _members[i];
                if (m.Id == me) continue;
                rows.Children.Add(Metro.ListRow(m.Name, RoleOf(m), () => DoTransfer(m)));
                rows.Children.Add(Metro.Hairline());
            }
            if (rows.Children.Count == 0) rows.Children.Add(ContentKit.Hint("群里还没有别人。"));

            panel.Children.Add(new ScrollViewer
            {
                Content = rows,
                MaxHeight = ContentKit.Px(300),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            panel.Children.Add(Metro.Button("关闭", HideOverlay));
            ShowOverlay(ContentKit.Sheet(panel));
        }

        private void DoTransfer(GroupMember m)
        {
            HideOverlay();
            Api.ActionPost("transfer", new Dictionary<string, object>
            {
                { "conv_id", ConvId }, { "user_id", m.Id }
            },
            r => Dispatcher.BeginInvoke(() => { _status = "群主已转让给 " + m.Name + "。"; Load(); }),
            err => Dispatcher.BeginInvoke(() => { _status = "转让失败：" + err; Render(); }));
        }

        /// <summary>
        /// 成员操作。对应安卓 MetroListBox(成员操作)（:305-332）：
        /// 查看资料 / 设为或取消管理员（仅群主）/ 移出群聊（群主或管理员）。
        ///
        /// 「查看资料」这一行没有做：它要跳 ProfilePageV2（在 SettingsPages.cs 里），
        /// 本文件不硬引用别的页面类，保证 ContentPages.cs 单独放进任何一棵树都能编译。
        /// 等 SettingsPages.cs 落地后，把下面三行加回来即可（安卓 :311 的 onOpenProfile）：
        ///   ProfilePageV2.UserId = m.Id; ProfilePageV2.UserName = m.Name;
        ///   Nav.To(new ProfilePageV2());
        /// </summary>
        private void ShowMemberActions(GroupMember m)
        {
            var panel = new StackPanel();
            panel.Children.Add(SheetTitle(string.IsNullOrEmpty(m.Name) ? "成员" : m.Name));
            if (RoleOf(m).Length > 0) panel.Children.Add(ContentKit.Hint(RoleOf(m)));

            if (_isOwner)
                panel.Children.Add(Metro.ListRow(m.Admin ? "取消管理员" : "设为管理员", null, () => SetAdmin(m, !m.Admin)));

            if (_manage && m.Id != MyId())
                panel.Children.Add(Metro.ListRow("移出群聊", null, () => Kick(m)));

            panel.Children.Add(Metro.Button("关闭", HideOverlay));
            ShowOverlay(ContentKit.Sheet(panel));
        }

        private void SetAdmin(GroupMember m, bool on)
        {
            HideOverlay();
            Api.ActionPost("setadmin", new Dictionary<string, object>
            {
                { "conv_id", ConvId }, { "user_id", m.Id }, { "on", on }
            },
            r => Dispatcher.BeginInvoke(() =>
            {
                _status = (on ? "已设为管理员：" : "已取消管理员：") + m.Name;
                Load();
            }),
            err => Dispatcher.BeginInvoke(() => { _status = "设置失败：" + err; Render(); }));
        }

        private void Kick(GroupMember m)
        {
            HideOverlay();
            Api.ActionPost("kick", new Dictionary<string, object>
            {
                { "conv_id", ConvId }, { "user_id", m.Id }
            },
            r => Dispatcher.BeginInvoke(() => { _status = "已移出：" + m.Name; Load(); }),
            err => Dispatcher.BeginInvoke(() => { _status = "移出失败：" + err; Render(); }));
        }

        /// <summary>
        /// 退群 / 解散。对应安卓两个 MetroMessageBox（:334-362）。
        /// 群主不能直接退群（服务端 409），所以群主看到的是「解散」。
        /// </summary>
        private void Leave()
        {
            string title = _isOwner ? "解散群聊" : "退出群聊";
            string q = _isOwner
                ? "「" + _title + "」会被真正删除：所有成员都会被移出，聊天记录无法恢复。确定解散？"
                : "你将不再收到「" + _title + "」的消息。确定退群？";

            if (MessageBox.Show(q, title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;

            Api.ActionPost(_isOwner ? "dissolve" : "leave", new Dictionary<string, object>
            {
                { "conv_id", ConvId }
            },
            r => Dispatcher.BeginInvoke(() => Nav.Back()),
            err => Dispatcher.BeginInvoke(() => { _status = "操作失败：" + err; Render(); }));
        }

        // =====================================================================
        // 弹层
        // =====================================================================
        private static TextBlock SheetTitle(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = Metro.Headline,
                Foreground = Metro.Fg,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, Metro.Gap)
            };
        }

        private void ShowOverlay(UIElement content)
        {
            _overlay.Children.Clear();
            _overlay.Children.Add(content);
            _overlay.Visibility = Visibility.Visible;
        }

        private void HideOverlay()
        {
            _overlay.Children.Clear();
            _overlay.Visibility = Visibility.Collapsed;
        }

        // 说明（本端不移植的部分）：
        //   1. 群文件区块（安卓 :197-220）：WP 端没有 ChunkTransfer 的文件列表接口，
        //      touch.php 也不返回 file 类消息的聚合，硬做只能造假数据，故整块不做；
        //   2. 消息免打扰 / 置顶会话（安卓 :156-158 前两行）：touch.php 没有 mute / pin action
        //      （只有 muteall），调用必然 404，所以只保留能真正生效的「全员禁言」；
        //   3. 清空聊天记录（安卓 :229）：服务端没有对应 action，本端也没有独立的消息库，
        //      做了就是假动作，故不做；
        //   4. 底部 AppBar（安卓 :233-252）：Assets/ 里只有 appbar-new / search / settings / me
        //      四个图标，没有「编辑 / 添加 / 解散」的语义图标，用错图标比用操作行更糟，
        //      因此三个动作改成 Actions() 里的操作行；
        //   5. 成员操作里的「查看资料」（安卓 :311 onOpenProfile）：要跳 ProfilePageV2，
        //      那个类在 SettingsPages.cs，本文件刻意不跨文件引用页面类（见 ShowMemberActions 注释）。
    }

    // ============================================================================
    // 二、发动态
    //
    // 对应安卓 feature/feed/*（截图 docs/screens/25-post.png 的输入区 + 发布按钮）：
    //   多行输入框 → Metro.TextBox_ 后设 AcceptsReturn / Height（Metro-API.md 规则 7）
    //   发布       → action=post（touch.php，字段 text，服务端截断到 2000 字）
    // ============================================================================
    public class PostPageV2 : PhoneApplicationPage
    {
        /// <summary>后端 action=post 用 mb_substr(...,0,2000) 截断，前端先对齐同一个上限。</summary>
        private const int MaxChars = 2000;

        private readonly Metro.TextBoxField _draft;
        private readonly TextBlock _counter;
        private readonly TextBlock _status;

        /// <summary>
        /// 入口参数：调用方（ChatsPage 的动态卡片）会先设 PostId 再进这一页。
        /// 本页只做「发动态」；帖子详情/评论视图要的是 touch.php 没有的单帖接口，
        /// 所以这里保留字段只为对齐调用方签名，不参与渲染（见类末尾说明）。
        /// </summary>
        public static int PostId;

        public PostPageV2()
        {
            Background = Metro.Bg;

            var body = new StackPanel
            {
                Margin = new Thickness(Metro.PageMargin, ContentKit.StatusBarInset, Metro.PageMargin, 0)
            };

            // ---- 返回 ----
            body.Children.Add(Metro.ListRow("\u2190 返回", null, () => Nav.Back()));

            // ---- 页头：Metro.Page 的标题层级（overline + 大标题 + 副标题）----
            body.Children.Add(Metro.Overline("动态"));
            body.Children.Add(new TextBlock
            {
                Text = "发动态",
                FontSize = Metro.TitleXl,
                Foreground = Metro.Fg,
                FontFamily = new FontFamily("Segoe UI Light"),
                Margin = new Thickness(0, 0, 0, Metro.Gap / 4)   // 标题与副标题的 2px 缝，从契约间距推导
            });
            body.Children.Add(new TextBlock
            {
                Text = "第一行会当作标题，后面几行是正文摘要。",
                FontSize = Metro.Caption,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, Metro.Gap)
            });

            // ---- 多行输入（规则 7）----
            _draft = Metro.TextBox_("这一刻的想法\u2026");
            _draft.Text.AcceptsReturn = true;
            _draft.Text.TextWrapping = TextWrapping.Wrap;
            _draft.Text.Height = ContentKit.Px(180);            // 约 180dp 高的多行框
            _draft.Text.VerticalContentAlignment = VerticalAlignment.Top;
            _draft.Text.TextChanged += (s, e) => UpdateCounter();
            body.Children.Add(_draft.Root);

            // ---- 字数 + 状态 ----
            _counter = new TextBlock
            {
                Text = "",
                FontSize = Metro.Tiny,
                Foreground = Metro.Dim,
                Margin = new Thickness(0, 0, 0, Metro.Gap)
            };
            body.Children.Add(_counter);

            _status = new TextBlock
            {
                Text = "",
                FontSize = Metro.Caption,
                Foreground = Metro.Dim,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, Metro.Gap)
            };

            // ---- 发布 ----
            body.Children.Add(Metro.Button("发布", Publish));
            body.Children.Add(_status);
            body.Children.Add(Metro.BottomInset());

            Content = new ScrollViewer
            {
                Content = body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            UpdateCounter();
        }

        private void UpdateCounter()
        {
            int n = (_draft.Value == null ? 0 : _draft.Value.Length);
            _counter.Text = n + " / " + MaxChars;
            _counter.Foreground = n > MaxChars ? Metro.Danger : Metro.Dim;
        }

        /// <summary>发布：action=post（字段 text）。对应安卓 ComposeBody 的 onSubmit。</summary>
        private void Publish()
        {
            string text = (_draft.Value == null ? "" : _draft.Value).Trim();
            if (text.Length == 0)
            {
                _status.Text = "写点什么再发吧。";
                _status.Foreground = Metro.Dim;
                return;
            }
            if (text.Length > MaxChars) text = text.Substring(0, MaxChars);

            _status.Text = "发送中\u2026";
            _status.Foreground = Metro.Dim;

            Api.ActionPost("post", new Dictionary<string, object> { { "text", text } },
                r => Dispatcher.BeginInvoke(() =>
                {
                    _draft.Value = "";
                    UpdateCounter();
                    _status.Text = "已发布。";
                    _status.Foreground = Metro.Success;
                }),
                err => Dispatcher.BeginInvoke(() =>
                {
                    _status.Text = "发布失败：" + err;
                    _status.Foreground = Metro.Danger;
                }));
        }
    }

    // ============================================================================
    // 三、论坛（公共频道帖子列表）
    //
    // 对应安卓 ForumScreen.kt：
    //   ForumScreen()          :63-214   → 构造函数 + Render()
    //   PostRow()              :217-250  → PostRow()（标题 / 摘要 / 作者 / 时间 / 赞 / 评论）
    //   排序切换（热门/最新）    :173-188  → SortRow()
    //   LazyColumn             :201-212  → Ui.Swap 原子重建列表
    //   DetailBody / ComposeBody:252-328 → 本端没有论坛正文接口，见类末尾说明
    //
    // 数据源：touch.php 的 action=hot（后端 backend-chat-live.php:1618），
    // 返回论坛 posts 表的 id / title / tags / votes / comment_count / ts / author，
    // 也就是安卓 ForumScreen 里 forumPosts 的同一批帖子。
    // ============================================================================
    public class ForumPageV2 : PhoneApplicationPage
    {
        private const string SortHot = "hot";   // 服务端顺序：votes DESC（安卓 sort = "hot"）
        private const string SortNew = "new";   // 客户端按时间倒序重排（安卓 sort = "new"）

        /// <summary>整页内容宿主，每次状态变化 Ui.Swap 原子重建（规则 3）。</summary>
        private readonly StackPanel _body = new StackPanel();

        private readonly List<ForumPost> _posts = new List<ForumPost>();
        private string _sort = SortHot;
        private bool _loaded;
        private string _status = "载入中…";

        /// <summary>论坛帖子（对应安卓 ChatApi.ForumPost 在本页用到的字段）。</summary>
        private sealed class ForumPost
        {
            public int Id;
            public string Title = "";
            public string Excerpt = "";   // 摘要
            public string Tags = "";
            public string Author = "";
            public long Ts;
            public int Votes;
            public int Comments;
        }

        public ForumPageV2()
        {
            Background = Metro.Bg;
            _body.Margin = new Thickness(Metro.PageMargin, ContentKit.StatusBarInset, Metro.PageMargin, 0);
            Content = new ScrollViewer
            {
                Content = _body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            Render();
            Loaded += (s, e) => { if (!_loaded) Load(); };
        }

        // =====================================================================
        // 渲染
        // =====================================================================
        private void Render()
        {
            Ui.Swap(_body, host =>
            {
                // ---- 返回（安卓顶栏 BackArrow :101-103）----
                host.Children.Add(Metro.ListRow("\u2190 返回", null, () => Nav.Back()));

                // ---- 页头：安卓顶栏「官方论坛」30sp → WP 大标题层级 ----
                host.Children.Add(Metro.Overline("公共频道"));
                host.Children.Add(new TextBlock
                {
                    Text = "论坛",
                    FontSize = Metro.TitleXl,
                    Foreground = Metro.Fg,
                    FontFamily = new FontFamily("Segoe UI Light"),
                    Margin = new Thickness(0, 0, 0, Metro.Gap / 4)   // 标题与副标题的 2px 缝，从契约间距推导
                });
                host.Children.Add(new TextBlock
                {
                    Text = "H+ 论坛 \u00B7 " + (_loaded ? _posts.Count + " 条帖子" : "载入中…"),
                    FontSize = Metro.Caption,
                    Foreground = Metro.Dim,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, Metro.Gap)
                });

                // ---- 排序 + 刷新（安卓 :173-188 的两个 ActionTile + :111-127 的刷新）----
                host.Children.Add(SortRow());
                host.Children.Add(Metro.ListRow("刷新", "重新拉取论坛帖子", Load));

                // ---- 状态行 ----
                if (_status != null && _status.Length > 0) host.Children.Add(ContentKit.Hint(_status));

                // ---- 列表 ----
                if (!_loaded)
                {
                    host.Children.Add(Metro.ProgressRing());       // 安卓 loading 态
                }
                else if (_posts.Count == 0)
                {
                    host.Children.Add(ContentKit.Hint("论坛还没有帖子。"));  // 安卓 :197-199
                }
                else
                {
                    var list = Ordered();
                    for (int i = 0; i < list.Count; i++)
                    {
                        host.Children.Add(PostRow(list[i]));
                        host.Children.Add(Metro.Hairline());           // 安卓每条后面一条 Hairline
                    }
                }

                // ---- 发帖入口（安卓 ActionTile("发帖", accent) :187）----
                host.Children.Add(new Border { Height = Metro.Gap });
                host.Children.Add(Metro.Button("发帖", () => Nav.To(new PostPageV2())));
                host.Children.Add(Metro.BottomInset());
            });
        }

        /// <summary>排序行：热门 / 最新。对应安卓两个 ActionTile（:177-186），选中项带 ✓。</summary>
        private UIElement SortRow()
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, Metro.Gap / 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var hot = Metro.ListRow(_sort == SortHot ? "热门 \u2713" : "热门", "按赞数", () => SetSort(SortHot));
            Grid.SetColumn(hot, 0);
            grid.Children.Add(hot);

            var fresh = Metro.ListRow(_sort == SortNew ? "最新 \u2713" : "最新", "按时间", () => SetSort(SortNew));
            Grid.SetColumn(fresh, 1);
            grid.Children.Add(fresh);

            return grid;
        }

        private void SetSort(string sort)
        {
            if (_sort == sort) return;
            _sort = sort;
            Render();
        }

        /// <summary>
        /// 按当前排序取列表。服务端 action=hot 固定 votes DESC，只返回前 30 条，
        /// 所以「最新」是在同一批数据上按时间倒序重排（服务端没有 sort 参数）。
        /// </summary>
        private List<ForumPost> Ordered()
        {
            var list = new List<ForumPost>(_posts);
            if (_sort == SortNew) list.Sort((a, b) => b.Ts.CompareTo(a.Ts));
            return list;
        }

        /// <summary>
        /// 一条帖子：标题（19sp，最多两行）+ 摘要 + 「作者 · 时间 · ★N · N 评论」。
        /// 对应安卓 PostRow()（:217-250）。
        /// </summary>
        private static UIElement PostRow(ForumPost p)
        {
            var stack = new StackPanel { Margin = new Thickness(0, Metro.Gap / 2, 0, Metro.Gap / 2) };

            stack.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(p.Title) ? "话题 " + p.Id : p.Title,
                FontSize = Metro.Body,                                  // 安卓 19sp
                Foreground = Metro.Fg,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.WordEllipsis,
                MaxHeight = ContentKit.Px(46)                           // 安卓 maxLines = 2
            });

            string excerpt = p.Excerpt;
            if (string.IsNullOrEmpty(excerpt) && !string.IsNullOrEmpty(p.Tags)) excerpt = "标签：" + p.Tags;
            if (!string.IsNullOrEmpty(excerpt))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = excerpt,                                     // 安卓没有摘要字段，见类末尾说明
                    FontSize = Metro.Caption,
                    Foreground = Metro.Dim,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.WordEllipsis,
                    MaxHeight = ContentKit.Px(40),                      // 两行
                    Margin = new Thickness(0, Metro.Gap / 4, 0, 0)
                });
            }

            stack.Children.Add(new TextBlock
            {
                Text = (string.IsNullOrEmpty(p.Author) ? "匿名" : p.Author)
                       + "   \u00B7   " + ContentKit.Clock(p.Ts)
                       + "   \u00B7   \u2605 " + p.Votes
                       + "   \u00B7   " + p.Comments + " 评论",
                FontSize = Metro.Tiny,                                  // 安卓 12sp
                Foreground = Metro.Dim,
                TextTrimming = TextTrimming.WordEllipsis,
                Margin = new Thickness(0, Metro.Gap / 4, 0, 0)
            });

            return stack;
        }

        // =====================================================================
        // 数据：action=hot（论坛热门帖子，不分板块）
        // =====================================================================
        private void Load()
        {
            _status = "载入中…";
            Render();

            Api.Action("hot", body =>
            {
                var list = new List<ForumPost>();
                string err = null;
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "posts");            // 后端 1618 的 key 是 posts
                    if (arr.Count == 0) arr = Json.Arr(d, "hot");   // 老版本用过 hot
                    foreach (var o in arr)
                    {
                        var c = o as Dictionary<string, object>;
                        if (c == null) continue;
                        var p = new ForumPost();
                        p.Id = ChatItem.PickInt(c, "id", "post_id");
                        p.Title = ChatItem.PickStr(c, "title", "name");
                        // 摘要：服务端 hot 目前只给 tags，没有正文摘要；
                        // 后端一旦补 excerpt/body/desc，这一行自动接上。
                        p.Excerpt = ChatItem.PickStr(c, "excerpt", "body", "desc", "subtitle", "summary");
                        p.Tags = Json.Str(c, "tags");
                        p.Author = ChatItem.PickStr(c, "author", "username");
                        p.Ts = Json.Long(c, "ts");
                        p.Votes = Json.Int(c, "votes");
                        p.Comments = ChatItem.PickInt(c, "comment_count", "comments");
                        list.Add(p);
                    }
                }
                catch (Exception ex) { err = ex.Message; }

                Dispatcher.BeginInvoke(() =>
                {
                    _loaded = true;
                    if (err != null)
                    {
                        _status = "帖子加载失败：" + err;
                        Render();
                        return;
                    }
                    _posts.Clear();
                    _posts.AddRange(list);
                    _status = "";
                    Render();
                });
            }, fail =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _loaded = true;
                    _status = "帖子加载失败：" + fail + "（检查网络后点「刷新」）";
                    Render();
                });
            });
        }

        // 说明（本端不移植 / 无法 1:1 的部分）：
        //   1. 帖子详情 DetailBody（安卓 :252-295）：touch.php 只有 action=hot 的列表，
        //      没有「单帖正文 + 回复」接口，因此本页只做列表，点行不跳转（不假装能打开）；
        //   2. 摘要：hot 返回的是 id/title/tags/votes/comment_count/ts/author，
        //      没有正文，所以摘要优先取 excerpt/body/desc（后端补了就自动生效），
        //      否则退回显示 tags；
        //   3. 发帖 ComposeBody（安卓 :297-328）：论坛发帖走的是 H+ 论坛 REST（backend/api.php），
        //      WP 端 Api.cs 只封装了 touch.php，没有这条通道；这里的「发帖」进入
        //      PostPageV2，发到 touch.php 的 chat_posts（与动态同一条通道），
        //      因为服务端 posts 表只读不写。要让论坛真正可发帖，得先在 Api.cs 加论坛 REST 封装；
        //   4. 点赞 / 评论数只读展示：action=like / comment 写的是 chat_posts（动态）而不是
        //      论坛 posts 表，跨表点赞会把数据写歪，所以不做点击点赞。
    }
}
