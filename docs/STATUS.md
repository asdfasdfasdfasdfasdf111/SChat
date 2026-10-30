# 当前状态卡（一页看完）

> 给新对话 / 新 agent 的唯一入口。读完这页 + `~/.dsh/skills/schat-project/SKILL.md` 就能接手。
> 最后更新：Beta 3.2（versionCode 51）

## 一句话

SChat（H+ 论坛的聊天客户端）在线上运行。Android 端已完成六层重构并持续加功能；
Windows Phone 端（WinUI 3）是独立的第二实现，功能是 Android 的子集。

## 关键事实

| 项 | 值 |
|---|---|
| 线上版本 | versionCode **51** / `Beta 3.2`，APK **2,246,909 B** |
| 下载地址 | `https://h-plus.gt.tc/backend/uploads/attachments/SChat-bate3.2.apk.bin` |
| 工程 | `/Users/apple/Downloads/111/mangochat` |
| 服务端权威副本 | `<工程>/backend-chat-live.php`（**66,008 B**）→ 部署为 `touch.php` |
| 编译 | `JAVA_HOME=/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home ./gradlew :app:assembleRelease` |
| 部署 | `python3 /tmp/deploy.py`（FTP `ftpupload.net` → `/h-plus.gt.tc/htdocs/`，自动回读比对） |
| 调接口 | `python3 /tmp/api.py "<url>"`（自动解慢速 AES 挑战，**别用裸 curl**） |
| 凭据 | `~/.schat_ftp` |
| 测试账号 | `swim111` / `asd123`（uid=1，服务端 7 个会话） |
| 源码交付 | `python3 tools/pack-src.py` → `~/Downloads/SChat-Android-src.zip` + `SChat-WP-src.zip` |

## 代码规模

| 端 | 语言 / UI 栈 | 文件 | 行数 |
|---|---|---|---|
| Android | Kotlin + Jetpack Compose | 50 个 `.kt` | 12,571 |
| Windows | C# + XAML（WinUI 3） | 5 个 Page | 2,476 |

Android 六层：`core / store / infra / ui / feature / app`（靠包分层，没有 Gradle 多模块，没有 DI 容器）。
`MainActivity.kt` 故意留在包根 —— `infra/service/ChatService.kt` 硬编码了 `import com.mango.chat.MainActivity`。

## 已上线功能（Android）

登录注册 · 会话列表 + 搜索 · 收发文字/图片/文件 · 语音消息 · 长按撤回 · 聊天背景 ·
群管理（改名/公告/加人/踢人/转让/解散/全员禁言）· 建群 · 好友申请 · 拉黑 · 举报 · 备注名 ·
动态（发/赞/评/配图裁剪）· **公共频道** · **官方论坛 App 内页面**（列表/热门最新/发帖/详情/评论/刷新）·
**Pivot 循环滑动** · 后台服务 + 锁屏通知 · 自动更新（分块下载 + 跳过版本记忆）·
本地消息持久化（手写 SQLite）· 诊断日志 · 缓存淘汰（150 MB 上限 LRU）· 分块中转 + 做种

## Windows Phone 端现状

**已做**：登录 · 最近 · 公共频道 · 联系人 · 动态 · 我 · 聊天页（文字/图片/文件/语音/撤回/背景）·
群管理 · 建群 · 官方论坛内页 · 循环 Pivot。

**没做**：搜索页 · 好友请求 · 图片裁切 · 系统通知 · 本地持久化 · 自动更新 · 黑名单/举报/备注 ·
诊断日志 · 动态详情页（`UiSpec.cs` 里留了 `PostPage` 路由名，页面还没建）。

**跨平台是一条命令**：`./tools/sync-all.sh` 会把能机械翻的四层（样式数字、路由清单、接口清单、界面文案）
从 Android 源码同步到 WP，并把翻不了的写进 `SChat-WP/SChat/GAPS.md` 点名。
现在 WP 缺 3 个页面（search / requests / post）、16 个接口。

两端共享的**只有** `ui/screens.json` 经 `tools/gen-ui.py` 生成的常量文件（45 行）：
强调色、底色、五个 Pivot 标题、字号、行高、头像尺寸、气泡配色、版本号。
**布局代码是各写各的**，不存在「同一份 UI 代码两端通用」。

