# WP8.1 UI 对照表（安卓为基准）

基准设备：安卓 360dp 宽；WP8.1 逻辑宽 480。换算 **×1.333**。
以下数值全部从安卓源码 `fontSize = N.sp` / `padding(...dp)` 直接读，不是目测。

## 字号映射（已核对一致）

| 安卓 | WP | 比值 | 用在哪 |
|---|---|---|---|
| 10sp | 13 | 1.30 | 群成员数「N 人」 |
| 12sp | 16 | 1.33 | 时间戳、二级说明 |
| 13sp | 17 | 1.31 | 状态行、overline、副标题 |
| 14sp | 19 | 1.36 | 会话预览 |
| 15sp | 20 | 1.33 | 空态提示 |
| 19sp | 25 | 1.32 | 正文/输入框 |
| 20sp | 27 | 1.35 | 好友申请姓名、气泡正文 |
| 23sp | 30 | 1.30 | 会话标题 |
| 34sp | 45 | 1.32 | 对话框中标题 |
| 52sp | 69 | 1.33 | 页面大标题 |

## 间距映射

| 安卓 | WP | 用在哪 |
|---|---|---|
| 9dp | 12 | 会话行上下 padding |
| 12dp | 16 | 字段间距 |
| 13dp | 17 | 头像右侧间距 |
| 16dp | 21 | 气泡内边距 |
| 24dp | 32 | 页面左右边距 |
| 44dp | 58 | SubPage overline 行高 |
| 46dp | 61 | 会话头像 |
| 54dp | 72 | 主按钮高 |
| 88dp | 117 | 联系人磁贴 |

## 组件对照

| 安卓 | WP 实现 | 状态 |
|---|---|---|
| `SubPage(overline, title, onBack)` | `Ui.Scaffold(overline, title, ...)` | ✅ 两行头 |
| `MetroTextBox(v, onChange, placeholder, password)` | `MField`（Border 2px + 覆盖 placeholder） | ✅ |
| `MetroButton(text, enabled, filled)` | `BigButton` / 底部按钮 | ✅ |
| `ListRow(title, subtitle)` | `Ui.ListRow` | ✅ |
| `Pivot(titles, index, onSelect)` | WP `Pivot` | ✅ |
| `AppBar{AppBarButton(glyph,label)}` | `AppBarBtn` + 底部 Grid | ✅ |
| `Hairline()` 1dp / fg 12% | `Ui.Hairline()` argb(31,255,255,255) | ✅ |
| `SkeletonRow()` | `Ui.SkeletonRow()` | ✅ |
| `MetroContextMenu` 长按四项 | `Ui.ShowMenu` + `Ui.HoldRow`（550ms） | ✅ 自绘 Popup |
| `metroPress` 按下白 7% | `HoldRow` 里 argb(18,255,255,255) | ✅ |
| `MetroSwap` 预览原地翻转 | — | ❌ 未做（Silverlight 需手写 Storyboard） |
| `metroContinuum` 跨设备连续性 | — | ❌ 不适用（WP8.1 无 Continuum） |
| `popIn` 消息落位动画 | — | ❌ 未做 |
| `Tile` 翻转磁贴 | — | ❌ 未做 |

## 界面清单（13 = 13）

| 安卓 | WP | 头部 overline/title |
|---|---|---|
| AuthScreen | LoginPage | SChat / 登录·注册·找回密码 |
| ChatsScreen | ChatListPage | Pivot 五页 + AppBar 四键 |
| ChatScreen | ChatPage | 标题 + ⋯ |
| CreateGroupScreen | CreateGroupPage | 群聊 / 新建群聊 |
| ForumScreen | ForumPage | 公共频道 / 帖子 |
| GroupInfoScreen | GroupInfoPage | 群聊 / 群信息 |
| MeScreen | MePage | 个人资料 / 我 |
| NewChatScreen | NewChatPage | 联系人 / 新消息 |
| PostScreen | PostPage | 动态 / 详情 |
| ProfilePage | ProfilePage | 联系人 / 资料 |
| RequestsScreen | RequestsPage | 联系人 / 好友申请 |
| SearchScreen | SearchPage | 搜索 / 搜索 |
| SettingsScreen | SettingsPage | 设置 / 设置 · 四 Pivot 标签 |

## 必须承认的验证缺口

**WP8.1 模拟器在 macOS + Apple Silicon 上跑不了**（Hyper-V/x64，平台已停支持）。
所以上表是**读码比对**的结果，不是截图比对。安卓侧可以真跑（`emulator -avd schat`）。

因此以下几类问题只能装机后暴露：
- 字号在真机上的实际视觉大小（Silverlight 的 FontSize 与 sp 不是同一量纲）
- Pivot 滑动/切换的行为差异
- Popup 遮罩的触摸穿透
- 长按 550ms 的手感是否合适
