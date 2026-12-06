# 三件事的决定（拍板，不用再问）

## 一、字段名：**接口按客户端现状，表名保持你的设计**

关键区分：**表名是数据库内部的事，客户端只依赖接口返回的 JSON 字段名。**

- 表继续叫 `convs` / `msgs` / `friend_req` / `remarks`（你的结构不动）
- **函数层做别名映射**，对外 JSON 必须是客户端现在的名字：
  `chats`（会话列表）、`messages`（消息数组）、`friends`、`release`、
  `last_text` / `last_kind` / `last_at`、`file_path` / `file_name` / `file_size`、
  `conv_id` / `from_id` / `user_id` / `quote_id` / `quote_who` / `quote_text` /
  `created_at` / `p2p` / `addr` / `hash` / `note` / `db`
- 理由：客户端已装在用户手机上，20 多个版本，全量升级强推不起；改接口映射是零风险，改三端客户端是高风险。

## 二、boot 签名：按客户端真实签名

```
boot(since)  →  { me, chats, messages, friends, pending, remarks, blocked, release }
```

`since` 是全局自增 `id` 游标（你保留 id 当游标是对的，跨会话用一个整数才自洽）。
`messages` 与 `friends`、`release` 必返——客户端 `ChatApi.kt:889` 依赖它们，缺一个就白屏。

## 三、Auth：**先不走 WorkBuddy Auth**

原生端 Origin 绑定没实测过，先别碰。分两步：

**阶段一（现在做）**：函数层自己鉴权
- 客户端继续用现网的 session token（`HPlus.kt` 那套 cookie/token）
- 函数用 `SECURITY DEFINER`，从 token 解析出 uid，再按 uid 做读写
- `GRANT EXECUTE TO authenticated` 之外不开放任何表——你现在的 RLS 保持原样
- 这样**客户端零改**，也不用赌 Origin 能不能过

**阶段二（以后可选）**：原生端实测通过再迁 Auth，那时才动 `HPlus.baseUrl`。

## 四、users.id 那个坑：用「业务主键 + 认证映射」绕开

不要把业务 id 改成 TEXT。做法：

```
users(
  id        BIGSERIAL PRIMARY KEY,      -- 客户端 HUser.id: Int 直接可用
  auth_uid  TEXT UNIQUE,                -- auth.uid() 落这里
  username, email, avatar, bio, created_at
)
```

所有表的外键都指向 `users.id`(int)，函数里用 `auth_uid = auth.uid()` 找到 int id 再干活。
**客户端一行都不用改。**

## 五、你那 5 处偏离我全部接受

`client_id` 幂等、`recalled_at`、全局 id 游标、`friend_req`、`remarks` —— 都是对的，
比我的契约更贴近现网实现，按你的走。

## 六、下一步就做这个（不要等我）

1. 建 `boot(since)` 与 `poll(id)` 两个 `SECURITY DEFINER` 函数，按上面第一节做字段映射
2. 给一个可复现的验证：插入 3 个用户 + 2 个会话 + 5 条消息的种子脚本，
   然后 `select boot(0)` 打印结果，把 JSON 贴给我
3. 我拿这份 JSON 跟客户端解析器逐字段比对，确认零改能跑，再谈改 `baseUrl`
