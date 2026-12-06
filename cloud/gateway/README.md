# SChat · HTTP 路由层（gateway）

> 产品名是 **SChat**。云环境的应用注册名目前仍显示「闪聊」（那是 WorkBuddy 侧的记录，代码与文案统一按 SChat）。

客户端 `HPlus.call` 的形状是 `GET <base>?action=poll&since=…`，云数据面只认
`/.cloud/database/rest/rpc/<函数名>`。这层薄壳只做协议翻译：**不碰数据库、不做业务判断、不缓存、不持有身份**。

线上：`https://schat.app.workbuddy.host/api`
（与该应用的云数据面同域；平台按路径把 `/.cloud/*` 分给云网关、其余交给本服务 —— 已实测两边同时可用。）

## 两条可直接跑的验证命令

```bash
# 版本（六键）
curl 'https://schat.app.workbuddy.host/api?action=version&sharecode=XCKN4N4XCB'

# 安装包响应头（Content-Length / Content-Disposition / Accept-Ranges）
curl -sI 'https://schat.app.workbuddy.host/dl/SChat.apk?sharecode=XCKN4N4XCB'
```

`sharecode` 带一次就会下发 30 天有效的 `__wb_rsc` cookie，之后可省（见下文「分享口令」）。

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
| `release` | 版本与安装包 `{versionCode, versionName, url, size, sha256, notes}`。**库函数里原本写死 52/Beta 3.3，网关转发时用 GitHub 那份缓存覆写**，保证与 `action=version` 一致（缓存未热时原样透传，不阻断 boot） |

**静态页只有两个：**

| 页面 | 用途 |
|---|---|
| `/dl` | 下载页：显示版本号、包大小与 SHA-256（读 `/api?action=version`），按钮指向 `/dl/SChat.apk` |
| `/reg` | 注册占位页：说明注册在客户端内完成；路径保留，将来接 Auth 时原地换成真表单 |

## 路径（只有这四个，别加）

| 路径 | 用途 |
|---|---|
| `/api` | 全部接口，`/api?action=boot` 与 `/api/boot` 两种写法都认 |
| `/dl` / `/reg` | 见上表 |
| `/dl/SChat.apk` | 安装包直链：流式转发 GitHub Release 资产，公开（不要 token） |
| 其它 | 一律 404 JSON `{"error":"未开放"}`，**根路径不挂任何东西** |

### `/api` 支持的动作

| action | 转发到 | 备注 |
|---|---|---|
| `boot` | `/rpc/boot?since=&token=` | |
| `poll` | `/rpc/poll?since=&conv=&full=&token=` | `recalled` 恒存在 |
| `recalls` | `/rpc/recalls?conv=&token=` | 客户端 `ChatApi.kt:172` 单独调用 |
| `version` | GitHub Release（缓存 5 分钟） | 不查库、不要 token；见下节 |
| `apk` | 302 到 `/dl/SChat.apk` | 不查库、不要 token |
| `ping` | `{"ok":true}` | 探活 |
| 其他 | `{"error":"暂未实现：…"}` HTTP 200 | 让客户端降级而不是卡住 |

## 更新服务：版本真源在 GitHub，不在数据库

**`GET /api?action=version`** 恒返回六个键，顺序固定：

```json
{"versionCode":64,"versionName":"Beta 4.5","url":"/dl/SChat.apk",
 "size":2274203,"sha256":"b50515e6…fd94","notes":""}
```

| 键 | 来源 |
|---|---|
| `versionCode` / `versionName` | `latest` 这个 tag 处的 `app/build.gradle.kts`（Release 元数据里没有） |
| `size` / `sha256` | 资产 `SChat.apk` 的 `size` 与 `digest`（GitHub 直接给，不用整包下载） |
| `notes` | Release body（空则 `""`） |
| `url` | 恒为本站 `/dl/SChat.apk`（相对路径） |

缓存：内存 5 分钟，**每 4 分钟后台刷新一次**（启动时预热），刷新失败沿用旧值并打日志。
响应头 `x-schat-release-cache: hit|miss|stale` 可看命中情况。

**`GET/HEAD /dl/SChat.apk`**：边收边发（`stream.pipeline`，不整包进内存），
带 `Content-Length`、`Content-Type: application/vnd.android.package-archive`、
`Content-Disposition: attachment; filename="SChat.apk"`、`Accept-Ranges: bytes`。
`Range` 请求透传，返回 206 + `Content-Range`。

两个路径都不需要 token，只需过平台那道 sharecode 门（或它下发的 `__wb_rsc` cookie）。

### 三个必须记住的坑（都已经踩过）

1. **不要用 `browser_download_url`**：那条走 `github.com`，本机和边缘都可能直连不通，
   表现是下载卡到 30 秒超时。改用 API 资产端点（`/releases/assets/<id>` + `Accept: application/octet-stream`），
   302 直接落到 `release-assets.githubusercontent.com`。
2. **不要用 `raw.githubusercontent.com` 读 gradle**：本机通、边缘不通，
   表现是 `versionCode` 退化成 `0`（客户端因此不会提示更新）。改走 `api.github.com/contents`（base64）。
3. **握手会被间歇重置**：边缘到 `api.github.com` 约一半请求在 ~10 秒后 TLS 断开。
   所以有：keep-alive 连接池、最多 3 次重试、以及**把 302 出来的签名直链缓存下来**
   （约 1 小时有效，下载直接打 CDN，绕开 `api.github.com`）。
   实测效果：连续 10 次 Range 请求 10/10 成功（改之前 5 次里有 3 次 502）。

匿名调用 `api.github.com` 限 60 次/小时/IP；缓存 + 后台刷新后约 36 次/小时，
需要余量就设 `SCHAT_GH_TOKEN`（只加 `Authorization`，不外泄）。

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
- `/api?action=version` → 六键齐全，`versionCode=64`、`sha256` 与 Release digest 一致，缓存命中 0.39s
- `/dl/SChat.apk` → HEAD 200/`content-length: 2274203`；整包 0.62s、sha 与 digest 一致；Range 连测 10/10 得 206
