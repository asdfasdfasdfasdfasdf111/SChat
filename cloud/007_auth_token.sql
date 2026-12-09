-- 007_auth_token.sql — 登录后签发 session token（SChat）
--
-- 目的：006 里说了「token 由老站写 sessions」，但 sessions 零 GRANT，老站连不到云库，
-- 那条路走不通。补一个 RPC 让 token 真正落地：
--   auth_token(username, pass_hash) → {ok, token, user_id} | {error:'bad_credentials'}
--
-- 语义：
--   1. 用 (username, pass_hash) 等值比对（老站原样那串 $2y$10$…，服务端不解析）；
--      不区分「用户不存在」和「密码不对」，统一 bad_credentials，不暴露用户名是否存在。
--   2. 命中则生成 32 字节随机 hex（64 个 hex 字符）写进 sessions，
--      created_at 默认 now()、expires_at = now() + 30 天。
--   3. 每次登录**新增一行**，不复用旧 token —— 同一账号登两次得到两个不同 token，
--      两台设备互不踢线；退出登录时删自己那一行即可。
--
-- 约束（跟 006 一致）：
--   · sessions 零 GRANT、零 POLICY（RLS 开着，不给 policy），唯一入口是 SECURITY DEFINER 函数。
--   · EXECUTE 只给 anon；这个环境的 DEFAULT PRIVILEGES 会把 authenticated / service_role
--     也带上，必须一起 revoke，光 revoke PUBLIC 是假的。
--
-- 执行顺序：001 → 002 → 003 → 005 → 006 → 007（本文件）。

-- ---------------------------------------------------------------- sessions
-- 002 已建过，这里写成 IF NOT EXISTS 只为让本文件能单独在干净库上跑。
-- 列序沿用 002（token, user_id, created_at, expires_at）；函数一律按列名插入，不依赖列序。
CREATE TABLE IF NOT EXISTS sessions (
  token      TEXT PRIMARY KEY,
  user_id    BIGINT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  expires_at TIMESTAMPTZ NOT NULL DEFAULT now() + interval '30 days'
);

ALTER TABLE sessions ENABLE ROW LEVEL SECURITY;
-- 刻意不建 policy、不 GRANT：这张表只允许函数内部读写（schat_uid 也只读它）。

-- ---------------------------------------------------------------- auth_token
-- 随机源：没有 pgcrypto（实测 pg_extension 里没有 gen_random_bytes），所以用两个
-- gen_random_uuid() 拼 64 个 hex 字符 —— PG13+ 内建，v4 UUID 各 122 位随机，两个足够。
CREATE OR REPLACE FUNCTION auth_token(
  username text,
  pass_hash text
)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
#variable_conflict use_variable
DECLARE
  uid bigint;
  nm  text := btrim(coalesce(username, ''));
  ph  text := coalesce(pass_hash, '');
  tok text;
  n   int := 0;
BEGIN
  IF nm = '' OR ph = '' THEN
    RETURN jsonb_build_object('error', 'bad_credentials');
  END IF;

  -- 列一律带表别名：函数开了 #variable_conflict use_variable，
  -- 裸写 pass_hash 会被解析成变量而不是 users.pass_hash（条件恒真，等于免密登录）。
  SELECT u.id INTO uid
    FROM users u
   WHERE u.username  = auth_token.username
     AND u.pass_hash = auth_token.pass_hash
     AND u.pass_hash <> ''
   ORDER BY u.id
   LIMIT 1;

  IF uid IS NULL THEN
    RETURN jsonb_build_object('error', 'bad_credentials');
  END IF;

  -- 撞主键的概率是 2^-122 量级，但撞了就重抽，绝不能让登录 500。
  LOOP
    n := n + 1;
    tok := replace(gen_random_uuid()::text, '-', '')
        || replace(gen_random_uuid()::text, '-', '');
    BEGIN
      INSERT INTO sessions (token, user_id, created_at, expires_at)
      VALUES (tok, uid, now(), now() + interval '30 days');
      EXIT;
    EXCEPTION WHEN unique_violation THEN
      IF n >= 3 THEN
        RAISE;
      END IF;
    END;
  END LOOP;

  RETURN jsonb_build_object('ok', true, 'token', tok, 'user_id', uid);
END
$fn$;

-- ---------------------------------------------------------------- 授权
-- 与 006 同样的三步：PUBLIC / authenticated / service_role 全收回，只留 anon。
REVOKE ALL ON FUNCTION auth_token(text, text) FROM PUBLIC, authenticated, service_role;

GRANT EXECUTE ON FUNCTION auth_token(text, text) TO anon;

-- 落库后的期望：proacl 里只剩 anon=X 与属主。
-- 自查：SELECT proname, proacl FROM pg_proc WHERE proname = 'auth_token';
