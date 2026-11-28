# SChat 模块化重构计划

> 参照：**你自己的 `Swim111Launcher`**（`~/Downloads/Swim111Launcher_副本`，424 个提交，
> 已经从那堆东西重构成分层干净的项目）。你给它定的三条规矩，SChat 照搬：
> 1. **目录即分层**（App / Features / Core / Infra / UI / Models）
> 2. **不用 DI 容器**，跨层依赖用构造器默认参数
> 3. **文档只描述真实存在的结构**，不写蓝图
>
> 这几条不是外部规范，是你自己项目里已经验证过、并且专门写进 ARCHITECTURE.md 的结论——
> 包括那条「ModuleContext 注册表已判定不适用，要重提模块化先回答它比构造器默认参数多解决什么问题」。

---

## 现状（重构前）

```
app/src/main/java/com/mango/chat/     ← 所有 .kt 平铺在一个包里
  Data.kt            1,618 行   ← ChatStore 什么都干
  ChatScreen.kt      1,224 行
  MainActivity.kt      709 行
  ChatsScreen.kt       706 行
  Ui.kt                663 行
  ChatApi.kt           631 行
  ...（共 9,780 行）
```

问题：
- `Data.kt` 一个类承载会话、消息、联系人、好友、动态、媒体、群管理、撤回、背景……
- 没有分层，网络/存储/UI 互相直接引用
- **没有版本控制**（连 git 都没有，改坏了只能靠备份）

---

## 目标结构

```
app/src/main/java/com/mango/chat/
├── App/                 入口与装配
│   ├── MainActivity.kt
│   └── AppNav.kt              屏幕定义、导航
├── Core/                领域模型（纯数据，不依赖 Android）
│   ├── Models.kt              Chat / Message / Contact / Post / FriendRequest
│   └── Time.kt                时间戳解析与显示规则
├── Store/               状态仓库（Data.kt 拆开后）
│   ├── ChatStore.kt           装配根 + 共享状态
│   ├── StoreChats.kt          会话列表、置顶、免打扰
│   ├── StoreMessages.kt       收发、同步、已读、撤回
│   ├── StorePeople.kt         联系人、好友申请、拉黑、备注
│   ├── StoreFeed.kt           动态、点赞、评论
│   └── StoreMedia.kt          媒体收发、分块、做种
├── Infra/               基础设施实现
│   ├── Net/                   HPlus.kt、ChatApi.kt
│   ├── Transfer/              ChunkTransfer、BlobFetcher、PeerServer
│   ├── Media/                 ImageShrink、AvatarImage、CropDialog
│   ├── Service/               ChatService（前台服务）
│   └── Update/                Updater
├── Features/            按功能切分（每块含自己的 Composable）
│   ├── Auth/
│   ├── Chats/
│   ├── Chat/
│   ├── Contacts/
│   ├── Feed/
│   ├── Profile/
│   └── Update/
├── UI/                  可复用组件（Metro 封装、气泡、头像、对话框）
└── gen/                 生成物（UiSpec.kt），标注「不要手改」
```

依赖方向**单向**：

```
Features → Store → Core
    ↓         ↓
   UI      Infra（Net / Transfer / Media / Service）
```

禁止反向：`Core` 不许引用 `Store`，`Infra` 不许引用 `Features`。

---

## 执行阶段（每阶段必须编译通过 + git commit）

### P0 建立版本控制（前提，不做完不许动代码）
- `git init`，`.gitignore` 排除 `build/`、`.gradle/`、`local.properties`、`*.keystore`
- 全量提交一次作为基线，打 tag `pre-refactor-v30`
- **这一步最重要**：没有基线就没有回滚能力

### P1 建目录 + 平移文件（不改一行逻辑）
- 按目标结构建包，文件挪过去，只改 `package` 声明和 `import`
- 每挪一批编译一次
- 风险低，但不能省——它把「结构」和「逻辑改动」彻底分开

### P2 拆 `Data.kt`（最高风险，最后做核心部分）
按职责拆成 `Store/` 下 6 个文件：
- 先拆出**纯数据/纯函数**（`Models`、`Time`）——零风险
- 再拆 `StoreFeed`（动态）和 `StorePeople`（联系人）——自成体系，依赖少
- 最后拆 `StoreMessages` / `StoreChats` / `StoreMedia`——它们互相引用最多
- `ChatStore` 保留为装配根：持有共享状态（`chats`、`threads`、`contacts` 等），
  把操作委托给各 `StoreXxx`（构造时传入 `ChatStore` 或所需状态）

**每个子步骤都要能编译 + 能跑通冒烟测试**，不能一口气拆完再编。

### P3 拆大 UI 文件
- `ChatScreen.kt` → `Features/Chat/` 下拆成 `ChatScreen` / `MessageBubble` / `Composer` / `MediaBodies`
- `ChatsScreen.kt` → `Features/Chats/` 下按 5 个分类页拆
- `Ui.kt` → `UI/` 下按组件拆
- 纯搬运，不改行为

### P4 补文档（对齐参考项目的形态）
- `ARCHITECTURE.md`：**只写当前真实结构**，分层表格 + 依赖方向 + 已知的单例
- `CHANGELOG.md`：从 v30 开始记，每天/每版一条
- `HANDOVER.md`：给下一个接手的人的入口说明
- `README.md`：怎么编、怎么部署、怎么发版

### P5 同步工具
- `tools/gen-ui.py` 输出路径跟着新包结构改（`gen/UiSpec.kt`）
- `docs/NEXT-SESSION.md` 的代码结构速查表更新

---

## 跨平台：一行命令出 WP 版

**已有的**：`ui/screens.json` + `tools/gen-ui.py` 生成两端常量（`UiSpec.kt` / `UiSpec.cs`），
`tools/sync-all.sh` 一条命令：生成 → 校验一致 → 打包 WP 源码。

**能做到的**：色值、字号、行高、页面清单、接口映射这些**会漂的规格**，一处改两端同步。

**做不到的（必须承认）**：Compose 的 Composable 和 WinUI 的 XAML 不是一一对应的，
无法从一份代码生成两套完整 UI。所以跨平台的正确做法是
「**共享规格 + 各自渲染 + 脚本校验一致性**」，而不是「生成 UI 代码」。

重构要保证这一点不被破坏：`ui/screens.json` 与 `tools/` 保持独立于 Android 包结构，
重构后 `./tools/sync-all.sh` 必须仍然一条命令可用。

---

## 验收标准

1. `./gradlew :app:assembleRelease` 通过
2. APK 装上能正常登录、收发消息、看图、发文件（冒烟测试四项）
3. `./tools/sync-all.sh` 一条命令成功
4. `git log` 能看到分阶段的提交历史（至少 P0–P4 各一个）
5. `ARCHITECTURE.md` 里写的每个目录都真实存在，且职责描述与代码一致
6. 没有任何文件的职责是「什么都干」——单个文件不超过 600 行

---

## 明确不做

- 不引入 DI 容器（参考项目的教训：注册表最后会被判定不适用）
- 不拆 Gradle 多模块（单 module + 目录分层已足够，拆子模块会让发版流程变复杂）
- 不改任何功能行为——重构期间只搬代码，不加功能
