-- 006_auth.sql — 登录回填 + 老 uid 映射（SChat）
--
-- 目的：老站（backend-chat-live.php 那套）的用户迁到新库时，保持「同一个老 uid 永远
-- 落到同一个新 id」，并且能继续用老站那串密码哈希登录。整段迁移的最后一块。
--
-- 三条约束：
--   1. 表依旧零 GRANT、零 POLICY（user_map 也开 RLS 且不给任何 policy）。
--      唯一入口是下面两个 SECURITY DEFINER 函数。
--   2. 两个函数 EXECUTE 只给 anon：先 REVOKE FROM PUBLIC 再 GRANT TO anon。
--      PG 建函数时默认给 PUBLIC 授权，不 revoke 等于没限制（这点容易漏）。
--   3. 幂等：auth_migrate 对同一个 old_uid 反复调用，返回同一个 new_id。
--
-- 执行顺序：001 → 002 → 003 → 005 → 006（本文件）。

-- ---------------------------------------------------------------- users.pass_hash
-- 存老站原样那串哈希（PHP password_hash 的输出，形如 $2y$10$...），服务端不解析。
-- 不给默认值以外的语义：空串 = 该用户还没有可用密码（新站内注册前的状态）。
ALTER TABLE users ADD COLUMN IF NOT EXISTS pass_hash TEXT NOT NULL DEFAULT '';

-- 登录查询走 (username, pass_hash) 等值，命中率高、代价低。
-- 注意这是普通索引不是唯一索引：老站允许同名不同哈希的历史脏数据留在库里，
-- 迁移阶段不该因为一行脏数据把整批卡住；登录仍然只取最早那一行（见函数里的 ORDER BY）。
CREATE INDEX IF NOT EXISTS users_login ON users(username, pass_hash);

