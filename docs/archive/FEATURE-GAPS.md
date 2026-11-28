# 功能缺口清单（FEATURE-GAPS）

> ⚠️ **这份是 2026-10-27 的快照，别当现状读。**
> 其中「消息不落盘」「没有上翻历史分页」「备注/举报无 UI 入口」「语音只能录不能放」
> **都已经在 10-31 的收尾里修好了**（证据：`infra/store/MessageStore.kt`、`StoreSync.kt:295` 的
> `loadOlder`、`ProfilePage.kt:280` 的备注入口、`infra/media/VoicePlayer.kt`）。
> 当前有效的缺口清单看 `docs/AUDIT-2026-11-29.md`。留这份是为了记住当初是怎么判的。
来源：2026-10-27 只读审计，结论已由主代理逐条复核。
用途：**重构完成后**的功能施工清单。重构期间不要动。

## 判据

用户原话："基本什么功能都没有""不要花哨的 QQ 秀""设置管理员这最基本的一个功能都没做"。
真相是：**功能数量不少，但至少 6 个是假动作** —— 界面上有、点了有反应，但服务端没有任何对应逻辑。
这比"没做"更伤信任，因为用户以为自己已经设成功了。

## 一、确认是假功能的（必须修，优先级最高）

| 功能 | 假在哪 | 证据（已复核） |
|---|---|---|
| **设置群管理员** | 后端 `chat_admins` 表只写不读；`chats` 不返回 role；前端 `ChatStore.setAdmin` **只改本地 `adminIds`，不调 `ChatApi.setAdmin`**，而 `ChatApi.setAdmin` 全项目**零引用**。结果：本机显示"管理员"+一条系统消息，重启即消失，别人永远看不到，被设的人**没有任何权限**（后端 rename/announce/kick 全部硬校验 owner） | `php:104,373,375`（无 SELECT）；`php:260-300`（成员无 role）；`Data.kt setAdmin`；`ChatApi.setAdmin` 零引用 |
| **转让群主** | 这一个是真通的：`Data.transferOwner` 会调 `ChatApi.groupAction("transfer")`，后端 `php:746` 有实现 | `Data.kt transferOwner`；`php:746` |
| **转发** | `forward()` 只 `copy()` 一条塞进本地 threads，**不调任何 API**，对方收不到 | `Data.kt forward` |
| **语音消息** | 全工程**零 `MediaPlayer`**，只能录不能放，气泡只画波形 | grep MediaPlayer 为空；`ChatScreen.kt` VoiceBody |
| **已读回执** | `settle()`/`toMessage()` 无条件 `Delivery.Read`，无任何服务端依据；设置里的开关不控制任何逻辑 | `Data.kt` settle/toMessage |
| **全员禁言** | 本地布尔，后端 `send` 不校验 | `Data.kt toggleMuteAll`；`php:963` |
| **免打扰** | 状态有，但 `ChatService` 发通知时不读 `muted` | `ChatService.kt` 通知段 |
| **解散群** | 实为退群，只删自己那条成员记录，群还在、owner 悬空 | `GroupInfoScreen.kt` 解散按钮 → `leaveGroup`；`php:716` |
| **撤回** | 后端置 `deleted=1` 且 sync 过滤掉，无 tombstone → **对端永远留着** | `php:474-484,955` |
| **备注名 / 举报** | 后端 + `ChatApi` + `ChatStore` 全都写好了，**零 UI 入口**（死代码） | `Data.setRemark`/`submitReport` 无调用点 |

## 二、三个 P0（不做就等于不是聊天软件）

1. **消息不落盘**：杀进程后消息全没，只剩会话列表首屏缓存。
   → 需要本地数据库（`infra/store/MessageStore.kt`），改 `Data.kt` 的 load/apply 路径。
2. **补拉只拿最老 500 条**：`sync(0)` 是 id ASC + LIMIT 500，而 `lastMsgId` 只存内存，
   一重启归零 → 每次冷启动看到的是**最古早的 500 条**，中间段永久丢失。
   → `php sync` 改成 since 双向分页；`lastMsgId` 落盘。
3. **没有历史上翻分页**：没有 `loadOlder()`，`LazyColumn` 只有已加载的那点数据。
   → 前端加 `loadOlder` + 后端 `before` 参数。

## 三、P1（用户能立刻感知）

- 未读数不准：纯本地 `+1`，重启按旧缓存覆盖，多设备全错 → 需服务端 `chat_reads`。
- 正在输入是假的：`typing` 只由本地假回复机器写入，真实对端永不触发。
- 群成员角色显示：除自己外永远显示"成员"（与管理员同一根因）。

## 四、不建议做

频道/订阅、多设备登录、全员禁言（后端要加列+校验）、群成员分页（等群真的大了再说）、
任何皮肤/装扮/等级类。

## 五、修这些时的一个通用坑

`Data.kt` 里所有 `scope.launch { ChatApi.xxx(...) }` 都**不处理返回值**（L593/607/629 等），
后端 403 被静默吞掉 → 用户点了没反应也没报错。
修任何一个群管理功能时，必须同时把返回值接出来上屏，否则修完还是"点了没反应"。

