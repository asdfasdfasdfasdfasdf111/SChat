# 后端接口速查（`touch.php`）

> 写 Windows / 任何新客户端时看这一页就够了。所有接口都是同一个文件：
> `https://h-plus.gt.tc/touch.php?action=<名字>`，带 `?action=` 分发，不是 REST。

## 0. 域名背后的三道门（**踩过，先读**）

1. **慢速 AES 挑战**：不带 cookie 的第一次请求会返回一段 JS（`slowAES.decrypt(...)`），
   里面是 `a`(key) / `b`(iv) / `c`(密文) 三个 hex。用 **AES-128-CBC** 解密 `c`，
   明文转 hex 就是 `__test` cookie 的值。带上它、并在 URL 后加 `&i=1` 再请求，才拿到真正的 JSON。
   `HPlus.kt` / `HPlus.cs` 已经封装好了。
2. **cookie 与 User-Agent 绑定**：换 UA 就等于没通过挑战。所以静态文件（头像、附件）也必须
   用**同一个 UA** 去取，否则永远 403。
3. **新上传的 `.php` 一律 403**（主机有恶意内容扫描）。所以所有接口都塞在这个已存在的
   `touch.php` 里，**不要再新建 php 文件**。

另外：
- `.apk` 文件直接访问是 404，安装包必须存成 `SChat-bateX.Y.apk.bin`。
- 响应默认已经 gzip（`boot` 压缩后约 2 KB），不要再自己压。
- 这台主机**每个请求固定开销 1.1–2.7 秒**（TLS + PHP 进程 + MySQL 连接），
  端点里查几张表完全淹没在噪声里。所以客户端的优化重点永远是**少发请求**，不是让 SQL 更快。

## 1. 登录（在 `backend/auth.php`，不在 touch.php）

```http
POST https://h-plus.gt.tc/backend/auth.php?action=login
Content-Type: application/json

{ "login": "swim111", "password": "asd123" }
```

返回 `{ "user": { "id": 0, "username": "...", "avatar": "...", ... } }`，登录态在 cookie 里。
**注意 `id` 可能是 0**（founder 虚拟账号），真实的数字 id 用 `action=me` 或 `action=boot` 拿。

其它：`?action=register`、`?action=sendCode`、`?action=me`、`?action=avatar`(multipart)、`?action=logout`。

## 2. 不需要登录的

| action | 说明 |
|---|---|
| `ping` | `{ok, build, php}`。客户端用它在候选文件名里判断哪个在跑 |
| `version` | `{versionCode, versionName, url, size, notes}` 自动更新用 |
| `setup` | 一次性建表；口令来自服务端配置 `SETUP_KEY`（未配则用 `PUBLISH_KEY`），只认请求头 `X-Setup-Key` 或 POST 的 `key` 字段，不再放 URL |
| `chunktest` | 分块存储自检，需要同一个口令（同上） |

## 3. 会话与消息（最常用）

### `action=boot&since=<游标>` —— **冷启动就用这一个**

一次返回全部首屏数据，避免 5 个往返：

```jsonc
{
  "schema": "chat-2026-10-23",
  "me":       { "id": 1, "username": "swim111" },
  "chats":    [ /* 见下 */ ],
  "messages": [ /* 见下 */ ],
  "requests": [ { "id", "from_id", "note", "created_at", "username", "avatar" } ],
  "remarks":  { "2": "给谁起的备注" },
  "blocks":   [ 9 ],
  "friends":  [ { "id", "username", "avatar" } ],
  "release":  { "versionCode", "versionName", "url", "size", "notes" },
  "chats_error"/"messages_error"/"extra_error": "出问题时才有"
}
```

每个子块独立降级 —— 某一块报错不会让整次启动白屏。

### `action=poll&since=<游标>&conv=<会话id>&full=<0|1>`

轮询用。一次返回新消息 + 当前会话的撤回清单（+ `full=1` 时带 chats）：

```jsonc
{ "messages": [...], "recalled": [57, 58], "chats": [...]? }
```

### `action=chats`

```jsonc
{ "chats": [ {
    "id": 12, "kind": "direct|group", "title": "", "owner_id": 0,
    "announcement": "", "bg": "", "mute_all": 0, "updated_at": "2026-10-30 08:59:08",
    "last_text": "hh", "last_kind": "text", "last_at": "...",
    "members": [ { "id": 1, "username": "swim111", "avatar": "...", "admin": 0 } ],
    "peer_id": 17, "peer_name": "Tragicsoda", "peer_avatar": ""
} ] }
```

`kind=direct` 时标题要自己用 `peer_name`（`title` 是空的）。
`owner_id = 0` 是「官方无主群」，任何客户端都不该给出改名/踢人/解散入口。

### `action=sync&since=<id>` / `&before=<id>` / `&conv=<id>`

