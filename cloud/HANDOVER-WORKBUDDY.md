# 交接 · WorkBuddy 新站（schat.app.workbuddy.host）

## 身份与入口

```
endpoint        https://schat.app.workbuddy.host
applicationId   wbapp_YF0Flrjv46w70IYdZPd0YY
publishableKey  PUT_WB_ACCESS_KEY_HERE
sharecode       XCKN4N4XCB          ← 分享口令门的钥匙
```

### 分享口令门（先搞清这个，否则全是 403）

平台开了"分享口令门"：**除 `/.cloud` 开头的路径外，不带 `?sharecode=XCKN4N4XCB` 一律 403**。
带上后平台种 30 天有效的 `__wb_rsc` cookie，之后同浏览器免带。

```
https://schat.app.workbuddy.host/dl/SChat.apk?sharecode=XCKN4N4XCB   → 200（2,275,979 B）
https://schat.app.workbuddy.host/dl.html                             → 403
```

客户端不硬编码这个值：`config/client.json` 放 GitHub raw，`HPlus.loadRemoteConfig()` 启动拉取，
**换口令不用重新发版**。

## 数据面

```
POST https://schat.app.workbuddy.host/.cloud/database/rest/rpc/<函数名>
Header: x-wb-webapp-access-key: <publishableKey>
Body:   JSON，返回值直接是函数返回的 JSON
```

网关还有一层 `GET /api?action=<动作>`，内部翻译成上面的 PostgREST rpc。
`/dl/SChat.apk` 是网关自己实现的**流式代理**（`stream.pipeline`），支持 HEAD 与 Range/206。

## 数据库安全模型（不要改坏它）

```
ENABLE ROW LEVEL SECURITY，零 GRANT，零 POLICY
所有表对外不可直读
只通过 SECURITY DEFINER 函数访问：
    REVOKE ALL FROM PUBLIC;
    GRANT EXECUTE ... TO anon;
```

意思是：客户端只能调函数，拿不到表。改函数时保持 `SECURITY DEFINER` + 显式 `SET search_path`。

## SQL 文件顺序（`cloud/`）

| 文件 | 作用 |
|---|---|
| `001_schema.sql` | 表结构：users / chats / messages / remarks / blocks / friends / sessions / user_map / conv_map |
| `003_functions.sql` | 业务函数：boot / chats / messages / send / poll / friends … |
| `006_auth.sql` | 登录与老库迁移回填（**幂等**，`ON CONFLICT ON CONSTRAINT user_map_pkey`，列名要带表别名） |
| `007_auth_token.sql` | `auth_token(username, pass_hash)` → `{ok, token, user_id}` 或 `{error:'bad_credentials'}`；32 字节 hex，`sessions` 表 30 天过期 |

契约与决策记录：`cloud/CONTRACT.md`、`cloud/ALIGN.md`、`cloud/DECISIONS.md`。

## 客户端契约（改任何一边都要对齐）

返回体统一 **snake_case**，字段名与 `app/.../ChatApi.kt` 逐一对齐：

```
me / chats / messages / requests / remarks / blocks / friends / release / recalled
last_text / last_kind / last_at / conv_id / user_id / from_id / kind / text
file_name / file_size / file_path / p2p / quote_id / quote_text / quote_who / created_at
```

`created_at` 格式固定 `'YYYY-MM-DD HH24:MI:SS'`。**不是 ISO8601** —— 客户端按字符串排序、
按字符串判"今天/昨天"，改成 ISO 会静默错乱。

登录态：请求头 `X-SChat-Token: <token>`；无 token 时后端返回 `{"error":"请先登录"}`。

## 已验证的事实（可直接复用，别重复踩）

```
auth_token(amani, h_demo_amani) → {"ok":true,"token":"550651bb…","user_id":1}
boot?token=<token>              → me + chats（amani / botree）
poll + X-SChat-Token            → messages（含 p2p 字段）
poll 不带 token                  → {"error":"请先登录"}
/api?action=version             → 200 {versionCode:66, size:2275979, sha256:"8b74fae…"}
/dl/SChat.apk?sharecode=…       → 200，2,275,979 B，约 2.09 s
```

网关侧实测（平台给的数字，别自己瞎猜）：

- 整包下载 0.62~0.76 s
- 边缘到 `api.github.com` 的 TLS 在 10 s 左右断掉约 50% → 网关必须用**长连接池 + 3 次重试 + 缓存 302 签名链接（约 1 小时）**
- Range 请求修前 3/5 返回 502，修后 10/10 返回 206
- 取 GitHub 资产要用 API asset 端点并带 `Accept: application/octet-stream`，不能用 `browser_download_url`
- `versionCode/versionName` 从 tag 对应 commit 的 `app/build.gradle.kts` 里读
- 网关会用自己的缓存覆盖 `boot.release`，使它与 `action=version` 一致（那 10 行别动）

## 已知问题 / 未完成

1. **`/dl`、`/dl.html`、`/dl/` 页面路由 502**（已反馈平台）。目前 Android 按钮直接指向
   `/dl/SChat.apk?sharecode=…` 绕开它；老站 `action=dl` 落地页仍是兜底。
2. **老→新 数据迁移未做**：需要 `import_bulk(payload jsonb)` RPC（已向平台申请），
   然后导出老库 19 个用户 + 会话 + 消息，用 `user_map` / `conv_map` 做幂等映射再导入。
3. **切换前要清演示数据**：`user_map` 里的 1001/2001/3001/4001、用户 `lin_migrate/lin_gw/lin_live`、
   amani 的演示密码哈希。
4. 客户端 baseUrl 还没切到新站 —— 卡在登录回填没接完，直接切会让所有用户掉线。
5. 老站 `action=dl` 改成 302 到新站，等 `/dl` 页面 502 修好后做。

## 登录回填的设计（用户明确要求的语义）

> 登录服务时，如果查询到新服务器没有，就去老服务器查；老服务器查到了，就把这个信息同步给新服务器。

实现位置：老站 `backend/auth.php` 登录成功后 → 调 `auth_migrate`（把老库用户写进新库，幂等）
→ 再调 `auth_token` 拿新站 token 返回给客户端。客户端只认 token，不关心来源。
论坛**不走新站**，仍旧访问老站。

## 常用自检命令

```bash
KEY=PUT_WB_ACCESS_KEY_HERE
BASE=https://schat.app.workbuddy.host

# 版本
curl -s "$BASE/api?action=version"

# 登录拿 token
curl -s -X POST "$BASE/.cloud/database/rest/rpc/auth_token" \
  -H "x-wb-webapp-access-key: $KEY" -H 'Content-Type: application/json' \
  -d '{"username":"amani","pass_hash":"h_demo_amani"}'

# 带 token 取会话
curl -s "$BASE/api?action=boot&token=<TOKEN>"

# 下载（注意 sharecode）
curl -sI "$BASE/dl/SChat.apk?sharecode=XCKN4N4XCB"
```

## 调用预算（别把站打挂）

```
单设备目标 ≤ 1500 请求/天
心跳：有新消息 15 s / 空闲 60→210 s / 失败指数退避 15→300 s
全站上限 50000 次/天
```

历史上心跳 15 s 常驻导致 8640 次/天/设备，**把 InfinityFree 打到两次暂停**——这条预算不是建议，是底线。
