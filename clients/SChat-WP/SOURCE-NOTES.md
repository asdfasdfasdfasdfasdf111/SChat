# 与 Android 版的功能对照（跨端关系）

> 这份文件只讲**一件事**：这个 Windows 客户端和 Android 客户端谁有谁没有、共享什么。
> · 总览与目录导航 → `README.md`
> · 交接、改动记录、没验证的部分、接手先做什么 → `HANDOFF.md`

## 这个包是什么

**Windows 客户端**的源码，C# + XAML，栈是 WinUI 3 / Windows App SDK 1.6。
不是 Android 代码的移植产物，是独立的一套实现，只共享一份「界面清单」的常量。

## 这份 WP 源码是怎么来的：一条命令

在 Android 工程根目录跑：

```bash
./tools/sync-all.sh          # 翻译 + 校验 + 打包（日常就这一条）
./tools/sync-all.sh --check  # 只校验
```

它翻译的是**能机械翻的四层**，不是源码：

| 层 | Android 来源 | 落到 WP 的哪里 |
|---|---|---|
| 样式数字 | `ui/screens.json` | `SChat/UiSpec.cs`（配色/字号/行高/头像/Pivot 标题/版本号） |
| 路由清单 | `app/app/Nav.kt` | `SChat/Spec.g.cs` 的 `Spec.Routes` |
| 接口清单 | `infra/net/ChatApi.kt` | `SChat/Spec.g.cs` 的 `Spec.Actions` |
| 界面文案 | `feature/` 里真实在用的中文 | `SChat/Spec.g.cs` 的 `Spec.Text` 常量 |

**翻不了的不硬翻**：Compose 的 `MetroPivot` / `MetroTile` 和 WinUI XAML 不是一一对应，
而且 Windows 端要的是 WP 原生观感（Segoe UI Light 大字、直角、无阴影），
机械翻译出来的界面既不原生也不好看。所以界面布局是**手写**的，其余全部自动同步。

差多少、差在哪，看 **`SChat/GAPS.md`** —— 由生成器每次重写，别手改。
现在缺 3 个页面（`search` / `requests` / `post`）、16 个接口（黑名单、备注、举报、服务端搜索、分块传输等）。

生成器还带一道**自欺检查**：`ui/wp-coverage.json` 是手写的「我做了」，
脚本会拿 `Api.cs` 里真实的 `Chat("xxx")` 调用去核对，声称做了但代码里没有就直接报错退出。
（第一次跑它抓出 10 条我过度声明的地方。）

## 这一版 WP 端也动了：启动从 3 个请求降到 1 个

服务器每个请求固定要 1 秒多（TLS + PHP 进程 + MySQL 连接），端点里查几张表完全淹没在噪声里。
所以真正有效的优化是**少发请求**：

- `Api.Boot(since)` 一次拿全：我 + 会话 + 历史消息 + 好友申请 + 好友 + 版本信息。
  `MainPage.Boot()` 原来依次发 `me → chats → version` 三个请求，现在一个。
- 修了一个每轮都在浪费的 bug：`PollTick()` 拉完 `Api.Sync` 之后又调 `ChatPage.Reload()`，
  而 `Reload()` 里又发一次同样的 `Sync` —— **每轮两次相同请求**。
  现在改成 `ChatPage.Absorb(msgs)`，把已经拉到的消息直接灌进去。
- `CheckUpdate` 优先用 boot 带回来的版本号，不再单独问一次。

抽出了 `ConvOf / MsgOf / ConvList` 三个解析函数，`Chats()`、`Sync()`、`Boot()` 共用同一份解析，
以后加字段只改一处。

## 注意：后端刚修了一个会让所有会话「没有消息」的 bug

Android Beta 2.7 修了线上故障：`chat_blocks` 表只在 `action=setup` 里建，老库里不存在，
而 `action=sync` 的 SQL 引用了它 → 整条查询 500 → 客户端显示「还没有消息」。
这是**后端**问题，Windows 端不需要改代码，接上同一个后端就已经好了。

不过 WP 端原来也会把「没拉到」显示成「还没有消息」（`Api.Sync` 出错时返回空列表），
这次一起改了：`Api.Sync` 改成返回 `null` 表示失败、空列表表示真的没有，
`LastSyncError` 带出服务端原因，`ChatPage` 空态会显示「载入失败 + 原因 + 重试按钮」。

## 先说清楚：它和 Android 版「界面代码完全一样」吗

**不一样。** 这一点直接写在最前面，免得编译出来跟预期对不上。

真正共享的只有 `ui/screens.json` 这一个 JSON，它经 `tools/gen-ui.py` 生成两端的常量文件：

