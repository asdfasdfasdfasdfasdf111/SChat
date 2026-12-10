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
| `/touch.php` / `/touch` | 与 `/api` 完全等价；老客户端把聊天接口路径写死在这两个上，只换域名即可 |
| `/backend/auth.php` | 登录/注册/验证码兼容口，响应形状照老 PHP |
| `/dl` / `/reg` | 见上表 |
| `/dl/SChat.apk`、`/dl/SChat.xap` | 安装包直链：**本地 `public/` 优先**，缺文件才回落 GitHub Release；支持 Range |
| 其它 | 一律 404 JSON `{"error":"未开放"}`，**根路径不挂任何东西** |

> 平台那道分享口令挡在所有路径前面：不带 `?sharecode=` 直接请求 `/dl/…` 会拿到 403 的「链接不完整」HTML 页，
> 不是网关的行为。客户端更新 URL 必须带 sharecode（或先换 `__wb_rsc` cookie）。

### `/api` 支持的动作

| action | 转发到 | 备注 |
|---|---|---|
| `boot` | `/rpc/boot?since=&token=` | |
| `poll` | `/rpc/poll?since=&conv=&full=&token=` | `recalled` 恒存在 |
| `recalls` | `/rpc/recalls?conv=&token=` | 客户端 `ChatApi.kt:172` 单独调用 |
| `auth_login` | `/rpc/auth_login?username=&pass_hash=` | 不要 token；命中 `{user:{id,username}}`，否则 `{error:"user_not_found"}` |
| `auth_migrate` | POST `/rpc/auth_migrate` | 不要 token，但**必须带 `X-SChat-Migrate-Key`**；见下节 |
| `version` | GitHub Release（缓存 5 分钟） | 不查库、不要 token；见下节 |
| `apk` | 302 到 `/dl/SChat.apk` | 不查库、不要 token |
| `ping` | `{"ok":true}` | 探活 |
| `chats` `friends` `requests` `remarks` `blocks` `me` | `boot` 切出对应键 | 客户端要这些 action，库里没有对应函数 |
| `sync` | `poll` 切出 `messages` | |
| `send` | POST `/rpc/send` | `conv_id,kind,text,file_name,file_size,file_hash,client_id` |
| `start` / `group` / `leave` / `dissolve` / `recall` | 对应 `009` 的写函数 | `start` 的 `user_id` 会重命名成 `peer` |
| `request` / `accept` / `decline` | 好友申请与应答 | `accept`/`decline` 传 `id`，内部改成 `req_id` + 固定 `accept` |
| `login` `auth_lookup` `register` `sendCode` `forgot` `reset` | 明文口令那条路 | 见「登录 / 验证码」一节 |
| `pin` `read` `mute` `deletechat` | `conv_pin` / `conv_read` / `conv_mute` / `conv_hide` | 会话行菜单；`on` → `on_` |
| `rename` `announce` `setbg` `setadmin` | `conv_rename` / `conv_announce` / `conv_setbg` / `conv_setadmin` | 群管理；`text` → `text_` |
| `block` `unfriend` `remark` `report` | `block_set` / `friend_remove` / `remark_set` / `report_add` | 联系人；`remark` 的 `target/text` → `target_id/name` |
| `post` `like` `comment` `comments` | `post_create` / `post_like` / `post_comment` / `post_comments_list` | 动态；`text` → `text_` |
| `hot` `posts` `find` `users` `search` `recalls` `uploadlog` | `posts_list` / `user_find` / `search_messages` / `recalled_list` / `diag_log` | 都走 POST RPC（PostgREST 的 RPC 只有 POST） |
| 其他 | `{"error":"暂未实现：…"}` HTTP 200 | 让客户端降级而不是卡住 |

## 登录与迁移（`006_auth.sql`）

数据库里两张表 + 两个函数，表依旧零 GRANT、零 POLICY，唯一入口是 `SECURITY DEFINER` 函数；
两个函数的 `EXECUTE` 只给 `anon`（`authenticated` / `service_role` 也一并收回，
这个环境给新对象配了 DEFAULT PRIVILEGES，光 revoke PUBLIC 是不够的）。

