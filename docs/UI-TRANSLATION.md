# 界面代码能不能「一端写完直接转另一端」

> 结论先放这儿：**不能「代码不改」，但 65% 的界面结构可以自动生成。**
> 下面是量出来的数，不是估计。

## 一、两个库不是对应的两套 API

`metro-1.0.1.aar`（`com.metrocompose`）是给 **Jetpack Compose** 写的 Zune/WP8 风格组件库，
不是 WP 原生控件库。`javap` 数出来的公开 Composable 一共 **20 个**：

```
AppBar  AppBarButton  ListRow  MetroBackdrop  MetroBottomBar  MetroButton
MetroCheckBox  MetroContextMenu  MetroInputBox  MetroListBox  MetroMessageBox
MetroPage  MetroRadio  MetroSuggestBox  MetroTextBox  MetroToggle
MetroTopBanner  MetroVolumeBanner  Pivot  SettingRow
```

它们在 WinUI 3 里的对应情况：

| metro-compose | WinUI 3 有没有对应 | 说明 |
|---|---|---|
| MetroButton | ✅ Button | 属性名不同，可直映 |
| MetroTextBox | ✅ TextBox | 可直映 |
| MetroCheckBox / MetroRadio / MetroToggle | ✅ CheckBox / RadioButton / ToggleSwitch | 可直映 |
| MetroListBox | ✅ ListView | 可直映 |
| MetroSuggestBox | ✅ AutoSuggestBox | 可直映 |
| MetroContextMenu | ✅ MenuFlyout | 形状不同，可映射 |
| MetroInputBox / MetroMessageBox | ✅ ContentDialog | 都是对话框，签名不同 |
| MetroPage | ⚠️ Page + Grid | 结构可映射，布局 DSL 不同 |
| AppBar / AppBarButton | ⚠️ CommandBar / AppBarButton | 语义接近，属性名不同 |
| **Pivot** | ❌ **WinUI 3 已移除 Pivot**（连 UWP 都不再推荐） | 现在 WP 端是用 `FlipView` + 手写大字标签仿的 |
| **MetroBottomBar** | ❌ 没有 | 自建 |
| **MetroTopBanner / MetroVolumeBanner** | ❌ 没有（`InfoBar` 只算半个） | 自建 |
| **MetroBackdrop** | ❌ 没有（`AcrylicBrush` 只算半个） | 自建 |
| **ListRow / SettingRow** | ❌ 没有 | 自建 UserControl |
| **MetroLongList** | ⚠️ ListView + `ISupportIncrementalLoading` | 可做但语义不同 |

**10 个能直映，10 个要各写一份。** 所以「UI 层代码可以不改」不成立——
不是因为风格对不对，而是因为 Compose 是 Kotlin DSL + 闭包 + 重组，
XAML 是声明式对象树 + 属性 + 事件，这不是改名字能对齐的东西。

## 二、真正的问题：界面主体根本没用那 20 个组件

`feature/` 里直接调用的 Compose 原语统计：

| 原语 | 次数 |
|---|---|
| `Text(` | 161 |
| `Spacer(` | 140 |
| `Column(` | 63 |
| `Row(` | 55 |
| `Box(` | 40 |
| `LazyColumn(` | 11 |
| 其它（Image / Canvas / Dialog / items…） | ~23 |

而我方 `ui/` 部件（`MetroButton` / `MetroField` / `MetroMessageBox` / `MetroListBox` / `ListRow` …）
合计只有 **63 次调用**。也就是说：**界面主体约 88% 的调用点写的是 Compose 自己的原语**，
不是那套 WP 组件。这才是「不能直接转」的真实原因。

## 三、可转译比例：504 / 779 = 65%

`tools/ui-vocab.py` 扫 `feature/` + `app/`（15 个文件 6,163 行）的结果：

```
界面调用点 779 个，其中布局 504 个（65%）可机械转到 XAML；
剩下 269 个状态/侧效必须两端各写一份。
Modifier 词表共 13 种：align、animateItem、clickable、fillMaxSize、fillMaxWidth、
                        height、imePadding、metroContinuum、padding、size、weight、width、widthIn
```

