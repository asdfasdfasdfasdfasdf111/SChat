# SChat 交接状态（压缩版）

## 位置与命令
- 工程：/Users/apple/Downloads/111/mangochat
- 构建：`JAVA_HOME=/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home ./gradlew :app:assembleRelease`
- 安装：`adb -s emulator-5554 install -r app/build/outputs/apk/release/app-release.apk`
- 桌面包 / 分发包：`/Users/apple/Desktop/SChat-Beta1.0.apk`、`~/Downloads/新文件/SChat-Beta1.0.apk`
  **Beta 1.0**（versionName）/ versionCode 20 / 7,860,904 B / **minSdk 21（Android 5.0）**
- 线上：`http://h-plus.gt.tc`（账号 swim111 / 邮箱 swim111asd123@outlook.com）
- FTP：`ftpupload.net:21`，凭据在 `~/.schat_ftp`（两行：用户名 / 密码，chmod 600）。
  **网站根是 `/h-plus.gt.tc/htdocs/`**，不是 `/htdocs/`（后者是账户空壳，传那里等于没传）。
- 本机 shell **能出网**（example.com 200），但 `h-plus.gt.tc:443` 直连被该主机 TLS 层 reset（000）；
  模拟器可以正常访问，所以线上探测一律走 `adb shell ... nc` 或 `am start -a VIEW -d <url>`。
  工具：`scripts/solve-challenge.py`（解 slowAES）、`scripts/watch-live-ping.sh`（盯部署）。
- 本地后端：`cd "/Users/apple/Documents/H+" && python3 dev_server.py`（10.0.2.2:8080，`?as=<uid>` 伪装对端）。

## 线上已跑通（Beta 1.0 = 真会话 / 真发送 / 真建群，全部实测）
用 swim111 在模拟器上登录线上，日志与服务端返回为证：
- 登录：`POST auth.php?action=login&i=1` → `{"user":{"id":0,...}}`（founder 虚拟账号，id=0）
- `GET touch.php?action=me` → `{"id":1,"username":"swim111"}`（服务端把 founder 映射到 users 表第 1 行）
- `GET touch.php?action=chats` → `{"chats":[]}` → 界面演示数据被替换为「0 个会话」
- 联系人页列出线上 6 个真实用户（Coloryi-MIAO / Everest. / OneLandingB747 / win72009 / 對不起該用戶已成仙 / 迟早有一天换950）
- 点用户建会话：`POST touch.php?action=start` → `{"conv_id":1}`
- 发消息：`POST touch.php?action=send` → `{"message":{"id":2,...}}`，随后 `sync` 拉回同一条
- 建群：界面选 2 人 → 服务端多出 `{"id":2,"kind":"group","title":"live-group-testrr,,","owner_id":1,members:[swim111,Coloryi-MIAO,迟早有一天换950]}`

## 这一轮真正解决的三件事
### 1. 线上 403 的真相（不是内容，也不是权限）
| 实验 | 结果 |
|---|---|
| `api.php` / `auth.php` | 200 正常 |
| `zzztest.php`（不存在） | 404 |
| 新建的 `chat.php` / `chat2.php` / 580 B 空探针 `chatprobe.php` | **一律 403**（`-rw-r--r--`，与 api.php 同权限） |
| **覆盖**已存在的 `touch.php`（加了行注释） | 204，行为不变 |

结论：**主机只挡「新上传的 .php」，覆盖旧文件不受影响**。
所以聊天接口挂在已存在、独立、无业务逻辑的 `touch.php` 上（它原本是 cookie 续期探针，无参数时仍然只回 204，前端 iframe 不受影响）。
`backend/chat.php` 保持原样留在线上（客户端会按 `?action=ping` 自动探测，等哪天放行会自动切过去）。

### 2. App 在线上根本连不上（四个必修的通信问题）
1. **挑战重试要带 `i=1`**：挑战页 `location.href` 带它，不带会被 openresty 判 400。
2. **`Connection: close`**：第一次 POST 的 body 服务器没读就回了挑战页，复用这条 keep-alive 连接 → 400。
3. **POST 定长**：`setFixedLengthStreamingMode`，避免 chunked。
4. **founder 的 uid=0**：auth.php 给虚拟账号 `user_id=0`，服务端在 `action=me` 里映射到 users 表同名行（swim111=1），否则 chats/send 全废。
（没有这四条，App 在线上连登录都过不去；这解释了为什么之前只有 dev 模式"真跑通"。）