| 对象 | 作用 |
|---|---|
| `user_map(old_uid, new_id, created_at)` | 老 uid → 新 id 的永久映射，`old_uid` 主键保证一个老账号只迁一次 |
| `users.pass_hash` | 老站原样那串哈希（`$2y$10$…`），服务端不解析、只做等值比对 |
| `auth_migrate(username, old_uid, profile)` | 幂等建号/认领；profile 认 `pass_hash`/`avatar`/`bio`/`email`/`auth_uid` |
| `auth_login(username, pass_hash)` | 比对哈希，命中回 `{user:{id,username}}`，否则 `{error:"user_not_found"}` |
| `auth_token(username, pass_hash)`（`007`） | 校验通过签发 30 天 session token：`{ok,token,user_id}`，否则 `{error:"bad_credentials"}` |

`auth_token` **只挂在数据面**（`/.cloud/database/rest/rpc/auth_token`），没有 `/api` 路由：
它是「老站服务端登录成功后换 token」的入口，调用方本来就持有应用密钥，多绕一层没有意义。
每次登录插一行新 token（旧 token 不失效），两台设备互不踢线；退出登录要删自己那行，
同样得再补一个 `auth_logout` —— `sessions` 零 GRANT，PHP 直接 DELETE 不了。

**`auth_migrate` 必须带口令**：它能把任意 `old_uid` 绑到某个用户名上，裸奔等于给所有人
一把「认领账号」的钥匙。口令只在网关环境变量 `SCHAT_MIGRATE_KEY` 和老站配置里，
APK 永远拿不到，也不需要。

```bash
# 幂等：同一个 old_uid 调两次，new_id 不变
curl -X POST 'https://schat.app.workbuddy.host/api?action=auth_migrate&sharecode=XCKN4N4XCB' \
  -H 'X-SChat-Migrate-Key: <SCHAT_MIGRATE_KEY>' \
  -H 'content-type: application/json' \
  -d '{"username":"someuser","old_uid":12345,"profile":{"pass_hash":"$2y$10$..."}}'
```

`profile` 里的 `pass_hash` **只在新建号时写入**；同名已存在（新站先注册过）只补空字段，
绝不覆盖已有哈希 —— 否则就是一条改密码的越权路径。

```bash
# 签 token（老站登录成功后调；同一账号调两次拿到两个不同 token，都可用）
curl -X POST 'https://schat.app.workbuddy.host/.cloud/database/rest/rpc/auth_token' \
  -H "x-wb-webapp-access-key: $SCHAT_CLOUD_KEY" \
  -H 'content-type: application/json' \
  -d '{"username":"amani","pass_hash":"$2y$10$..."}'
# → {"ok":true,"token":"<64 hex>","user_id":1}；失败 {"error":"bad_credentials"}
```

**迁完记得清演示数据**（我这轮联调留下的，别带进生产）：

```sql
DELETE FROM user_map WHERE old_uid IN (1001, 2001, 3001, 4001);
DELETE FROM users WHERE username IN ('lin_migrate', 'lin_gw', 'lin_live');
UPDATE users SET pass_hash = '' WHERE username = 'amani';   -- 演示哈希 h_demo_amani
DELETE FROM sessions WHERE token NOT LIKE 'tok_%';         -- 联调签出来的 token
```

## 登录 / 验证码（`010_auth_mail.sql`）

老客户端把路径写死在 `/backend/auth.php?action=…`（`HPlus.kt:88-133`），并且发的是**明文密码**。
所以网关额外接了这一条路径，响应形状照老 PHP；`/api?action=…` 同样可用。

| action | 参数 | 返回 |
|---|---|---|
| `login` | `login`(用户名或邮箱) + `password` | `{user:{id,username,avatar,bio}, token, migrated}`，同时 `Set-Cookie: schat_token=…` |
| `auth_lookup` | `username/login` + `password` | `{ok:true,user:{id,username},migrated:bool,token}` / `{error}` |
| `sendCode` | `email` | `{message, dev_code}`（`dev_code` 只在 `SCHAT_MAIL_DEV=1` 时有值） |
| `forgot` | `email` | 同上；邮箱没注册也回同一句话，不给枚举 |
| `register` | `username,email,password,code` | `{user:{id,username}, token}` + cookie |
| `reset` | `email,code,password` | `{ok:true,message}`；顺手清掉该用户全部 session |

