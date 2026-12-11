# Metro 原生控件契约（WP8.1 侧）

> **这是唯一允许使用的 UI 构件来源。**
> 页面代码里**禁止**出现 `new StackPanel` / `new Border` 手拼控件来"模仿"某个控件；
> 需要新构件就往 `Metro.cs` 里加方法，而不是在页面里现场拼。

安卓基准是 `app/libs/metro-1.0.1.aar`（`com.metrocompose`，仿 WP8.1 的 Compose 库）。
每个方法名都与 metro-compose 的同名 composable 对应，照安卓源码直译时不用换脑子。

尺寸换算：**安卓 360dp ↔ WP8.1 逻辑宽 480，系数 ×1.333**。

---

## 颜色

| 字段 | 值 | 安卓对应 |
|---|---|---|
| `Metro.Bg` | `#000000` | `colors.bg` |
| `Metro.Card` | `#1C1C1E` | `colors.card` |
| `Metro.Bubble` | `#262628` | `colors.bubble` |
| `Metro.Accent` | `#1BA1E2` | `colors.accent` |
| `Metro.Fg` | `#FFFFFF` | `colors.fg` |
| `Metro.Dim` | `#86868B` | `colors.dim` |
| `Metro.Danger` | `#FF453A` | `colors.danger` |
| `Metro.Success` | `#32D74B` | `colors.success` |
| `Metro.Transparent` | 透明 | — |

## 字号（已换算）

| 字段 | 值 | 安卓 sp |
|---|---|---|
| `Metro.TitleXl` | 69 | 52 |
| `Metro.Title` | 48 | 36 |
| `Metro.Headline` | 34 | 25 |
| `Metro.Body` | 25 | 19 |
| `Metro.Caption` | 20 | 15 |
| `Metro.Micro` | 17 | 13 |
| `Metro.Tiny` | 16 | 12 |

## 间距（已换算）

`PageMargin`=32（24dp）· `Gap`=16（12dp）· `ButtonHeight`=72（54dp）
`FieldPaddingV`=19（14dp）· `FieldPaddingH`=16（12dp）

---

## 构件 API

### 页面骨架
```csharp
// 对应 MetroPage(title, subtitle, content)
// 大标题(69) + 副标题(20) + 可滚动内容
PhoneApplicationPage Metro.Page(string title, string subtitle, UIElement content)
```

### 按钮
```csharp
// 对应 MetroButton(text, enabled, onClick)：满宽、高 72、accent 底
Button Metro.Button(string text, Action onClick, bool enabled = true)
```

### 输入框
```csharp
// 对应 MetroTextBox(value, onValueChange, placeholder, password)
// 直角 + 2px 边框 + placeholder；模板已在 App.ApplyGlobalStyles 里换成透明底
Metro.TextBoxField f = Metro.TextBox_("用户名或邮箱", password: false);
f.Root            // 放进容器的 Border
f.Value           // 读写文本
```

### 开关
```csharp
// 对应 MetroToggle(checked, onChange) / SettingRow(label, checked, onChange)
CheckBox Metro.Toggle(string label, bool isOn, Action<bool> onChange)
```

### 列表行
```csharp
// 对应 ListRow(title, subtitle, onClick, trailing)
Button Metro.ListRow(string title, string subtitle, Action onClick,
                     FrameworkElement trailing = null, FrameworkElement leading = null)
```

### 头像（**方形**，不是圆形）
```csharp
// 对应安卓 Atoms.kt 的 Avatar：Box.size().background(color)，没有 clip(CircleShape)
// 颜色 = 12 色 palette + Java hashCode，字号 = size*0.36
Border Metro.Avatar(string initials, double size = 48, string colorKey = null)
```

### 底部图标栏（**原生 ApplicationBar**）
```csharp
// 对应 AppBar { AppBarButton(glyph,label,onClick) }
// 图标必须是 XAP 里的 48×48 白色 PNG，放 Assets/
ApplicationBar bar = Metro.AppBar(
    new Metro.AppBarSpec("/Assets/appbar-new.png", "新消息", () => {...}),
    new Metro.AppBarSpec("/Assets/appbar-search.png", "搜索", () => {...})
);
ApplicationBar = bar;   // 赋值给 PhoneApplicationPage
```

现成图标：`Assets/appbar-new.png`、`appbar-search.png`、`appbar-settings.png`、`appbar-me.png`

### 杂项
```csharp
FrameworkElement Metro.BottomInset(double extra = 0)   // 对应 MetroBottomInset
TextBlock        Metro.Overline(string text)           // 对应 Overline
Border           Metro.UnreadBadge(int count, bool muted = false)  // 方形角标
ProgressBar      Metro.ProgressRing()                  // 对应 MetroProgressRing
Border           Metro.Hairline()                      // 1px 分隔线
```

---

## 必须遵守的规则

1. **控件一律原生**：能用 `Pivot`/`ApplicationBar`/`TextBox`/`CheckBox`/`Button` 就别自己拼。
2. **禁止魔法数字**：字号间距一律用 `Metro.*` 常量，不要写 `26`、`32` 这种裸数字。
3. **列表渲染必须原子**：用 `Ui.Swap(host, build)`，先搭好再整体替换。
   直接 `host.Children.Clear()` 再逐条加，中途抛异常会留下黑屏（踩过）。
4. **不要复用控件实例**：每次渲染都 `new`，否则第二次挂载抛
   `Element is already the child of another element`。
5. **顶部留 20px** 让开状态栏，否则大标题被裁。
6. **导航用 `Nav.To(new XxxPage())`**，`Nav.To` 会登记 `App.CurrentPage`
   （锁屏解锁后靠它恢复，别再改回启动页）。

---

## 页面 → 安卓源码 / 截图 对照

| WP 页面 | 安卓源码 | 参考截图 |
|---|---|---|
| `ChatListPage`（最近/公共频道/联系人/动态/我） | `feature/chats/ChatsScreen.kt` | `docs/screens/01-panorama-recent.png`、`26-zh-home.png` |
| `ChatPage`（对话） | `feature/chat/ChatScreen.kt` | `docs/screens/04-conversation.png`、`27-zh-chat.png` |
| `GroupInfoPage` | `feature/chat/GroupInfoScreen.kt` | `docs/screens/17-group-info.png`、`28-zh-group-info.png` |
| `LoginPage`/`RegisterPage`/`ForgotPage` | `feature/auth/AuthScreen.kt` | 登录页 |
| `ForumPage`（公共频道帖子） | `feature/forum/ForumScreen.kt` | `docs/screens/24-feed.png` |
| `NewChatPage`/`CreateGroupPage` | `feature/contacts/NewChatScreen.kt` | `18-new-message.png`、`20-create-group.png` |
| `SearchPage` | `feature/chats/SearchScreen.kt` | `22-search.png`、`31-zh-search.png` |
| `RequestsPage` | `feature/contacts/*` | `23-friend-requests.png` |
| `SettingsPage` | `feature/profile/SettingsScreen.kt` | `08-settings-personalise.png`、`29-zh-settings.png` |
| `MePage`/`ProfilePage` | `feature/profile/MeScreen.kt`、`ProfilePage.kt` | `07-contact-card.png`、`36-avatar-applied.png` |
| `PostPage`（发动态） | `feature/feed/*` | `25-post.png` |