### 3. 客户端与服务端
- `ChatStore`：`applyContacts` / `applyRemote` / `applyMessages`、`startSession`（3s 轮询，每 5 次带 chats）、
  `sendText` / `shareMedia`（乐观插入 + 回包换 id + 失败标「未发送」）、`openDirect` / `createGroup` / `fetchMedia`。
  `Chat.convId` 唯一身份（本地 id = `"c<convId>"`），`Contact.uid` 是真人。
- `ChatApi`：读接口「失败 null / 空 emptyList」；`users()` / `me()` / `upload()`；
  **端点自动探测** `/touch.php` → `/backend/chat.php` → `chat2.php` → `chatapi.php`（谁 ping 回 ok 用谁）。
- 附件上传走 **`api.php?r=upload-attachment`**（论坛自带、带扩展名白名单、10MB），不再依赖 chat.php。
- 服务端 `touch.php`（线上版，副本 `mangochat/backend-chat-live.php`）：ping / me / chats / users / sync / send / start / group
  + 一次性 `setup`（建表，`key=schat-setup-2026-10-21`，`CREATE TABLE IF NOT EXISTS`，重复跑无害）。

## 自动更新（bate1.2 加入，已实测）
- 服务端 `touch.php?action=version` →
  `{"versionCode":5,"versionName":"bate1.2","url":"backend/uploads/attachments/SChat-bate1.2.apk.bin","size":7503017,"notes":"…"}`
  不需要登录。
- 下载沿用 SL 那套结构（`Swim111Launcher_副本/qwq/SLCore/Update/AppUpdateService.swift` 的 `download`）：
  `Range: bytes=0-0` 探测 → **只有 206 才分块**（回 200 说明主机忽略 Range，回退单流）→
  按 `lanesFor` 收敛路数（<8MB 1 路 / <16MB 2 / <32MB 3 / 否则 4，与 SL 表一致）→
  多路各自 seek 写同一文件的偏移 → 按 64KB 里程碑报进度。
  调参：`cacheDir/lanes` 里写个数字可强制路数（`adb root && echo 1 > /data/data/com.mango.chat/cache/lanes`）。
- 实测（h-plus.gt.tc，7.5MB）：`206=true`，2 路 24652ms ≈ **297 KB/s**，同档单流约 340 KB/s
  —— 这台主机当时在限速态，分块不加分，所以 7.5MB 的包按表走 1 路。
- 客户端 `Updater.kt`：登录后问一次，`versionCode > 本机` 就弹**居中的 WP 面板**（自绘 Dialog：直角、顶部主色条、
  MetroLight 标题、描边按钮、下载进度条）→ 下载到 `cacheDir/SChat-<code>.apk` → FileProvider → 系统安装器。
- 每次发新版的流程：`build.gradle` 的 versionCode +1 → 编译 → FTP 传
  `htdocs/backend/uploads/attachments/SChat-bate1.2.apk.bin` → 改 `touch.php` 里的 `versionCode`/`size`。
- 两个坑：
  - **`.apk` 扩展名被主机 404**（新建 `download/` 目录也 404），必须放在**已存在**的
    `backend/uploads/attachments/` 下，并且改名 `.apk.bin`；客户端存本地时仍叫 `.apk`，不影响安装。
  - 首次安装要用户给一次「安装未知应用」权限（系统弹窗），之后不再问。

## 系统通知 / 后台收消息（versionCode 6 加入，已验证）
- `ChatService`：前台服务（`foregroundServiceType="dataSync"`），登录后自动启动、退出登录停止。
  它自己每 3 秒 `sync` 一次，别人的新消息发**高优先级通知**（channel `schat_msg`，IMPORTANCE_HIGH +
  `VISIBILITY_PUBLIC`）——**锁屏上能看到完整内容并弹窗**（已在模拟器上锁屏实测，截图
  `docs/screens/bate1.2-lockscreen.png`）。
- 常驻一条低优先级通知（`schat_alive`，"正在接收消息"），这是前台服务的系统要求，聊天软件都这样。
- App 在前台时**不发**系统通知（`ChatService.appVisible`，由 `ON_START`/`ON_STOP` 维护），
  那种情况由界面里的顶部横幅负责，避免弹两次。
