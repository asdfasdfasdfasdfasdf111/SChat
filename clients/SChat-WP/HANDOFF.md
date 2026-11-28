# 交接文档 —— SChat for Windows Phone（WinUI 3）

> 写给接手的人。**先读这一页，再动代码。**
> 最后一节「待办」是我认为最该先做的顺序；上面几节是"别踩我踩过的坑"。

---

## 0. 最重要的五句话

1. **这份代码从来没有编译过。** 交付方的机器是 macOS，WinUI 的 XAML 编译链
   （`PresentationBuildTasks`）只在 Windows 上存在。所以"能编过"这件事**没有被验证**，
   只做了能在 macOS 上做的静态检查（见 §3）。
2. 我改过的地方集中在 6 个文件，全在 §2 列出来了。**改过的文件代码风格不统一是正常的**，
   我尽量跟原有风格走，但没有重写。
3. 接手前这个工程的 `ChatPage.xaml.cs` 里 **有 6 个方法各写了两遍**（`CS0111`，编不过），
   我删掉了旧的那一份。如果你在 git 历史里看到过那个版本，那是坏的。
4. 只有一个后端：`https://h-plus.gt.tc/`。Android、Windows、Win7 三个客户端打的是同一个。
   后端接口见同目录的 [`../SChat-Android-src.zip` 里的 `docs/API.md`]，或直接读 `Api.cs`
   —— 它本身就是一份可执行的接口清单。
5. **不要新建 `.php` 文件**。这台免费主机会把新上传的 php 一律 403，所有接口都塞在
   已存在的 `touch.php` 里，用 `?action=` 分发。

---

## 1. 这个工程是什么

- WinUI 3 / Windows App SDK 1.6，`net8.0-windows10.0.19041.0`，非打包应用（直接出 exe）
- 5 个页面：`LoginPage` / `MainPage` / `ChatPage` / `ProfilePage` / `SettingsPage`
- 没有 MVVM 框架、没有依赖注入、没有第三方 UI 库
- `MainPage` 是 Pivot 外壳：顶部一排特大字（`Tab0..Tab4`），下面是 `FlipView` 装 7 项
  —— **5 个真页面 + 首尾两个影子项**，用来实现「滑过最后一个回到第一个」

---

## 2. 我改过什么（按文件，附原因）

### `SChat/Api.cs`

| 改动 | 原因 |
|---|---|
| 新增 `Boot(BootData?)` / `record BootData` | 冷启动原来要发 `me → chats → version` 三个请求，合成一个。服务器每个请求固定 1~3 秒，这是最大的一笔 |
| `Sync()` 返回类型 `List<Msg>` → **`List<Msg>?`** | 原来出错也返回空列表，界面就把"没拉到"显示成"还没有消息"，用户以为对方没发过消息 |
| 新增 `LastSyncError` | 把服务端 500 的真实原因（`error` + `db` 字段）带出来，供 UI 显示 |
| 抽出 `ConvList()` / `ConvOf()` / `MsgOf()` | 原来 `Chats()` 和 `Sync()` 各写一份解析，加字段要改两处 |

### `SChat/MainPage.xaml.cs`

| 改动 | 原因 |
|---|---|
| `Boot()` 改走 `Api.Boot()` | 见上，3 个往返 → 1 个 |
| `ShowChats(List<Conv>)` 重载 | 让 boot 拿到的会话直接渲染，不必再拉一次 |
| `CheckUpdate(Api.BootData? boot = null)` | boot 已经把版本号带回来了，不再单独请求 `action=version` |
| `PollTick()` 里 `cp.Reload()` → `cp.Absorb(msgs)` | **原来每轮发两次一模一样的 `sync`**：`PollTick` 自己拉一次，`Reload()` 里又拉一次 |

### `SChat/ChatPage.xaml.cs`

