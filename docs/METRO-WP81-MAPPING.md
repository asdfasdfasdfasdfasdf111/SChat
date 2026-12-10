# metro-compose → WP8.1 映射表

安卓端用的 UI 库 `app/libs/metro-1.0.1.aar`（`com.metrocompose`）本身就是**仿 WP8.1 的**，
所以每个控件在 Silverlight 里都有直接对应物。**迁移的正确做法是照安卓源码逐行翻，不是看截图重画。**

API 来自 `javap` 反解 `classes.jar`，不是猜的。

## 控件映射

| metro-compose | 签名要点 | WP8.1 C# 对应 |
|---|---|---|
| `MetroPage(title, subtitle, modifier, content: ColumnScope.() -> Unit)` | 页标题+副标题+滚动体 | `PhoneApplicationPage` + 标题 `TextBlock`(69) + 副标题(20) + `ScrollViewer` |
| `MetroTextBox(value, onValueChange, modifier, placeholder, password)` | 直角、2dp 边框、placeholder | `MField`（`Pages.cs`，Border 2px + TextBox/PasswordBox + 覆盖 placeholder） |
| `MetroButton(text, modifier, enabled, onClick)` | 满宽、高 54dp、accent 底 | `BigButton`（高 72） |
| `ListRow(title, subtitle, modifier, onClick, trailing)` | 标题+副标题行 | `Ui.ListRow` / `GenUi.ListRow` |
| `Pivot(titles, selectedIndex, modifier, onSelect)` | 横向分页 | `Microsoft.Phone.Controls.Pivot` |
| `MetroPivot(titles, modifier, pagerState, ...)` | 同上，循环分页版 | 同上（WP 的 Pivot 本身就循环） |
| `AppBar(modifier, content)` + `AppBarButton(glyph, label, modifier, enabled, onClick)` | 底部图标栏 | 底部 `Grid` + `AppBarBtn(glyph,label)` |
| `SettingRow(label, checked, modifier, onChange)` | 设置开关行 | `ToggleSwitchRow`（CheckBox） |
| `MetroToggle(checked, modifier, onChange)` | 开关 | 同上 |
| `MetroCheckBox` / `MetroRadio` | | `CheckBox` / `RadioButton` |
| `Tile(text, color, w, h, icon, modifier, onClick)` | 磁贴 | `Border` + 文字（无翻转动画） |
| `MetroBottomInset()` | 底部留白 | `Margin` |
| `MetroContextMenu` | 长按菜单 | 无对应（WP 无 ContextMenu 引用库）→ `Popup` 自绘 |
| `MetroInputBox` / `MetroListBox` | 弹窗 | `CustomMessageBox`（`Microsoft.Phone.Controls`）或 `Popup` |

## 主题常量

`MetroTheme.colors` / `UiSpec` 与 `shared/ui/tokens.json` 同源：

```
bg #000000 · card #1C1C1E · bubble #262628 · accent #1BA1E2
text #FFFFFF · subtle/dim #86868B · danger #FF453A · success #32D74B
```

## 尺寸换算

安卓 360dp 宽 ↔ WP8.1 480 逻辑单位 → **约 ×1.33**：

```
标题 52sp → 69      副标题 15sp → 20     正文 19sp → 25
按钮高 54dp → 72    字段内边距 14/12 → 19/16    页边距 24 → 32    字段间距 12 → 16
```

## 已对齐 / 待对齐

| 界面 | 安卓源码 | 状态 |
|---|---|---|
| 登录 | `feature/auth/AuthScreen.kt` LoginScreen | ✅ 已对齐（结构+文案逐字） |
| 注册 | 同上 RegisterScreen | ✅ 已对齐 |
| 找回密码 | 同上 ForgotScreen | ✅ 已对齐（含「再输一次新密码」） |
| 主界面 Pivot | `feature/chats/ChatsScreen.kt:133` | ✅ 标题改为 最近/公共频道/联系人/动态/我 |
| 主界面 AppBar | `ChatsScreen.kt:146` | ✅ +新消息 / ⌕搜索 / ⚙设置 / 我 |
| 最近（会话列表） | `RecentSection` | 🟡 结构在，行样式待逐项对 |
| 公共频道 | `PublicChannel` | 🟡 |
| 联系人 | `PeopleSection` | 🟡 |
| 动态 | `FeedSection` | 🟡 |
| 我 | `MeSection` | 🟡 |
| 聊天 | `feature/chat/ChatScreen.kt` | 🟡 气泡/输入栏待对齐 |
| 群信息 | `GroupInfoScreen.kt` | 🟡 |
| 新建聊天/建群/搜索/好友申请/设置 | 各自文件 | 🟡 |

## 一个必须承认的限制

**这台 Mac 跑不了 WP8.1 模拟器**（需要 Windows + Hyper-V，且该平台已停止支持）。
所以 WP 侧只能做到「源码逐项对齐 + 编译通过」，**没法截图比对**。
安卓侧可以真跑（`emulator -avd schat`）并截图，作为唯一视觉基准。
