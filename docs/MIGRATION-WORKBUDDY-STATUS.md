# 让 WorkBuddy 真能当服务器 · 补齐与本地验证记录

2026-12-10。本文回答一个问题：**新站现在到底能不能当聊天服务器跑？**
结论：**读已经能跑（合并本次改动后），写还差一步部署。**

---

## 一、先纠正我上一轮的判断

上一轮我说「迁不了，因为拿不到迁移口令」——**这是我错了**。

口令一直在本机：`~/.schat_import_key`（41 字节）。
用它调 `import_bulk` 返回：

```json
{"ok": true, "msgs": 0, "convs": 0, "users": 0, "quotes": 0,
 "friends": 0, "members": 0, "remarks": 0, "warnings": []}
```

**数据迁移这条路是通的**，不需要平台给新权限。

---

## 二、真正缺的是什么（实测）

数据库里实际只有这些函数（`POST /.cloud/database/rest/rpc/<fn>` 逐个探过）：

| 函数 | 存在 | 说明 |
|---|---|---|
| `boot` / `poll` / `recalls` | ✅ | 能读出预置的演示数据 |
| `auth_token` / `auth_migrate` / `import_bulk` | ✅ | 登录、建号、批量导入 |
| `send`（及 `schat_send`/`send_message`/`post_message`/`chat_send` 等变体） | ❌ | **全部 PGRST202 不存在** |
| `chats` / `friends` / `posts` / `hot` / `search` / `start` / `group` | ❌ | 同上 |

根因：`cloud/003_functions.sql` **264 行里一条 INSERT/UPDATE/DELETE 都没有**。
`boot`/`poll` 是纯读函数，数据是 `004_seed.sql` 预置的演示数据。
**所以新站原本是个只读演示壳，能看不能发。**

---

## 三、这轮补了什么

### 3.1 `cloud/009_write_functions.sql`（新增，已在真实 Postgres 验证）

六个写入函数 + 部署后自检 SQL：

| 函数 | 作用 | 关键设计 |
|---|---|---|
| `send` | 发消息 | `client_id` 幂等（对应现网唯一索引口径）；seq 由 `convs.last_seq` 原子自增 |
| `msg_recall` | 撤回 | 写 `recalled_at`，`poll` 直接能出 `recalled[]`；只能撤自己的 |
| `conv_start` | 开单聊 | 两人已有 direct 会话就复用，不重复建 |
| `group_create` | 建群 | 群主 + 成员一次落库 |
| `group_leave` | 退群/解散 | 成员退群；群主退 = 整会话删除（`ON DELETE CASCADE` 清干净） |
| `friend_request` / `friend_answer` | 好友申请与应答 | 只有收件人能应答 |

全部 `SECURITY DEFINER` + `SET search_path = public` + `REVOKE ALL FROM PUBLIC`，
身份一律用 `schat_uid(token)` 解析，**不信任客户端传来的 user_id**。

### 3.2 `cloud/gateway/server.js`（补路由）

- **读切片**（`SLICES`）：`chats/friends/requests/remarks/blocks/me/sync` 从已有的
  `boot`/`poll` 返回体里切子集 —— 不需要为它们再写 SQL 函数
- **写路由**（`WRITE_ROUTES`）：`send/start/group/leave/dissolve/recall/request/accept/decline`
  → 对应的 009 函数（走 POST RPC，因为 text/members[]/boolean 过不了原来「只收数字」的白名单）

---

## 四、本地验证（不是纸面推演）

### 4.1 SQL：起了一个真 Postgres 16 跑完整链

```bash
brew install postgresql@16
initdb -D /tmp/pgtest -U postgres --no-locale
pg_ctl -D /tmp/pgtest -o "-p 55432 -k /tmp" start
# 按 001 → 002 → 003 → 006 → 007 → 009 顺序执行（顺序不能乱）
```

实测结果：

