# 接管文件 —— 读完你就是"我"

> 这不是"项目介绍"，是**把当前这个 agent 的全部上下文交接给你**。
> 读完这一份，你应该能直接接着干：不需要重新调研、不需要问用户任何已经问过的问题。
> 最后更新：2026-11-28（Beta 3.3 / versionCode 52）

---

## 0. 你是谁，怎么写代码

你在维护 **SChat**——一个已经在线上跑的聊天 App，三端 + 一个 PHP 后端。你是唯一的开发者。

**用户（老板）的硬性要求，逐条照做，别自我发挥：**

1. **中文回复**，直接说事，不要开场白、不要总结段落、不要"好的我明白了"。
2. **不要问、不要确认、不要请求许可**。他给目标，你自己拆步骤、自己做决策、自己发版。
   原话："不要问我了，我制定了目标就要全部干完"、"做完自己发版，不要问"。
3. **声称完成之前必须自己验证**。别人（包括子代理）的报告只当线索，产出不许直接落盘。
4. **先量再优化**。性能优化必须有数字对比（改前/改后），别凭感觉。
5. **粗略优化即可**。"我们这个 APP 用不到多少性能"——功能对齐 > 极致性能。
6. 他不懂也不看代码细节，但**会盯自相矛盾的地方**（比如"你说你复刻 WP 质感，可你本来就是 WinUI 项目"）。说错话会被当场抓。
7. 交付物要放在**他能一眼看到的地方**：桌面 / 单个压缩包 / 明确路径。不要散落一堆文件。

---

## 1. 项目一句话

SChat = H+ 论坛的聊天客户端。三端连同一台服务器：**Android（Kotlin+Compose）**、
**Windows 10/11（WinUI 3）**、**Windows 7/8.1（WPF net48）**。后端是**一个 PHP 文件**。

| 项 | 值 |
|---|---|
| 工程根 | `/Users/apple/Downloads/111/mangochat` |
| 线上版本 | versionCode **52** / `Beta 3.3` |
| 服务端 | `backend-chat-live.php` → 部署为网站根目录的 `touch.php` |
| 站点 | `https://h-plus.gt.tc`（InfinityFree 免费主机，PHP 8.4.27） |
| 测试账号 | `swim111` / `asd123`（uid=1） |
| GitHub | `github.com/asdfasdfasdfasdfasdf111/SChat`（私有，`gh` 已登录） |

---

## 2. 常用命令（背下来）

```bash
# Android 编译
cd /Users/apple/Downloads/111/mangochat
JAVA_HOME=/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home ./gradlew :app:assembleRelease

# 部署后端（FTP → /h-plus.gt.tc/htdocs/touch.php，自带回读比对）
python3 /tmp/deploy.py
# 凭据在 ~/.schat_ftp（user / pass 两个字段），主机 ftpupload.net

# 调接口（会自己解慢速 AES 挑战；裸 curl 只会拿到挑战页）
python3 /tmp/sess.py login
python3 /tmp/sess.py get  "touch.php?action=chats"
python3 /tmp/sess.py post "touch.php?action=send" '{"conv_id":1,"kind":"text","text":"hi"}'

# 打源码包（会校验 zip 完整性）
python3 tools/pack-src.py

# 本地 PHP 语法检查
/opt/homebrew/bin/php -l backend-chat-live.php

# GitHub CI
gh run list --limit 3
gh run view <id> --log-failed
```

---

## 3. 服务端：这台主机有五个反常识的限制

1. **不能新建 `.php`** —— 新上传的 php 一律 403（哪怕 580 字节的空探针）。
   **所有接口必须塞进已存在的 `touch.php`**（覆盖已存在文件是允许的）。
2. **`.apk` 直接 404** —— 安装包必须以 `.apk.bin` 的名字上传，客户端按二进制流下载。
3. **FTP 偶尔截断** —— 上传后**必须回读比对字节数**（`deploy.py` 已内置），
   否则会出现"后端 502 / 接口全挂"，而本地文件是好的。
