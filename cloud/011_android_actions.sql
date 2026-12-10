-- 011_android_actions.sql — 迁移到新站所需的剩余 action（SChat）
--
-- 背景：001/003/006/007/009/010 之后，新站能登录、能收发消息、能建群、能加好友。
--   但把安卓端真实的 action 清单（app/.../infra/net/ChatApi.kt）逐个对下来，
--   还有一大批调用在新站没有落点 —— 换 baseUrl 之后这些按钮会静默失败：
--
--     会话行菜单   pin / read / mute / deletechat
--     群管理       rename / announce / setbg / setadmin
--     联系人       block / unfriend / remark / report
--     动态与频道   hot / posts / like / comment / comments
--     搜索         find / users / search
--     撤回         recalls
--
--   而且库里**根本没有 posts / comments / likes / reports 这些表** ——
--   「动态」和「公共频道」在新站完全没有落脚点，不是缺函数，是缺表。
--   本文件一并建表。
--
-- 三条硬规矩（与 009 一致）：
--   1. SECURITY DEFINER + 显式 SET search_path = public
--   2. 身份一律 schat_uid(token)，不信任客户端传来的 user_id
--   3. created_at 一律 to_char(..., 'YYYY-MM-DD HH24:MI:SS')，绝不返回 ISO8601
--
-- 执行顺序：001 → 002 → 003 → 006 → 007 → 008 → 009 → 010 → 011
--   平台限制：一条语句一次调用（多语句 prepared statement 会被拒），
--   所以本文件按语句逐条执行，不要整文件一次性丢进去。
--
-- 幂等：所有 ALTER / CREATE TABLE 都带 IF NOT EXISTS，函数用 CREATE OR REPLACE，
--   可以重复执行。

-- ================================================================
-- 一、表结构补充
-- ================================================================

-- 会话的每用户状态。原来 conv_user 只有 last_read_seq，
-- 置顶 / 静音 / 删除（隐藏）都没有地方存。
ALTER TABLE conv_user ADD COLUMN IF NOT EXISTS pinned    boolean NOT NULL DEFAULT false;
ALTER TABLE conv_user ADD COLUMN IF NOT EXISTS muted     boolean NOT NULL DEFAULT false;
ALTER TABLE conv_user ADD COLUMN IF NOT EXISTS hidden_at timestamptz;

-- 会话级的背景与群公告
ALTER TABLE convs ADD COLUMN IF NOT EXISTS bg           text NOT NULL DEFAULT '';
ALTER TABLE convs ADD COLUMN IF NOT EXISTS announcement text NOT NULL DEFAULT '';