## 性能：这台主机上什么才有用（实测）

先做了受控测量，结论和直觉相反：

| 端点 | 最小耗时 | 说明 |
|---|---|---|
| `version`（端点内**一行库都不查**） | 1303 ms | |
| `me`（1 次查库 + 鉴权 + 1 次写） | 1157 ms | |
| `chats`（2 次查库 + 成员 JOIN） | 1123 ms | **比不查库的 version 还快** |

抖动最大见过 19 秒。所以：**SQL 和 DDL 优化在这台免费主机上量不出来**，
端点里的工作量完全淹没在每请求固定开销（TLS + PHP 进程 + MySQL 连接）里。
唯一有意义的优化是**减少请求数**和**减少感知等待**。

已做（Beta 3.2）：修一个会让冷启动卡 45 秒的问题，并清掉启动期的重复请求。

| 项 | 前 | 后 |
|---|---|---|
| 端点探测（`action=ping`） | 2 次，且会去试已下线的 `backend/chat.php`（握手超时 15s×3 ≈ 45s） | **1 次，6 秒单次超时，不通就直接用首选** |
| 启动期 `action=me` | 2 次 | **0 次**（uid 由 boot 带回 / 从 prefs 读） |
| 启动期 `action=sync(0)` | 1 次 | **0 次**（服务等界面把游标落盘） |
| 有缓存的冷启动总请求（20 秒） | 卡住，只在放本地缓存 | **6 个：1 ping + 1 boot + 4 轮询** |

顺带修了 Windows 工程的 `MSB4041`：两个 `.csproj` 的 `<Project>` 都补上了
`xmlns="http://schemas.microsoft.com/developer/msbuild/2003"`，
并新增 `tools/check-csproj.py` 做静态体检（缺命名空间会直接报出来，已反向验证）。

已做（Beta 3.1）：**打开 R8 + 资源压缩**（之前 `isMinifyEnabled = false`）。

| 指标 | 前 | 后 |
|---|---|---|
| 安装包 | 8,007,759 B | **2,246,193 B（-72%）** |
| dex（未压缩） | 19.22 MB | **3.05 MB（-84%）** |
| 更新包下载耗时（同一路径实测） | 91.5 s | **36.8 s（-60%）** |

R8 的坑在这类工程上主要是「本地 AAR 没有 consumer rules」，所以
`app/proguard-rules.pro` 里显式保了 `com.metrocompose.**`、`MainActivity`、`ChatService`。
验证做了全套：登录、会话列表、聊天收发（真发了一条 `r8test` 并已读）、
公共频道、设置页、`aapt2` 确认 FileProvider / ChatService / 五套密度图标 / `xml/file_paths` 都还在。

已做（Beta 3.0）：继续攻「少发请求」和「少占内存」，全部实测：

| 改动 | 前后 | 怎么量的 |
|---|---|---|
| 前台不再双轮询（界面和服务各拉一遍） | 60 秒 **29 → 8** 次请求（-72%） | 临时计数日志 + 服务的「已跳过 N 次」 |
| 服务重启接着界面游标（不再 `sync(0)`） | 每次启动省 1 次往返 | 代码路径 |
| 头像：IO 解码 + 按显示尺寸降采样 + 内存 LRU + 磁盘缓存 | Native 堆 **18.7 → 14.5 MB**（-22%） | 旧/新 APK 各 3 次采样的中位数 |
| 聊天图片按显示尺寸降采样 | 单张 7.7 MB → 约 1.2 MB | 尺寸推算 + 同上 |

> PSS 中位数 51.4 → 47.2 MB，但两组区间有重叠，**不当作结论**；
> `gfxinfo` 的 janky 比例波动太大（模拟器软渲染），也不当作结论。
> 只把 3/3 一致、成因明确的 Native 堆记成有效收益。

已做（Beta 2.9）：把还能省的两处也并进 boot —— 好友列表（「联系人」标签一打开本来要单独拉）
和版本信息（启动时本来要单独查一次）。**Android 冷启动请求数 5 → 3 → 1**。
WP 端启动同样从 `me→chats→version` 三个往返降到 1 个，并修掉轮询每轮发两次 sync 的浪费。

已做（Beta 2.8）：

