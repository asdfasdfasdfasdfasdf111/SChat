# ARCHITECTURE

本文件**只描述当前真实存在的结构**。没有的东西不写，规划中的东西写进 `docs/STATUS.md` 的未完成清单。

## 一句话

单 Gradle module（`com.android.application`），Kotlin + Jetpack Compose，
编译期用 **package 分层**得到模块化，**不用 Gradle 多模块、不用 DI 容器**。
依赖靠构造器默认参数注入（本项目既定风格）。

## 分层与依赖方向

```
app  ──▶ feature ──▶ store ──▶ core
 │          │          │
 │          └──▶ ui ───┘
 └──────────────▶ infra ──▶ core
```

- `core` 不知道任何人。纯数据 + 纯函数。
- `infra` 不认识 Compose（11 个文件 `androidx.compose` import 数全为 0，这是重构时刻意守住的）。
- `ui` 不认识 `store`（`Ui.kt` 时代就零 `ChatStore` 引用，拆分后保持）。
- `store` 不依赖 `ui` / `feature`。
- `feature` 只通过 `ChatStore` 门面拿数据，不直接碰 `StoreXxx`。

## 各层职责

### core/（120 行）
`Model.kt` —— 12 个类型：`Contact` / `Chat` / `ChatKind` / `Message` / `MsgKind` /
`Delivery` / `Incoming` / `FriendRequest` / `Comment` / `Post` / `HitKind` / `SearchHit`。
用 `androidx.compose.ui.graphics.Color`（`Chat.color` / `Contact.color`），因此 core 依赖 compose 的类型，
但不依赖 compose runtime。