| 改动 | 原因 |
|---|---|
| `Reload()` 拆出 `Apply(List<Msg>)`；新增 `public void Absorb(List<Msg>)` | 让轮询把已经拉到的消息直接灌进来，消掉那次重复请求 |
| 空态区分「还没有消息」/「载入失败 + 原因 + 重试」 | 见前面 `LastSyncError` 的原因 |
| **删掉 6 个重复方法**（`GroupInfo_Click` / `Back_Click` / `Send_Click` / `Attach_Click` / `PickAndSend` / `ToggleVoice` 各两份） | 原文件里旧版本残留，`CS0111` 编不过。保留的是带录音面板计时器的那一份 |

### `SChat/SChat.csproj`

`<Project>` 上补了 **MSBuild 命名空间**：

```xml
<Project Sdk="Microsoft.NET.Sdk" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
```

少了它会直接报 `MSB4041: 项目的默认 XML 命名空间必须为 MSBuild XML 命名空间`
（新版 `dotnet build` 能容忍，旧版 MSBuild / Visual Studio 不行）。

### `README.md` / `SOURCE-NOTES.md` / 本文件

重写。原来那句「照 WP 的质感做」容易让人以为在模仿某个控件库，已改成明确说明：
**只有 Pivot 那一排大字是手排的，因为 WinUI 3 删掉了 Pivot 控件**，其余全是原生控件。

### 没动过的

`App.xaml` 的样式、`Models.cs`、`Storage.cs`、`PeerServer.cs`、`ProfilePage`、`SettingsPage`、
全部 `.xaml` 布局 —— 保持原样。

---

## 3. 我验证了什么 / 没验证什么

**已验证（macOS 上能做的静态检查）**

- 全部 `.xaml` 是合法 XML
- 每个 `.cs` 的 `{}` 配平
- 全工程**没有重复成员**（这条是接手前就坏的，已修）
- `Api.cs` 里没有残留的 UWP-only API
- `UiSpec.cs` / `Spec.g.cs` 版本号与 Android 侧一致（脚本断言）

**没验证（需要你在 Windows 上做）**

- ❌ 能不能编译
- ❌ 能不能启动
- ❌ 5 个页面是否都能正常渲染
- ❌ 发送/上传/语音/群管理是否真的可用
- ❌ XAML 里的 `Click="..."` 处理函数是否都对得上（我人工看过，但没有编译器背书）

**所以第一次编译报错是正常预期，不是你搞坏了什么。**

---

## 4. 接手第一步：编出来

```bat
cd SChat-WP
build.cmd
```

失败时看同目录 `build.log`。最可能遇到的几类，按概率排：

| 症状 | 大概原因 | 怎么查 |
|---|---|---|
| `MSB4041` | `.csproj` 少了 MSBuild 命名空间 | 应该已经修好了；确认 `<Project ... xmlns="http://schemas.microsoft.com/developer/msbuild/2003">` 在 |
| `CS0246 找不到类型 WindowsAppSDK` / `Mica` 之类 | NuGet 没还原成功 | `dotnet restore` 单独跑一次，看是不是网络/源的问题 |
| XAML 相关 `CS1061` / "找不到 InitializeComponent" | XAML 没参与编译（`.csproj` 里 `UseWinUI` 丢了）或文件没被 glob 到 | 确认 `<UseWinUI>true</UseWinUI>`，以及 `SChat/*.xaml` 都在项目目录下 |
| `XamlCompiler` 报某个 `Click="Xxx"` 不存在 | XAML 事件名和 code-behind 方法名对不上 | 报错会给出文件名和行号，直接照改 |
| 运行时 `NullReferenceException` 在 `InitializeComponent` | XAML 里引用了不存在的 `StaticResource` | 对照 `App.xaml` 里的 `x:Key` |
| `WindowsAppSDKSelfContained` 相关 | 需要 Windows App SDK 运行时 | 项目已设 `WindowsAppSDKSelfContained=true`，理论上不依赖机器预装 |

编出来之后的自测顺序（别跳）：

1. 登录页能不能出来 → 用 `swim111` / `asd123` 登录
2. 「最近」有没有会话列表、名字对不对
3. 点进任意会话，历史消息在不在
4. 发一条消息，看是否出现在列表里
5. 切「公共频道」「联系人」「动态」「我」四个标签
6. 长按标题换聊天背景、群会话里点「群信息」

