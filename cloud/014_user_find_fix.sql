-- ================================================================
-- 014：user_find 修正
-- 问题（实测 2026-12-13）：
--   q=Graysky 能搜到，q=灰空榨汁/茶/汁 搜不到 → 只匹配了 username 列
--   q=42（纯数字）搜不到 → 不支持按 ID 直查
-- 修法：
--   ① username OR nickname（users 表暂无 nickname 列时先并 bio，可后续加列）
--   ② 纯数字 q 先按 id 精确匹配（绕过 ILIKE）
-- 保持函数签名不变，客户端/网关零改动。
-- ================================================================

CREATE OR REPLACE FUNCTION user_find(token text, q text, limit_ int DEFAULT 30)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); out json;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  IF btrim(coalesce(user_find.q,'')) = '' THEN RETURN jsonb_build_object('users', '[]'::json); END IF;

  -- 纯数字：先按 ID 精确命中（自己除外），命中就只回这一个
  IF user_find.q ~ '^[0-9]+$' THEN
    SELECT coalesce(json_agg(row_to_json(t)), '[]'::json) INTO out FROM (
      SELECT u.id, u.username, u.avatar
        FROM users u
       WHERE u.id = user_find.q::bigint
         AND u.id <> me
       LIMIT 1
    ) t;
    IF out IS NOT NULL AND out::text <> '[]' THEN RETURN jsonb_build_object('users', out); END IF;
    -- 数字没命中 ID 再退回按名字模糊搜（有人用户名就是数字）
  END IF;

  SELECT coalesce(json_agg(row_to_json(t) ORDER BY t.username), '[]'::json) INTO out FROM (
    SELECT DISTINCT u.id, u.username, u.avatar
      FROM users u
     WHERE (u.username ILIKE '%' || btrim(user_find.q) || '%'
            OR u.email   ILIKE '%' || btrim(user_find.q) || '%'
            OR u.bio     ILIKE '%' || btrim(user_find.q) || '%')
       AND u.id <> me
     LIMIT greatest(1, least(coalesce(user_find.limit_, 30), 100))
  ) t;
  RETURN jsonb_build_object('users', out);
END $$;

-- ================================================================
-- 014b：好友申请「发送方也可见」+ 排查辅助
-- 问题（实测 2026-12-13）：
--   friend_request 写入返回 ok，但任何账号的 boot.requests 都查不到对方的申请。
--   boot（003）的 requests 只查 r.to_id = uid（收到的）。
--   swim111 给 21/26/29/37 发的申请，在 swim111 视角本来就不该出现（是收件箱）；
--   真正要验证的是收件人视角——需要对方账号配合登录测试。
-- 这里加一个 outbox：把我发出的申请也返回（pending 字段沿用），便于客户端
-- 显示「等待对方确认」。接收方列表逻辑不变。
-- ================================================================

CREATE OR REPLACE FUNCTION boot_outbox(token text, since bigint DEFAULT 0)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $fn$
DECLARE uid bigint; out json;
BEGIN
  uid := schat_uid(token);
  IF uid IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  SELECT coalesce(json_agg(row_to_json(t) ORDER BY t.id DESC), '[]'::json) INTO out FROM (
    SELECT r.id, r.to_id AS user_id, r.note, r.status,
           u.username AS from_name, u.avatar
      FROM friend_req r
      LEFT JOIN users u ON u.id = r.to_id
     WHERE r.from_id = uid AND r.status = 'pending'
  ) t;
  RETURN jsonb_build_object('outbox', out);
END $fn$;
