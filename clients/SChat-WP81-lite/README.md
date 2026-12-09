# SChat WP8.1 XAP（免 MSBuild 构建链）

微软已下架 WP8.1 SDK 的官方下载，且 GitHub 无法托管 1.1 GB 安装包，
所以本目录用「最小依赖」方式产 XAP：不需要 VS，不需要 MSBuild，不需要 XAML 编译器。

## 原理

| 常规做法 | 这里怎么做 |
|---|---|
| MSBuild + Silverlight for Phone targets | 直接用 `csc.exe` 编译成 `SChat.dll` |
| XAML 编译器生成 InitializeComponent | **全部用 C# 建 UI**（无 .xaml 文件，绕开编译器） |
| MSBuild 打包 XAP | 手工 zip：AppManifest.xaml + WMAppManifest.xml + dll + Assets |

## 依赖（只需一次）

从 `windowsphone81sdkupdate1.iso`（941 MB）里把 MSI **解包**（不需要管理员）：

```
msiexec /a <iso>\packages\WindowsPhone81GDR1SDK\WindowsPhoneSdk-ARM.msi /qn TARGETDIR=C:\wp81\WindowsPhoneSdk-ARM
```

解包后得到 68 个引用库：
`C:\wp81\WindowsPhoneSdk-ARM\Reference Assemblies\Microsoft\Framework\WindowsPhone\v8.1\`

## 构建

```
powershell -ExecutionPolicy Bypass -File build\buildxap.ps1   # csc 编译
powershell -ExecutionPolicy Bypass -File build\mkxap.ps1      # 打包（正斜杠条目）
```

产物 `C:\wp81\SChat.xap`。

## 踩过的坑

1. `csc @rsp` 会读框架目录的 `csc.rsp`，自动带上 .NET Framework 的 System.dll，
   与 WP8.1 引用库同标识冲突（CS1703）→ **必须命令行加 `/noconfig`**（写在 rsp 里无效，报 CS2023）。
2. `ZipFile::CreateFromDirectory` 在 Windows 上写入**反斜杠**条目名，ZIP 规范要求 `/`，
   手机端解包失败 → 必须用 `ZipArchive.CreateEntry` 逐个写、手动替换分隔符。
3. WP8.1 SDK ISO 只装模拟器，`Windows Phone\v8.1` 下只有 `Emulation`；
   开发用的 targets/引用库要单独从 MSI 解包。
4. 项目里不要放 .xaml：没有 XAML 编译器时，`InitializeComponent` 不存在，
   全部 UI 用 C# 建（`RootFrame.Content = new MainPage()`）。

## 当前状态

最小可运行版：标题 + 账号密码框 + 登录按钮 + 启动时探测后端 `action=version`。
完整客户端（会话列表、收发消息、文件传输）在此基础上扩展。