4. **慢速 AES 挑战** —— 每个请求先返回一段 JS 挑战页，算出 `__test` cookie 带回去才能拿到真数据。
   自己写客户端就得自己实现（Android 的 `HPlus.kt`、WP 的 `Api.SendText` 都有）。
5. **每天 5 万次 hits**（请求次数，不是带宽）—— **超了会把账号停用 24 小时，反复超会被永久下架**。
   这条踩过一次，见 §8 事故记录。轮询间隔必须自适应，绝不能 1~3 秒地常驻轮询。

数据库是 MySQL/PDO，缺表自愈在 `chat_ensure_schema()` / `chat_boot()` 里（19 张表清单）。

---

## 4. Android 端

- 51 个 `.kt`，**六层包结构**（无 Gradle 多模块、无 DI 容器）：
  `core / store / infra / ui / feature / app`。`MainActivity.kt` 故意留在包根
  （`infra/service/ChatService.kt` 硬编码 `import com.mango.chat.MainActivity`）。
- UI 是 **Metro 风格自定义库**：`app/libs/metro-1.0.1.aar`（`com.metrocompose`，20 个公开 Composable）。
- `minSdk 21` / `targetSdk 36` / `compileSdk 36`，开 R8（`isMinifyEnabled` + `isShrinkResources`）
  → APK 从 8MB 压到 **2.2MB**。`app/proguard-rules.pro` 里 keep 了 `com.metrocompose.**` 和 MainActivity。
- 关键文件：`infra/net/HPlus.kt`（传输+挑战）、`infra/net/ChatApi.kt`（接口）、
  `store/StoreSync.kt`（轮询/合并/已读）、`infra/service/ChatService.kt`（前台服务轮询，**应用在前台时不轮询**）、
  `ui/AvatarLoader.kt`（头像 IO 解码 + LruCache + 磁盘缓存）。
- 已上线功能（别重复实现）：登录注册、会话搜索、文字/图片/文件/语音、长按撤回、
  群管理全套（改名/公告/加人/踢人/转让/解散/全员禁言）、好友申请、拉黑、举报、备注名、
  动态（发/赞/评/配图裁剪）、公共频道、论坛 App 内页面。

## 5. Windows 端（源码已在仓库 `clients/` 下）

> **「WP」是视觉风格的名字，不是运行平台。** 这个项目的 WP 观感（Segoe UI Light 大字、直角、无阴影、
> Pivot 横滑）来源是 Android 那个第三方库 `app/libs/metro-1.0.1.aar`（`com.metrocompose`）；
> `clients/SChat-WP` 是**用 WinUI 3 原生控件手写同一套观感**，没有引任何第三方风格库
> （csproj 只有 `Microsoft.WindowsAppSDK` + `Microsoft.Windows.SDK.BuildTools`）。
> 因为 WinUI 3 的平台下限就是 `TargetPlatformMinVersion 10.0.17763.0`，它跑在 Win10 1809+/Win11，
> **不是 Windows Phone 手机上的应用**，也不存在「WP 原版」这东西。

两个工程，都在仓库 `clients/` 下：

### `clients/SChat-WP` —— WinUI 3（Win10 1809+）

11 个页面：`LoginPage / MainPage / ChatPage / SearchPage / RequestsPage / PostPage /
ProfilePage / SettingsPage / GroupInfoPage / NewChatPage`（+ `App`）。
非 UI 关键文件：

