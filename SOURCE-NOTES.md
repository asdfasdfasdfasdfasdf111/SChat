# SChat Android 源码（Beta 2.7 / versionCode 46）

## 这个包是什么

Android 客户端的**纯源码**。已经去掉了 `.git`、`app/build/`、`.gradle/`、`build/`、`.idea/`，
所以比之前那份 116 MB 的干净很多 —— 里面只有能编的东西。

## 编译

前置：JDK 21、Android SDK（compileSdk 36）。

```bash
# 1. 签名文件已经在 keystore/debug.keystore，app/build.gradle.kts 里 signingConfigs.bundled 指向它，
#    密码 android / 别名 androiddebugkey。要换成你自己的正式签名就改这一段。
# 2. local.properties 里 sdk.dir 是原机器路径，改成你本机的 Android SDK 路径，
#    或者直接删掉让它读环境变量 ANDROID_HOME。
# 3. 编译
./gradlew :app:assembleRelease
# 产物：app/build/outputs/apk/release/app-release.apk
```

minSdk 21 / targetSdk 36，开了 core library desugaring。
`app/libs/metro-1.0.1.aar` 是 WP8 风格 UI 套件（`com.metrocompose`），必须留着。

## 目录怎么读

六层，靠包而非 Gradle module 分隔（没有多模块、没有 DI 容器）：

| 目录 | 职责 |
|---|---|
| `core/` | 数据模型（`Model.kt`，12 个类型），不含逻辑 |
| `store/` | 状态与业务逻辑。`ChatStore` 是门面，`StoreChats / StoreMessages / StorePeople / StoreFeed / StoreSearch / StoreSync` 按领域拆开，`StoreBase` 放公共的协程/重试/状态发布 |
| `infra/` | 碰系统和大外部世界的东西：`net/`（HTTP + 慢速 AES 挑战）、`transfer/`（分块传输、P2P、缓存淘汰）、`media/`（图片压缩、语音播放）、`service/`（后台轮询服务、自动更新）、`store/MessageStore`（手写 SQLite，没用 Room）、`prefs/`、`Diag`（诊断日志环形缓冲） |
| `ui/` | 原子组件：`Atoms / Chrome / Forms / Tiles / Modifiers / SubPage / AvatarImage / CropDialog` |
| `feature/` | 一个页面一个文件。登录、会话列表与搜索、聊天（含群资料/建群）、联系人（含新聊天/好友请求）、动态、论坛、我（含设置） |
| `app/` | `App.kt`（根 + 状态装配）、`Nav.kt`（路由）、`Shell.kt`（Pivot 外壳） |

`MainActivity.kt` 故意留在包根，因为 `infra/service/ChatService.kt` 里硬编码了
`import com.mango.chat.MainActivity`。

`UiSpec.kt` 是**生成物**，别手改；它来自 `ui/screens.json`，跑 `python3 tools/gen-ui.py` 重新生成。
Windows Phone 那份 `UiSpec.cs` 由同一个脚本产出，两边的强调色、字号、Pivot 标题永远一样。

## 这一版改了什么

### Beta 2.7 — 修「所有会话点进去都说没有消息」

线上真实故障。根因在后端：`chat_blocks` 这张表只写在 `action=setup` 里，而 setup 只在最初跑过一次，
后来加的这张表在老库里从来不存在；可 `action=sync` 的 SQL 里有
`NOT IN (SELECT blocked_id FROM chat_blocks WHERE user_id = ?)`，表不存在 → 整条查询抛错 → HTTP 500 →
客户端 `ChatApi.sync()` 拿到 null → 每个会话都显示「还没有消息」。
会话列表看不出来，因为它只对 `chat_messages` 取子查询，不碰这张表。

- 后端：setup 里的全部建表语句抽成幂等函数 `chat_ensure_schema()`；
  请求开头 `chat_boot()` 用 `chat_blocks` 当哨兵探一次，缺表就补。新增表请同时加进去。
- 后端：`sync` 失败时把 PDO 的真实原因写进 JSON（`error` + `db`），不再是空白 500。
- 客户端：`ChatApi.lastSyncError` → `StoreState.loadError` → 聊天页空态区分
  「真的没有消息」和「载入失败」，后者显示原因 + 重试按钮。

### Beta 2.6 — 修 Android 7 不显示图标

原因：`res/mipmap-anydpi-v26/ic_launcher.xml` 是自适应图标，`-v26` 限定符表示它只对
API 26+ 生效。而工程里**只有**这一个 mipmap，API 24/25（Android 7.0 / 7.1）解析
`@mipmap/ic_launcher` 时找不到任何候选，启动器就退化成系统默认图标或者空白。

修法：
- 新增 `tools/gen-launcher-icons.py`，从 `drawable/ic_launcher_foreground.xml` 的矢量方块
  阵列直接渲染传统位图，输出 `mipmap-{mdpi,hdpi,xhdpi,xxhdpi,xxxhdpi}/ic_launcher.png`
  （48/72/96/144/192 px，白色圆角底 + 原图案 86% 占比），外加同尺寸一套 `ic_launcher_round.png`。
- 新增 `mipmap-anydpi-v26/ic_launcher_round.xml`（自适应圆图标）。
- `AndroidManifest.xml` 补 `android:roundIcon="@mipmap/ic_launcher_round"`（API 24 会忽略该属性，无风险）。

已验证（静态）：`aapt2 dump resources` 里 `mipmap/ic_launcher` 现在同时有
`(mdpi)(hdpi)(xhdpi)(xxhdpi)(xxxhdpi)` 五个 PNG 和 `(anydpi-v26)` 一个 XML，
且编译进 APK 后中心像素是 `(17,17,17,255)`、四角 alpha=0（图案是实心黑、背景是白色圆角）。
API 24/25 上 `anydpi-v26` 因 `config.sdkVersion=26 > 24` 被平台过滤掉，只剩密度 PNG 可选，
所以一定会命中。

**未做**：真机 / 模拟器上的 Android 7 实跑。本机磁盘已满（228 GB 用了 204 GB），
API 24 系统镜像下载时报 `No space left on device`，装不下一个 AVD。装上后启动器里
图标正常出现即算确认。

图案要改就改 vector，然后重新跑 `python3 tools/gen-launcher-icons.py`。
**注意 AOSP 颜色是 `#AARRGGBB`（alpha 在前），不是 CSS 的 `#RRGGBBAA`** —— 按 RGBA 解析会让图案
变成 alpha=0x11 的近透明色（第一次生成就是这么错的，PNG 看着像「白底挖了几个透明洞」）。

图案要改就改 vector，然后重新跑 `python3 tools/gen-launcher-icons.py`。

## 后端

`backend-chat-live.php` 是后端全文，线上部署为 `touch.php`。改后端就改这个文件再上传覆盖。
数据库口令、慢速 AES 挑战（`__test` cookie）等都在里面。

## 文档

- `docs/ARCHITECTURE.md` — 分层与数据流
- `docs/FEATURE-GAPS.md` — 已知缺口清单
- `docs/PROGRESS.md` — 进度与验证配方
- `docs/STATUS.md` — 当前状态速查
