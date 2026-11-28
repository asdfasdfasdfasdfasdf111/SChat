# 重构执行规格（REFACTOR-EXEC）

本文件是**施工图**，不是架构说明。方向由人定，子代理照此执行，主代理验收。
施工完成后才写 `ARCHITECTURE.md`，且只描述届时真实存在的结构。

## 0. 铁律

1. **每个阶段结束时必须 `./gradlew :app:compileDebugKotlin` 通过，并单独 git commit。**
   一个阶段一个提交，任何阶段编译不过就不许进入下一阶段。
2. **只平移，不改行为。** 这一轮不优化逻辑、不删死代码（`RangeDownloader` 除外）、
   不合并重复实现。行为变更留给功能阶段。
3. **按包分批，不按主题分批。** 每个子代理只拿一个阶段、一份文件白名单。
4. 禁止 Gradle 多模块（用户明确否决）。模块化 = 单 module 内的 package 划分。
5. 禁止 DI 容器。依赖走**构造器默认参数**，这是本项目的既定风格。

## 1. 目标包结构

```
com.mango.chat/
├── core/         纯数据与纯函数，零 Android UI 依赖
│   ├── Model.kt        Contact/Chat/Message/Post/Comment/FriendRequest/SearchHit
│   │                   + ChatKind/MsgKind/Delivery/HitKind/Incoming
│   ├── Ids.kt          chatIdFor / convIdOf / contactIdFor
│   ├── Format.kt       initialsOf / stampOf / timeLabel / humanSize / palette / colorFor
│   └── Accents.kt      accentNamesZh + accentColors
├── infra/        没有 Compose import（已核实 11 个文件全是 0）
│   ├── net/            HPlus.kt, ChatApi.kt
│   ├── transfer/       BlobFetcher.kt, ChunkTransfer.kt, PeerServer.kt
│   ├── media/          ImageShrink.kt, Uri.kt, Files.kt
│   ├── service/        ChatService.kt, Updater.kt
│   └── prefs/          LocalPrefs.kt, Prefs.kt
├── store/
│   ├── StoreState.kt   所有共享可变状态集中于此（见 §2）
│   ├── ChatStore.kt    门面：对外公开 API 全部保留原名，内部委托给下面几个
│   ├── StoreChats.kt   会话列表 / 群管理 / 未读 / 置顶
│   ├── StoreMessages.kt 发送 / 撤回 / 转发 / 删除 / 媒体拉取
│   ├── StorePeople.kt  联系人 / 好友申请 / 备注名
│   ├── StoreFeed.kt    动态流 / 点赞 / 评论
│   └── StoreSearch.kt  本地搜索 + 服务端搜索
├── ui/           通用 Metro 组件，零 Store 依赖（已核实 Ui.kt 命中 ChatStore = 0）
│   ├── Atoms.kt        Avatar / Overline / OnlineDot / UnreadBadge / onAccent / SendArrow
│   ├── Modifiers.kt    metroPress / popIn / DaySeparator
│   ├── Tiles.kt        ChatAvatar / ChatTile / PersonTile / AccentSwatch
│   ├── Chrome.kt       Hint / SectionLabel / Hairline / ActionTile / ThemeTile / BackArrow
│   ├── SubPage.kt      SubPageTitleSizes / SubPage / SubPageTitle
│   ├── Forms.kt        ToggleRow / MetroField / InputDialog
│   ├── AvatarImage.kt
│   └── CropDialog.kt
├── feature/
│   ├── auth/           AuthFlow
│   ├── chats/          ChatsScreen + 6 个 section + SearchScreen + IncomingBanner
│   ├── chat/           ChatScreen + ChatHeader/Bubble/Composer + GroupInfoScreen
│   │                   + CreateGroupScreen
│   ├── contacts/       NewChatScreen + RequestsScreen
│   ├── feed/           FeedSection / PostComposer / PostCard / PostScreen
│   ├── profile/        MeScreen / ProfilePage / SettingsScreen
│   └── update/         UpdateDialog
└── app/          MainActivity.kt + Nav.kt + App.kt（MangoChat 拆五段，见 §5）
```

## 2. 共享状态方案（拆 Data.kt 的先行决策）

原 `ChatStore` 有 7 个字段被所有子 Store 交叉使用：
`chats` / `threads` / `pending` / `remote` / `myUid` / `nextId` / `lastMsgId`。

**方案：新建 `store/StoreState.kt`，把这 7 个字段 + `contacts` / `requests` /
`posts` / `hotPosts` / `typing` / `banner` / `activeChat` / `seq` / `nextGroup` /
`nextPost` / `replyIndex` / `hidden` 全部收进一个 `@Stable class StoreState`。**