- 后端 `action=boot`：冷启动一次拿全（我 + 会话 + 消息 + 好友申请 + 备注 + 拉黑）
- 后端 `action=poll`：一轮拿全（新消息 + 当前会话撤回清单 + 需要时带会话列表）
- `chats` 里每请求重跑的 11 条 `CREATE/ALTER` 删掉（改由请求开头的 `chat_boot()` 统一保证）
- 客户端轮询自适应：按上一轮实测耗时的 2 倍、夹在 3–20 秒之间（原来死写 3 秒，请求一直在排队）
- 会话列表按**时间**拉（30 秒一次），不再按轮数

实测：冷启动串行 5 请求 **12129 ms → 2619 ms**（-78%），按最小值 **7841 → 1736 ms**（-78%）。

## 这一版（Beta 2.7）改了什么

**修「所有会话点进去都显示还没有消息」**（这是线上真实的阻塞级 bug）。

根因：`chat_blocks` 这张表只写在 `action=setup` 里，而 setup 只在最初跑过一次。
后来加的这张表在老库里从来不存在，可 `action=sync` 的 SQL 里有一个
`NOT IN (SELECT blocked_id FROM chat_blocks WHERE user_id = ?)` —— 表不存在，整条查询抛错，
接口返回 **500**，客户端 `ChatApi.sync()` 返回 null，界面上就是「还没有消息」。
会话列表看不出来问题，因为它只对 `chat_messages` 取子查询，不碰这张表。

修法：
- 后端把 setup 里的全部建表语句抽成幂等的 `chat_ensure_schema()`，请求开头用 `chat_boot()`
  拿 `chat_blocks` 当哨兵探一下，缺就补。**以后再加表不会再出现同一类事故。**
- `sync` 失败时把 PDO 的真实原因带回 JSON（`error` + `db`），不再空白。
- 客户端 `ChatApi.lastSyncError` → `StoreState.loadError` → 聊天页空态区分
  「真的没有消息」和「载入失败」，后者显示原因 + 重试按钮。

验证：服务端 8 个会话逐个调 `sync` 全部 200 且有消息；模拟器装 Beta 2.7 点开会话，
历史消息正常上屏（Everest. 会话看到 Hi / 这个真的能用? / ? / 哈喽 / Njh 已读）。

## Beta 2.6 改了什么

只修一个 bug：**Android 7（API 24/25）不显示应用图标**。
根因是 `res/` 里只有 `mipmap-anydpi-v26/ic_launcher.xml`（自适应图标，`-v26` 只对 API 26+ 生效），
API 24/25 解析 `@mipmap/ic_launcher` 找不到任何候选。
修法：`tools/gen-launcher-icons.py` 从矢量 `drawable/ic_launcher_foreground.xml` 渲染五套传统位图
（48/72/96/144/192 px），另加 `ic_launcher_round` 一套和 `mipmap-anydpi-v26/ic_launcher_round.xml`，
Manifest 补 `android:roundIcon`。

## 下一步

1. 补齐 Windows 端上面列的 ❌（按文件逐个写，不是改开关）
2. 服务端搜索 / 单成员禁言 / @提及 的收尾
3. 消息持久化的端到端复验（配方见 `docs/PROGRESS.md`；上次卡在测试账号服务端无消息）

## 远控 agent（命令级）

目标机（Windows）跑 `SChat-Remote/agent.ps1`，它主动出站轮询 `touch.php?action=agent`；
操控方用 `tools/remote.py` 下命令、取结果。

- **做不到**：看桌面 / 动鼠标。免费 PHP 主机每请求 1~3 秒、没有长连接，传画面不可行。
- **能做**：命令级远控。目标机不需要公网 IP、不开端口，只要保持那个 PowerShell 窗口开着。
- 后端 `action=agent` 用两张表 `chat_agent_pair` / `chat_agent_box`，行 30 分钟自动清。
- 已验证：register → claim → push → next → result → out 全链路（用 Mac 上的替身 agent 跑通，
  下 `uname -s; echo hello-from-remote` 回 `Darwin` / `hello-from-remote`，exit=0）。

## 铁律

**做完自己发版，不要问。** 版本号要同时改 `app/build.gradle.kts` 和后端 `action=version`，
APK 以 `SChat-bate<版本>.apk.bin` 上传，改完必须验证 `action=version` 和 APK 下载 SHA256。