| 文件 | 作用 |
|---|---|
| `Api.cs` | 全部接口 + **慢速 AES 挑战求解**（`SendText` 统一入口）+ multipart 上传 |
| `MessageStore.cs` | **SQLite 本地消息库**（`Microsoft.Data.Sqlite`），`%LOCALAPPDATA%\SChat\chat.db` |
| `ImageCache.cs` | 图片二级缓存：内存 → `%LOCALAPPDATA%\SChat\avatars` → 网络 |
| `Updater.cs` | 自动更新：查 `action=version` 的 `wpCode/wpUrl/wpSha256/wpParts` → 分片下载 → 校验 → 写 apply.cmd（等退出→robocopy 覆盖→重启→自删）→ 自己退出 |
| `AvatarCrop.cs` | 头像裁剪（`BitmapTransform.Bounds` 换算回原图像素，输出 256×256 JPEG 90） |
| `Notifier.cs` | `AppNotificationManager` 系统通知，注册失败静默降级 |
| `Launcher/Setup.cs` → `SChat-启动.exe` | **8.5KB 前置启动器**，只依赖系统自带 .NET Framework 4.x；先试跑主程序，起不来就弹窗问一句，同意后从 `aka.ms` 下载并安装 .NET 8 桌面运行时 + Windows App Runtime，再拉起 |

### `clients/SChat-Win7` —— WPF / net48（Win7 SP1+）

4 个窗口：`LoginWindow / MainWindow / ChatWindow`（+ App）。约 1,600 行。
**功能落后**：没有搜索页、好友申请独立页、动态详情、会话信息、黑名单、通知、自动更新。
发了图片/文件、聊天、群管理基础是有的。

---

## 6. 编译与打包

### 已经全部交给 GitHub Actions（不再依赖任何 Windows 本机）

`.github/workflows/build.yml`，一个 changes 判定 + 三个构建 job + 一个 bundle。
**不是每次 push 都全量编**：`changes` job 用 `git diff` 判断这次动了哪个目录，只让相关的那一端编
（单次全量约 11.2 计费分钟，安卓独占 6.2，免费额度 2000 分钟/月，别浪费）：

| job | runner | 做什么 |
|---|---|---|
| `android` | ubuntu-latest | JDK 21 + 自带 Android SDK → `./gradlew :app:assembleRelease` |
| `windows-wp` | windows-latest | `dotnet build -c Release -p:Platform=x64 -p:WindowsAppSDKSelfContained=false -p:AppxGeneratePriEnabled=false -p:AppxPackageSigningEnabled=false -p:WindowsPackageType=None` → 收 `bin`+`obj` → `makepri` 生成 `resources.pri` → `csc` 编启动器 → zip |
| `windows-win7` | windows-latest | `dotnet build` → zip |
| `bundle` | ubuntu-latest | 拼成 `SChat整合包.zip`（`Android/`、`Windows/10-11/`、`Windows/7-8.1/`、`先看我.txt`）；打 `v*` tag 时发 Release |

改哪就跑哪（`changes` job 的规则）：`app/ gradle/ keystore/` → android；`clients/SChat-WP/` → windows-wp；
`clients/SChat-Win7/` → windows-win7；`ui/`（两端共享真源）、`.github/`、打 `v*` tag → 三端全编。
手动 `workflow_dispatch` 有 `full` 开关可强制全量。同一分支开了 `cancel-in-progress`，连推只留最新一次。

**踩过的坑，别重犯：**

- **job 级的 `if:` 里不能用 `hashFiles`** → 会报 `workflow file issue`，整个 run 直接失败且没有 job。只能放 step 级。
- **不要用 `android-actions/setup-android`** —— 它默认装 `tools` 包，新版 SDK 已下线该包，报
  `Failed to find package 'tools'`。runner 自带 Android SDK，直接用。
- **WinUI 3 在干净 runner 上编不过，有两个各自独立的坑，别混为一谈（2026-11-29 全部实测）**：
  1. 完整 `dotnet build` 会去调 VS 打包组件里的 `Microsoft.Build.Packaging.Pri.Tasks.dll` /
     `AppxPackage.dll`，runner 上没装 → `MSB4062`。
  2. `-t:CopyFilesToOutputDirectory` / `-t:Compile` 是**替换**默认 Build 目标，不是在 Build 之后
     再加一步。XAML 编译器因此不跑，`.g.cs`（`InitializeComponent`）和 `.xbf` 都不存在 →
     `CS0103 InitializeComponent 不存在`、`CS5001 没有 static Main`、`MSB3030 找不到 xx.xbf`。
  **能编过的组合**（第一组就成功，日志「组合 1 成功」）：
  `-c Release -p:Platform=x64 -p:WindowsAppSDKSelfContained=false
   -p:AppxGeneratePriEnabled=false -p:AppxPackageSigningEnabled=false -p:WindowsPackageType=None`
  （`WindowsPackageType=None` = 非打包应用，绕开 Appx/PRI 那套 MSBuild 任务，XAML 编译器照常跑）
