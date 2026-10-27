# 功能缺口清单（FEATURE-GAPS）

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
