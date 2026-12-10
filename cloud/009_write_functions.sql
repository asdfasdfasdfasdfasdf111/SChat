-- 009_write_functions.sql — 补齐「能发消息」的写入函数（SChat）
--
-- 背景：001/003/006/007 建出来的是一套**只读**数据面。
--   003_functions.sql（264 行）里没有任何 INSERT/UPDATE/DELETE，
--   boot/poll 能读出预置的演示数据，但 `send` 函数根本不存在 ——
--   实测：POST /.cloud/database/rest/rpc/send → PGRST202 Could not find the function.
--   所以新站在补齐本文件之前**只能看、不能发**，不能拿来当聊天服务器。
--
-- 本文件补七件事：
--   send           发消息（含 client_id 弱网幂等，与现网 msgs 唯一索引口径一致）
--   msg_recall     撤回（写 recalled_at，poll 靠它出 recalled[]）
--   conv_start     开单聊（已存在则直接返回，不重复建）
--   group_create   建群
--   group_leave    退群 / 群主解散
--   friend_request / friend_answer  好友申请与应答
--
-- 与现有代码保持一致的三条硬规矩：
--   1. SECURITY DEFINER + 显式 SET search_path = public（RLS 开着、零 GRANT，
--      表只能由函数内部访问）
--   2. 身份一律用 schat_uid(token) 解析，不信任任何客户端传来的 user_id
--   3. 返回值 snake_case，created_at 用 to_char(..., 'YYYY-MM-DD HH24:MI:SS')
--      —— 客户端按字符串排序、判「今天」，绝不能返回 ISO8601
--
-- 已在本环境执行通过（2026-12-10）。执行顺序：001 → 002 → 003 → 006 → 007 → 008 → 009
--   ⚠️ 007 必须在 002 之后：002 才把 users.id 改成 BIGINT，007 建 sessions 外键时
--      如果 users.id 还是 TEXT，user_id 的类型对不上，建表语句直接失败。
--   平台限制：一条语句一次调用（多语句 prepared statement 会被拒）。
--
-- 本轮部署时对原稿做的四处修正，都在函数里写了注释：
--   * group_create 的标题判空改 btrim（原稿 `= ''` 会让纯空格标题建出空群）
--   * friend_request 的 ON CONFLICT 是空语句（表上没有 (from_id,to_id) 唯一约束），改成手动判重
--   * friend_answer 原来只删申请不写 friends，接受好友等于没接受；改成写 friends 双向
--   * send 补 unique_violation 兜底（(from_id,client_id) 是全局唯一索引，跨会话复用 client_id 会撞）

-- ---------------------------------------------------------------- send
CREATE OR REPLACE FUNCTION send(
  token     text,
  conv_id   bigint,
  kind      text    DEFAULT 'text',
  text      text    DEFAULT '',
  file_name text    DEFAULT '',
  file_size bigint  DEFAULT 0,
  file_hash text    DEFAULT '',
  client_id text    DEFAULT ''
)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
DECLARE
  me     bigint := schat_uid(send.token);
  v_seq  bigint;
  v_id   bigint;
  v_dup  bigint;