### infra/（约 2,300 行）
| 子包 | 文件 | 职责 |
|---|---|---|
| `net/` | `HPlus.kt` 330 | h-plus 账号层：登录/注册/头像/cookie/**slowAES 挑战**求解 |
| | `ChatApi.kt` 727 | `chat.php` 客户端：会话/消息/动态/好友/备注/举报/搜索/分块 |
| `transfer/` | `ChunkTransfer.kt` 155 | 文件分块中转，`encode` 产出 `chunk:<blob>/<total>/<size>/<name>` |
| | `BlobFetcher.kt` 182 | 按 hash 从 PeerServer 或服务端取 blob |
| | `PeerServer.kt` 180 | 局域网做种 HTTP 服务端，`GET /h/<hash16>` |
| `media/` | `ImageShrink.kt` 81 | 上传前压缩：`forChat` 1600px/85、`forPost` 1080px/82 |
| | `VoicePlayer.kt` 140 | 语音播放器，`MediaPlayer` 单实例 |
| `service/` | `ChatService.kt` 251 | 前台保活 Service + 通知 + 后台预取 |
| | `Updater.kt` 289 | 自更新：检查/多车道下载/安装 |
| `prefs/` | `LocalPrefs.kt` 16 | SharedPreferences 包装 |

**已知反向依赖**：`service/ChatService.kt` 里有 `import com.mango.chat.MainActivity`
（两处 `PendingIntent::class.java`）。这是为了让 `MainActivity` 能留在根包、manifest 零改动而刻意保留的。

### store/（约 1,500 行）
```
StoreState   73   全部可变状态（chats/threads/pending/remote/myUid/lastMsgId/nextTemp/hidden/palette…）
StoreBase   181   被多方复用的工具：contact/thread/update/bump/bumpPreview/system/clock/
                  chatIdFor/convIdOf/colorFor/initialsOf/stampOf/timeLabel/previewOf/localGroup
StoreChats  310   会话列表 + 群管理（含 dissolveGroup / transferOwner / setAdmin）
StoreMessages 352 发送（文本/图片/文件/语音）+ 撤回 + 转发 + 媒体拉取
StorePeople 103   联系人 + 好友申请 + 备注名 + 举报
StoreFeed    87   动态流 + 点赞 + 评论
StoreSearch  58   本地搜索 + 服务端搜索
StoreSync   261   服务端会话映射 + applyMessages + 轮询
ChatStore   129   门面：68 个 public 方法同签名转发给上面各域
Sample/Replies    演示数据与假回复语料（本轮未动，来源有争议，见 PROGRESS）
```

**门面铁律**：`ChatStore` 对外的公开签名一个都不许变，30 多个 UI 文件在用。

### ui/（1,000 行）
`Atoms` 117 / `Modifiers` 89 / `Tiles` 166 / `Chrome` 136 / `SubPage` 93 / `Forms` 165 /
`AvatarImage` 81 / `CropDialog` 153。零 `store` 依赖，可直接复用。

### feature/（约 4,800 行）
```
auth/AuthScreen        409   登录注册
chats/ChatsScreen      686   首页：公共频道/我/最近/置顶/联系人/动态
chats/SearchScreen     275   本地 + 服务端搜索
chat/ChatScreen       1255   单会话：气泡/输入框/录音/附件
chat/GroupInfoScreen   506   群信息 + 成员管理 + 群文件
chat/CreateGroupScreen 160   建群
contacts/NewChatScreen 299   发起会话 / 搜人
contacts/RequestsScreen 77   好友申请
feed/PostScreen        206   动态详情
profile/{Me,Profile,Settings}Screen  225/180/206
```

### app/（901 行）
`App.kt` 570（`rememberStore` / `LoginGate` / `Navigator`）/ `Nav.kt` 43（`Screen` 路由编解码）/
`Shell.kt` 248（横幅、更新弹窗、在线态、可见性副作用、`clearAccountFootprint` 登出清理）。

### 根包（82 行）
`MainActivity.kt` 40（Activity 骨架，manifest 注册的是 `.MainActivity`）、
`UiSpec.kt` 42（**代码生成产物**，由 `tools/gen-ui.py` 从 `ui/screens.json` 生成，不要手改）。

## 分层体检（报事实，不下判决）

`tools/check-layers.py` 每次 `sync-all.sh` 都跑，但它**只判两种东西**——因为只有这两种是结构事实，
不是口味：

| 级别 | 判什么 | 为什么能判死 |
|---|---|---|
| **error** | 层间**循环依赖** | A 要 B、B 要 A：任何拆法都编不过或没法独立测试 |
| **error** | `core/` 引用任何上层 | 共享内核一旦指向上层，所有层都被拖进来 |
| note | 形如 `ui → infra`、`feature → store` 的跨层引用 | **判不了**：可能是没抽接口，也可能本来就该这么写。只列出来给人看 |

这条区别是刻意的。给机器一张「什么算越层」的表，它就能证明任何仓库都在越层——
规矩对人成立，因为人能自己判断例外；对机器不成立，机器只会照着表下结论。

所以默认退出码是 0（有 note 也照样过），只有真出环或 core 反向才拦。
发布前想严一点自查，用 `python3 tools/check-layers.py --strict`。

2026-11-28 实测（当前树）：

| 层 | 文件 | 行数 |
|---|---:|---:|
| `app` | 3 | 902 |
| `feature` | 13 | 5,358 |
| `ui` | 9 | 1,150 |
| `store` | 10 | 2,288 |
| `infra` | 13 | 3,352 |
| `core` | 1 | 126 |
| 包根（故意留） | 2 | 84 |

结果：**没有环，`core/` 也没指向任何人**；另有 44 处跨层引用（`feature→ui` 13、`feature→store` 9、
`store→infra` 9、`feature→infra` 7 等），按设计方向本来就该存在，列出仅供人看。

包根那两个文件是故意不挪的——`MainActivity.kt` 被 `infra/service/ChatService.kt` 硬编码引用，
`UiSpec.kt` 是生成物，两边都不属于任何一层。

## 后端

单文件 `backend-chat-live.php`（**本地这份是权威副本**，线上部署为 `touch.php`）。

线上主机约束（踩过的坑）：
- 新建 `.php` 一律 403（恶意扫描），所以**所有端点都在 `touch.php` 这一个文件里**，靠 `?action=` 分发
- `.apk` 扩展名 404，所以 APK 存成 `SChat-bate1.2.apk.bin`
- 宿主机**连不上** `h-plus.gt.tc`，只能用模拟器里的 App 验证
- FTP 偶尔截断上传 → 每次上传后必须读回比对 SHA256

## 跨平台产物

`ui/screens.json` + `tools/gen-ui.py` → `UiSpec.kt`（Kotlin）与 `UiSpec.cs`（WinUI）。
`tools/sync-all.sh` 串起来。

## 工具

| 脚本 | 用途 |
|---|---|
| `tools/release.py` | 一键发版：构建 → 上传 APK → 读回校验 → 改写 version 端点 → 部署 touch.php → 桌面副本 |
| `tools/gen-ui.py` | 从 `screens.json` 生成 `UiSpec` |
| `tools/sync-all.sh` | 跨平台同步 |
| `tools/winbridge.py` | Windows 侧桥接 |
