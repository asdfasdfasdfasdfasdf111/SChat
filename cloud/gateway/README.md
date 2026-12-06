# SChat · HTTP 路由层（gateway）

> 产品名是 **SChat**。云环境的应用注册名目前仍显示「闪聊」（那是 WorkBuddy 侧的记录，代码与文案统一按 SChat）。

客户端 `HPlus.call` 的形状是 `GET <base>?action=poll&since=…`，云数据面只认
`/.cloud/database/rest/rpc/<函数名>`。这层薄壳只做协议翻译：**不碰数据库、不做业务判断、不缓存、不持有身份**。

线上：`https://schat.app.workbuddy.host/api`
（与该应用的云数据面同域；平台按路径把 `/.cloud/*` 分给云网关、其余交给本服务 —— 已实测两边同时可用。）

## 一句话清单（客户端逐字段比对用）

**`/api?action=boot` 恒返回 11 个顶层键**，一个都不能少：

| 键 | 一句话 |
|---|---|
| `schema` | 协议版本标记，恒为 `"chat-2026-10-23"`，客户端不读但别删 |
| `me` | 当前登录者 `{id, username}` |
| `chats` | 会话列表，每项含 `members` / `peer_id·peer_name·peer_avatar` / `last_text·last_kind·last_at` / `announcement·bg·mute_all` |
| `messages` | 全量消息，每条含 `p2p`、`quote_id·quote_text·quote_who`、`file_name·file_path·file_size` |
| `friends` | 联系人 `[{id, username, avatar, remark}]` |
| `pending` | 待处理好友申请 `[{id, from_id, note, username, avatar, created_at}]` |
| `requests` | 与 `pending` **同内容**，客户端读的是这个（两者都留，别只给一个） |
| `remarks` | 备注映射 `{"2": "老李"}`，键是对方 id 的字符串 |
| `blocks` | 我拉黑的 id 数组 `[3]`，客户端读的是这个 |
| `blocked` | 与 `blocks` **同内容**，兼容旧调用 |
| `release` | 版本与安装包 `{versionCode, versionName, url, size, notes}` |

**静态页只有两个：**

| 页面 | 用途 |
|---|---|
| `/dl` | 下载页：显示版本号与包大小，按钮走 `/api?action=apk`（302 到旧站托管，迁 Storage 后改直链即可，页面不用动） |
| `/reg` | 注册占位页：说明注册在客户端内完成；路径保留，将来接 Auth 时原地换成真表单 |

## 路径（只有这三个，别加）

| 路径 | 用途 |
|---|---|
| `/api` | 全部接口，`/api?action=boot` 与 `/api/boot` 两种写法都认 |
| `/dl` / `/reg` | 见上表 |
| 其它 | 一律 404 JSON `{"error":"未开放"}`，**根路径不挂任何东西** |

### `/api` 支持的动作

| action | 转发到 | 备注 |
|---|---|---|
| `boot` | `/rpc/boot?since=&token=` | |
| `poll` | `/rpc/poll?since=&conv=&full=&token=` | `recalled` 恒存在 |
| `recalls` | `/rpc/recalls?conv=&token=` | 客户端 `ChatApi.kt:172` 单独调用 |
| `version` / `apk` | 本地常量 / 302 | 不查库、不需要 token |
| `ping` | `{"ok":true}` | 探活 |
| 其他 | `{"error":"暂未实现：…"}` HTTP 200 | 让客户端降级而不是卡住 |

token 三来源，优先级：query `token` → 请求头 `X-SChat-Token` → cookie `schat_token`/`PHPSESSID`。

## 分享口令（sharecode）：换 cookie，不拼 URL

这道门在平台侧，本服务只是被它拦在后面。规则：

1. **启动时换一次**：带 `?sharecode=<码>` 请求任意路径（建议 `/api?action=ping`），
   成功即下发 `__wb_rsc`，`Max-Age=2592000`（30 天），`Path=/; HttpOnly; Secure; SameSite=None`。
2. **之后全靠 cookie**：`/`、`/api`、`/dl`、`/reg` 都能免码访问；`HPlus` 现有的 cookie 存取逻辑直接复用。
3. **`action()` 的可选追加开关默认关**：只有在「403 且页面标题是『链接不完整』」时才置位，
   带一次 `&sharecode=` 重换 cookie，换到立刻关回去。常开等于把码暴露在每条 URL 上（日志、代理、截图）。
4. **sharecode 不进 APK**：APP 公开分发，写进常量等于公开，换码就得发版。放远程配置（GitHub 静态文件），
   客户端拉取后缓存，遇到 403 再拉一次，仍不行才提示用户。建议字段：
   ```json
   { "apiBase": "https://schat.app.workbuddy.host/api", "sharecode": "<当前码>", "updatedAt": "2026-12-06" }
   ```
   远程配置必须放在**不经过这道门**的地方（GitHub raw 可达即可），
   否则「取配置」本身就需要码，形成自锁。

## 三条硬约束（别改回去）

1. **路由只挂 `/api`**，根路径留给平台与既有页面。
2. **静态页只有 `/dl` 与 `/reg`**。
3. **访问密钥只从环境变量 `SCHAT_CLOUD_KEY` 读**。源码无默认值，缺了直接 `exit(1)`
   （本地实测：`[schat] 缺少环境变量 SCHAT_CLOUD_KEY，拒绝启动`）。启动方式：
   ```bash
   SCHAT_CLOUD_KEY=wbpk_… node server.js
   ```
   密钥属服务端，**绝不进客户端**；客户端只认 baseUrl、token、sharecode。

## 环路保护

转发请求带 `x-schat-hop: 1`；进来的请求若已有该头，说明 `/.cloud/*` 被路由到了本服务自身，
立即返回「转发环路」错误而不是无限嵌套。同域部署时域名相同不能当判据，只能靠这个标记。

## 本地跑

```bash
SCHAT_CLOUD_KEY=… PORT=3000 node server.js
# 可选：SCHAT_UPSTREAM 覆盖上游
```

## 已验证（2026-12-06 线上）

- `/api?action=boot` → 11 个顶层键、5 条消息、每条带 `p2p`
- `/api?action=poll&since=4&conv=1&full=1` → `recalled:[6]`、增量只回 id=5、带 `chats`
- `/api/boot` 路径写法 → 200；token 放 `X-SChat-Token` 可用；无 token → `{"error":"请先登录"}`
- `/` → 平台 403 门（未被本服务接管）；`/dl`、`/reg` 带 cookie → 200
- `/.cloud/database/rest/rpc/boot` 仍 200 —— 数据面未被整段接管