---

# 已核实的 S0（比"假功能"更严重，2026-10-27 主代理逐条复核）

行号基于 P4 完成时的树（根包 Data.kt 尚未拆）。

## S0-1 缓存不存 ownerId，重启后"人人都是群主"

`exportChats` 只存 `id/conv/kind/title/initials/color/avatar/preview/time/unread/pinned/muted/members`
（Data.kt:1116-1124）—— **`ownerId` / `adminIds` / `announcement` / `bg` 全都没存**。
重启后 `importChats` 直接 `Chat(...)` 构造，`ownerId` 走默认值 `"me"`。

叠加 Data.kt:1085 这一行：

```kotlin
conv.ownerId == myUid || conv.ownerId <= 0 -> "me"
```

后端只要没给 owner_id（或给 0），前端就把当前用户当群主。
**后果：冷启动后每个人打开群都能看到"解散群 / 转让群主 / 改群名 / 编辑公告"。**

## S0-2 "解散群"其实是自己退群

点解散 → `leaveGroup` → 后端 `leave` **只 DELETE 自己那条 chat_members 行**（php:716-719）。
群对其他人完好无损，只有自己看不到，且本地历史被清空。用户以为群没了。

## S0-3 群主退群 → 群永久锁死

`leave` 不迁移 `owner_id`、不清理 `chat_admins`。于是 `owner_id` 指向已不在群的人，
而所有群操作都卡在这行（php:720）：

```php
if ((int) $c['owner_id'] !== $uid) json_out(['error' => '只有群主能这样操作'], 403);
```

剩余成员全 403，原群主不在群无法转让 → **不能改名、不能踢人、不能解散，无 UI 可修复**。

## S0-4 冷启动窗口内所有群操作都是"本地演出"

群操作全部 gate 在 `if (remote && conv > 0)`（Data.kt 群管理段共 7 处）。
`remote` 只由 `applyRemote` 置 true，唯一入口 `startSession()` 的 `chats()` 在
`loggedIn = true` **之后**才 await，而首屏缓存先画。
→ 这十几秒内改名/加人/踢人/转让/公告/背景全部显示"成功"，重启即消失，对方从未收到。
（窗口真实长度未实测，代码注释自称"十几秒"。）

## S0-5 静默失败：13 处 `scope.launch` 吞掉后端错误

群管理 7 处（Data.kt:483/492/503/519/540/548/555），其它 Data.kt:699/745/747/754/
1264/1283/1301/1438/1454。对照：只有 `sendText`/`settle` 做了失败标记。
→ 后端 403（比如管理员想改名）被静默吞掉，用户点了没反应也没报错。

## 群管理其它确认项

| 项 | 严重度 | 结论 |
|---|---|---|
| 建群（服务端未连通时） | S1 | `if (!remote) localGroup(...)` → `g-new-N`、convId=0，群里只有自己，重启消失 |
| 改群背景 | S1 | 入口对**全员**开放（ChatScreen 长按），后端仅群主；且 bg 存 `chat_conversations` → **单聊改背景会把对方背景也改掉** |
| 全员禁言 | S1 | 无权限门，任何成员可点；纯本地布尔；后端 `send` 不校验；不在 exportChats |
| 单人禁言 | S1 | **功能不存在**（不是假的，是没做），Model 无成员级 mute 字段 |
| 加成员不校验 | S2 | php addmembers/group 不校验 target 是否存在、无同意机制 → 群里出现 username 为空的幽灵成员；可被强行拉群 |
| 越权 | 负向 | 普通成员**无法**绕过前端改群，后端硬校验挡住了。真正问题反向：管理员也不能 |

## 修复时必须一起做的

1. `exportChats`/`importChats` 补齐 `ownerId`/`adminIds`/`announcement`/`bg`/`muteAll` 字段。
2. 去掉 `ownerId <= 0 -> "me"` 这个兜底，改成"未知角色"（不能默认自己是群主）。
3. 后端 `chats` 返回 `admin_ids` 数组和 `owner_id`，前端解析进 `Chat.adminIds`。
4. 后端 `rename/announce/addmembers/kick/setbg` 放行 `chat_admins` 里的人（不是只认 owner）。
5. 后端 `leave` 补：群主退群时迁移 owner 或拒绝退群（要求先转让）；清理 `chat_admins`。
6. 新增 `dissolve` 分支：只有群主能解散，真删 `chat_conversations` + `chat_members` + `chat_admins`。
7. 所有 `scope.launch { ChatApi.xxx }` 接住返回值，失败要上屏。

---

# 消息链路已核实项（2026-10-27 主代理逐条复核）

## S0-A 发送失败永远不可见（属实，最致命的静默丢消息路径）

`feature/chat/ChatScreen.kt:167`：

```kotlin
val rows = remember(messages.size) { buildList { ... } }
```

`remember` 的 key 只有 `messages.size`。而 `settle()`（发送成功替换 tempId）、失败标记、
`recall()` 的原地替换**都是换元素、size 不变** → `rows` 不重建，仍持有旧 Message 对象引用
→ 失败气泡、进度、撤回文案**永远不重绘**，重试入口物理不可达。