- Android → `app/src/main/java/com/mango/chat/UiSpec.kt`（45 行）
- Windows → `SChat/UiSpec.cs`（45 行）

里面只有：强调色 `#1BA1E2`、纯黑底、Pivot 的五个标题（最近 / 公共频道 / 联系人 / 动态 / 我）、
字号（标题 42 / Pivot 34）、行高 68、头像 44、聊天气泡配色、版本号。
**样式数字一样，布局代码是各写各的。**

Android 是 Kotlin + Jetpack Compose，12 个 `feature/` 页面共 12,571 行；
Windows 是 C# + XAML，5 个 Page 共 2,476 行。

## 功能对照

| 功能 | Android | Windows |
|---|---|---|
| 登录 / 注册 | ✅ | ✅ |
| 最近（会话列表） | ✅ | ✅ |
| 公共频道（热门） | ✅ | ✅ |
| 联系人 | ✅ | ✅ |
| 动态（Feed） | ✅ | ✅ |
| 我 / 个人资料 | ✅ | ✅ |
| 聊天页（文字、图片、文件） | ✅ | ✅ |
| 语音消息 | ✅ | ✅ |
| 长按撤回 | ✅ | ✅ |
| 聊天背景 | ✅ | ✅ |
| 群管理（改名/公告/加人/踢人/转让/解散/全员禁言） | ✅ | ✅ |
| 建群 | ✅ | ✅ |
| 官方论坛（列表 / 热门最新 / 发帖 / 详情 / 评论 / 刷新） | ✅ | ✅ |
| Pivot 循环滑动（滑过「我」回到「最近」） | ✅ | ✅ |
| 搜索页 | ✅ | ❌ |
| 好友请求 | ✅ | ❌ |
| 图片裁切（发图前裁剪） | ✅ | ❌ |
| 系统通知（锁屏弹出） | ✅ | ❌ |
| 本地消息持久化（SQLite） | ✅ | ❌ 只有轻量键值存储 |
| 自动更新（检查版本 + 下载安装） | ✅ | ❌ |
| 黑名单 / 举报 / 备注 | ✅ | ❌ |
| 诊断日志 | ✅ | ❌ |
| 动态详情页 | ✅ | ❌（`UiSpec.cs` 里留了 `PostPage` 这个路由名，但页面还没建） |

也就是说：**论坛页、循环 Pivot、群管理、语音、撤回、背景这些是这一轮新做的，其余仍是旧状态。**
要补齐上面这些 ❌ 的话，得逐页写，不是改个开关的事。

## 编译

需要 **Windows 10 1809+ 或 Windows 11**，以及 [.NET 8 SDK](https://dot.net/download)。
macOS 上编不了（WinUI 3 只出 Windows 目标）。

**最快：双击 `build.cmd`**，它会 restore → build → publish，完了自动打开输出目录，
失败的话日志在 `build.log`。

手动等价命令：

```bat
dotnet restore SChat\SChat.csproj
dotnet build   SChat\SChat.csproj -c Release -p:Platform=x64
dotnet publish SChat\SChat.csproj -c Release -r win-x64 --self-contained false -p:Platform=x64 -o publish
```

产物 `publish\SChat.exe`，双击即跑（`WindowsPackageType=None`，非打包应用，不用签名不用装）。

## 目录

```
SChat/
  SChat.csproj          项目文件（WinUI 3，x64/x86/ARM64）
  App.xaml(.cs)         应用入口 + 全局样式（WpButton / WpTextBox 等）
  MainPage.xaml(.cs)    Pivot 外壳：五个分类 + 论坛 + 新建群 + 发动态 + 资料/设置入口
  ChatPage.xaml(.cs)    会话页：气泡、发文字/图片/文件、语音、撤回、群资料、聊天背景
  LoginPage.xaml(.cs)   登录注册
  ProfilePage.xaml(.cs) 个人资料（改昵称、换头像）
  SettingsPage.xaml(.cs)设置
  Api.cs                全部后端调用（慢速 AES 挑战、登录、会话、消息、朋友、动态、论坛）
  Models.cs             数据模型
  Storage.cs            本地轻量存储
  PeerServer.cs         局域网直连收文件
  UiSpec.cs             生成物，来自 ui/screens.json，别手改
  Assets/               图标与启动图
build.cmd               一键编译发布
agent.ps1               开发辅助脚本
README.md               设计与技术选型说明
```

`Api.Url(path)` 的规则是 `Base + "backend/" + path`，所以论坛地址写 `api.php/posts`
而不是 `/backend/api.php/posts`（写成后者会拼成 `backend//backend/api.php`）。

## 后端

跟 Android 版**同一个后端**，`https://h-plus.gt.tc/`。
REST 部分在 `/backend/api.php`（论坛），其余在 `/touch.php?action=...`。