---

## 5. 代码怎么读（三条主线）

**① 启动流**

```
App.xaml.cs → MainPage.Boot()
  └─ Api.Boot(Storage.SyncCursor)   // 一次拿全：我 + 会话 + 消息 + 申请 + 好友 + 版本
     ├─ ShowChats(b.Chats)          // 渲染会話列表
     ├─ 把 b.Messages 灌进 _cache   // 进会话时不用再拉一次
     ├─ CheckUpdate(b)              // 用 boot 带回的版本号判断
     └─ _poll.Start()               // 3 秒定时器（自适应）
```

**② 消息流**

```
MainPage.PollTick()  → Api.Sync(Storage.SyncCursor) → 合并进 _cache → ChatPage.Absorb(msgs)
ChatPage.Reload()    → Api.Sync(自己的游标)         → Apply(...) → Render()
ChatPage.Send_Click() → Api.Send(...) → 拿到 message 节点 → 追加到 _msgs → Render()
```

`_cache` 是 `Dictionary<int, List<Msg>>`（会话 id → 消息），全局唯一一份，跨页面共享。
`Storage.SyncCursor` 是**服务端消息 id 的游标**，只拉比它新的。

**③ 渲染约定**（想改界面先看这些）

- 颜色/字号全部来自 `UiSpec.cs`（生成物）和 `App.xaml` 的样式
- 头像：有图用 `BitmapImage`，没图用「名字首字 + 按名字哈希取的色块」（`AvatarFor` / `ColorOf`）
- 气泡：自己发的是强调色 `#1BA1E2`，别人的是 `#1F1F1F`，**一律直角**
- 大标题用 `Segoe UI Light`，字号 30~42；正文 `Segoe UI` 13~14

---

## 6. 后端三道门（不读会浪费半天）

1. **慢速 AES 挑战**：不带 cookie 的第一请求返回一段 JS（`slowAES.decrypt`），
   要 AES-128-CBC 解出 `__test` cookie，再带 `&i=1` 重放。`Api.cs` 用 `HttpClient` +
   `CookieContainer` 已经自动走完这条，**你不用管** —— 但用 curl / Postman 直接调会一直拿到 HTML。
2. **cookie 按 User-Agent 绑定**：换 UA 等于没通过挑战。
3. **`.apk` 直链 404**：安装包必须存成 `SChat-bateX.Y.apk.bin`。

另外几条实测结论，能省你不少猜测：

- 服务器**每个请求固定开销 1.1~2.7 秒**（TLS + PHP 进程 + MySQL 连接），抖动最大见过 19 秒。
  端点里查几张表完全淹没在噪声里 —— 所以优化重点是**少发请求**，不是优化 SQL。
- 响应**默认已经 gzip**（`boot` 压缩后约 2 KB）。
- `sync` 服务端 `LIMIT 500`，大账号冷启动要分几轮才补齐（客户端推进游标即可）。

---

## 7. 已知坑（代码层面）

| 坑 | 说明 |
|---|---|
| `agent.ps1` 已失效 | 它请求 `touch.php?action=box`，后端早就没这个 action 了，可以删 |
| 群聊标题 | `Conv.Title` 在单聊里是空串，标题要用 `PeerName`（`Conv.Display` 已经处理） |
| `owner_id == 0` | 是「官方无主群」，**不要**给出改名/踢人/解散入口（后端会拒，但界面上也别给） |
| 时间字段 | 全部是 `"yyyy-MM-dd HH:mm:ss"` 字符串，服务器本地时间，没有时区 |
| `mute_all` / `bg` / `announcement` | 老库可能没有这些列，后端每次请求会兜底建列；客户端按缺省值处理即可 |
| 发送消息返回 | 外层包了一层：`{ "message": { ... } }`，不是扁平的那条消息 |

---

## 8. 待办（按我建议的顺序）

1. **先让它编过、跑起来**（§4）—— 在这之前谈功能都是空的
2. 对照 `SChat/GAPS.md` 补页面，缺口现在有 3 个路由：`search`（搜索页）、
   `requests`（好友请求独立页）、`post`（动态详情页）。
   `Spec.g.cs` 里已经有这些路由名，照着 `Spec.Routes` 加页面即可
