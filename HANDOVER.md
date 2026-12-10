# 交接 · 2026-12-10

## 一句话现状

SChat 安卓 4.7 在线可用；Windows 包可用；**WP8.1 的 XAP 编译链已打通并出过包**，
但界面只写了 3 屏、**一次都没在 Mac 上编译过**（Windows 机器已关机）。

## 三端在哪

```
app/                       安卓 Kotlin + Compose（主线，36 个界面）
clients/SChat-WP/          Windows WinUI 3 + 36 屏转写（Gen/）
clients/SChat-Win7/        Windows 7 客户端
clients/SChat-WP81-lite/   WP8.1 XAP（C# + Silverlight，免 MSBuild）
backend-chat-live.php      服务端唯一权威副本
cloud/                     新站 Postgres 函数与契约
shared/ui/tokens.json      三端共享颜色/字号/文案/界面清单
```

## WP8.1 那条链（最容易断的地方，重点看）

**别再用 MSBuild**。微软下架了 WP8.1 SDK，MSBuild 路线彻底断。可用的做法：

1. 从 `~/Downloads/windowsphone81sdkupdate1.iso`（941 MB）里解 MSI 取引用库：
   ```
   msiextract WindowsPhoneSdk-ARM.msi   # 68 个 DLL 在 Reference Assemblies\...\WindowsPhone\v8.1\
   ```
2. 用 `csc` / `mcs` 直接编译，命令行的关键点是 **`/noconfig` 必须写在命令行上**
   （写在 rsp 里无效，会报 CS2023；不加会被框架自带 System.dll 撞成 CS1703）
3. 打包必须**逐条 CreateEntry 并手动把 `\` 换成 `/`**，
   `ZipFile::CreateFromDirectory` 在 Windows 上写反斜杠，手机端解包失败
4. 工程里**不能有 .xaml**：没有 XAML 编译器就没有 `InitializeComponent`，
   导航也不能用 `NavigationService.Navigate("/xx.xaml")`，要直接换 `RootFrame.Content`

脚本：`clients/SChat-WP81-lite/build/{buildxap.ps1,mkxap.ps1}`，坑已写进该目录 README。

## 未完成（按优先级）

1. **编译验证三屏**（登录/会话/聊天）—— Mac 上装 `msitools mono` 即可，不需要 Windows
2. 更新服务（`action=version` 比对 + 提示下载，照抄安卓 `Updater.kt` 逻辑）
3. 图片/文件收发（走现有 `kind=file` 通道）
4. 补齐界面：通讯录 / 我 / 设置 / 未读角标 / 本地缓存
5. **视频通话**：产品里根本不存在（0 处实现），"视频"是 `kind=file` 当文件传的。
   要做是三端一起新做（信令 + 通道 + 权限 + NAT），不是给 WP 补一个

## 环境事实

```
Mac: macOS 15.7.7, arm64, brew 在 /opt/homebrew/bin/brew
     Mac 公网 IPv6 2409:8a60:1833:9ba0::/64，局域网 IPv4 192.168.1.27
Win11(ASUS EXPERTBOOK LAPTOP-59RKJBKU): 192.168.1.64
     已装 OpenSSH 服务端在 2222 端口，密钥 ~/.ssh/w11（已配好 root 登录免密）
     自启：schtasks /create /tn SChatSSH /tr "C:\SChatSSH\OpenSSH-Win64\sshd.exe -f C:\SChatSSH\sshd_config" /sc onlogon /f
     SSD 关闭防火墙后只有 445/135 开放，Windows 机器现在**关机**
     WP8.1 SDK 的 MSI 已解包到 C:\wp81\WindowsPhoneSdk-ARM\Reference Assemblies\...
局域网 HTTP：python3 -m http.server 8899 --bind 192.168.1.27（在 ~/Desktop 下）
```

## 服务端契约（改客户端前必看）

- 所有 JSON **snake_case**，与 `ChatApi.kt` 逐字段对齐
- `created_at` 固定 `YYYY-MM-DD HH24:MI:SS`，不是 ISO8601（界面按字符串排序/判"今天"）
- 老站 `h-plus.gt.tc/touch.php`：`action=version|dl|upload|send|messages|chats|auth_token`
- 版本号/APK 大小/下载地址三个变量在文件头部，`action=version` 和 `action=dl` 页都从它们取值
- 新站 `schat.app.workbuddy.host`：所有路径要带 `?sharecode=XCKN4N4XCB`，
  数据走 `POST /.cloud/database/rest/rpc/<fn>` + 头 `x-wb-webapp-access-key`

## 踩过的坑（贴墙上的）

1. `size` 字段曾三次漂移导致每次启动重下 2.2 MB → 必须 `@filesize()` 读实际值并与 CI 对齐
2. GitHub Actions 建不了 XAP（无 SDK、安装器下架）；UWP 也缺 UAP 参考程序集（MSB3644）
3. `gh`/`git push` 频繁 `SSL_ERROR_SYSCALL`、`api.github.com EOF` → 循环重试 3~5 次即可
4. UU远程的终端会话会断且每次要重置窗口 → 已弃用，改 SSH
5. 用户态远程 agent / ttyd 在这台 Win11 上会被 Defender 删或拿不到控制台 → 只能 SSH
6. `Start-Process` 没有 `-Command` 参数（提权要用 `-ArgumentList '-File',<ps1>`）
7. WP8.0 的 XAP 在 Win10 Mobile 上装不上，只兼容 8.1 Silverlight

## 用户明确要求过的事

- 做完自己发版，不要问；不要叫他点确认
- UI 与安卓保持一致（用 `shared/ui/tokens.json` 做单一样式源，UI 代码本身无法跨语言共用）
- 必须先有 XAP（appx 可以并行，但不能只有 appx）
- 干完让 Windows 机器休眠或关机
