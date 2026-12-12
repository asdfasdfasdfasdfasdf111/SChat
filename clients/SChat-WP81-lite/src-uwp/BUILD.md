# SChat UWP 移植版 —— 构建与安装

## 这份代码是什么

从 `src/SChat.cs`（WP8.1 Silverlight，9,817 行）迁移而来，**不是重写**：

| | 原 WP8.1 | 现 UWP |
|---|---|---|
| UI 控件 | `TextBlock` `StackPanel` `Grid` `Border` `Button` | **同名同义**，仅换命名空间 |
| 命名空间 | `System.Windows.*` | `Windows.UI.Xaml.*` |
| 平台 API | 14 个专有类型 | 见下表替换 |

UI 构建逻辑（约 90% 代码）逐行保留。

## 被替换的 14 个平台 API

| WP8.1 | UWP | 说明 |
|---|---|---|
| `PhoneApplicationPage` | `Page` | 基类 |
| `PhoneApplicationFrame` | `Frame` | |
| `Pivot` / `PivotItem` | **同名内置**（`Windows.UI.Xaml.Controls`） | UWP 自带，不需要 Toolkit |
| `ApplicationBar` / `ApplicationBarIconButton` | `CommandBar` / `AppBarButton` | `.Buttons`→`.PrimaryCommands`，`.IconUri`→`.Icon`，`.Text`→`.Label` |
| `MessageBox` | `ContentDialog` | 同步→异步，见 `UwpCompat.Alert/Confirm/Choice` |
| `WebBrowserTask` | `Launcher.LaunchUriAsync` | |
| `PhotoChooserTask` | `FileOpenPicker` | |
| `ShellToast` | `ToastNotification` | |
| `VibrateController` | `VibrationDevice` | |
| `IsolatedStorageSettings` | `ApplicationData.LocalSettings` | 见 `AppSettings` 适配层 |
| `IsolatedStorageFileStream` | `LocalFolder` + `System.IO` | 见 `AppFs` |
| `Dispatcher.BeginInvoke` | `DispatcherQueue.TryEnqueue` | 94 处，见 `UwpCompat.UiPost` |
| `DispatcherTimer` | `DispatcherQueueTimer` | 必须 `CreateTimer()`，不能 `new` |
| `HttpWebRequest` | `HttpClient` | UWP 的 `CookieContainer` 会抛 NotImplemented |
| `WriteableBitmap.SaveJpeg` | `RenderTargetBitmap` + `BitmapEncoder` | 截图 |
| `BackKeyPress` | `SystemNavigationManager.BackRequested` | |

**另外解锁的三个能力**（Silverlight 完全做不到）：

1. `PackageManager.AddPackageAsync` —— 应用自己装更新包
2. `ApplicationData` —— 登录态**覆盖更新天然保留**，不再需要照片库 hack
3. 双击 `.appx` 即可安装，**不需要 ImMobile / 刷机工具**

## 构建环境（唯一障碍）

需要 Visual Studio 2022 + 「通用 Windows 平台开发」工作负载：

```
VS Installer → 修改 → 工作负载 → 勾选「通用 Windows 平台开发」
（含 MSBuild / UWP SDK / MakeAppx / .NET Native 工具链）
```

装完在 VS 里打开 `SChat.Uwp.csproj`，平台选 **ARM**（W10M 手机）或 **x64**（PC），
然后「生成 → 生成解决方案」，再「项目 → 发布 → 创建应用包」。

## 安装

### PC
双击 `Install.ps1`（右键 → 使用 PowerShell 运行）。
它会先把自签名证书导入「受信任的根证书颁发机构」，再 `Add-AppxPackage`。

### W10M 手机
把 `.appx` 拷到手机「下载」目录，**直接点它**即可安装 ——
W10M 原生支持 appx，不需要 ImMobile、不需要跳证书检查。

前提：手机已开启「开发者模式 / 旁加载」，且已信任 `SChatDev` 证书
（把 `.cer` 一并拷过去点一下即可）。

## 与 WP8.1 版的差异记录

- `TokenVault` 从「照片库文件名隐写」简化为直接存 `LocalSettings`
- `CaptureScreen` 改为 `RenderTargetBitmap`（异步 fire-and-forget）
- `Http`/`UploadAttachment` 改用 `HttpClient`，回调签名不变，上层代码没动
- `MessageBox` 22 处改成回调式：`Alert`(13) / `Confirm`(8) / `Choice`(2)
