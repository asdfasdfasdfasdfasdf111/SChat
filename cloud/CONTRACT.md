# SChat 后端迁移契约（WorkBuddy Cloud Service）

> 用途：这份文件是**接口与数据结构的唯一约定**，给谁实现都一样。
> 现状：Android 客户端调用 `touch.php` 的 12 个 action；目标是在 WorkBuddy 云环境里
> 用 Database + Auth + 静态托管 重实现其中 8 个，`version/apk` 走静态。

## 一、迁移范围

| 原 action | 新实现 | 说明 |
|---|---|---|
| `boot` | 函数 `boot` | 冷启动一次拿全：我 / 会话 / 未读 / 好友申请 |
| `poll` | 函数 `poll` | 增量：新消息 + 撤回清单（客户端带游标） |
| `send` | 函数 `send` | 写消息（**只写文本与文件标签，不写字节**） |
| `chats` | 并入 `boot` | 会话列表 |
| `seeds` / `seed` / `want` / `wants` | 函数 `seeds` / `seed` | 做种与打洞信令，带 TTL |
| 注册 / 登录 / 找回 | **Auth 模块** | 替掉自建 users 表 + Brevo 验证码邮件 |
| `version` / `apk` / 落地页 / 注册页 | **静态托管** | 零额度，覆盖同一路径即可发版 |

不做：`chunk_*`（文件已零字节过服务器，中继是最后兜底，可暂不迁）。

## 二、表结构（Database）

```
users      id, username(uniq), email(uniq), avatar, bio, created_at
convs      id, kind(text|group), title, owner_id, last_seq, updated_at
conv_mem   conv_id, user_id, role, joined_at        -- 复合主键 (conv_id,user_id)
conv_user  user_id, conv_id, last_read_seq          -- 「我参与的会话」索引
msgs       id, conv_id, seq, from_id, kind, text, file_name, file_size,
           file_hash, created_at                    -- 索引 (conv_id, seq)
blocks     user_id, blocked_id
seeds      hash, user_id, addr, updated_at          -- 索引 (hash)，updated_at 做 TTL
wants      hash, user_id, addr, created_at          -- 索引 (hash)，created_at 做 TTL(2min)
```

要点：
- `msgs.seq` 每个会话单调递增，客户端用 `poll?since=<seq>` 拉增量 → 一轮一个请求。
- `seeds.updated_at` 超过 10 分钟视为离线；`wants.created_at` 超过 2 分钟作废。
- **文件字节不进任何表**，只有 `file_hash` 标签。

## 三、接口契约（函数入参 → 出参）

### POST /boot
入：`{ token }`
出：`{ me:{id,username,avatar}, convs:[{id,title,kind,last_seq,last:{text,kind,at}}],
      pending:[friend requests], remarks:{uid:name}, blocked:[uid] }`

### GET /poll?since=<seq>&conv=<id?>
入：`{ token, since, conv? }`
出：`{ msgs:[{id,conv_id,seq,from_id,kind,text,fileName,fileSize,fileHash,at}],
      recalled:[msgId], convs?:[...] }`

### POST /send
入：`{ token, conv, kind, text?, fileName?, fileSize?, fileHash? }`
出：`{ id, seq, at }`

### POST /seed
入：`{ token, hash, addr }`（addr 可含 `v4,v6` 双地址）→ 出：`{ok:true}`

### GET /seeds?hash=<hash>
入：`{ token, hash }`
出：`{ peers:[addr...], hosted:false, size:0 }`
（`hosted` 恒 false：服务器不再持有任何文件）

### POST /want
入：`{ token, hash, addr }` → 出：`{ok:true}`

### GET /wants?hash=a,b,c
入：`{ token, hash }` → 出：`{ wants:[{hash,addr}] }`

## 四、客户端改动（一处）

`HPlus.baseUrl` 从 `https://h-plus.gt.tc` 改为新环境 endpoint；
Auth 换成云服务的登录后，`forgotPassword/resetPassword` 两处调用删除。

## 五、验收

1. `boot` 一次拿到会话列表与未读数（对比现网返回一致）
2. 两台设备互发 20 条消息，`poll` 增量正确、无重复无丢
3. 发一个 5MB 文件：服务器侧 `msgs` 只有标签行，无任何字节
4. 单设备静默 1 小时：请求数 ≤ 60