BEGIN
  IF me IS NULL THEN
    RETURN jsonb_build_object('error', '请先登录');
  END IF;
  IF NOT EXISTS (SELECT 1 FROM conv_mem m WHERE m.conv_id = send.conv_id AND m.user_id = me) THEN
    RETURN jsonb_build_object('error', '不在这个会话里');
  END IF;

  -- 弱网重发幂等：同一发送者 + 同一 client_id 只落一条
  -- （对应现网 chat_messages(user_id, client_id) 唯一索引的口径）
  IF coalesce(send.client_id, '') <> '' THEN
    SELECT m.id INTO v_dup FROM msgs m
     WHERE m.conv_id = send.conv_id
       AND m.from_id = me
       AND m.client_id = send.client_id
     LIMIT 1;
    IF v_dup IS NOT NULL THEN
      RETURN jsonb_build_object('ok', true, 'id', v_dup, 'duplicate', true);
    END IF;
  END IF;

  -- seq 每会话单调递增；UPDATE 会锁住 convs 这一行，并发发送因此串行取号
  UPDATE convs c
     SET last_seq = c.last_seq + 1, updated_at = now()
   WHERE c.id = send.conv_id
  RETURNING c.last_seq INTO v_seq;

  IF v_seq IS NULL THEN
    RETURN jsonb_build_object('error', '会话不存在');
  END IF;

  BEGIN
    INSERT INTO msgs (conv_id, seq, from_id, kind, text, file_name, file_size, file_hash, client_id)
    VALUES (send.conv_id, v_seq, me, coalesce(nullif(send.kind,''),'text'),
            coalesce(send.text,''), coalesce(send.file_name,''),
            coalesce(send.file_size,0), coalesce(send.file_hash,''), coalesce(send.client_id,''))
    RETURNING id INTO v_id;
  EXCEPTION WHEN unique_violation THEN
    -- (from_id, client_id) 是**全局**唯一索引（001 的 msgs_idem），
    -- client_id 被同一发送者拿去别的会话用过就会撞；这仍然是一次重发，按幂等返回。
    SELECT m.id, m.seq INTO v_id, v_seq FROM msgs m
     WHERE m.from_id = me AND m.client_id = send.client_id
     LIMIT 1;
    IF v_id IS NULL THEN RAISE; END IF;
    RETURN jsonb_build_object('ok', true, 'id', v_id, 'seq', v_seq, 'duplicate', true);
  END;

  RETURN jsonb_build_object('ok', true, 'id', v_id, 'seq', v_seq);
END;
$fn$;

-- ---------------------------------------------------------------- msg_recall
-- 现网是 deleted=1 软删 + 独立 recalls 清单；这里用 recalled_at 表达，poll 直接
-- WHERE recalled_at IS NOT NULL 就能出清单（见 001_schema 里 msgs 的偏离 B 注释）。
CREATE OR REPLACE FUNCTION msg_recall(token text, msg_id bigint)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
DECLARE
  me bigint := schat_uid(msg_recall.token);
  n  int;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  UPDATE msgs m
     SET recalled_at = now()
   WHERE m.id = msg_recall.msg_id
     AND m.from_id = me          -- 只能撤回自己的
     AND m.recalled_at IS NULL;
  GET DIAGNOSTICS n = ROW_COUNT;
  IF n = 0 THEN RETURN jsonb_build_object('error','撤回失败（不是你的消息或已撤回）'); END IF;
  RETURN jsonb_build_object('ok', true);
END;
$fn$;

-- ---------------------------------------------------------------- conv_start
-- 开单聊：两人之间已有 direct 会话就复用，不重复建
CREATE OR REPLACE FUNCTION conv_start(token text, peer bigint)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
DECLARE
  me   bigint := schat_uid(conv_start.token);
  v_id bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  IF me = conv_start.peer THEN RETURN jsonb_build_object('error','不能和自己开会话'); END IF;
  -- 没有这条，peer 传错时会在 conv_mem 上撞外键，客户端只看到 500
  IF NOT EXISTS (SELECT 1 FROM users u WHERE u.id = conv_start.peer) THEN
    RETURN jsonb_build_object('error','对方不存在');
  END IF;

  SELECT c.id INTO v_id
    FROM convs c
    JOIN conv_mem a ON a.conv_id = c.id AND a.user_id = me
    JOIN conv_mem b ON b.conv_id = c.id AND b.user_id = conv_start.peer
   WHERE c.kind = 'direct'
   LIMIT 1;

  IF v_id IS NULL THEN
    INSERT INTO convs (kind, title, owner_id) VALUES ('direct', '', me)
    RETURNING id INTO v_id;
    INSERT INTO conv_mem (conv_id, user_id, role) VALUES (v_id, me, 'owner');
    INSERT INTO conv_mem (conv_id, user_id, role) VALUES (v_id, conv_start.peer, 'member');
    INSERT INTO conv_user (user_id, conv_id) VALUES (me, v_id) ON CONFLICT DO NOTHING;
    INSERT INTO conv_user (user_id, conv_id) VALUES (conv_start.peer, v_id) ON CONFLICT DO NOTHING;
  END IF;

  RETURN jsonb_build_object('ok', true, 'conv_id', v_id);
END;
$fn$;

