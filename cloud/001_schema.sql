-- SChat 云环境 · 建表迁移（WorkBuddy Cloud Service / PostgreSQL）
--
-- 应用：SChat（云环境注册名暂为「闪聊」）  applicationId = wbapp_YF0Flrjv46w70IYdZPd0YY
-- 数据面：https://schat.app.workbuddy.host
-- 已在本环境执行通过（2026-12-06）。逐条对应 CONTRACT.md 第二节，
-- 但有三处**刻意的偏离**，都写在下面各表注释里 —— 契约原文那三处会让客户端坏掉。
--
-- 执行方式：workbuddy_cloudservice_db_exec_sql，mode=migrate，**一条语句一次调用**。
-- 全部 IF NOT EXISTS，可重复执行。
--
-- 安全姿势：10 张表全部 ENABLE ROW LEVEL SECURITY，且**不给 anon / authenticated 任何
-- GRANT、不建任何 POLICY**。也就是说现在数据面拿 publishableKey 也读不到一行 —— 这是
-- 故意的：唯一的门是后面的 SECURITY DEFINER 函数（boot / poll / send …），
-- 表本身不对客户端开放。加函数时只 GRANT EXECUTE 给 authenticated。

-- ── 1. users ────────────────────────────────────────────────────────────────
-- id 用 TEXT 而不是整型：WorkBuddy Auth 的 auth.uid() 返回 text（如 EchhGXFadSANiCSaVim2wQ），
-- 现网 PHP 的整型 user_id 无法直接平移，客户端 HUser.id:Int 也要跟着改成 String。
CREATE TABLE IF NOT EXISTS users (
  id         TEXT PRIMARY KEY DEFAULT auth.uid(),
  username   TEXT UNIQUE,
  email      TEXT UNIQUE,
  avatar     TEXT NOT NULL DEFAULT '',
  bio        TEXT NOT NULL DEFAULT '',
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- ── 2. convs ────────────────────────────────────────────────────────────────
CREATE TABLE IF NOT EXISTS convs (
  id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  kind       TEXT NOT NULL DEFAULT 'direct' CHECK (kind IN ('direct', 'group')),
  title      TEXT NOT NULL DEFAULT '',
  owner_id   TEXT NOT NULL DEFAULT auth.uid(),
  last_seq   BIGINT NOT NULL DEFAULT 0,
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- ── 3. conv_mem ─────────────────────────────────────────────────────────────
CREATE TABLE IF NOT EXISTS conv_mem (
  conv_id   BIGINT NOT NULL REFERENCES convs(id) ON DELETE CASCADE,
  user_id   TEXT NOT NULL,
  role      TEXT NOT NULL DEFAULT 'member',
  joined_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  PRIMARY KEY (conv_id, user_id)
);

-- ── 4. conv_user ────────────────────────────────────────────────────────────
CREATE TABLE IF NOT EXISTS conv_user (
  user_id       TEXT NOT NULL,
  conv_id       BIGINT NOT NULL REFERENCES convs(id) ON DELETE CASCADE,
  last_read_seq BIGINT NOT NULL DEFAULT 0,
  PRIMARY KEY (user_id, conv_id)
);

-- ── 5. msgs ─────────────────────────────────────────────────────────────────
-- 偏离 A：加了 client_id。契约的验收第 2 条要求「互发 20 条无重复」，但现网靠
--   chat_messages(user_id, client_id) 唯一索引做弱网重发幂等（backend-chat-live.php:726-744）。
--   没有这一列，「无重复」在 4G 抖动下必然失败。
-- 偏离 B：加了 recalled_at。契约 poll 要返回 recalled[]，但 msgs 里没有任何能表达撤回的列；
--   现网是 deleted=1 软删 + 独立 recalls 清单（:1254-1266 / :2011-2019）。
--   recalled_at 非空 = 已撤回，poll 直接 WHERE recalled_at IS NOT NULL 出清单。
-- 偏离 C：保留全局自增 id 作为**游标**（跟现网一致），seq 只做会话内排序/间隙检测。
--   契约「seq 每会话单调递增 + 单个 poll?since=<seq>」不自洽 —— 不带 conv 时跨会话没法用
--   一个整数表达游标；客户端现在传的就是全局 id（ChatApi.kt:951）。
CREATE TABLE IF NOT EXISTS msgs (
  id          BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  conv_id     BIGINT NOT NULL REFERENCES convs(id) ON DELETE CASCADE,
  seq         BIGINT NOT NULL,
  from_id     TEXT NOT NULL,
  kind        TEXT NOT NULL DEFAULT 'text'
              CHECK (kind IN ('text', 'photo', 'file', 'voice', 'system')),
  text        TEXT,
  file_name   TEXT NOT NULL DEFAULT '',
  file_size   BIGINT NOT NULL DEFAULT 0,
  file_hash   TEXT NOT NULL DEFAULT '',
  client_id   TEXT NOT NULL DEFAULT '',
  recalled_at TIMESTAMPTZ,
  created_at  TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- ── 6. blocks ───────────────────────────────────────────────────────────────
CREATE TABLE IF NOT EXISTS blocks (
  user_id    TEXT NOT NULL,
  blocked_id TEXT NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  PRIMARY KEY (user_id, blocked_id)
);

-- ── 7. seeds ────────────────────────────────────────────────────────────────
-- PK 是 (hash, user_id)：同一个人对同一 hash 只留一条，重新通告就 upsert。
-- updated_at 超过 10 分钟算离线（TTL 由 seeds 函数在做查询时判断，不靠定时清理）。
CREATE TABLE IF NOT EXISTS seeds (
  hash       TEXT NOT NULL,
  user_id    TEXT NOT NULL,
  addr       TEXT NOT NULL,
  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  PRIMARY KEY (hash, user_id)
);

-- ── 8. wants ────────────────────────────────────────────────────────────────
-- created_at 超过 2 分钟作废，同上，查询时判断。
CREATE TABLE IF NOT EXISTS wants (
  hash       TEXT NOT NULL,
  user_id    TEXT NOT NULL,
  addr       TEXT NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  PRIMARY KEY (hash, user_id)
);

-- ── 9. friend_req ───────────────────────────────────────────────────────────
-- 偏离 D：契约第二节列了 8 张表，但 boot 要返回 pending（好友申请）—— 没有表可查。
--   现网对应 chat_friend_requests（backend:653）。
CREATE TABLE IF NOT EXISTS friend_req (
  id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  from_id    TEXT NOT NULL,
  to_id      TEXT NOT NULL,
  note       TEXT NOT NULL DEFAULT '',
  status     TEXT NOT NULL DEFAULT 'pending'
             CHECK (status IN ('pending', 'accepted', 'declined')),
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- ── 10. remarks ────────────────────────────────────────────────────────────
-- 偏离 E：同上，boot 要返回 remarks（{uid: 备注名}），契约没给表。
--   现网对应 chat_remarks（backend:687）。
CREATE TABLE IF NOT EXISTS remarks (
  user_id   TEXT NOT NULL,
  target_id TEXT NOT NULL,
  name      TEXT NOT NULL DEFAULT '',
  PRIMARY KEY (user_id, target_id)
);

-- ── 索引 ────────────────────────────────────────────────────────────────────
-- 会话内 seq 唯一：发送时 seq = convs.last_seq + 1，这条索引兜住并发重复分配。
CREATE UNIQUE INDEX IF NOT EXISTS msgs_conv_seq ON msgs(conv_id, seq);
-- 幂等键：只对带 client_id 的行生效（历史/系统消息不参与）。
CREATE UNIQUE INDEX IF NOT EXISTS msgs_idem ON msgs(from_id, client_id) WHERE client_id <> '';
-- poll 的两种拉法：跨会话（按 id）和单会话（按 conv_id + id）。
CREATE INDEX IF NOT EXISTS msgs_conv_id ON msgs(conv_id, id DESC);
CREATE INDEX IF NOT EXISTS conv_mem_user ON conv_mem(user_id);
CREATE INDEX IF NOT EXISTS conv_user_conv ON conv_user(conv_id);
CREATE INDEX IF NOT EXISTS friend_req_to ON friend_req(to_id, status);
CREATE INDEX IF NOT EXISTS friend_req_from ON friend_req(from_id, status);

-- ── RLS：全表开，但一条 POLICY 都不建 ───────────────────────────────────────
ALTER TABLE users      ENABLE ROW LEVEL SECURITY;
ALTER TABLE convs      ENABLE ROW LEVEL SECURITY;
ALTER TABLE conv_mem   ENABLE ROW LEVEL SECURITY;
ALTER TABLE conv_user  ENABLE ROW LEVEL SECURITY;
ALTER TABLE msgs       ENABLE ROW LEVEL SECURITY;
ALTER TABLE blocks     ENABLE ROW LEVEL SECURITY;
ALTER TABLE seeds      ENABLE ROW LEVEL SECURITY;
ALTER TABLE wants      ENABLE ROW LEVEL SECURITY;
ALTER TABLE friend_req ENABLE ROW LEVEL SECURITY;
ALTER TABLE remarks    ENABLE ROW LEVEL SECURITY;