-- 动态（公共频道 / 朋友圈）
CREATE TABLE IF NOT EXISTS posts (
  id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  author_id  BIGINT NOT NULL,
  text       TEXT NOT NULL DEFAULT '',
  image      TEXT NOT NULL DEFAULT '',
  board      TEXT NOT NULL DEFAULT 'hot',
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS post_likes (
  post_id  BIGINT NOT NULL REFERENCES posts(id) ON DELETE CASCADE,
  user_id  BIGINT NOT NULL,
  PRIMARY KEY (post_id, user_id)
);

CREATE TABLE IF NOT EXISTS post_comments (
  id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  post_id    BIGINT NOT NULL REFERENCES posts(id) ON DELETE CASCADE,
  author_id  BIGINT NOT NULL,
  text       TEXT NOT NULL DEFAULT '',
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- 举报（原来完全没有落点）
CREATE TABLE IF NOT EXISTS reports (
  id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  from_id    BIGINT NOT NULL,
  kind       TEXT NOT NULL DEFAULT 'user',
  target     TEXT NOT NULL DEFAULT '',
  reason     TEXT NOT NULL DEFAULT '',
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- 诊断日志（安卓 uploadlog 要写点东西进来）
CREATE TABLE IF NOT EXISTS diag_logs (
  id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  user_id    BIGINT NOT NULL,
  note       TEXT NOT NULL DEFAULT '',
  payload    TEXT NOT NULL DEFAULT '',
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- ================================================================
-- 二、会话行菜单：pin / read / mute / deletechat
-- ================================================================

CREATE OR REPLACE FUNCTION conv_pin(token text, conv_id bigint, on_ boolean DEFAULT true)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  INSERT INTO conv_user(user_id, conv_id, pinned) VALUES (me, conv_pin.conv_id, on_)
    ON CONFLICT (user_id, conv_id) DO UPDATE SET pinned = on_;
  RETURN jsonb_build_object('ok', true, 'pinned', on_);
END $$;

CREATE OR REPLACE FUNCTION conv_read(token text, conv_id bigint)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); seq bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  SELECT last_seq INTO seq FROM convs WHERE id = conv_read.conv_id;
  INSERT INTO conv_user(user_id, conv_id, last_read_seq) VALUES (me, conv_read.conv_id, COALESCE(seq, 0))
    ON CONFLICT (user_id, conv_id) DO UPDATE SET last_read_seq = COALESCE(seq, 0);
  RETURN jsonb_build_object('ok', true);
END $$;

CREATE OR REPLACE FUNCTION conv_mute(token text, conv_id bigint, on_ boolean DEFAULT true)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  INSERT INTO conv_user(user_id, conv_id, muted) VALUES (me, conv_mute.conv_id, on_)
    ON CONFLICT (user_id, conv_id) DO UPDATE SET muted = on_;
  RETURN jsonb_build_object('ok', true, 'muted', on_);
END $$;

-- 删除会话 = 给自己隐藏，不动别人的记录、也不真删消息
CREATE OR REPLACE FUNCTION conv_hide(token text, conv_id bigint)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  INSERT INTO conv_user(user_id, conv_id, hidden_at) VALUES (me, conv_hide.conv_id, now())
    ON CONFLICT (user_id, conv_id) DO UPDATE SET hidden_at = now();
  RETURN jsonb_build_object('ok', true);
END $$;

-- ================================================================
-- 三、群管理：rename / announce / setbg / setadmin
-- ================================================================

CREATE OR REPLACE FUNCTION conv_rename(token text, conv_id bigint, title text)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); ok boolean;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  IF btrim(coalesce(title, '')) = '' THEN RETURN jsonb_build_object('error', '群名称不能为空'); END IF;
  SELECT (owner_id = me OR role IN ('owner','admin')) INTO ok
    FROM convs c LEFT JOIN conv_mem m ON m.conv_id = c.id AND m.user_id = me
    WHERE c.id = conv_rename.conv_id;
  IF NOT coalesce(ok, false) THEN RETURN jsonb_build_object('error', '只有群主或管理员能改名'); END IF;
  UPDATE convs SET title = btrim(conv_rename.title), updated_at = now() WHERE id = conv_rename.conv_id;
  RETURN jsonb_build_object('ok', true);
END $$;

CREATE OR REPLACE FUNCTION conv_announce(token text, conv_id bigint, text_ text)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); ok boolean;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  SELECT (c.owner_id = me OR m.role IN ('owner','admin')) INTO ok
    FROM convs c LEFT JOIN conv_mem m ON m.conv_id = c.id AND m.user_id = me
    WHERE c.id = conv_announce.conv_id;
  IF NOT coalesce(ok, false) THEN RETURN jsonb_build_object('error', '只有群主或管理员能改公告'); END IF;
  UPDATE convs SET announcement = coalesce(text_, ''), updated_at = now() WHERE id = conv_announce.conv_id;
  RETURN jsonb_build_object('ok', true);
END $$;

CREATE OR REPLACE FUNCTION conv_setbg(token text, conv_id bigint, bg text)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); mem boolean;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  SELECT EXISTS(SELECT 1 FROM conv_mem WHERE conv_mem.conv_id = conv_setbg.conv_id
                AND user_id = me) INTO mem;
  IF NOT mem THEN RETURN jsonb_build_object('error', '不在这个会话里'); END IF;
  UPDATE convs SET bg = coalesce(conv_setbg.bg, ''), updated_at = now() WHERE id = conv_setbg.conv_id;
  RETURN jsonb_build_object('ok', true);
END $$;

-- 设/取消管理员。必须是群主。
CREATE OR REPLACE FUNCTION conv_setadmin(token text, conv_id bigint, user_id bigint, on_ boolean DEFAULT true)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); owner bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  SELECT c.owner_id INTO owner FROM convs c WHERE c.id = conv_setadmin.conv_id;
  IF owner IS NULL THEN RETURN jsonb_build_object('error', '会话不存在'); END IF;
  IF owner <> me THEN RETURN jsonb_build_object('error', '只有群主能设置管理员'); END IF;
  IF conv_setadmin.user_id = owner THEN RETURN jsonb_build_object('error', '群主不需要设管理员'); END IF;
  UPDATE conv_mem SET role = CASE WHEN on_ THEN 'admin' ELSE 'member' END
   WHERE conv_mem.conv_id = conv_setadmin.conv_id AND conv_mem.user_id = conv_setadmin.user_id;
  RETURN jsonb_build_object('ok', true, 'admin', on_);