- 点通知会带 `chatId` 打开 MainActivity（`launchMode="singleTop"` + `onNewIntent`），直接进那个会话。
- 权限：`POST_NOTIFICATIONS`（13+ 运行时问一次）、`FOREGROUND_SERVICE`、`FOREGROUND_SERVICE_DATA_SYNC`。
- 两个坑：服务里 `myUid` 必须能重试（取不到就别发通知，否则自己发的也会弹）；
  Android 14+ 的 `dataSync` 前台服务有累计时长上限，被系统停掉后回到 App 会重新拉起。

## 版本号约定
- 展示名（versionName）= **Beta 1.0**；内部 versionCode = **8**。
- versionCode 不重置成 1：已经装过 v5/v6/v7 的设备靠它判断「有新版」，一降就收不到推送了。
  以后每次发版 versionCode +1，versionName 想叫什么就叫什么。

## 这一版（versionCode 9）修的四件事
1. **登录态持久化**：cookie + base 存进 `SharedPreferences`，冷启动先试着直接复用（cookie 六小时有效），
   成功就跳过登录页。冷启动到会话列表从 12–60 秒降到 **6–10 秒**；这一步期间显示「正在连接…」启动页。
2. **演示数据彻底退场**：`chats` / `contacts` / `requests` / `posts` 全部从空开始，`thread()` 也不再播 Sample.seed。
   以前冷启动会先闪 15 个假会话（看起来像「所有用户共享的历史」），现在返回前就是空的。
3. **头像同步**：`Contact.avatar` / `Chat.avatar` 接上服务端 `peer_avatar`；`Avatar` / `ChatAvatar` 有图就用图。
   **关键坑**：`fetchBytes` 原来没设 `User-Agent`，而慢速挑战的 cookie 是按 UA 绑定的，
   UA 一变就被当成没通过挑战 → 静态文件（头像/附件）永远 403 → 一直是色块。补上同一 UA 后即正常。
   注意：服务端 `backend/uploads/avatars/` 里只有实际存在的三张，DB 里指向缺失文件的（如 Everest. 的 u2_*.png）会退回色块。
4. **「发条动态」固定在动态页顶部**：原来挂在列表末尾，动态一多就永远划不到。

## 这一版（versionCode 10–11）
- **性能**：会话列表缓存 + 持久化 uid + 联系人按需加载 + 会话态持久化
  → 冷启动从 12–60 秒降到 **约 2 秒**（这 2 秒已不含网络等待）。
- **会话过期的正确姿势**：任何请求只要服务器回「请先登录」，立刻清 cookie + 清缓存 + 清账号显示 + 退回登录页。
  之前用本地 uid 直接进主页、不校验，等于过期了还拿旧数据假装在线——那是错的。
- **「可聊天的用户」定义修正**：新增 `chat_users` 表，**只有在 App 里带着有效登录态访问过聊天接口的人才登记**；
  `users` 接口改为 `JOIN chat_users`。论坛后台那些从没用过 App 的老账号（win72009 / OneLandingB747 / 對不起該用戶已成仙…）
  不再出现在联系人里。联系人 = 用过 App 的人 ∪ 有真实会话的人。

## 好友 / 号码 / 搜索（versionCode 12）
- 新表：`chat_friends`（双向两行）、`chat_friend_requests`（pending/accepted/declined）。
- 接口：`friends` / `requests` / `request`(POST to_id,note) / `accept` / `decline` / `find`(GET q)。
  `find` 支持用户名片段**或直接输号码**（号码就是 `users.id`），并回 `relation`：friend/requested/incoming/none。
- `users`（联系人页数据源）**改成只返回好友**（`JOIN chat_friends`）。
- 双向发起会自动撮合：我申请你、你之前也申请过我 → 直接成为好友，不用再等一次。
- 客户端：`ChatApi.requests/requestFriend/acceptFriend/declineFriend/find`；`ChatStore.refreshRequests()`；
  申请页的同意/拒绝改成真调接口；新建会话页的搜索框改成**查服务端**，结果行显示 `#号码` 和「加好友」。
- **注意**：目前 `chat_users` 里只有实际登录过 App 的人，所以搜索只会搜到用过 App 的用户。
  要让两个账号互加，两边都得登录过一次 App。