库里怎么校验：`010` 装了 `pgcrypto`，`schat_verify()` 支持两条路 ——
传**明文**走 `crypt()`（bcrypt，`$2y$`→`$2a$` 前缀替换），传**库里那串哈希**仍走等值比较，
所以 007 的老调用方不受影响。`auth_token` 和 `auth_lookup` 都改成调它。

验证码：只存 `sha256(code)`，一条 `addr+scene` 同时只有一条有效，10 分钟过期、60 秒内不许重发、
错 5 次作废、校验成功即核销（`used_at`）。注册验证码与找回密码验证码用 `scene` 区分，互不通用。

**发信通道**（`SCHAT_MAIL_DRIVER`）：

| 值 | 需要的环境变量 | 说明 |
|---|---|---|
| `log`（默认） | — | 不发信，只把验证码打到网关日志；**生产必须换掉** |
| `resend` | `SCHAT_MAIL_KEY`、`SCHAT_MAIL_FROM` | HTTPS 调 `api.resend.com`，不碰 SMTP 端口 |
| `http` | `SCHAT_MAIL_URL`、可选 `SCHAT_MAIL_SECRET` | POST `{to,subject,text}` 给自家发信服务（可以直接指老站 `mailer.php`） |

`SCHAT_MAIL_DEV=1` 会把验证码放进响应体的 `dev_code`（对应老站 `MAIL_DRIVER=log` 的行为），
**只能在本地/灰度开**。

`SCHAT_OLD_AUTH_URL`：新站查不到的账号去这里问一次（老论坛/老站登录接口），
约定返回 `{user:{id,username,…}}` 或 `{id,username}`；认领时用它的 `id` 当 `old_uid` 调 `auth_migrate`。
`SCHAT_OLD_AUTH_MODE=form` 时按 `application/x-www-form-urlencoded` 发。
不配就只认本地账号。

## 批量导入（`008_import_bulk.sql`）

老库导出 → 新库，一个函数一次事务：`import_bulk(payload jsonb, import_key text)`。
硬错误（外键、CHECK、类型）整批回滚；脏值（`'0000-00-00'`、字符串型数字）走容错版
`schat_big` / `schat_ts` 降级成 `NULL`，不拖垮整批。

| 对象 | 作用 |
|---|---|
| `conv_map(old_id PK, new_id UNIQUE)` | 老会话 id → 新会话 id |
| `schat_secret(name, val_hash)` | 存 sha256，明文口令不进库、不进仓库 |
| `msgs.import_quote` | 迁移期存旧引用消息的 **seq**，回填完 `quote_id` 就没用了 |
| `import_bulk(payload, import_key)` | 主函数，`EXECUTE` 只给 `anon` |

payload 五个数组，键都可缺省：`users / convs / members / msgs / remarks / friends`。

```bash
curl -X POST 'https://schat.app.workbuddy.host/.cloud/database/rest/rpc/import_bulk' \
  -H "x-wb-webapp-access-key: $SCHAT_CLOUD_KEY" \
  -H 'content-type: application/json' \
  -d "{\"import_key\":\"$(cat ~/.schat_import_key)\",\"payload\":$(cat dump.json)}"
# → {"ok":true,"users":2,"convs":1,"members":2,"msgs":2,"remarks":1,"friends":1,"quotes":1,"warnings":[]}
```

**幂等**：用户/会话靠 `user_map` / `conv_map` 短路，成员/好友靠 `ON CONFLICT DO NOTHING`，
消息靠 `msgs_conv_seq(conv_id, seq)`，备注靠 `DO UPDATE ... WHERE name IS DISTINCT FROM`。
同一份 payload 跑第二遍，所有计数都是 `0`，行数一个不变。计数就是「本次真写进去的行数」。

**`quote_id` 填旧库同一会话内的 `seq`**，不是旧库的消息主键：payload 里没有旧消息 id，
只有 seq 能表达引用关系。回填分两步（先按 0 插、再按 `(conv_id, seq)` 更新），
所以引用可以指向同一批里更靠后的消息。

`members` 的计数含「会话主人兜底」那几行：老导出里 owner 有时不在 members 里，
缺了他 `boot` 就看不到这个会话，函数会补一条 `role='owner'` 的 membership。

口令：`~/.schat_import_key`（600，只在本机与老站配置里）；库里只有它的 sha256。
换口令 = `UPDATE schat_secret SET val_hash = ... WHERE name = 'import_bulk';`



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

