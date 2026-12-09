# SChat for Windows Phone（WinUI 3）—— 先看这一页

Windows 上的客户端，界面照 Windows Phone 的比例与语气做：**大号 Segoe UI Light 标题、
纯黑底、直角无圆角、横排大字当 Pivot**。技术栈是 **原生 WinUI 3 / Windows App SDK 1.6**，
控件全是系统原生的 `ListView / TextBox / Button / Grid / FlipView`。

> 系统要求：**Windows 10 1809（build 17763）及以上 / Windows 11**。
> Windows 7 跑不了（Windows App SDK 的下限 + .NET 8 不支持 Win7），那是另一个工程。

---

## 一分钟了解现状

| 项 | 状态 |
|---|---|
| **能编过吗** | **没有人验证过。** 交付这台机器是 macOS，WinUI 的 XAML 编译链只在 Windows 上存在 |
| 做完的功能 | 登录 / 最近 / 公共频道 / 联系人（含搜人、好友申请）/ 动态 / 我 / 聊天（文字、图片、文件、语音、撤回、聊天背景）/ 群管理 / 建群 / 官方论坛内页 / 循环 Pivot |
| 没做的功能 | 搜索页、独立的好友请求页、图片裁切、系统通知、本地消息持久化、自动更新、黑名单/举报/备注界面、诊断日志 |
| 差多少、差在哪 | 看 [`SChat/GAPS.md`](SChat/GAPS.md) —— 脚本自动生成，改完 Android 会重写 |

**接手第一件事：在 Windows 上把它编出来。** 步骤和"编不过先查哪"都在 [`HANDOFF.md`](HANDOFF.md)。

---

## 这个包里有什么

```
SChat-WP/
├── README.md            ← 你正在看的这一页（总览 + 导航）
├── HANDOFF.md           ← 交接文档：改过什么、哪些没验证、接手先做什么、踩过的坑
├── SOURCE-NOTES.md      ← 与 Android 版的功能对照表、跨端关系说明
├── build.cmd            ← 双击就编（restore → build → publish）
├── agent.ps1            ← 旧的联调脚本，**已失效**（指向的 action=box 后端早删了），忽略即可
└── SChat/
    ├── SChat.csproj     项目文件（net8.0-windows10.0.19041，非打包应用，直接出 exe）
    ├── app.manifest     DPI / OS 兼容声明
    ├── App.xaml         全局样式：WpButton / WpButtonFilled / WpBox / WpHint / WpTitle / WpSub / WpBody + 调色板
    ├── App.xaml.cs      应用入口
    │
    ├── LoginPage.xaml(.cs)    登录（账号密码 → auth.php → 进 MainPage）
    ├── MainPage.xaml(.cs)     Pivot 外壳 + 五个分类 + 官方论坛 + 新建群 + 发动态（最大的文件）
    ├── ChatPage.xaml(.cs)     会话页：气泡、发送、图片/文件/语音、撤回、群资料、聊天背景
    ├── ProfilePage.xaml(.cs)  个人资料（改昵称、换头像）
    ├── SettingsPage.xaml(.cs) 设置
    │
    ├── Api.cs            所有后端调用（登录、会话、消息、好友、动态、论坛、上传）
    ├── Models.cs         数据模型：Conv / Msg / Friend / FriendRequest / Post
    ├── Storage.cs        本地状态（已读位置、同步游标），走 ApplicationData.LocalSettings
    ├── PeerServer.cs     局域网直连：本机起一个小 HTTP 服务，让别人直接从你这取文件
    │
    ├── Spec.g.cs         **生成物**：路由 / 接口 / 界面文案常量（从 Android 源码抽的）
    ├── UiSpec.cs         **生成物**：配色、字号、行高、Pivot 标题、版本号
    ├── GAPS.md           **生成物**：与 Android 的差距清单
    └── Assets/           清单占位图
```

带 **生成物** 标记的三个文件别手改 —— 在 Android 工程根目录跑 `./tools/sync-all.sh` 会重写它们。
其余文件随便改。

---

## 编译（需要 Windows）

```bat
:: 最快
build.cmd

:: 或者手动
dotnet restore SChat\SChat.csproj
dotnet build   SChat\SChat.csproj -c Release -p:Platform=x64
dotnet publish SChat\SChat.csproj -c Release -r win-x64 --self-contained false -p:Platform=x64 -o publish
```

产物 `publish\SChat.exe`，双击即跑（`WindowsPackageType=None`，不用签名、不用安装）。
需要 **.NET 8 SDK**；失败会在同目录留 `build.log`。

---

## 一句话架构

界面是原生 WinUI 3 控件，**只有 Pivot 那一排大字是手排的**（WinUI 3 把 Pivot 控件删掉了，
UWP 有、WinUI 3 没带过来），所以「照 WP 做」只指这一个观感，不是整套自定义控件。

业务代码集中在两处：`Api.cs`（网络）+ 各页面的 code-behind（状态与渲染）。
没有 MVVM 框架、没有依赖注入、没有第三方 UI 库 —— 故意的，一个文件能读完一个页面。

> 顺带澄清：Android 端用的 `metro-1.0.1.aar`（`com.metrocompose`）是 **Jetpack Compose**
> 的组件库，和这个工程**一行代码关系都没有**。Android 和 Windows 是两个独立工程，
> 共享的只有后端接口 + `ui/screens.json` 里的样式数字。

<!-- build trigger 2026-12-09: WP 客户端走 GitHub Actions 重新打包，产物 SChat-WP.zip（WinUI 3，win-x64 自包含） -->