END $$;

-- ================================================================
-- 四、联系人：block / unfriend / remark / report
-- ================================================================

CREATE OR REPLACE FUNCTION block_set(token text, user_id bigint, on_ boolean DEFAULT true)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  IF block_set.user_id = me THEN RETURN jsonb_build_object('error', '不能拉黑自己'); END IF;
  IF on_ THEN
    INSERT INTO blocks(user_id, blocked_id) VALUES (me, block_set.user_id) ON CONFLICT DO NOTHING;
  ELSE
    DELETE FROM blocks WHERE user_id = me AND blocked_id = block_set.user_id;
  END IF;
  RETURN jsonb_build_object('ok', true, 'blocked', on_);
END $$;

CREATE OR REPLACE FUNCTION friend_remove(token text, user_id bigint)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  DELETE FROM friends
   WHERE (friends.user_id = me AND friends.friend_id = friend_remove.user_id)
      OR (friends.user_id = friend_remove.user_id AND friends.friend_id = me);
  DELETE FROM remarks WHERE user_id = me AND target_id = friend_remove.user_id;
  RETURN jsonb_build_object('ok', true);
END $$;

CREATE OR REPLACE FUNCTION remark_set(token text, target_id bigint, name text)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  IF btrim(coalesce(remark_set.name, '')) = '' THEN
    DELETE FROM remarks WHERE user_id = me AND remarks.target_id = remark_set.target_id;
  ELSE
    INSERT INTO remarks(user_id, target_id, name) VALUES (me, remark_set.target_id, btrim(remark_set.name))
      ON CONFLICT (user_id, target_id) DO UPDATE SET name = btrim(remark_set.name);
  END IF;
  RETURN jsonb_build_object('ok', true);
END $$;

CREATE OR REPLACE FUNCTION report_add(token text, kind text, target text, reason text)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  INSERT INTO reports(from_id, kind, target, reason)
    VALUES (me, coalesce(report_add.kind,'user'), coalesce(report_add.target,''), coalesce(report_add.reason,''));
  RETURN jsonb_build_object('ok', true);
END $$;

-- ================================================================
-- 五、动态 / 公共频道：posts / hot / like / comment / comments
-- ================================================================

CREATE OR REPLACE FUNCTION post_create(token text, text_ text, image text DEFAULT '')
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); new_id bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  IF btrim(coalesce(text_, '')) = '' AND coalesce(image, '') = '' THEN
    RETURN jsonb_build_object('error', '内容不能为空');
  END IF;
  INSERT INTO posts(author_id, text, image) VALUES (me, coalesce(text_,''), coalesce(image,''))
    RETURNING id INTO new_id;
  RETURN jsonb_build_object('ok', true, 'id', new_id);
END $$;

CREATE OR REPLACE FUNCTION post_like(token text, post_id bigint)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); liked boolean; cnt int;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  -- 点一下切换：已赞则取消
  DELETE FROM post_likes WHERE post_likes.post_id = post_like.post_id AND user_id = me;
  IF NOT FOUND THEN
    INSERT INTO post_likes(post_id, user_id) VALUES (post_like.post_id, me) ON CONFLICT DO NOTHING;
    liked := true;
  ELSE
    liked := false;
  END IF;
  SELECT count(*) INTO cnt FROM post_likes WHERE post_likes.post_id = post_like.post_id;
  RETURN jsonb_build_object('ok', true, 'liked', liked, 'likes', cnt);
END $$;

CREATE OR REPLACE FUNCTION post_comment(token text, post_id bigint, text_ text)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); new_id bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  IF btrim(coalesce(text_, '')) = '' THEN RETURN jsonb_build_object('error', '评论不能为空'); END IF;
  INSERT INTO post_comments(post_id, author_id, text) VALUES (post_comment.post_id, me, btrim(text_))
    RETURNING id INTO new_id;
  RETURN jsonb_build_object('ok', true, 'id', new_id);
END $$;