```jsonc
{ "messages": [ {
    "id": 57, "conv_id": 12, "user_id": 2, "username": "Everest.",
    "kind": "text|photo|file|voice|system", "text": "哈喽",
    "file_name": "", "file_size": 0, "file_path": "", "p2p": "",
    "quote_id": 0, "quote_text": null, "quote_who": null,
    "created_at": "2026-10-30 00:48:53"
} ] }
```

- 不传 `before` = 增量：`id > since`，升序，最多 500 条。
- 传 `before` = 上翻一页：`id < before`，服务端按 id DESC 取 50 条后**反转**，客户端拿到正序。
- 失败会回 `{ "error": "读取消息失败", "db": "..." }` + HTTP 500 —— 客户端**必须**区分
  「真的没有消息」和「没拉到」，否则用户会以为对方没发过东西。

### `action=send`（POST JSON）

```json
{ "conv_id": 12, "kind": "text", "text": "hi",
  "file_path": "", "file_name": "", "file_size": 0,
  "p2p": "", "client_id": "uuid-用于去重", "quote_id": 0 }
```

返回 `{ "message": { ...同上一条消息的字段... } }`（**注意外面包了一层 `message`**）。
`client_id` 是弱网重试去重用的，同一 (user_id, client_id) 只会落一条。

### 其它会话相关

| action | 参数 | 说明 |
|---|---|---|
| `start` | POST `{user_id}` | 找/建单聊，返回 `{conv_id}` |
| `group` | POST `{title, members:[id]}` | 建群 |
| `rename` / `announce` / `setbg` | POST `{conv_id, ...}` | 群名 / 公告 / 聊天背景 |
| `addmembers` / `kick` / `setadmin` | POST `{conv_id, user_id}` | 群成员与管理员 |
| `transfer` / `leave` / `dissolve` / `muteall` | POST `{conv_id, ...}` | 转让 / 退群 / 解散 / 全员禁言 |
| `recall` | POST `{id}` | 撤回自己发的一条 |
| `recalls` | GET `&conv=` | 该会话被撤回的消息 id 列表 |
| `search` | POST `{q, conv?}` | 只在「我参与的会话」里搜 |

## 4. 联系人 / 好友

| action | 说明 |
|---|---|
| `friends` | `{friends:[{id,username,avatar}]}` 只含**真好友** |
| `users` | 站内用户目录（含非好友），用于搜索加人 |
| `find&q=` | 按用户名片段或号码搜 |
| `requests` | 我收到的待处理申请 |
| `request` | POST `{to_id, note}` 发申请 |
| `accept` / `decline` | POST `{id}` 处理申请 |
| `unfriend` | POST `{user_id}` |
| `block` / `blocks` | 拉黑 / 拉黑列表（拉黑后对方消息不再出现在 `sync`） |
| `remark` / `remarks` | 备注名（只对自己可见） |
| `report` | POST `{kind, target, reason}` 举报 |
| `uploadlog` | POST 诊断日志文本 |

## 5. 动态 / 公共频道 / 论坛

| action | 说明 |
|---|---|
| `posts` | 动态流 |
| `post` | POST `{text, image_path}` 发动态 |
| `like` / `comment` | POST `{id, text?}` |
| `hot` | 公共频道 = 论坛热门帖（`title/author/time/…`） |

论坛网页版还有一套 REST：`/backend/api.php/posts`、`/posts/<id>`、`/posts/<id>/comments`。
**注意** `Api.Url(path)` 的规则是 `Base + "backend/" + path`，所以这里要写 `api.php/posts`，
写成 `/backend/api.php/posts` 会拼成 `backend//backend/api.php`。

## 6. 附件：上传 / 分块 / 做种

| action | 说明 |
|---|---|
| `upload` | multipart，返回 `{path, size, dedup}`。小文件走它 |
| `chunk_put` / `chunk_get` / `chunk_info` / `chunk_done` | 大文件分块中转（块 20 分钟过期） |
| `seed` / `seeds` | 做种：谁手上有这个文件（局域网直连用） |
| `peer` / `peer_of` | 上报 / 查询在线直连地址 |

服务器存储很小、带宽接近无限 —— 所以设计上是「文件不长期落盘，块过期就没了，
靠各客户端互相做种」。**不要**假设文件永久可用。

## 7. 数据形状（和客户端 `Models.cs` / `Model.kt` 对应）

```
Conv    id, kind, title, owner_id, announcement, bg, mute_all, updated_at,
        last_text, last_kind, last_at, members[], peer_id, peer_name, peer_avatar
Msg     id, conv_id, user_id, username, kind, text, file_name, file_size,
        file_path, p2p, quote_id, quote_text, quote_who, created_at
Friend  id, username, avatar
Post    id, user_id, username, avatar, text, image_path, created_at, likes, liked
```

时间一律是 `"yyyy-MM-dd HH:mm:ss"` 字符串（**服务器本地时间，没有时区**）。