-- ---------------------------------------------------------------- group_create
CREATE OR REPLACE FUNCTION group_create(token text, title text, members text[] DEFAULT '{}')
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
DECLARE
  me      bigint := schat_uid(group_create.token);
  v_id    bigint;
  v_title text := btrim(coalesce(group_create.title, ''));
  m       text;
  v_m     bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  -- btrim：标题是 "   " 时 = '' 判不出来，会建出一个没有名字的群
  IF v_title = '' THEN RETURN jsonb_build_object('error','群名不能为空'); END IF;

  INSERT INTO convs (kind, title, owner_id) VALUES ('group', v_title, me)
  RETURNING id INTO v_id;

  INSERT INTO conv_mem (conv_id, user_id, role) VALUES (v_id, me, 'owner');
  INSERT INTO conv_user (user_id, conv_id) VALUES (me, v_id) ON CONFLICT DO NOTHING;

  FOREACH m IN ARRAY coalesce(group_create.members, '{}')
  LOOP
    -- members 是 text[]，客户端可能塞空串或字符串 id；schat_big 转不动就跳过
    v_m := schat_big(m);
    CONTINUE WHEN v_m IS NULL OR v_m = me;
    CONTINUE WHEN NOT EXISTS (SELECT 1 FROM users u WHERE u.id = v_m);
    INSERT INTO conv_mem (conv_id, user_id, role) VALUES (v_id, v_m, 'member')
      ON CONFLICT DO NOTHING;
    INSERT INTO conv_user (user_id, conv_id) VALUES (v_m, v_id) ON CONFLICT DO NOTHING;
  END LOOP;

  RETURN jsonb_build_object('ok', true, 'conv_id', v_id);
END;
$fn$;

-- ---------------------------------------------------------------- group_leave
-- 普通成员退群；群主退群 = 解散（整会话删掉，msgs/conv_mem 靠 ON DELETE CASCADE）
CREATE OR REPLACE FUNCTION group_leave(token text, conv_id bigint)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
DECLARE
  me    bigint := schat_uid(group_leave.token);
  owner bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;

  SELECT c.owner_id INTO owner FROM convs c WHERE c.id = group_leave.conv_id;
  IF owner IS NULL THEN RETURN jsonb_build_object('error','会话不存在'); END IF;

  IF owner = me THEN
    DELETE FROM convs WHERE id = group_leave.conv_id;
    RETURN jsonb_build_object('ok', true, 'dissolved', true);
  END IF;

  -- 加表别名：group_leave 的参数名 conv_id 与列名同名，不加会报 ambiguous
  DELETE FROM conv_mem  m WHERE m.conv_id = group_leave.conv_id AND m.user_id = me;
  DELETE FROM conv_user u WHERE u.conv_id = group_leave.conv_id AND u.user_id = me;
  RETURN jsonb_build_object('ok', true, 'dissolved', false);
END;
$fn$;