## 环境变量（部署时的 startCmd 就是这张表）

| 变量 | 必填 | 用途 |
|---|---|---|
| `SCHAT_CLOUD_KEY` | 是 | 数据面 `x-wb-webapp-access-key`；缺了拒绝启动 |
| `SCHAT_MIGRATE_KEY` | 建议 | `/api?action=auth_migrate` 的口令，客户端拿不到 |
| `SCHAT_MAIL_DRIVER` | 是 | `log`（不发信）/ `brevo` / `resend` / `http` |
| `SCHAT_MAIL_BREVO_KEY` | brevo 时 | Brevo v3 API key（`PUT_BREVO_KEY_HERE…`） |
| `SCHAT_MAIL_FROM_NAME` / `SCHAT_MAIL_FROM_EMAIL` | brevo 时 | 发件人显示名与地址，后者必须已在 Brevo 认证 |
| `SCHAT_OLD_AUTH_URL` | 可选 | 老论坛登录端点；`auth_lookup` 本地没命中时去这里认领账号 |
| `SCHAT_OLD_AUTH_MODE` | 可选 | `json`（默认）/ `form` |
| `SCHAT_UPSTREAM` | 可选 | 覆盖上游，默认同域 `https://schat.app.workbuddy.host` |
| `SCHAT_PUBLIC_URL` | 可选 | 拼附件绝对地址用的对外前缀。不设则依次取 `x-forwarded-host` → `Host`（非回环）→ `UPSTREAM` 的 origin。**平台代理会把 Host 改写成 `127.0.0.1`**，所以上传返回的 `path` 曾一度是 `https://127.0.0.1/dl/blob/3`，手机端图片全裂 |
| `SCHAT_APK_FILE` / `SCHAT_XAP_FILE` | 可选 | 覆盖 `public/` 下的安装包路径 |

⚠️ 这些值只在 startCmd 里。**用面板重新发布时一定要把 startCmd 带上**，否则环境变量会跟着丢，
表现为 ping 正常、但发信报「未配置 SCHAT_MAIL_BREVO_KEY」。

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

## 已验证（2026-12-10 线上，011 + 32 条写路由）

- `/touch.php?action=ping` → `{"ok":true,"build":"schat-gateway-2026-12-10",…}`（客户端 `endpoint()` 只认含 build 的候选）
- `POST /.cloud/database/rest/rpc/conv_pin` `{"token":"x","conv_id":1,"on_":true}` → `{"error":"请先登录"}`，函数已解析（不是 PGRST202）
- `/dl/SChat.xap?sharecode=…` → 200、**89126** 字节、`application/octet-stream`；
  `Range: bytes=0-99` → 206/100；sha256 `5ce4dcb6…dc57e6`（2026-12-10 19:55 换包后）
- `/dl/SChat.apk?sharecode=…` → 200、**2275482** 字节（sha256 `f8bc9a63…5e9e99`，Beta 4.8 含图片上传 sharecode 修复）；
  不带 sharecode → 平台 403 门
- 附件（012）：`POST /backend/api.php?r=upload-attachment` 收 multipart → `{"path":"https://schat.app.workbuddy.host/dl/blob/3","size":5}`，
  `GET /dl/blob/3` → 200、5 字节、`text/plain`；`blob_put` 直连数据面 → `{"id":1,"ok":true,"size":5}`，未登录 → `{"error":"请先登录"}`
  —— **`path` 的域名必须走 `publicBase()`，平台代理会把 Host 改成 127.0.0.1**
- `/api?action=sendCode` → Brevo 返回 2xx，事件流里能看到 `delivered`（messageId `<2026…@smtp-relay.mailin.fr>`）
- `/api?action=find&q=bo` → `{"users":[{"id":2,"username":"botree"}]}`；`posts`/`search` 同样带 `limit` 可用
  —— 客户端传 `limit`，库里参数叫 `limit_`，`WRITE_ROUTES` 里这 5 条必须写
  `rename:{limit:'limit_'}`，漏了就是整组 `PGRST202: public.user_find(limit, q, token)`
- `/dl/SChat.apk` → HEAD 200/`content-length: 2274203`；整包 0.62s、sha 与 digest 一致；Range 连测 10/10 得 206
