-- 017_fix_auth_migrate.sql — 修复：老论坛账号在登录时无法迁移
--
-- 症状（2026-12-17 实测）：登录接口返回 {"error":"账号迁移失败"}，
--   直接打网关的 auth_migrate 路由得到：
--     上游 404: {"code":"DATABASE_42P01","message":"missing FROM-clause entry for table \"nex\""}
--   → 云端的 auth_migrate 函数体坏掉了（跟 006_auth.sql 里这份对不上）。
--   auth_migrate 一挂，所有只有老站账号的人（WP 端全是）都登不进来：
--   loginFlow 走到 auth_migrate 就 return '账号迁移失败'。
--
-- 修法：用 006 里那份（导入 008 时验证过能建号）重新 CREATE OR REPLACE 一遍。
--   users 的 AFTER INSERT 触发器 trg_auto_join_feedback（015）会自动把人拉进反馈群，
--   不需要在函数里再补。user_map 的幂等 / 同名认领 / email 撞唯一就丢弃重试，逻辑都在下面。
--
-- 执行：一条语句一次（WorkBuddy 云数据库 db_exec_sql，mode=migrate）。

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

-- 授权（和 006 一致）
REVOKE ALL ON FUNCTION auth_migrate(text, bigint, jsonb) FROM PUBLIC, authenticated, service_role;
GRANT EXECUTE ON FUNCTION auth_migrate(text, bigint, jsonb) TO anon;

-- 自查：随便调一次应返回 {"ok":true,...}，而不是 42P01
--   SELECT auth_migrate('zz_probe', 999999999, '{}'::jsonb);