3. 会话列表的预览行在收到新消息后要跟着更新（`PollTick` 里已经有 `Api.Chats()` 分支，
   但 `ChatPage.Absorb` 之后没通知列表重绘，可以加个回调）
4. 图片/头像没有本地缓存：现在每次启动都会重新下载所有头像。加个磁盘缓存能明显省流量
5. 系统通知、本地消息持久化、自动更新 —— 三块都是空的，优先级看你要不要

---

## 9. 协作约定（如果还要和 Android 端一起维护）

- **`Spec.g.cs` / `UiSpec.cs` / `GAPS.md` 是生成物**，别手改。Android 工程根目录
  `./tools/sync-all.sh` 会从 `ui/screens.json` + `Nav.kt` + `ChatApi.kt` + 界面文案重新生成它们。
- 生成器带一道**自欺检查**：`ui/wp-coverage.json` 是手写的「我做了哪些」，
  脚本拿 `Api.cs` 里真实的 `Chat("xxx")` 调用去核对，声称做了但代码里没有会直接报错。
  你加了新接口，记得在 `wp-coverage.json` 的 `actions` 里登记。
- 版本号只有一处真源：Android 的 `app/build.gradle.kts`。`UiSpec.cs` 的版本号是生成出来的。

---

## 10. 编译验证（2026-10-31 实测：Windows 10 19045 + .NET SDK 8.0.427）

第一次真机编译就抓到三个只有编译才会暴露的问题，**都已修好并写回仓库**：

| 问题 | 报错 | 修法 |
| --- | --- | --- |
| 全项目没有隐式 using | `CS0246 Task<> / List<>` ×20 | `SChat/SChat.csproj` 加 `<ImplicitUsings>enable</ImplicitUsings>` |
| `Colors` 找不到 | `CS0103` | `App.xaml.cs` 加 `using Microsoft.UI;` |
| `ChatArgs` 少一个参数 | `CS7036` | `MainPage.xaml.cs:379` 补 `Bg`（传 `""`） |

验证命令与结果：

```powershell
& "$env:USERPROFILE\dotnet8\dotnet.exe" build SChat.csproj -c Release -p:Platform=x64 -t:CoreCompile -nologo
# → Build succeeded.   0 Error(s)
```

`-t:CoreCompile` 会先跑 XAML 编译再跑全部 C# 编译，所以**代码层面是干净的**。

**打包阶段还差一步**：完整 `dotnet build` 会停在
`MSB4062` —— 缺 `Microsoft.Build.AppxPackage.dll` / `Microsoft.Build.Packaging.Pri.Tasks.dll`。
这两个 MSBuild 任务由 Visual Studio 的 **MSIX 打包工具**组件提供，
光装 .NET SDK 不够（实测：这台机器只有 VS2015，它带的 `v14.0\AppxPackage` 里
有 `Microsoft.Build.AppxPackage.dll` 但**没有** `Pri.Tasks.dll`，且是 .NET Framework 版，
dotnet SDK 的 MSBuild 加载不了）。
要出可运行的 exe，机器上需要装 VS2022 的 *Windows 应用打包项目* 或 *UWP 工具* 组件。

### 10.1 顺手修掉的一个功能缺口（编译验证过：0 个 CS 错误）

`MainPage.PollTick()` 原来是这么开头的：

```csharp
if (Frame.CurrentSourcePageType != typeof(ChatPage)) return;
```

结果就是**停在会话列表页时完全不轮询** —— 新消息不会自己出现，必须手动切一次页。
现在改成聊天页和列表页都轮询，在列表页收到新消息就重画一遍（预览行 + 未读角标跟着动），
重画只在「最近」页（`Pages.SelectedIndex == 1`）发生，顺带把游标推进，
不会因为切到别的 tab 就漏消息。

### 10.2 这一轮的优化（都已真机编译验证：0 个 C# 错误）

**1) 图片二级缓存 `ImageCache.cs`（新增文件）**

