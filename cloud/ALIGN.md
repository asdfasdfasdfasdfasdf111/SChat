改契约、对齐现网客户端。理由：客户端已经发出去了（用户装在手机上，20 多个版本），
契约只是一份文档，改文档的成本远低于让所有用户升级。

## 客户端实际的字段名（ChatApi.kt 里 optString/optInt/put 的原样）

snake_case，不是驼峰：
    conv_id, from_id, user_id, file_path, file_name, file_size,
    quote_id, quote_who, quote_text, created_at, p2p, addr, hash, note, db

## 游标
增量用 `since_seq`（每会话单调递增的 seq），不是时间戳。

## 幂等
发送带 `client_id`（客户端生成的 UUID），服务器按 (user_id, client_id) 唯一，
重复提交返回同一条消息，不新建。

## 契约缺的三块，按这个补
1. friends：`action=friends` → `{friends:[{id,username,avatar,remark}]}`；
   `action=friend_add` / `friend_accept` → 申请人/被申请人 + 状态
2. release：`action=version` → `{versionCode, versionName, url, size, sha256, notes}`，
   url 指静态托管的 APK（零额度）
3. 幂等：上面那条 client_id 约定，写进 msgs 表的唯一索引

补齐之后按 CONTRACT.md 建表，先只实现 boot 和 poll。
