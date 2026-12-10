# WorkBuddy 迁移 · 实测状态（2026-12-10）

用户要求「迁到 WorkBuddy 服务器，账号依旧互通」。以下是**逐项实测**的结果，
区分「已迁完」「能迁但有阻塞」「迁不了」。

---

## 一、已经在新站跑通的（实测证据）

| 能力 | 状态 | 证据 |
|---|---|---|
| 站点存活 | ✅ | `GET /api?action=version` → 200，带 `sharecode` 种 30 天 `__wb_rsc` cookie |
| 版本接口 | ✅ | `{"versionCode":66,"versionName":"Beta 4.7","size":2275979,"sha256":"8b74faec…"}` |
| APK 下载 | ✅ | `HEAD /dl/SChat.apk?sharecode=…` → 200，`content-length: 2275979`，`accept-ranges: bytes` |
| 登录发 token | ✅ | `POST /.cloud/database/rest/rpc/auth_token` → `{"ok":true,"token":"f94742…","user_id":1}` |
| boot 返回会话 | ✅ | `boot` → `me{amani}` + 2 个会话（含 members/last_text/announcement） |
| poll 返回消息 | ✅ | 含 `p2p`、`quote_*`、`file_*` 字段 |
| recalls | ✅ | `{"recalled":[6]}` |

**这意味着「发版与下载」这条链已经在新站上了**：老站 `action=version` 返回的 `url`
就是 `https://schat.app.workbuddy.host/dl/SChat.apk?sharecode=XCKN4N4XCB`。
用户点更新下载的就是新站的包。

---

## 二、卡住的两件硬事（这才是没迁完的原因）

### 阻塞 1：数据面 18 个接口未实现（stage 1）

实测 20 个 action，只有 4 个能用：

```
version   ✅    boot      ✅    poll      ✅    recalls   ✅
chats     ❌ 暂未实现   sync      ❌ 暂未实现   messages  ❌ 暂未实现
send      ❌ 暂未实现   friends   ❌ 暂未实现   requests  ❌ 暂未实现
find      ❌ 暂未实现   hot       ❌ 暂未实现   posts     ❌ 暂未实现
me        ❌ 暂未实现   blocks    ❌ 暂未实现   remarks   ❌ 暂未实现
search    ❌ 暂未实现   upload    ❌ 暂未实现   start     ❌ 暂未实现
group     ❌ 暂未实现   peer      ❌ 暂未实现   seeds     ❌ 暂未实现
```

**所以不能切客户端 baseUrl。** 安卓 `ChatApi` 依赖 `chats / sync / send / friends / hot /
posts / requests / find / search / upload / start / group` 等，一切过去这些全返回
`{"error":"暂未实现"}` → 会话列表空白、发不出消息、点进会话没消息。
这正是交接文档第 4 条「直接切会让所有用户掉线」的实测依据。

### 阻塞 2：迁移口令拿不到

- `auth_migrate` 在线上**是启用的**（返回「迁移口令不对」而不是「迁移接口未启用」）
- 但口令存在**网关环境变量 `SCHAT_MIGRATE_KEY`** 和老站配置里，**仓库内没有明文**
- 没有它就无法把老站账号写进新库（`user_map(old_uid → new_id)` 幂等映射）
- 同理 `import_bulk` 也需要 `schat_secret.import_bulk` 对应的口令，实锤返回 `{"error":"bad_key"}`

---

## 三、还差的三件收尾（交接文档已列，本次复核依然成立）

1. **演示数据没清**：新库里是 `amani / botree / cactus` + 2026-12-05 的演示会话。
   切换前必须清（`user_map` 里的 1001/2001/3001/4001、`lin_migrate/lin_gw/lin_live`）。
2. **`/dl` 页面 502**（`/dl/SChat.apk` 直链是好的，只是 HTML 落地页挂）。
3. **老站 `action=dl` 还没改 302**（等 `/dl` 页面修好）。

---

## 四、账号互通：设计已就绪，缺一把钥匙

交接文档第 ⑨ 条写的语义是对的，机制也真实存在：

```
老站 auth.php 登录成功
  → POST 新站 auth_migrate(username, old_uid, profile)   ← 需要 X-SChat-Migrate-Key
  → 调 auth_token 换新站 token
  → 把 token 返给客户端（客户端只认 token，不关心来源）
论坛不走新站，仍旧访问老站
```

**现在的状态**：客户端仍走老站 session cookie（能正常用），
新站 `auth_token` 对同一个用户名+哈希也能发 token ——
**「同一套账号两边都认」这件事在协议层已经成立**，
缺的是「新站没有这个用户时自动建号」那一步，而那一步卡在口令上。

拿到口令后要做的（约 30 行 PHP，加在老站 `auth.php` 的 login 分支后面）：

```php
// 登录成功后后台同步到新站，失败静默跳过（绝不能因为它挂掉登录）
try {
    $r = curl_post('https://schat.app.workbuddy.host/.cloud/database/rest/rpc/auth_migrate',
        ['username'=>$u['username'], 'old_uid'=>$u['id'],
         'profile'=>['pass_hash'=>$u['password'], 'email'=>$u['email']]],
        ['X-SChat-Migrate-Key: '.SCHAT_MIGRATE_KEY]);
    // 再调 auth_token 拿新站 token，随登录响应返回
} catch (Exception $e) { /* 忽略 */ }
```

---

## 五、一句话总结

> **下载与版本已经在新站；账号协议两边都认；数据面还差 18 个接口、一把迁移口令和一次清库。**
> 在数据面补齐之前把客户端切过去，等于把 App 弄瘫——所以本次**没有切**。

要推进，需要你提供其中任一项：
1. `SCHAT_MIGRATE_KEY`（或允许我在网关补 18 个 action 并重新部署）
2. 或者明确「只迁下载/版本，数据留老站」——那现在已经完成了