-- 帖子列表（board='hot' 按赞数）
CREATE OR REPLACE FUNCTION posts_list(token text, board text DEFAULT 'new', limit_ int DEFAULT 50)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); out json;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  SELECT coalesce(json_agg(row_to_json(t) ORDER BY t.sort_key DESC), '[]'::json) INTO out FROM (
    SELECT p.id,
           p.text,
           p.image,
           coalesce(u.username, '匿名')        AS author,
           p.author_id,
           (SELECT count(*) FROM post_likes l WHERE l.post_id = p.id)       AS likes,
           (SELECT count(*) FROM post_comments c2 WHERE c2.post_id = p.id)  AS comments,
           EXISTS(SELECT 1 FROM post_likes l2 WHERE l2.post_id = p.id AND l2.user_id = me) AS liked,
           to_char(p.created_at, 'YYYY-MM-DD HH24:MI:SS') AS created_at,
           CASE WHEN lower(coalesce(posts_list.board,'new')) = 'hot'
                THEN (SELECT count(*) FROM post_likes l3 WHERE l3.post_id = p.id)
                ELSE 0 END AS sort_key
      FROM posts p LEFT JOIN users u ON u.id = p.author_id
     ORDER BY p.created_at DESC
     LIMIT greatest(1, least(coalesce(posts_list.limit_, 50), 200))
  ) t;
  RETURN jsonb_build_object('posts', out);
END $$;

CREATE OR REPLACE FUNCTION post_comments_list(token text, post_id bigint)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); out json;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  SELECT coalesce(json_agg(row_to_json(t) ORDER BY t.id), '[]'::json) INTO out FROM (
    SELECT c.id, coalesce(u.username,'匿名') AS username, c.text,
           to_char(c.created_at, 'YYYY-MM-DD HH24:MI:SS') AS created_at
      FROM post_comments c LEFT JOIN users u ON u.id = c.author_id
     WHERE c.post_id = post_comments_list.post_id
  ) t;
  RETURN jsonb_build_object('comments', out);
END $$;

-- ================================================================
-- 六、搜索 / 用户查找 / 撤回列表 / 诊断日志
-- ================================================================

CREATE OR REPLACE FUNCTION user_find(token text, q text, limit_ int DEFAULT 30)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); out json;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  IF btrim(coalesce(user_find.q,'')) = '' THEN RETURN jsonb_build_object('users', '[]'::json); END IF;
  SELECT coalesce(json_agg(row_to_json(t) ORDER BY t.username), '[]'::json) INTO out FROM (
    SELECT u.id, u.username, u.avatar
      FROM users u
     WHERE u.username ILIKE '%' || btrim(user_find.q) || '%'
       AND u.id <> me
     LIMIT greatest(1, least(coalesce(user_find.limit_, 30), 100))
  ) t;
  RETURN jsonb_build_object('users', out);
END $$;

CREATE OR REPLACE FUNCTION search_messages(token text, q text, conv_id bigint DEFAULT 0, limit_ int DEFAULT 50)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); out json;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  IF btrim(coalesce(search_messages.q,'')) = '' THEN RETURN jsonb_build_object('hits', '[]'::json); END IF;
  SELECT coalesce(json_agg(row_to_json(t) ORDER BY t.id DESC), '[]'::json) INTO out FROM (
    SELECT m.id, m.conv_id, m.text,
           to_char(m.created_at, 'YYYY-MM-DD HH24:MI:SS') AS created_at
      FROM msgs m
     WHERE m.text ILIKE '%' || btrim(search_messages.q) || '%'
       AND m.recalled_at IS NULL
       AND EXISTS(SELECT 1 FROM conv_mem cm WHERE cm.conv_id = m.conv_id AND cm.user_id = me)
       AND (coalesce(search_messages.conv_id, 0) = 0 OR m.conv_id = search_messages.conv_id)
     LIMIT greatest(1, least(coalesce(search_messages.limit_, 50), 200))
  ) t;
  RETURN jsonb_build_object('hits', out);
END $$;

CREATE OR REPLACE FUNCTION recalled_list(token text, conv bigint)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); out json;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  SELECT coalesce(json_agg(m.id ORDER BY m.id), '[]'::json) INTO out
    FROM msgs m
   WHERE m.conv_id = recalled_list.conv
     AND m.recalled_at IS NOT NULL
     AND EXISTS(SELECT 1 FROM conv_mem cm WHERE cm.conv_id = m.conv_id AND cm.user_id = me);
  RETURN jsonb_build_object('recalled', out);
END $$;

