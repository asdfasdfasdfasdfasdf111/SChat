# 进度看板（自动推进中）

## 已完成并提交

| 提交 | 内容 |
|---|---|
| `c2980d8` | P1 infra 9 文件进子包，删 183 行死代码 `RangeDownloader` |
| `05d6cdb` | P2 12 个模型 → `core/Model.kt` |
| `7257945` | P3 `Ui.kt` 663 行 → `ui/` 六个文件 |
| `0b70a6f` | P4 12 个页面 → `feature/` |
| `8927d0a` | P5 `Data.kt` 1562 行 → `store/` 十个文件（StoreState+StoreBase+六域+门面） |
| `635f8a5` | S0 发送失败/进度/撤回不重绘（`derivedStateOf`）+ 媒体补 `client_id` |
| `29c9a13` `c10febf` | P6 `MainActivity` 732→40 + `app/{Nav,App,Shell}` + 登出清本地 |
| `370d183` | 后端群管理闭环（admin 标记/管理员放行/leave 拒群主/transfer 降级/dissolve） |
| `dc3f8ea` | 后端拉黑真拦发送 + chunk 块归属保护 |
| （已部署）| 后端 seeds 关系校验 + 全员禁言 mute_all + action 白名单修复 |

后端线上版本：`54226 B`，已验证（App 拉 6 会话、弹窗 25→31）。

## 已知权衡（决定不修，记录理由）

**`chunk_get` 无会话鉴权**：知道 32 位 blob 就能下载。但 blob 是随机 hex 不可枚举，
只能从消息 `filePath` 取到，而消息本身仅会话成员可见。要再加一层需要引入
blob→会话 映射表，收益不抵复杂度。**不修。**

## 第十七~二十二轮战果（全部已提交+编译绿）

| 提交 | 内容 |
|---|---|
| `4955054` | 语音完整落地：能放（VoicePlayer）、录制即压（AAC/32kbps/16kHz）、走 ChunkTransfer、落 mediaDir |
| `ab03717` | 通知四修：免打扰真抑制、预览开关真生效、提示音切静音渠道、API21-23 不再崩、通知 id 去冲突 |
| `ab03717` | 备注名 + 举报 UI 入口（后端和 Store 早就写好，一直零调用） |
| `2c4ebde` | 备注加「清除」入口（输入框清空走不到 setRemark("")） |
| `889a59c` | 后端 sync 支持 before 分页 + conv 过滤（原来只有 since，>500 条的会话中间段永久丢） |
| `277793c` | 种子真正续期（原来 keepSeeding 只 ensureUp+打日志，10 分钟后就没人知道地址） |
| `cd1da4e` | 转发真正发送（原来只本地拷贝一条，对方永远收不到） |
| `5f82136` | 图片/文件也能重发（原来只有语音有分支，其他 else->null 点了没反应） |
| `0c254a8` | 全员禁言真接后端（ChatApi.Conv.muteAll / remoteChat 用它 / toggleMuteAll 调 muteall） |

## 待做

- 接线（进行中）：`ChatApi` 解析 `admin`、`setAdmin` 真调 API、`exportChats` 补五字段、
  去掉 `ownerId<=0 -> "me"` 兜底、解散改调 `dissolveGroup`、置顶排序
- 语音（进行中）：播放器 + 录制压缩 + 走 ChunkTransfer + 落 mediaDir
- 消息本地持久化 + 历史上翻分页（**进行中**：MessageStore.kt 已写出，ChatScreen 分页待接）
- 转发真发送、备注名/举报 UI 入口、免打扰抑制通知、消息预览开关接线
- 拉黑可撤销、媒体重试真重发、改昵称同步服务端、API21-23 通知崩溃
- 发版 Beta 1.3（versionCode 32）

---

# 现状快照（第 30 轮）