-- ---------------------------------------------------------------- user_map
-- 老 uid → 新 id 的永久映射。old_uid 做主键保证「一个老账号只迁一次」；
-- new_id 唯一保证「一个新 id 不被两个老账号认领」（否则登录会指向同一个人）。
CREATE TABLE IF NOT EXISTS user_map (
  old_uid    BIGINT PRIMARY KEY,
  new_id     BIGINT NOT NULL UNIQUE REFERENCES users(id) ON DELETE CASCADE,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

ALTER TABLE user_map ENABLE ROW LEVEL SECURITY;
-- 刻意不建 policy、不 GRANT：这张表只允许函数内部读写。

-- ---------------------------------------------------------------- auth_migrate
-- auth_migrate(username, old_uid, profile) → {ok, new_id, id, username, created}
--
-- profile 支持的键（都可缺省）：
--   pass_hash  老站的密码哈希，落到 users.pass_hash
--   avatar     头像地址
--   bio        签名
--   email      邮箱（撞了唯一约束就丢掉它继续，不让整次迁移失败）
--   auth_uid   将来接 WorkBuddy Auth 时用，现在留空即可
--
-- 语义：
--   · old_uid 已在 user_map → 原样返回那个 new_id，created=false（幂等）
--   · username 已存在（新站先注册过）→ 认领那一行，只补空字段，created=false
--   · 都没有 → 建一行，created=true
CREATE OR REPLACE FUNCTION auth_migrate(
  username text,
  old_uid bigint,
  profile jsonb DEFAULT '{}'::jsonb
)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
#variable_conflict use_variable
DECLARE
  nm      text := btrim(coalesce(username, ''));
  uid     bigint;
  created boolean := false;
  ph      text := coalesce(profile ->> 'pass_hash', '');
  av      text := coalesce(profile ->> 'avatar', '');
  bi      text := coalesce(profile ->> 'bio', '');
  em      text := nullif(btrim(coalesce(profile ->> 'email', '')), '');
  au      text := nullif(btrim(coalesce(profile ->> 'auth_uid', '')), '');
BEGIN
  IF old_uid IS NULL OR old_uid <= 0 THEN
    RETURN jsonb_build_object('error', 'old_uid_invalid');
  END IF;

  IF nm = '' THEN
    nm := btrim(coalesce(profile ->> 'username', ''));
  END IF;
  IF nm = '' THEN
    RETURN jsonb_build_object('error', 'username_required');
  END IF;

  -- ① 幂等短路
  SELECT m.new_id INTO uid FROM user_map m WHERE m.old_uid = old_uid;
  IF uid IS NOT NULL THEN
    RETURN jsonb_build_object(
      'ok', true, 'new_id', uid, 'id', uid,
      'username', (SELECT u.username FROM users u WHERE u.id = uid),
      'created', false);
  END IF;

  -- ② 同名已存在 → 认领（只填空值，不覆盖新站里已有的资料）
  SELECT u.id INTO uid FROM users u WHERE u.username = nm ORDER BY u.id LIMIT 1;

  IF uid IS NULL THEN
    BEGIN
      INSERT INTO users (auth_uid, username, email, avatar, bio, pass_hash)
      VALUES (au, nm, em, av, bi, ph)
      RETURNING id INTO uid;
      created := true;
    EXCEPTION WHEN unique_violation THEN
      -- 两种可能：并发下别人刚把这名字建好（回读即可）；
      -- 或者只有 email 撞了（同名没撞）——那就不带 email 再插一次。
      SELECT u.id INTO uid FROM users u WHERE u.username = nm ORDER BY u.id LIMIT 1;
      IF uid IS NULL THEN
        INSERT INTO users (auth_uid, username, avatar, bio, pass_hash)
        VALUES (au, nm, av, bi, ph)
        RETURNING id INTO uid;
        created := true;
      END IF;
    END;
  ELSE
    UPDATE users u SET
      pass_hash = CASE WHEN u.pass_hash = '' THEN ph ELSE u.pass_hash END,
      avatar    = CASE WHEN u.avatar    = '' THEN av ELSE u.avatar    END,
      bio       = CASE WHEN u.bio       = '' THEN bi ELSE u.bio       END,
      auth_uid  = coalesce(u.auth_uid, au)
    WHERE u.id = uid;
  END IF;

  -- 注意：不能用 `ON CONFLICT (old_uid)`。函数开了 #variable_conflict use_variable，
  -- 冲突目标里的 old_uid 会被解析成变量（非列引用），PG 报 42P10
  -- 「there is no unique or exclusion constraint matching the ON CONFLICT specification」。
  -- 改成按约束名指定，绕开名字歧义。
  INSERT INTO user_map (old_uid, new_id) VALUES (auth_migrate.old_uid, uid)
  ON CONFLICT ON CONSTRAINT user_map_pkey DO NOTHING;

  -- 并发下可能被另一个请求抢先插入（DO NOTHING 之后这里读到的才是权威值）
  SELECT m.new_id INTO uid FROM user_map m WHERE m.old_uid = auth_migrate.old_uid;

  RETURN jsonb_build_object(
    'ok', true, 'new_id', uid, 'id', uid,
    'username', (SELECT u.username FROM users u WHERE u.id = uid),
    'created', created);
END
$fn$;

-- ---------------------------------------------------------------- auth_login
-- auth_login(username, pass_hash) → {user:{id,username}} | {error:'user_not_found'}
--
-- 只做比对，不签发 token：签发在 007_auth_token.sql 里（sessions 零 GRANT，
-- 老站连不上库，只能走函数）。这样客户端零改，登录后拿到 session token 就能走 boot/poll。
-- 故意不区分「用户不存在」和「密码不对」——同一个返回值，避免暴露用户名是否存在。
CREATE OR REPLACE FUNCTION auth_login(
  username text,
  pass_hash text DEFAULT ''
)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
#variable_conflict use_variable
DECLARE
  u record;
BEGIN
  IF btrim(coalesce(username, '')) = '' OR coalesce(pass_hash, '') = '' THEN
    RETURN jsonb_build_object('error', 'user_not_found');
  END IF;

  SELECT x.id, x.username INTO u
    FROM users x
   WHERE x.username = btrim(auth_login.username)
     AND x.pass_hash = auth_login.pass_hash
     AND x.pass_hash <> ''
   ORDER BY x.id
   LIMIT 1;

  IF u.id IS NULL THEN
    RETURN jsonb_build_object('error', 'user_not_found');
  END IF;

  RETURN jsonb_build_object(
    'user', jsonb_build_object('id', u.id, 'username', u.username));
END
$fn$;

-- ---------------------------------------------------------------- 授权
-- PG 默认把新函数的 EXECUTE 给 PUBLIC，所以「只给 anon」必须显式 revoke。
-- 另外这个环境给新对象配了 DEFAULT PRIVILEGES，authenticated / service_role 也会自动带上
-- EXECUTE（实测 proacl 里有），所以一并收回，否则「只给 anon」是假的。
REVOKE ALL ON FUNCTION auth_migrate(text, bigint, jsonb) FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION auth_login(text, text) FROM PUBLIC, authenticated, service_role;

GRANT EXECUTE ON FUNCTION auth_migrate(text, bigint, jsonb) TO anon;
GRANT EXECUTE ON FUNCTION auth_login(text, text) TO anon;

-- 落库后的期望：proacl 里只剩 anon=X 与属主，其它角色一个都没有。
-- 自查：SELECT proname, proacl FROM pg_proc WHERE proname IN ('auth_migrate','auth_login');