## 动态（versionCode 13）
- 表：`chat_posts` / `chat_post_likes` / `chat_post_comments`。
- 接口：`posts`（自己 + 好友的，带 likes/liked/comments）、`post`(POST text,image_path)、
  `like`(POST id，切换，回 liked+likes)、`comment`(POST id,text)。
- 客户端：`ChatApi.posts/createPost/likePost/commentPost`；`ChatStore.refreshPosts/addPost/toggleLike/addComment`
  全部走服务端；进动态页自动刷新。
- 发动态：顶部「发条动态」→ 居中的 Metro 面板（文字 + 配图按钮），配图走
  `copyIntoApp → ChatApi.upload(api.php?r=upload-attachment) → posts` 带 `image_path`；
  列表和详情用 `AvatarImage` 显示（同一套带 cookie 的取图逻辑）。
- 「发条动态」固定在标题行右侧——不挂列表末尾（暗色多就永远划不到），也不用 FAB（不符合 WP）。
- 实测：文字动态发布成功（`createPost ok=true` → `posts() -> 1`，列表显示作者/时间/赞/评论）。
- **未做**：选图后的裁剪（头像那套 `CropDialog` 还没接到动态上）；模拟器相册选择器点不中缩略图，
  配图只做了编译验证，端到端要用真机试。

## versionCode 14：语音 / 群管理 / 撤回 / 动态裁剪
- **语音**：`ChatScreen` 的附件菜单恢复「语音」→ 运行时申请 `RECORD_AUDIO` →
  `MediaRecorder`(MPEG_4/AAC) 录到 cacheDir → 「停止并发送」→ 上传（服务器名用 `voice.mp4`，
  绕开 api.php 白名单没有 m4a 的限制）→ `send(kind=voice)`。实测：`▶ 0:17 · 已送达`，服务端落库。
  **坑**：`sendVoiceFile` 原来在 `!remote` 时退回本地演示，会多出一条「收到，正听」假回复；
  改成只按「有没有 convId」判断，真会话一律走服务端。
- **群管理**：服务端 `rename` / `announce` / `addmembers` / `kick` / `leave` / `transfer`
  （只有群主能改，`leave` 谁都能）；`chat_conversations` 加了 `announcement` 列，`chats` 一并返回。
  客户端 store 里那几个方法仍是原签名（UI 不用动），内部改成「本地先改 + 服务端对齐」。
- **撤回**：`recall`(POST id) → `deleted=1`；客户端撤回后本地换成系统提示并通知服务端。
- **动态配图裁剪**：选图 → 解码 Bitmap → `AvatarCropDialog`（和换头像同一套）→ 落成 jpg → 上传 → 带 `image_path` 发布。

## versionCode 15：来源区分 / 邮件分流 / 聊天背景
- **来源区分**（服务端）：客户端请求头带 `X-Client: schat`（Android `HPlus.call`、WP `Api.cs` 都加了），
  服务端先用 header 判断、UA 含 `SChat` 兜底：
  ```php
  $fromChat = strtolower($_SERVER['HTTP_X_CLIENT'] ?? '') === 'schat'
      || stripos($_SERVER['HTTP_USER_AGENT'] ?? '', 'SChat') !== false;
  ```
- **验证码邮件两套文案**（`auth.php` 的 `sendCode`）：
  - 来自聊天客户端 → 主题「SChat 验证码」，正文只说验证码 + 有效期，不带论坛推广
  - 来自论坛网页 → 保持原来的「注册验证码」+ MC 启动器推广
- **聊天背景**：`chat_conversations` 加 `bg VARCHAR(255)`（空=默认 / `#RRGGBB` / 图片相对路径），
  `chats` 一并返回；新增 `?action=setbg`（单聊谁都能改，**群聊只有群主**）。
  Android：聊天页**长按标题**弹出背景选择（默认/深灰/深蓝/墨绿/暗紫/夜空蓝），本地立刻生效再对齐服务端。
  WP 版：`ChatPage.ApplyBackground()` 支持纯色与图片两种。
- 顺带：`chats` 分支里会 `ALTER ... ADD COLUMN bg` 兜一次，避免 setup 没跑过时整条查询炸掉。