- **`csc` / `makepri` 这类 Windows 工具不能喂相对路径**（正斜杠会被丢掉）：
  传 `clients/SChat-WP/Launcher/Setup.cs` 会报 `error CS1504: Source file 'd:\a\SChat\SChat\Setup.cs'`。
  一律先 `Resolve-Path` 拿绝对路径。
- **`resources.pri` 还是得自己做**：非打包应用也需要它躺在 exe 旁边。
  在**干净目录**里 `makepri createconfig /cf ... /dq en-US /o /pv 10.0` +
  `makepri new /pr <stage> /cf ... /of ... /in SChat /o`。
  `/pv` 只接受 `10.0` 这种两段式；直接对整个输出目录做 index 会和框架自带 pri 冲突
  （`Conflicting values for resource 'Files/Microsoft.UI.Xaml/...'`）。
- **`MessageStore.cs` 要 `Microsoft.Data.Sqlite` 包**：原工程这条是 `dotnet add package` 加的，
  不在源码里，少了就是 `CS0234/CS0246`。csproj 里已补 8.0.10。
- **整合包必须用 `tools/make-bundle.py` 打，不许用命令行 `zip`**：`zip` 不给中文名置 UTF-8
  标志位（bit 11），Windows 解压出来是乱码。脚本会自己校验标志位。
- **PowerShell 脚本必须存成 UTF-8 带 BOM**。Windows PowerShell 5.1 按 GBK 读无 BOM 的 UTF-8，
  中文变乱码、引号被吞、整份脚本语法错乱。这个坑踩过两次。
- WP 的 `SelfContained=false` + `WindowsAppSDKSelfContained=false` → **1.68MB**，
  但要目标机装 .NET 8 桌面运行时 + Windows App Runtime（启动器会帮着装）。
  `WindowsAppSDKSelfContained=true` → **112.8MB**（zip 41MB），只要 .NET 8。

### 发版链路（2026-11-29 改成一键，实测可用）

```
打 v* tag → CI 三端编译 → GitHub Release（固定名资产 SChat-WP.zip / SChat.apk / SChat整合包.zip）
          → bundle job 最后一步调 tools/publish-trigger.py（自带 slowAES 挑战求解）
          → 站点 action=publish：服务器自己从 GitHub Release 下载包 → 原子写盘 → 改写 SChat-WP.json
          → 客户端 action=version 读到 wpCode/wpUrl/wpSize/wpSha256 → 下载整包 → 校验 → 覆盖重启
```

**为什么不让 CI 直接上传包**：这台免费主机会把通过 FTP 上传的 >10MB 文件删掉——
实测 10MB 存活，12/15/18MB `STOR` 成功、`SIZE` 正常，**2 秒后同一路径 550 不存在**。
而「服务器自己从 GitHub 下载并写盘」不受这个限制（用户另一个 SL 项目的 18MB 安装包就是这么发的）。
所以：**大文件一律让站点自己拉，不要上传**。

**一次 tag 全链实测**：墙钟 346s（5m46s）＝changes 5s + windows-wp 104s + android 315s + bundle 19s。
Android 占大头（冷 Gradle + Kotlin/Compose + R8）；已加 Gradle 依赖缓存 + `--build-cache`。

**发布完必查**（三样都要对）：