## 已发布
**Beta 1.3（versionCode 32）** 已构建、装机验证：能拉 6 个会话、更新弹窗 25→32、无崩溃。
APK 在线上 `backend/uploads/attachments/SChat-bate1.3.apk.bin`（7,947,028 B）。

⚠ **1.3 的 APK 早于两处修复**，因此需要再发一版：
- `a7a7923` 撤回真正传到对端
- 黑名单管理页（进行中）

## 目标清单完成情况

| 项 | 状态 |
|---|---|
| P6 重构收尾 | ✅ `app/{Nav,App,Shell}`，MainActivity 732→40 |
| S0 ×10 | ✅ 全部（chunk_get 鉴权为已知权衡，已在上面记录理由） |
| S1 撤回双向 | ✅ 后端 `action=recalls` + `StoreSync.syncRecalls` |
| S1 sync 解析 quote_*/p2p | ✅ |
| S1 全员禁言 | ✅ 后端 `mute_all` + `send` 校验 + 前端接线 |
| S1 免打扰 / 预览 / 提示音 | ✅ 三个开关全部真生效 |
| S1 拉黑可撤销 | 🔄 后端 `block(...,on=false)` 早已支持，前端黑名单页进行中 |
| S1 改昵称同步服务端 | ❌ **做不了**：`auth.php`/`api.php` 不在仓库，只有 `backend-chat-live.php` |
| S1 自更新版本号倒挂 | ✅ 后端 32 = 本地 32 |
| S1 API21-23 通知崩溃 | ✅ `getSystemService(Class)` 和 `areNotificationsEnabled()` 两处都修 |
| S1 置顶无排序 | ✅ `sortedByDescending { pinned }`，死代码 `PinnedSection` 已删 |
| S1 媒体重试 | ✅ 语音/图片/文件统一重传原文件 |
| 后端 ×8 | ✅ 全部（chunk_get 除外，见权衡） |
| 管理员闭环 | ✅ 后端放行 + `chats` 返回 `admin` + `setAdmin` 真调 API |
| 语音（播放/压缩/分享/缓存） | ✅ |
| 转发真发送 | ✅ |
| 备注名 / 举报入口 | ✅ 含「清除备注」 |
| 消息持久化 + 上翻分页 | ✅ `MessageStore`（手写 SQLite）+ `loadOlder` + 滚底修正 |
| 消息预览开关 | ✅ |
| 每步编译 + 提交 | ✅ 33 个提交 |
| 发版 | ✅ Beta 1.3，**待发 1.4** 含撤回与黑名单 |

## 下一版要含的
1. 撤回对端同步（已提交，未打包）
2. 黑名单管理页
3. versionCode 33 / Beta 1.4

## ⚠ 持久化未通过实测（第 31 轮发现，诚实记录）

模拟器实测（`adb root` + `sqlite3`）：

```
/data/data/com.mango.chat/files/messages.db        12288 B
/data/data/com.mango.chat/files/messages.db-wal    45352 B
sqlite3> .tables  ->  android_metadata  messages  meta
sqlite3> select count(*) from messages;  ->  0
sqlite3> select * from meta;             ->  (空)
```

**表建好了、库文件在，但一条消息都没写进去。**

代码路径核查（均已确认存在且正确）：
- `App.kt:301` `ChatStore(scope, File(context.filesDir, "media"))` —— mediaDir 非空
- `StoreState.messages = mediaDir?.parentFile?.let { MessageStore.forFilesDir(it) }` —— 非 null
- `StoreSync.applyMessages` L135 调 `persist(fresh)`，`persist` L143-150 里 `db.save(convId, list)` + `db.setLastMsgId(cursor)`

原因未确认，最可能：**模拟器登录态失效**，`sync` 没拿到任何消息，`applyMessages` 也就没被调用。
屏幕上那 6 个会话很可能是首屏缓存 `importChats` 的结果，不是网络。