```kotlin
@Stable
class StoreState(
    val scope: CoroutineScope,
    val mediaDir: File?,
    // …状态字段全部在这里，类型与默认值照抄原 ChatStore
)
```

各子 Store 一律写成：

```kotlin
class StoreChats(private val s: StoreState = StoreState()) { … }
```

`ChatStore` 变成门面：

```kotlin
@Stable
class ChatStore(val state: StoreState = StoreState()) {
    private val chats = StoreChats(state)
    private val messages = StoreMessages(state)
    // …把原来所有公开函数原地保留为转发
    fun openChat(id: String) = chats.openChat(id)
    val chats get() = state.chats   // 原来直接暴露的属性也要保持可读
}
```

**约束**：`ChatStore` 对 UI 的公开签名**一个都不许变**，否则 10 个 UI 文件全要改。
UI 文件在这一轮完全不参与重构。

## 3. 阶段划分（每阶段一份白名单，阶段独立提交）

| 阶段 | 内容 | 风险 | 验收 |
|---|---|---|---|
| P1 | `infra/` 9 个文件**整体平移** + 删 `RangeDownloader` + manifest 同步 | 低 | 编译 0 error |
| P2 | `core/`：Model.kt（12 个 data class/enum）+ Ids.kt + Format.kt + Accents.kt，**从 Data.kt 抽出成员函数** | 中 | 编译 |
| P3 | `ui/` 把 Ui.kt 663 行切 6 个文件 + AvatarImage + CropDialog 归位 | 低 | 编译 |
| P4 | `feature/` 按屏平移，含 5 条 UI→Infra 直连的**原样保留** | 中 | 编译 |
| P5 | `store/`：StoreState + 4 个子 Store + ChatStore 门面 | **高** | 编译 + 冷启动拉会话 |
| P6 | `app/`：MangoChat 434 行拆成装配/登录轮询/导航三段 | **高** | 编译 + 冷启动 |

**串行推进**，不并行：Gradle 只有一把构建锁，两个阶段同时编译会互相卡死。
每阶段编译通过并提交后，才派下一阶段。

P1 之所以只移动文件、不抽函数：`chatIdFor`/`convIdOf`/`initialsOf` 等是
`ChatStore` 的**成员**，抽成顶层函数会牵动全部调用点，属 P2。
P1 是零逻辑变更的机械平移，出错也只会是"缺 import"这种编译器能抓到的错。

## 4. P1 的白名单（第一个派出去的活）

新建：`infra/net/{HPlus,ChatApi}.kt`、`infra/transfer/{BlobFetcher,ChunkTransfer,PeerServer}.kt`、
`infra/media/ImageShrink.kt`、`infra/service/{ChatService,Updater}.kt`、
`infra/prefs/LocalPrefs.kt`、`core/{Ids,Format,Accents}.kt`

删除：`RangeDownloader.kt`（183 行，全项目零引用，已核实）

修改：只许改这些新文件的 `package` 行与 `import`。**原文件删除、新文件创建，内容逐字照搬。**

⚠ 关键坑：项目现在**全部是同包隐式引用，0 条 `import com.mango.chat.*`**。
移出根包后，凡是跨包引用的符号都要显式 import。编译器会逐个报 unresolved reference，
照着补即可 —— 这是本阶段唯一的工作量，不要试图"顺手优化"。

## 5. P6 的 MangoChat 拆法

`MainActivity.kt:144–577`（434 行）按职责切：
- L74–113 `Screen` sealed + `encodeScreen`/`decodeScreen` → `app/Nav.kt`
- L149–160 偏好装配 + L161 `store` 创建 → `app/App.kt` 的 `rememberStore()`
- L228–296 登录/轮询状态机 → `app/App.kt` 的 `LoginGate`
- L300–310 `signOutLocally` → `app/App.kt`
- L312+ 导航分发 → `app/App.kt` 的 `Navigator`

## 6. 已知未决（P5 时再定，不要提前动）

- `Sample`（245 行演示数据）能否删：注释说"全部从空开始"，但 `contact()` 仍有兜底。
  **这一轮不删**，原样搬到 `store/StoreState.kt` 隔壁。
- `Replies` + `scheduleReply`（121 行假回复）是否还生效：**这一轮不动**。
- `initialsOf` 两处实现不一致：**这一轮不修**，只把 `Data.kt` 那份搬到 `core/Format.kt`，
  `MeScreen` 那份留在原地。合并是行为变更，属功能阶段。