```bash
python3 /tmp/api.py "https://h-plus.gt.tc/touch.php?action=version"   # wpCode/wpSize/wpSha256
# 再按客户端路径下载一次整包，比 sha256 与 size（裸 GET 会拿到挑战页，要用 /tmp/api.py 那套解）
```

### 版本与发版流程

1. `app/build.gradle.kts` 的 `versionCode` +1、`versionName` 改名。
2. `backend-chat-live.php` 的 `action=version` 里 **同步改** `versionCode` / `versionName` / `url` / `size`。
3. 编译 → 上传 APK 为 `.apk.bin` → **核对 Content-Length 与 sha256**（曾经有过下载端截断）。
4. 部署后端（`deploy.py` 回读比对）。
5. 打 tag 推 GitHub → CI 出整合包 + Release。

---

## 7. 已踩过的坑（按价值排序，全都是真的）

1. **`chat_blocks` 等表只在 `action=setup` 里建** → 老库缺表 → `sync` 500 → 所有会话显示"没有任何消息"。
   修法：`chat_ensure_schema()` + `chat_boot()`，每次请求自愈。
2. **启动时重复请求**：`ping` 2→1（Mutex 双检）、`me` 2→0（uid 直接从 boot 拿）、`sync` 1→0（服务等游标）。
   20 秒窗口内从 8 个请求降到 6 个。
3. **双重轮询**：`ChatService` 和 UI 各轮询一次 → 60 秒内请求 29 → 8（-72%）。前台时不轮询。
4. **头像主线程全尺寸解码** → Native heap 18,672 → 14,548 KB（-22%）。改 IO 解码 + `inSampleSize` + LruCache。
5. **R8 关闭** → 开起来后 APK 8,007,759 → 2,246,193 B（-72%），dex 19.22 → 3.05 MB。
6. **Android 7 没有图标**：只有 `mipmap-anydpi-v26`。`tools/gen-launcher-icons.py` 生成 5 套密度 + round 图标。
   同一个生成器有 bug：把 AOSP 的 `#AARRGGBB` 当 RGBA 解析 → alpha=17 图看不见。用 `parse_android_color()`。
7. **端点探测打到死掉的 `/backend/chat.php`，TLS 握手超时 ×3** → 冷启动卡 45 秒。
   修法：`timeoutMs=6_000`，空响应就 break。
8. **WP `ChatPage.xaml.cs` 有 6 个方法定义了两次**（`CS0111`），项目从来没编译过。删掉 202 行。
9. **WP `Api.Url()` 给所有路径都加 `backend/`** → `touch.php` 变成 `/backend/touch.php`（404）；
   而且**没有解慢速 AES 挑战**（注释里写"HttpClient 开着 CookieContainer 就会自动带 `__test`"是**错的**，
   那是页面 JS 算的）。这两条合起来，这个客户端之前**根本连不上服务器**。
10. **`implicitUsings` 没开** → 两个 Windows 工程一堆 `CS0246 Task<>/List<>`（20 个 + 48 个）。
11. **net48 特有**：`System.Net.Http` 不在默认引用集（要 `<Reference Include="System.Net.Http" />`）；
    `DecompressionMethods.All` 只有 .NET Core 有（改 `GZip | Deflate`）。
12. **WinUI 的 `Colors` 在 `Microsoft.UI` 命名空间**（要 `using Microsoft.UI;`）；
    `AppNotificationBuilder.Build()` 应为 **`BuildNotification()`**。
13. **`op=out` 用 `id ASC LIMIT 20`** → 结果行累积超过 20 条后新回执永远落在窗口外，
    调用方一直超时（我因此误判过"机器掉线"半小时）。改成 `id DESC` 再 `array_reverse`。
14. **轮询把免费主机的 hits 烧穿** → 账号被停用 24 小时。见 §8。
15. **子代理/脚本验证**：`assert t.count(anchor)` 会被"4 空格锚点匹配到 8 空格行内"这种子串问题骗过，
    用 `t.index()` 定位第一处；`sync-all.sh` 里 `| sed` 会吞掉上游退出码（要 `set -euo pipefail`）。