CREATE OR REPLACE FUNCTION diag_log(token text, note text, payload text DEFAULT '')
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  INSERT INTO diag_logs(user_id, note, payload)
    VALUES (me, left(coalesce(note,''), 200), left(coalesce(payload,''), 32000));
  RETURN jsonb_build_object('ok', true);
END $$;

-- ================================================================
-- 七、权限收口（与 009 一致：只给函数授权，表本身不给）
-- ================================================================

-- 一（续）、RLS：与 001 的其余表一致 —— 开 RLS、不建 POLICY、不给表授权，
-- 只有 SECURITY DEFINER 函数（属主）能穿过。011 原稿漏了这 5 条，线上已补。
ALTER TABLE posts          ENABLE ROW LEVEL SECURITY;
ALTER TABLE post_likes     ENABLE ROW LEVEL SECURITY;
ALTER TABLE post_comments  ENABLE ROW LEVEL SECURITY;
ALTER TABLE reports        ENABLE ROW LEVEL SECURITY;
ALTER TABLE diag_logs      ENABLE ROW LEVEL SECURITY;

REVOKE ALL ON FUNCTION conv_pin(text,bigint,boolean) FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION conv_read(text,bigint)                     FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION conv_mute(text,bigint,boolean) FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION conv_hide(text,bigint)                     FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION conv_rename(text,bigint,text) FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION conv_announce(text,bigint,text)            FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION conv_setbg(text,bigint,text)               FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION conv_setadmin(text,bigint,bigint,boolean) FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION block_set(text,bigint,boolean)               FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION friend_remove(text,bigint)                   FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION remark_set(text,bigint,text) FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION report_add(text,text,text,text)            FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION post_create(text,text,text)                FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION post_like(text,bigint)                     FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION post_comment(text,bigint,text) FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION posts_list(text,text,int)                  FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION post_comments_list(text,bigint)            FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION user_find(text,text,int)                   FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION search_messages(text,text,bigint,int)      FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION recalled_list(text,bigint) FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION diag_log(text,text,text)                   FROM PUBLIC, authenticated, service_role;

GRANT EXECUTE ON FUNCTION conv_pin(text,bigint,boolean)           TO anon, authenticated;
GRANT EXECUTE ON FUNCTION conv_read(text,bigint)                  TO anon, authenticated;
GRANT EXECUTE ON FUNCTION conv_mute(text,bigint,boolean)          TO anon, authenticated;
GRANT EXECUTE ON FUNCTION conv_hide(text,bigint)                  TO anon, authenticated;
GRANT EXECUTE ON FUNCTION conv_rename(text,bigint,text)           TO anon, authenticated;
GRANT EXECUTE ON FUNCTION conv_announce(text,bigint,text)         TO anon, authenticated;
GRANT EXECUTE ON FUNCTION conv_setbg(text,bigint,text)            TO anon, authenticated;
GRANT EXECUTE ON FUNCTION conv_setadmin(text,bigint,bigint,boolean) TO anon, authenticated;
GRANT EXECUTE ON FUNCTION block_set(text,bigint,boolean)            TO anon, authenticated;
GRANT EXECUTE ON FUNCTION friend_remove(text,bigint)                TO anon, authenticated;
GRANT EXECUTE ON FUNCTION remark_set(text,bigint,text)              TO anon, authenticated;
GRANT EXECUTE ON FUNCTION report_add(text,text,text,text)         TO anon, authenticated;
GRANT EXECUTE ON FUNCTION post_create(text,text,text)             TO anon, authenticated;
GRANT EXECUTE ON FUNCTION post_like(text,bigint)                  TO anon, authenticated;
GRANT EXECUTE ON FUNCTION post_comment(text,bigint,text)          TO anon, authenticated;
GRANT EXECUTE ON FUNCTION posts_list(text,text,int)               TO anon, authenticated;
GRANT EXECUTE ON FUNCTION post_comments_list(text,bigint)         TO anon, authenticated;
GRANT EXECUTE ON FUNCTION user_find(text,text,int)                TO anon, authenticated;
GRANT EXECUTE ON FUNCTION search_messages(text,text,bigint,int)   TO anon, authenticated;
GRANT EXECUTE ON FUNCTION recalled_list(text,bigint)              TO anon, authenticated;
GRANT EXECUTE ON FUNCTION diag_log(text,text,text)                TO anon, authenticated;