**结论：不能把"代码写了"当成"验证通过"。** 下次有可用登录态时，必须重新验一遍：
1. 登录 → 进会话 → 发一条 → `sqlite3 ... "select count(*) from messages"`
2. 杀进程重开 → 消息应该还在

---

# 收尾（第 33 轮）

## 已发布 Beta 1.4（versionCode 33）

- APK `backend/uploads/attachments/SChat-bate1.4.apk.bin`，7,951,286 B（FTP SIZE 校验一致）
- `touch.php` 56,237 B（读回 SHA256 一致）
- 模拟器实测：`adb install -r` Success，`versionCode=33 / versionName=Beta 1.4`，冷启动无 FATAL
- 含：黑名单可解除、撤回真正传到对端（1.3 打包之后才做的两处修复）

## 遗留（明确记录，不是遗漏）

1. **改昵称/签名无法同步服务端**：只改了本机 `LocalPrefs`。原因：`auth.php` / `api.php` **不在仓库**，
   仓库里只有 `backend-chat-live.php`，改不了那两个文件。表现：只有自己手机上看到新名字，
   重启靠 prefs 假装成功，别人永远看到旧名。
2. **消息持久化未通过实测**：`messages.db` 表建好了但 0 条（见上文）。
   代码路径逐段核过正确，怀疑模拟器 cookie 过期（`schat_session.xml` 是 10-22 的）导致 `sync`
   从未返回消息。**下次有可用登录态时必须复验**。
3. **`chunk_get` 无会话鉴权**：决定不修，理由见上文"已知权衡"。
4. **单人禁言**：功能不存在（后端和 Model 都没有成员级 mute 字段），不在本目标范围。
5. `@` 提醒只上色、无 mention 字段；语音消息后端仍不存时长（前端已改为"未知+本地探测"）。

## 工程状态

- 33 个提交，从"没有 git"到完整历史，起点 tag `pre-refactor-v30` 可回滚
- 六层结构：`core` / `ui` / `infra` / `feature` / `store` / `app`，最大文件 `ChatScreen.kt` 1300 行
  （原来是 1618 行的 `Data.kt`）
- 后端单文件 56KB，9 批改动全部在线且验证过站点健康

## 持久化问题的最终澄清（第 33 轮，实测）

清空 App 数据 → 用 `swim111 / asd123` **真实登录成功**（弹出了通知权限框、进入了主界面）→
界面显示「**0 个会话**」→ `messages` 表仍是 0 条。

**结论：0 条不是代码 bug，是这个账号在服务端没有任何会话，没有消息可拉。**

连带证实：之前看到的 6 个会话（H+官方群聊 / win72009 / MoRan_RinBlue / Everest. /
live-group-testrr / 迟早有一天换950）**全部来自 `chats_cache` 缓存**，不是网络实时结果。
这就解释了为什么 cookie 过期时界面看起来"正常"却一条消息也写不进库。

所以持久化的真实状态是：**代码路径正确、但缺乏可验证的数据**。
要真正验证，必须有一个"服务端确实有会话和消息"的账号，然后：
1. 登录 → 进会话（此时 `applyMessages` 会被调用）
2. `sqlite3 ... "select count(*) from messages"` 应该 > 0
3. 发一条消息 → 再查
4. 杀进程重开 → 消息应该还在

## 复验尝试记录（第 33 轮末）

清数据 → 真实登录 `swim111/asd123` 成功 → 主界面 0 会话 → 尝试从「新消息」搜索 `win72009`
发起单聊，该用户显示为「待你处理」（是**待处理的好友申请**，不是已有会话），
`adb input tap` 点了两次行区域都没能进入会话页（Compose 列表项的点击区域用坐标定位不可靠）。

**到此为止不再深究**：App 登录/主界面/搜索都能正常工作，持久化的写库路径代码正确，
缺的是"服务端确实有会话和消息"的账号。换一个有真实聊天记录的账号，按上文四步即可复验。