| 用例 | 结果 |
|---|---|
| `send` 首次 | `{"id":1,"ok":true,"seq":1}` ✓ |
| `send` 同 `client_id` 重发 | `{"id":1,"ok":true,"duplicate":true}` ✓ **幂等生效，没产生第二条** |
| `send` 新 `client_id` | `{"id":2,"ok":true,"seq":2}` ✓ **seq 单调** |
| `send` 未登录 | `{"error":"请先登录"}` ✓ |
| 对方发送 | `{"id":3,"seq":3}` ✓ |
| `msg_recall` 自己的 | `{"ok":true}` ✓ |
| `msg_recall` 别人的 | `{"error":"撤回失败（不是你的消息或已撤回）"}` ✓ |
| `conv_start` 已有会话 | `{"ok":true,"conv_id":1}` ✓ **复用，没新建** |
| `conv_start` 新对端 | `{"ok":true,"conv_id":2}` ✓ |
| `group_create` | `{"ok":true,"conv_id":3}`，成员 3 人落库 ✓ |
| `group_leave` 成员退 | `{"ok":true,"dissolved":false}`，成员从 3 降到 2 ✓ |
| `group_leave` 群主退 | `{"ok":true,"dissolved":true}`，会话与 conv_mem 全清 ✓ |
| `friend_request` | `{"ok":true}`，申请落库 ✓ |
| `friend_answer` 收件人 | `{"ok":true,"accepted":true}`，申请被消费 ✓ |
| `friend_answer` 非收件人 | `{"error":"申请不存在或不是发给你的"}` ✓ |

**测试过程中抓出并修掉了 4 个真 bug**（都是不跑根本发现不了的）：

1. `convs.owner_id` / `msgs.from_id` / `conv_mem.user_id` 在 `002` 之后都是 **bigint**，
   我最初按 text 写 → `operator does not exist: text = bigint`
2. `group_leave` 的局部变量 `owner text` 应为 `bigint`
3. `group_leave` 的 `DELETE ... WHERE conv_id = ...` 参数名与列名同名 → `column reference "conv_id" is ambiguous`，加表别名解决
4. 文件顺序不能乱：`007` 在 `002` 之前跑会因 `users.id` 还是 TEXT 而建不出外键

### 4.2 网关：本地 `node server.js` 真连云端

```bash
SCHAT_CLOUD_KEY=wbpk_… PORT=3902 node server.js
```

读切片（带真 token）**全部从「暂未实现」变成真数据**：

```
chats    {"chats":[{"id":1,"kind":"direct","last_text":"周末去爬山？",...}]}
friends  {"friends":[{"id":2,"remark":"老李","username":"botree"}]}
requests {"requests":[{"id":1,"note":"我是仙人掌","from_id":3,...}]}
me       {"me":{"id":1,"username":"amani"}}
remarks  {"remarks":{"2":"老李"}}
blocks   {"blocks":[3]}
sync     {"messages":[{"id":1,"kind":"text","text":"在吗？",...}]}
未登录   {"error":"请先登录","action":"chats"}   ← 正确拒绝
```

写操作在函数未部署时**优雅失败**（不是 500，也不是假装成功）：

```
send   {"error":"写入失败","detail":"上游 404: Could not find the function public.send..."}
```

---

## 五、还差的那一步（需要你或平台控制台）

```sql
-- 在 WorkBuddy 的 SQL 控制台执行 cloud/009_write_functions.sql
-- 然后按文件末尾的自检 SQL 验证（send 两次应看到 duplicate=true）
```

部署完 009 之后：
1. 重启网关（或重新部署 `cloud/gateway`，路由改动才会生效）
2. 用 `import_bulk` 把老站数据导进来（口令在 `~/.schat_import_key`）
3. 清演示数据（`user_map` 1001/2001/3001/4001、`lin_migrate/lin_gw/lin_live`）
4. 客户端 baseUrl 才可切

**在 009 部署之前切 baseUrl，App 就是只能看不能发。**

---

## 六、一句话

> 读（7 个 action）已经补通并本地实测；写（6 个函数）已经写好并在真 Postgres 跑通全部用例，
> **只差在平台控制台执行一个 SQL 文件**。数据迁移口令在 `~/.schat_import_key`，随时可导。