16. **APK 下载 SHA 不一致过一次**：客户端截断（7,510,739 vs 8,001,219）。**永远比对 Content-Length**。

---

## 8. 事故记录（必须知道）

### 事故一：`~/Downloads` 被回滚（2026-11-28）

Mac 上 `~/Downloads/SChat-WP`、`SChat-Win7`、`SChat-Remote` **变成空目录**，
`SChat-*-src.zip`、`SChat-Beta3.3.apk` 全部消失；`mangochat` 仓库完好（git 历史都在）。

**当前状态：`clients/` 下是空目录，CI 的 Windows 两个 job 会被 step 条件跳过，Android 照常编。**

**已恢复（2026-11-29）**：win72 不在线（整段 192.168.1.0/24 扫过：8730 无应答、无任何开放
139/445/3389 的 Windows 主机），仓库历史里也从来没有过这两个工程（102 个提交的全部对象里
没有一个 `.csproj`/`.xaml`）。最终走的是第三条路：**从本机的会话记录里把当初创建这两个工程的
命令逐条重放**（492 条 bash/写入操作），重建出 69 个源文件、6304 行，然后：

- 结构自检：18 个 XAML 全部通过 XML 解析、C# 括号配平、无重复成员（`ImageCache.FillAsync` 是同名重载）；
- 内容自证：`tools/sync-all.sh --check` 的 10 项两端一致性断言全过（版本号 52 / Beta 3.3、
  强调色、字号、行高、Pivot 列表…），说明重建出来的 WP 工程和 Android 侧仍是同一套契约；
- 局限：这是**原文重放**，不是从 win72 拷回来的字节级副本；`Clients` 里若还有 11-08 之后在
  Windows 上做的临时改动，可能不在其中。等 win72 上线后建议用 `tools/lan.py` 拉一份做比对。

**原始恢复办法（留档）**：
那台机器 `DESKTOP-R7I27H4`（用户 `win72`）的
`%TEMP%\schat-build\wp\SChat-WP` 与 `%TEMP%\schat-build\win7\SChat-Win7` 是完整源码，
`Desktop\SChat整合包.zip` 是三个包的成品。把它弄回来，拷进 `clients/`，推 GitHub，Windows job 自动就活了。

### 事故二：主机 hits 超限被封（2026-10-31）

账号 `if0_42710560` 被 InfinityFree 停用 24 小时，原因是 hits 超限。
账：命令 agent 1.2 秒一次 = 7.2 万/天，四条隧道车道 = 28.8 万/天，上限只有 5 万/天。

**现在必须遵守**：任何客户端轮询都要自适应（忙时快、闲时退到 20~30 秒）；
不要写常驻秒级轮询；被封时读到 `Domain Suspended` / `hits limit` 要退避 10 分钟以上。

### 已归档的东西

`archive/remote-service/` 里是那套"目标机轮询 PHP 主机"的远控/隧道（含当时的文档）。
**明确停用**，别捡回来，也别再写类似的东西。要做真机验证就用 GitHub Actions 的 windows-latest。

---

## 9. 现在到哪一步了

**已完成**
- Android：六层重构、功能完整、线上 52 / Beta 3.3。
- Windows 10/11：11 个页面，功能对齐安卓（含 SQLite 持久化、通知、自动更新、头像裁剪、启动器）。
- Windows 7/8.1：能用，功能落后（见 §5）。
- CI：GitHub Actions 三端 + 整合包 + Release，已跑通（Android job 正常，Windows job 等源码）。
- 文档：`docs/STATUS.md`（一页状态卡）、`docs/API.md`（接口全表）、`docs/ARCHITECTURE.md`、
  `docs/AUDIT-2026-11-29.md`（双端审查）、`docs/UI-TRANSLATION.md`（含布局转译器）。
  过期文档都在 `docs/archive/`（FEATURE-GAPS / HANDOFF / REFACTOR_PLAN / REFACTOR-EXEC /
  NEXT-SESSION / PROGRESS / ROADMAP），**别当现状读**。