**修法**：key 改成能反映内容的量（如 `messages.toList()` 的版本号 / 或不用 remember，
或对每个 message 用 `key(message.id)` + 让 Message 携带可变状态）。

## S0-B 媒体消息不传 client_id（属实，是否 500 取决于线上索引）

- 文本：`ChatApi.send(..., clientId = local.clientId)`（Data.kt:656/1339）✅ 有 UUID
- 媒体（图片/文件/语音）：**不传**，落到 `clientId = ""`（Data.kt:1352 附近）
- 后端 `php:267` 有 `ALTER TABLE chat_messages ADD UNIQUE KEY uniq_client (user_id, client_id)`
- 后端幂等检查 `if ($clientId !== '')` 才查重，空串**跳过检查**，直接 INSERT `client_id=''`
- catch 分支会用老 SQL **再插一次**，`client_id` 仍是 `''`

→ 若线上该 UNIQUE 索引存在：同一用户第 2 条媒体撞唯一键，两条 INSERT 全抛异常 → **500**。
→ 需要远程核对 `SHOW INDEX FROM chat_messages`（未验证，主代理连不上该域名，只能用模拟器 App 实测）。

**无论索引是否存在，媒体不传 client_id 都是 bug**：媒体失败重试会重复入库。
**修法**：`shareMedia`/`sendVoiceFile` 一律生成 `UUID.randomUUID().toString()` 传给 send。

## S1 recall 几乎从不真正发出（属实）

`Data.kt:699`：`if (remote && messageId > 0) scope.launch { ChatApi.recall(messageId) }`
而乐观消息 id 是负数（`nextTemp = -1L`，`nextTemp--`）。
→ 发送中的消息撤回不发请求（合理），但**发送成功后 settle 换了 id，UI 拿的还是旧对象**（S0-A 同因）
→ 用户点撤回，服务端那条没被标记，下次 sync 又拉回来 → **撤回后反而多一条**。

## S1 引用回复重启后消失（属实 —— 主代理最初判断错误，此处更正）

`ChatApi` 里有**两处**消息解析，只有一处带 `quote_*`：

| 位置 | 函数 | 解析 quote_* / p2p |
|---|---|---|
| `ChatApi.kt:576-589` | **sync（拉历史）** | ❌ 完全没有 |
| `ChatApi.kt:621-635` | send（发送响应） | ✅ quoteId/quoteText/quoteWho 都有 |

主代理第一次 grep 到 632-634 就断定"子代理报错"，**这是错的** —— 632-634 属于 send 的响应解析，
不是 sync。真实情况：**发送方本机看得到引用，接收方/重启后就没了**（sync 不解析）。
`p2p` 字段同样只在这两处之一出现，重启后恒空。

**修法**：sync 的 `Msg(...)` 构造补 `quoteId`/`quoteText`/`quoteWho`/`p2p` 四个字段。

## 其它（未逐一复核，按子代理报告记录）

- 负 id 排序把新发消息顶到会话最上方；跨天 `day-today` 重复 key 可能导致 LazyColumn 崩溃。
- settle 竞态：POST 在飞时轮询插入服务端那条 → 同 id 双气泡 → 重复 key 崩溃。
- 冷启动 `sync(0)` 取最老 500 条，且全部按 unread=1 计数 → 显示"200 条未读"。
- `ChatService` 首次启动把最老 500 条一起弹通知；通知 id 用 `convId % 500` 会互相覆盖。
- `@` 提醒只上色，后端无 mention 字段；语音时长写死 12 秒。
- 会话>200 时（后端 `chats` LIMIT 200）同步游标可能永久卡死。

---

# 用户明确要求的实现方式

## 语音 = 图片的同款管线（2026-10-27 用户指示）

原话："语音的处理逻辑和图片相似。也是高码率压缩，也是那样，群友分享。全部录入缓存。"

对应到现有代码，三段一一对应：

| 环节 | 图片怎么做的 | 语音要怎么做 |
|---|---|---|
| 采集即压缩 | `ImageShrink.forChat` 1600px / JPEG 85 | `MediaRecorder` 设 AAC / 16000Hz / 32kbps（默认 128kbps/44.1kHz，省 4 倍），**录制时压，不做后处理转码** |
| 分发 | `ChunkTransfer` 分块 + `PeerServer` 做种，群友互传 | 同一条路，语音文件也走 `ChunkTransfer.send` + 种子 |
| 落盘 | 存 `mediaDir`，按 hash 寻址 | 同样存 `mediaDir`，**全部录进缓存，杀进程还在** |

**注意**：现在语音走的是 5 天就清的附件通道（`upload`），而 `ChunkTransfer` 只有 20 分钟 TTL。
要让"群友分享"真的成立，必须把 chunk TTL 和种子续期一起修（见 S0 相关项），否则语音一样会过期拿不到。

当前语音的硬伤（必须先修才能谈上面这些）：**全工程零 MediaPlayer，只能录不能放**。