以前每次启动、每次切页都 `new BitmapImage(new Uri(...))`，等于把所有头像和动态配图
从头下一遍 —— 会话列表 8 个 + 好友 20 个就是几十个请求，而这台服务器每个请求固定 1~3 秒。
现在同一张图只下一次：内存字典 → `%LOCALAPPDATA%\SChat\avatars`（按 URL 的 SHA-1 命名） → 网络。
头像先显示首字母占位，图回来再替换，行高不跳；离线也有图。聊天里的图片和大图预览同样走它。

**2) `ShowChats` 加 3 秒节流**

切回「最近」页原本无条件重拉 `/chats`。现在 3 秒内不重复拉；
`PollTick` 收到新消息、同意好友后这两个场景传 `force: true` 绕过节流，保证立刻刷新。

**3) 顺带确认**：`Requests` / `Search` / 动态详情这三块功能其实已经在
「联系人」页和「动态」页里内联实现了（同意/拒绝、搜索号码、点赞/评论都在），
`Spec.Routes` 里那三个独立路由属于「Android 有独立页面、WP 用内联方式实现」，
不是缺功能。真正缺的仍然是 GAPS 里写的图片裁切、本地持久化、系统通知、自动更新、分块传输。

---

## 11. 功能对齐（这一轮补完的）

Android 的 10 个路由现在 WP 都有对应实现：

| Android 路由 | WP 对应 | 状态 |
| --- | --- | --- |
| `auth` | `LoginPage` | 已有 |
| `chats` | 最近 tab（+ 顶部「搜索」入口） | 已有 |
| `new` | 联系人 tab（搜号码 / 好友列表） | 已有（用搜索代替全量用户列表） |
| `create` | 建群按钮 → 选好友 | 已有 |
| `search` | **`SearchPage`（新增）** | 联系人 / 会话 / 消息 三段结果，消息走服务端 `action=search` |
| `requests` | **`RequestsPage`（新增）** | 接受 / 拒绝，接受后直接进会话 |
| `thread` | `ChatPage` | 已有；**新增撤回显示**（`action=recalls` 拉清单，被撤回的渲染成「X 撤回了一条消息」） |
| `info` | **`GroupInfoPage`（新增）** | 改名、公告、成员列表、设/取消管理员、移出、加成员、转让群主、退群、解散；单聊则是备注名 / 拉黑 / 举报 / 删除好友 |
| `me` | 我 tab → `ProfilePage` / `SettingsPage` | 已有；**新增黑名单**（列出来 + 解除） |
| `post` | **`PostPage`（新增）** | 作者、正文、配图、点赞、评论列表、写评论 |
| `forum` | 公共频道 tab | 已有 |

`ChatPage` 的「信息」按钮以前只在群里出现，现在单聊也出现（备注/拉黑/举报/删好友都在里面）。
原来那个内联的群管理对话框（60 多行）已经删掉，统一走 `GroupInfoPage`，避免两套实现。

**补完的第二批（之前被我按"WP 做不到"糊过去了，其实是能做）**：

| 项 | 现在的实现 |
| --- | --- |
| 本地消息持久化 | **`MessageStore.cs`（SQLite，`Microsoft.Data.Sqlite`）**，库在 `%LOCALAPPDATA%\SChat\chat.db`；消息和会话都落盘，进会话先读盘再补差量，断网也能翻历史，撤回会把本地正文清掉 |
| 免打扰 / 置顶 | `Storage` 里按会话存本地偏好，列表置顶排前面，免打扰的会话不弹通知 |
| 全员禁言 | 会话信息页的开关，走 `action=muteall` |
| 全量用户目录 | **`NewChatPage`**，走 `action=users`，按名字/号码筛选，点谁跟谁开会话 |
| 系统通知 | **`Notifier.cs`**：`AppNotificationManager.Register()` + `AppNotificationBuilder`，注册失败静默降级（非打包应用也支持） |
| 自动更新 | 设置页「检查更新」→ 比对 `versionCode` → 打开下载页；不做静默安装 |
| 诊断日志 | 设置页「上传诊断日志」，走 `action=uploadlog` |
| 清图片缓存 | 设置页「清图片缓存」，`ImageCache.ClearDisk()` |