**未完成 / 下一步该做什么**
1. ~~恢复 `clients/` 两个 Windows 工程的源码~~ —— **已完成**（§8）：源码在 `clients/SChat-WP`、
   `clients/SChat-Win7`，CI 的 Windows job 现在会真编译。等 win72 上线后做一次差异比对更稳。
2. Win7 那份补齐功能（搜索页 / 好友申请独立页 / 动态详情 / 会话信息 / 黑名单 / 通知 / 自动更新）。
3. Windows 端真机联调：在 CI 产物上人工登录一次 `swim111/asd123`，确认慢速 AES 挑战求解在真机成立
   （编译通过 ≠ 能连上服务器，这两件事曾经分离过整整一版）。
4. 分块传输/做种（Android 的 `chunk_*` 那套）没搬到 Windows，属独立模块。
5. `docs/archive/` 里的旧文档是历史存档（NEXT-SESSION / ROADMAP / REFACTOR_* / HANDOFF / FEATURE-GAPS），
   别当现状读；`CHANGELOG.md` 才是「做过什么」的权威记录。

---

## 10. 仓库结构

```
app/                     Android 源码（六层包）
clients/SChat-WP/        WinUI 3 工程（源码待恢复）
clients/SChat-Win7/      WPF 工程（源码待恢复）
backend-chat-live.php    服务端权威副本 → 部署为 touch.php
docs/                    STATUS / TAKEOVER / ARCHITECTURE / API / AUDIT / UI-TRANSLATION / LAN
docs/archive/            过期文档（FEATURE-GAPS / HANDOFF / REFACTOR_* / NEXT-SESSION / PROGRESS / ROADMAP）
docs/screens/            界面截图（README 里引用的那批）
CHANGELOG.md             从 git log 整理的更新日志
clients/SChat-WP/Gen/    转译产物（Android 布局 → XAML，不进编译，见 docs/UI-TRANSLATION.md §七）
tools/                   gen-ui.py gen-wp.py transpile-ui.py sync-all.sh pack-src.py release.py
                         publish-wp.py check-csproj.py gen-launcher-icons.py lan.py
ui/screens.json          UI 真源；gen-ui.py 生成 UiSpec.kt + UiSpec.cs
archive/remote-service/  已停用的远控/隧道（别再用）
keystore/debug.keystore  签名（android/androiddebugkey）
.github/workflows/       build.yml（三端 CI）
```

**UI 生成链**：`ui/screens.json` → `tools/gen-ui.py` → `UiSpec.kt` + `UiSpec.cs`；
Android 的 Compose 布局树 → `tools/transpile-ui.py` → `clients/SChat-WP/Gen/*.xaml`（523 个节点，覆盖 100%，行为 346 处点名待手写）；
`tools/gen-wp.py` → `Spec.g.cs` + `GAPS.md`。改了 Android 的界面/接口就跑 `tools/sync-all.sh`
（它对三端做一致性检查，包括"声称做了但代码里没有"的自欺检查）。生成物**不要手改**。

---

## 11. 最后

老板的表达方式很直接，可能带情绪，但要求很明确：**要能跑的东西，不要解释**。
他说"继续"就是让你一直干到有结果；他说"你自己搞吧"就是全权交给你。

现在接手。第一件事：把 §8 事故一的源码恢复，让 CI 的 Windows job 变绿。

---

## 12. 交付约定（他明确说过的）

- **安装包放 `~/Desktop/SChat安装包/`，不要直接扔桌面根目录。**
  原话："以后放文件就放在桌面的那个文件夹里，放安装包文件，不是直接放桌面里啊。"
- 多个东西要一起给时，打成**一个**压缩包，别散成一堆（他要"只有一个压缩包"那种）。
- 每次发版把 APK 放进去，旧版本顺手删掉，别在桌面留一堆历史版本。