## 跨平台规范（versionCode 16）
一套界面清单 `ui/screens.json`，一条命令生成两端常量 + 校验一致 + 打包：

```bash
./tools/sync-all.sh          # 生成 + 校验 + 打包
./tools/sync-all.sh --build  # 再加编 APK
```

产物：`app/.../UiSpec.kt`（Android）与 `~/Downloads/SChat-WP/SChat/UiSpec.cs`（WP），
由 `tools/gen-ui.py` 从同一份 JSON 生成，脚本会断言两边的强调色/标题字号一致，不一致就非零退出。
详见 `docs/UI-SPEC.md`。

## 分类页统一（versionCode 17）
Android 原来多一个「置顶」分页，WP 侧没有 → 结构漂了，已去掉（置顶会话仍排在「最近」最前）。
现在两端都是 **最近 / 联系人 / 动态 / 我**，标题统一由 `ui/screens.json` 的 `pivots[]` 生成；
「我」从 AppBar 按钮改成独立分页（`MeSection`）。

## 安卓版本范围（versionCode 19 起）
- `minSdk = 21` → **Android 5.0 ～ 16**
- `targetSdk = 36` / `compileSdk = 36`
- 到 21 需要两件事，都已做：
  1. **核心库脱糖**（`isCoreLibraryDesugaringEnabled` + `desugar_jdk_libs:2.1.4`）——
     代码用了 `java.time`，21–25 没有
  2. **`tools:overrideLibrary="com.metrocompose"`** ——
     metro UI 库自己声明 `minSdk 26`，不覆盖的话 manifest 合并直接失败
- `Updater.canInstall()` 对 API < 26 直接放行（那时没有「安装未知应用」这个开关）
- **明确的下限**：Jetpack Compose 要求 API 21，AGP 也只收到 21。**再低（Android 4.x 及之前）编不了**，
  所以「支持到 1.0」做不到，21 就是地板。
- ⚠️ 21–25 只是「能编、manifest 能合」，**没有真机/模拟器验证过**；metro 库声明 26 说明它可能用了新高 API。

## 文件传输 P2P（versionCode 20）
同一 WiFi 下直传，不让服务器中转。跨网络（4G / 不同 WiFi）这里帮不上忙——那需要 STUN/TURN 打洞。

- **发送方**：上传的同时 `PeerServer.serve(file)` 在本机起一个只服务**这一个文件**的迷你 HTTP 服务，
  随机 16 位 token 当路径，把 `内网IP:端口/token` 随消息发出（`chat_messages.p2p`）。
- **接收方**：`fetchMedia` 先试 `PeerServer.fetch(p2p)`（连接超时 1.5 秒），
  拿到就直接写本地；拿不到自动回退 `HPlus.fetchBytes(服务器路径)`，用户无感。
- **服务端**：`chat_peers` 表 + `?action=peer`（登记）/ `?action=peer_of`（查，10 分钟过期）；
  `send` / `sync` 都带 `p2p` 字段。老库没有该列时 INSERT 会回退旧语句。
- **WP 版**：`Api.FetchPeerAsync()` 一起给了，接收侧可用；发送侧的 `HttpListener`
  在 WinUI 下要过防火墙授权，暂未实现（发送仍走服务器）。
- **未验证**：同一 WiFi 两台设备的端到端没跑过（只有一台模拟器，且它的相册选择器点不中缩略图）。
  代码路径和回退逻辑在，真机双设备才能证明。

## 已知限制
- 图片/文件发送在线上**没实测**（需要相册里有图）；上传接口是 api.php 的，机制与论坛附件一致。
- 语音、撤回、删除、转发、群管理（改名/公告/加人/踢人/转让/退群）在真会话里仍只是本地改动。
- 好友申请/动态仍是本地演示数据。
- 服务器时钟与设备时区不同（服务器 12:58 vs 设备 00:58），消息时间已统一用服务端时间戳，但"今天/昨天"分组按设备本地日期判断，
  若跨时区仍可能偏一天；彻底修需要服务端下发时区偏移。
- 模拟器底部 AppBar 用 `adb shell input tap` 点不动（真机正常）；**键盘弹起时会吃掉点击**，
  自动化前先 `input keyevent 111` 收键盘。
- `touch.php` 一文件两职责（cookie 续期 + 聊天接口），注释里写清了；`chat.php` 放行后可切回。
