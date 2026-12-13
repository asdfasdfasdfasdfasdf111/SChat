-- ================================================================
-- 015：SChat反馈群 = 全员群
-- 需求（用户 2026-12-13）：
--   · 反馈群默认存在，所有人都在里面，新注册的用户自动加入
--   · 无法删除、所有人都看得到全部对话
-- 实现：
--   ① 常量函数 feedback_conv_id() —— 群 id 的唯一真源（不存在则自动建）
--   ② auth 注册后自动拉人进群（挂到现有注册函数之后；找不到注册函数时
--      用触发器兜底：users 有新行 → 自动入群）
--   ③ boot 的 chats 里无需特判——conv_mem 有记录自然会出现在会话列表
-- ================================================================

CREATE OR REPLACE FUNCTION feedback_conv_id()
RETURNS bigint LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public AS $fn$
DECLARE v_id bigint; v_owner bigint;
BEGIN
  SELECT id INTO v_id FROM convs WHERE kind='group' AND title='SChat反馈群' ORDER BY id LIMIT 1;
  IF v_id IS NOT NULL THEN RETURN v_id; END IF;

  -- 首个用户当 owner（最小 id），没有用户时返回空
  SELECT min(id) INTO v_owner FROM users;
  IF v_owner IS NULL THEN RETURN NULL; END IF;

  INSERT INTO convs (kind, title, owner_id) VALUES ('group', 'SChat反馈群', v_owner)
  RETURNING id INTO v_id;
  INSERT INTO conv_mem (conv_id, user_id, role) VALUES (v_id, v_owner, 'owner')
    ON CONFLICT DO NOTHING;
  INSERT INTO conv_user (user_id, conv_id) SELECT v_owner, v_id ON CONFLICT DO NOTHING;
  RETURN v_id;
END $fn$;

-- 新用户自动入群（users 表 AFTER INSERT 触发器）
CREATE OR REPLACE FUNCTION auto_join_feedback_group()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $fn$
DECLARE v_id bigint;
BEGIN
  v_id := feedback_conv_id();
  IF v_id IS NOT NULL THEN
    INSERT INTO conv_mem (conv_id, user_id, role) VALUES (v_id, NEW.id, 'member')
      ON CONFLICT DO NOTHING;
    INSERT INTO conv_user (user_id, conv_id) VALUES (NEW.id, v_id)
      ON CONFLICT DO NOTHING;
  END IF;
  RETURN NEW;
END $fn$;

DROP TRIGGER IF EXISTS trg_auto_join_feedback ON users;
CREATE TRIGGER trg_auto_join_feedback
AFTER INSERT ON users
FOR EACH ROW EXECUTE FUNCTION auto_join_feedback_group();

-- 存量用户一次性补齐（幂等）
DO $do$
DECLARE v_id bigint; u record;
BEGIN
  v_id := feedback_conv_id();
  IF v_id IS NULL THEN RETURN; END IF;
  FOR u IN SELECT id FROM users LOOP
    INSERT INTO conv_mem (conv_id, user_id, role) VALUES (v_id, u.id, 'member')
      ON CONFLICT DO NOTHING;
    INSERT INTO conv_user (user_id, conv_id) VALUES (u.id, v_id)
      ON CONFLICT DO NOTHING;
  END LOOP;
END $do$;

-- 禁止退出/删除全员群（客户端调 leave/kick 时服务端拒绝）
CREATE OR REPLACE FUNCTION conv_leave_guard()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $fn$
DECLARE v_title text;
BEGIN
  SELECT title INTO v_title FROM convs WHERE id = OLD.conv_id;
  IF v_title = 'SChat反馈群' THEN
    RAISE EXCEPTION 'SChat反馈群是全员群，不能退出';
  END IF;
  RETURN OLD;
END $fn$;

DROP TRIGGER IF EXISTS trg_no_leave_feedback ON conv_mem;
CREATE TRIGGER trg_no_leave_feedback
BEFORE DELETE ON conv_mem
FOR EACH ROW EXECUTE FUNCTION conv_leave_guard();

-- group_leave/dissolve 函数级保护（触发器只在直接 DELETE 时拦，函数里走的是 convs 删除，得单独拦）
CREATE OR REPLACE FUNCTION group_leave(token text, conv_id bigint)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
DECLARE
  me    bigint := schat_uid(group_leave.token);
  owner bigint;
  title text;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;

  SELECT c.owner_id, c.title INTO owner, title FROM convs c WHERE c.id = group_leave.conv_id;
  IF owner IS NULL THEN RETURN jsonb_build_object('error','会话不存在'); END IF;

  IF title = 'SChat反馈群' THEN
    RETURN jsonb_build_object('error','SChat反馈群是全员群，不能退出或解散');
  END IF;

  IF owner = me THEN
    DELETE FROM convs WHERE id = group_leave.conv_id;
    RETURN jsonb_build_object('ok', true, 'dissolved', true);
  END IF;

  DELETE FROM conv_mem WHERE conv_id = group_leave.conv_id AND user_id = me;
  DELETE FROM conv_user WHERE conv_id = group_leave.conv_id AND user_id = me;
  RETURN jsonb_build_object('ok', true);
END;
$fn$;