**头像裁剪**（不是发图裁剪 —— 安卓也只有头像要裁）：

- 新增 `AvatarCrop.cs`：选图 → 方形视口，拖动 + 滑杆缩放 → 用 `BitmapTransform.Bounds` 把
  视口那块换算回原图像素 → 256×256 JPEG（质量 90）→ 上传。
- 新增 `Api.UploadAvatar()`（multipart 到 `backend/auth.php?action=avatar`）。
- `ProfilePage` 现在**显示真实头像**并带「换头像」按钮（以前这里只画首字母，根本没拉过头像）。

**顺手发现并修掉的两个致命 bug（之前这个客户端其实连不上服务器）**：

1. **没有解慢速 AES 挑战**。原注释写着「HttpClient 开了 CookieContainer 就会自动把 `__test`
   带回去」——这是错的：`__test` 是页面里的 JS 算出来的，HttpClient 不执行 JS。
   结果是每个请求都拿到那段挑战页 HTML，`JsonNode.Parse` 全部失败。
   现在 `Api.SendText()` 统一处理：命中挑战页就用 `Aes` 解出 cookie、写回 `CookieContainer`、
   带 `?i=1` 重试一次。
2. **URL 拼错**。`Url()` 给所有路径都加 `backend/`，于是 `touch.php` 变成
   `/backend/touch.php`（404）。现在按路径区分：`touch.php` 在站点根目录，其余在 `backend/` 下。
   同时 `Base` 从 `http://` 改成 `https://`。

另外补的：`MessageStore`（SQLite 本地库）、`Notifier`（系统通知）、免打扰/置顶/全员禁言、
`NewChatPage`（全量用户目录）、设置页三项（检查更新 / 上传诊断日志 / 清图片缓存）。

**仍然没做的只有一项**：分块传输 / 做种（`chunk_*` 那套 P2P 大文件传输）。
WP 发文件走 `action=upload` 一次传完，大文件慢但能成；整套协议搬过来是另一个功能模块。

真机验证：`C# 编译错误数: 0`（11 个 XAML 页面）。

---

## 12. 前置启动器（8.5 KB，只依赖系统自带组件）

`Launcher/Setup.cs` → `SChat-启动.exe`（**8,704 字节**），用 Windows 自带的
`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 编译（C# 5 语法，不要用新特性）。

它做的事：

1. **先直接试跑 `SChat.exe`**，6 秒还在跑就说明环境齐了，自己静默退出——正常情况用户根本看不到它。
2. 秒退就检查 `%ProgramFiles%\dotnet\shared\Microsoft.WindowsDesktop.App\8.*` 在不在。
3. 弹一个 `MessageBox`问「缺运行环境，要不要自动装（约 95MB，只需一次）」。
4. 同意后用 `WebClient` 从微软官方短链下载两个安装器，`Verb=runas` 提权静默安装：
   - `https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe`（`/install /passive /norestart`）
   - `https://aka.ms/windowsappsdk/1.6/latest/windowsappruntimeinstall-x64.exe`（`--quiet`）
5. 再试跑一次，成不成都会给明确提示。

为什么能这么小：.NET Framework 4.x 是 **Windows 自带**的，所以这个 exe 不需要带任何框架。

实测（关掉应用后跑启动器）：启动器自己退出、`SChat` 进程起来、窗口标题正常。

## 13. 三个发行包（都在目标机桌面）

| 包 | zip | 解压后 | 依赖 |
| --- | --- | --- | --- |
| `SChat-WP-精简版.zip` | **575 KB** | 1.68 MB | .NET 8 桌面运行时 + Windows App Runtime（启动器会帮着装） |
| `SChat-WP-自带运行时.zip` | 41.4 MB | 112.8 MB | 只要 .NET 8 桌面运行时（WinAppSDK 已自带） |
| `SChat-Win7.zip` | 447 KB | 1.15 MB | .NET Framework 4.8（Win10+ 自带；Win7 需装） |

两个 WP 包都放了 `SChat-启动.exe`。
