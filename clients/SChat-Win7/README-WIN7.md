# SChat for Windows 7（WPF / .NET Framework 4.8）

## 先回答两件事

**1. 为什么之前那个工程跑不了 Win7 —— 不是配置问题，是技术栈根本不在那儿**

| 目标系统 | WinUI 3 工程（`SChat-WP`） | **本工程（WPF net48）** |
|---|---|---|
| Windows 7 SP1 | ❌ **Windows App SDK 最低要求 Windows 10 版本 1809（build 17763）** | ✅ |
| Windows 8.1 | ❌ | ✅ |
| Windows 10 1809+ | ✅ | ✅ |
| Windows 11 | ✅ | ✅ |
| 运行时 | .NET 8 + Windows App SDK 运行时 | .NET Framework 4.8（Win7 要自己装） |

而且不能靠“把 target 改低”解决：**.NET 8 本身就不支持 Windows 7**
（微软的支持列表从 Windows 10 1607 起）。要上 Win7，只能是
**WPF / WinForms + .NET Framework 4.8** 这条线，或者彻底换第三方框架（Qt 之类）。

所以这不是“改一个开关”，是**第二个 Windows 客户端**。两个都在，按客户机选择：
Win7/8.1 用这个，Win10/11 用 `SChat-WP`（WinUI 3，观感更现代）。

**2. winui 那个工程没有“模仿别人的控件库”**

`SChat-WP` 是**原生 WinUI 3 工程**，控件全部是系统原生的 `ListView / TextBox / Button / Grid`。
唯一手排的是 **Pivot 那一排大字**，因为 **WinUI 3 把 Pivot 控件删掉了**（UWP 时代就有，WinUI 3 没带过来）。
所以“复刻”指的只是这一个观感，不是整套控件。README 里那句措辞容易误读，已改。

顺带澄清另一件事：`metro-1.0.1.aar`（`com.metrocompose`）是**Android 端**用的
Jetpack Compose 组件库，和 Windows 端一行代码关系都没有。两端是两个独立工程。

## 这个工程是什么

- **技术栈**：WPF + .NET Framework 4.8（`net48`），C# 最新语法
- **复用了 WinUI 版的哪些文件**：`Api.cs`（只改了 `Upload` 的签名，从 `StorageFile` 换成路径）、
  `Models.cs`、`UiSpec.cs`（生成物）—— 这三份是纯 .NET，跟 UI 框架无关
- **必须重写的**：`Storage.cs`（WinUI 版用 UWP 的 `ApplicationData`，Win7 没有，改成
  `%LOCALAPPDATA%\SChat\settings.ini`）、全部 XAML 与窗口代码
- **没做的**：附件上传 UI、语音、群管理、论坛（API 都在 `Api.cs` 里，界面没画）

## 已实现

登录 / 最近（会话列表 + 未读数 + 预览）/ 公共频道 / 联系人（点人开会话）/ 动态 /
我（昵称 + 号码 + 版本）/ 聊天窗口（历史 + 发送 + 自动刷新）/ 自适应轮询间隔 /
已读位置落盘（重启不会又全变未读）

## 编译

需要 Windows + .NET SDK（8.x 就能编 `net48`）。

```bat
dotnet restore SChat.Win7.csproj
dotnet build   SChat.Win7.csproj -c Release
```

产物：`bin\Release\net48\SChat7.exe`。**双击即跑**，不用装 .NET 8，但客户机要有
**.NET Framework 4.8**（Win7 默认没有，微软官网有离线安装包）。

`: 一键脚本` → 双击 `build.cmd`，失败日志在 `build.log`。

## Win7 上必须注意的三个点

1. **TLS**：Win7 默认只开 TLS 1.0。`App.xaml.cs` 启动时强制补上 `Tls12`，
   否则某些 HTTPS 链路会握手失败，而且报错很不明显（表现为“点了没反应”）。
   现在后端地址是 `http://`，但换 HTTPS 时这条就关键了。
2. **DPI**：`app.manifest` 里声明了 `dpiAware=true`，高分屏下不会糊；
   同时声明了 Win7/8/8.1/10 四个 `supportedOS`，`GetVersionEx` 才不会骗人。
3. **字体**：Win7 自带 Segoe UI Light，大标题不需要额外装字体。

## 和另外两个端的关系

| | Android | WinUI 3 (`SChat-WP`) | 本工程 (Win7) |
|---|---|---|---|
| 语言/UI | Kotlin + Compose | C# + XAML (WinUI 3) | C# + XAML (WPF) |
| 共享的 | 后端接口、样式数字（`ui/screens.json`）、界面文案 | ← 同 | ← 同 |
| 后端 | 同一个 `touch.php` | ← 同 | ← 同 |

两端共用同一个后端，所以后端的性能优化这里同样受益（冷启动一次 `action=boot` 拿全）。

## 现状：**没有编译验证过**

这台机器是 macOS，WPF 的 XAML 编译链（`PresentationBuildTasks`）只在 Windows 上存在，
`dotnet` 也没装。所以只能做静态检查：XAML 是合法 XML、C# 括号配平、无重复成员、无 UWP 残留 API。
第一次 `build.cmd` 如果报错，把 `build.log` 贴回来。

---

## 编译与运行验证（2026-10-31 实测）

Windows 10 19045 + .NET SDK 8.0.427，从零编译抓到三个问题，都已修好：

| 问题 | 报错 | 修法 |
| --- | --- | --- |
| 没有隐式 using | `CS0246 Task<> / List<>` ×48 | csproj 加 `<ImplicitUsings>enable</ImplicitUsings>` |
| `System.Net.Http` 不在默认引用集 | `CS0234 System.Net.Http` | csproj 加 `<Reference Include="System.Net.Http" />` |
| `DecompressionMethods.All` 只有 .NET Core 有 | `CS0117` | 改成 `DecompressionMethods.GZip \| DecompressionMethods.Deflate` |

```powershell
& "$env:USERPROFILE\dotnet8\dotnet.exe" build SChat.Win7.csproj -c Release -nologo
# → Build succeeded.   bin\Release\net48\SChat7.exe（103,936 字节）
```

**运行验证**：`SChat7.exe` 启动后进程存活、窗口标题 `SChat`，8 秒烟测通过
（本机 .NET Framework 4.8 `Release=533509`）。