**这是好消息**：子集小得离谱。

- 容器只有 5 种：`Column`→StackPanel(V)、`Row`→StackPanel(H)、`Box`→Grid、
  `LazyColumn`→ListView、`LazyRow`→ListView(H)
- 叶子只有 5 种：`Text`→TextBlock、`Image`→Image、`Icon`→FontIcon、`Divider`→Border、`Spacer`→尺寸占位
- 修饰符只有 13 种，全部有一行 XAML 写法（`weight` 要落到 Grid 的 `*`；`metroContinuum` 无对应需自实现）
- 子集外只有 6 处：`Canvas` 自绘 1 处、`Dialog` 4 处、`animateItem` 1 处

WP 端那边所需的基础也已经在了：`App.xaml` 里已有 `WpButton / WpButtonGhost / WpBox / WpHint /
WpAppBarButton / WpTitle / WpSub / WpBody / WpAccent / WpBg / WpPanel / WpSubtle / WpDim`，
XAML 里用到的原生控件只有 10 种（Border/Button/FlipView/Grid/ListView/ScrollViewer/StackPanel/TextBlock/TextBox + ContentDialog）。

## 四、所以「源码级转译层」该怎么做

不是翻译 Compose，而是**先把界面收敛到上面那个子集，再翻译子集**。四步，每步都有可验收的标准：

| 阶段 | 做什么 | 验收 |
|---|---|---|
| 1 | 把 5 容器 + 5 叶子 + 13 modifier 定义成我方**中立词汇表**（`ui/Nodes.kt` 的 IR 类型，不是 Composable） | `ui-vocab.py` 显示「子集外 = 0」，且词汇表能被序列化成 JSON |
| 2 | 把 504 个布局调用点改成产出 IR 树（每个 screen 一个 `ScreenSpec`） | 任意 screen 能 dump 成一段 JSON，且 JSON 里没有 Compose 类型 |
| 3 | 写两个 emitter：IR → Compose（Kotlin）、IR → XAML（C#） | 用 IR 生成的 Android 界面与原界面像素级对得上；WP 端能编译 |
| 4 | 事件与状态留在各端：IR 只输出**事件名 + 状态键**，两端各自绑 | 契约检查：IR 里每个事件名，两端都有绑定 |

第 2 步是真正的工作量（504 个调用点），但它**是机械的**——这正是「不限算力」能吃掉的部分。
第 4 步是必须承认的天花板：`remember` / `LaunchedEffect` / `derivedStateOf` / 动画驱动
这类东西无法跨语言生成，269 个调用点永远要两端各写一份。

## 五、转不了的，提前说清楚

- **自绘**：`ChatScreen` 有 1 处 `Canvas`（语音波形）。XAML 要做等价要么 `WriteableBitmap` 要么 Composition，只能各写。
- **自定义动画**：`animateItem`、气泡入场、`infiniteRepeatable` 的加载指示。Compose 的 `animate*AsState`
  与 WinUI 的 `ThemeTransition` / Composition animation 不是同一套模型。
- **Pivot 与循环滑动**：WinUI 3 没有 Pivot，现在是 `FlipView` + 头尾影子项手写仿的。这段永远两套。
- **输入法/键盘行为**：`imePadding` 对 `InputPane`，表现差异大，要各自调。

## 六、回到「只优化一端」这个问题

| 层 | 能不能只做一端 |
|---|---|
| 后端（`touch.php`） | ✅ 能。两端打同一个后端，优化一次都受益 |
| 业务逻辑 / 状态机 | ✅ 能。WP 端没有 Store 层，逻辑只活在 Kotlin 里 |
| 界面**结构** | ⚠️ 收敛到子集之后可以只写一份（IR），生成两份 |
| 界面**事件与动画** | ❌ 不能。269 个调用点永远两端各写 |
| 界面**观感微调** | ❌ 不能。WP 的大字/直角/无阴影要单独调 |

**今天的状态**：界面结构还不能只写一份，因为那 504 个调用点还是 Compose 直写。
把它收敛成 IR 之后，「只写一份」才在这个 App 上成立。