-- ---------------------------------------------------------------- 好友
CREATE OR REPLACE FUNCTION friend_request(token text, to_id bigint, note text DEFAULT '')
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
DECLARE
  me bigint := schat_uid(friend_request.token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  IF me = friend_request.to_id THEN RETURN jsonb_build_object('error','不能加自己'); END IF;
  IF NOT EXISTS (SELECT 1 FROM users u WHERE u.id = friend_request.to_id) THEN
    RETURN jsonb_build_object('error','对方不存在');
  END IF;
  IF EXISTS (SELECT 1 FROM friends f WHERE f.user_id = me AND f.friend_id = friend_request.to_id) THEN
    RETURN jsonb_build_object('ok', true, 'already', true);
  END IF;

  -- friend_req 上没有 (from_id,to_id) 唯一约束，ON CONFLICT 在这里等于没写，
  -- 连点两次会攒出两条 pending，boot.requests 里就是两条重复申请。
  IF NOT EXISTS (SELECT 1 FROM friend_req r
                  WHERE r.from_id = me AND r.to_id = friend_request.to_id
                    AND r.status = 'pending') THEN
    INSERT INTO friend_req (from_id, to_id, note)
    VALUES (me, friend_request.to_id, coalesce(friend_request.note,''));
  END IF;

  RETURN jsonb_build_object('ok', true);
END;
$fn$;

-- 接受好友必须**写关系**：boot 的 friends 是 SELECT ... FROM friends WHERE user_id = uid，
-- 只删申请不写关系，客户端永远不会看到这个好友（原稿的注释当时说「库里可能另有 friends 表」，
-- 002 已经建了，就是这张）。
CREATE OR REPLACE FUNCTION friend_answer(token text, req_id bigint, accept boolean)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
DECLARE
  me    bigint := schat_uid(friend_answer.token);
  other bigint;
  n     int;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  IF friend_answer.accept IS NULL THEN RETURN jsonb_build_object('error','缺少 accept'); END IF;

  -- 只处理发给我的、还在 pending 的；状态改成 accepted/declined 而不是删行，
  -- 留痕，也让「重复应答」自然返回错误。
  UPDATE friend_req r
     SET status = CASE WHEN friend_answer.accept THEN 'accepted' ELSE 'declined' END
   WHERE r.id = friend_answer.req_id
     AND r.to_id = me
     AND r.status = 'pending'
  RETURNING r.from_id INTO other;
  GET DIAGNOSTICS n = ROW_COUNT;

  IF n = 0 THEN
    RETURN jsonb_build_object('error','申请不存在、已处理过或不是发给你的');
  END IF;

  IF friend_answer.accept THEN
    INSERT INTO friends (user_id, friend_id) VALUES (me, other) ON CONFLICT DO NOTHING;
    INSERT INTO friends (user_id, friend_id) VALUES (other, me) ON CONFLICT DO NOTHING;
  END IF;

  RETURN jsonb_build_object('ok', true, 'accepted', friend_answer.accept, 'peer', other);
END;
$fn$;

-- ---------------------------------------------------------------- 权限
-- 这个环境给新函数配了 DEFAULT PRIVILEGES，光 revoke PUBLIC 不够 ——
-- authenticated / service_role 也要一起收回，再单独把 anon 放回来。
REVOKE ALL ON FUNCTION send(text,bigint,text,text,text,bigint,text,text) FROM PUBLIC, anon, authenticated, service_role;
REVOKE ALL ON FUNCTION msg_recall(text,bigint)            FROM PUBLIC, anon, authenticated, service_role;
REVOKE ALL ON FUNCTION conv_start(text,bigint)            FROM PUBLIC, anon, authenticated, service_role;
REVOKE ALL ON FUNCTION group_create(text,text,text[])     FROM PUBLIC, anon, authenticated, service_role;
REVOKE ALL ON FUNCTION group_leave(text,bigint)           FROM PUBLIC, anon, authenticated, service_role;
REVOKE ALL ON FUNCTION friend_request(text,bigint,text)   FROM PUBLIC, anon, authenticated, service_role;
REVOKE ALL ON FUNCTION friend_answer(text,bigint,boolean) FROM PUBLIC, anon, authenticated, service_role;

GRANT EXECUTE ON FUNCTION send(text,bigint,text,text,text,bigint,text,text) TO anon, authenticated;
GRANT EXECUTE ON FUNCTION msg_recall(text,bigint)            TO anon, authenticated;
GRANT EXECUTE ON FUNCTION conv_start(text,bigint)            TO anon, authenticated;
GRANT EXECUTE ON FUNCTION group_create(text,text,text[])     TO anon, authenticated;
GRANT EXECUTE ON FUNCTION group_leave(text,bigint)           TO anon, authenticated;
GRANT EXECUTE ON FUNCTION friend_request(text,bigint,text)   TO anon, authenticated;
GRANT EXECUTE ON FUNCTION friend_answer(text,bigint,boolean) TO anon, authenticated;

-- ---------------------------------------------------------------- 部署后自检
--   SELECT proname, prosecdef, proconfig FROM pg_proc
--    WHERE proname IN ('send','msg_recall','conv_start','group_create','group_leave',
--                      'friend_request','friend_answer') ORDER BY 1;
--   -- 用真实 token 发一条（把 <TOKEN> / <CONV> 换掉）
--   SELECT send('<TOKEN>', <CONV>, 'text', 'hello', '', 0, '', 'probe-1');
--   SELECT send('<TOKEN>', <CONV>, 'text', 'hello', '', 0, '', 'probe-1');  -- 应 duplicate=true
