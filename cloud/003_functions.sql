-- SChat 云环境 · v3：boot / poll（SECURITY DEFINER，别名映射到客户端现用字段）
-- 约定来源：cloud/DECISIONS.md（字段名按客户端、boot(since)、阶段一函数层自鉴权）
--
-- 设计要点：
--   * 表名保持 convs / msgs / friend_req / remarks；对外 JSON 一律用客户端现在的键名。
--   * 表零 GRANT、零 POLICY 不变；唯一入口是下面这几个函数。
--   * 阶段一没有 WorkBuddy JWT，数据面身份是 anon，所以 EXECUTE 必须给 anon；
--     函数内部靠 sessions.token 校验身份，表本身仍然谁也读不到。
--   * created_at / last_at 统一输出 'YYYY-MM-DD HH24:MI:SS'，和现网 PHP DATETIME 同格式，
--     客户端一直把它当字符串存，换成 ISO8601 会让排序和「今天」判断错位。

-- ── token -> uid ────────────────────────────────────────────────────────────
-- 优先级：显式入参 > 请求头 x-schat-token > Cookie 里的会话 cookie。
-- 现网会话存在 PHP 侧 MySQL，PG 读不到，所以登录成功后要把 token 写进 sessions 表。
CREATE OR REPLACE FUNCTION schat_uid(token text DEFAULT NULL)
RETURNS bigint
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public
AS $fn$
DECLARE
  t text := token;
  h jsonb;
BEGIN
  IF t IS NULL OR t = '' THEN
    BEGIN
      h := current_setting('request.headers', true)::jsonb;
    EXCEPTION WHEN OTHERS THEN
      h := NULL;
    END;
    IF h IS NOT NULL THEN
      t := NULLIF(h ->> 'x-schat-token', '');
      IF t IS NULL AND coalesce(h ->> 'cookie', '') <> '' THEN
        SELECT m[1] INTO t
          FROM regexp_matches(h ->> 'cookie', '(?:^|;\s*)(?:schat_token|PHPSESSID)=([^;]+)') m
         LIMIT 1;
      END IF;
    END IF;
  END IF;
  IF t IS NULL OR t = '' THEN
    RETURN NULL;
  END IF;
  RETURN (SELECT s.user_id FROM sessions s WHERE s.token = t AND s.expires_at > now());
END
$fn$;

-- ── 消息载荷（sync / boot.messages / poll.messages 共用）────────────────────
-- since>0 走增量（id > since，正序，上限 500）；before>0 走上翻（id < before，倒序取 50 再翻正）。
-- 过滤：必须是会话成员；不含已撤回；不含把我拉黑的人发的。
CREATE OR REPLACE FUNCTION schat_messages(
  uid bigint, since bigint DEFAULT 0, conv bigint DEFAULT 0, before bigint DEFAULT 0)
RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public
AS $fn$
  WITH q AS (
    SELECT m.id, m.conv_id, m.from_id, m.kind, m.text, m.file_name, m.file_size,
           m.file_path, m.p2p, m.quote_id, m.created_at, u.username,
           (SELECT left(q2.text, 60) FROM msgs q2 WHERE q2.id = m.quote_id) AS quote_text,
           (SELECT qu.username FROM msgs q3 LEFT JOIN users qu ON qu.id = q3.from_id
              WHERE q3.id = m.quote_id) AS quote_who
      FROM msgs m
      JOIN conv_mem mm ON mm.conv_id = m.conv_id AND mm.user_id = uid
      LEFT JOIN users u ON u.id = m.from_id
     WHERE m.recalled_at IS NULL
       AND m.from_id NOT IN (SELECT b.blocked_id FROM blocks b WHERE b.user_id = uid)
       AND (conv = 0 OR m.conv_id = conv)
       AND CASE WHEN before > 0 THEN m.id < before ELSE m.id > since END
     ORDER BY m.id DESC
     LIMIT CASE WHEN before > 0 THEN 50 ELSE 500 END
  )
  SELECT coalesce(jsonb_agg(jsonb_build_object(
           'id', id,
           'conv_id', conv_id,
           'user_id', from_id,
           'username', coalesce(username, ''),
           'kind', kind,
           'text', text,
           'file_name', file_name,
           'file_size', file_size,
           'file_path', file_path,
           'p2p', p2p,
           'quote_id', quote_id,
           'quote_text', coalesce(quote_text, ''),
           'quote_who', coalesce(quote_who, ''),
           'created_at', to_char(created_at, 'YYYY-MM-DD HH24:MI:SS')
         ) ORDER BY id), '[]'::jsonb)
    FROM q;
$fn$;

-- ── 会话列表（boot.chats / poll.chats / chats）──────────────────────────────
-- last_text / last_kind 取「最后一条未撤回消息」，last_at 取「最后一条消息」——
-- 和现网 chat_chats_payload 的两条子查询语义一致（撤回后预览要回退到上一条）。
CREATE OR REPLACE FUNCTION schat_chats(uid bigint)
RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public
AS $fn$
  WITH my AS (
    SELECT c.* FROM convs c
      JOIN conv_mem m ON m.conv_id = c.id
     WHERE m.user_id = uid
  ),
  last_live AS (
    SELECT DISTINCT ON (m.conv_id) m.conv_id, m.kind, m.text
      FROM msgs m JOIN my ON my.id = m.conv_id
     WHERE m.recalled_at IS NULL
     ORDER BY m.conv_id, m.id DESC
  ),
  last_any AS (
    SELECT DISTINCT ON (m.conv_id) m.conv_id, m.created_at
      FROM msgs m JOIN my ON my.id = m.conv_id
     ORDER BY m.conv_id, m.id DESC
  ),
  mem AS (
    SELECT cm.conv_id, cm.user_id, coalesce(u.username, '') AS username,
           coalesce(u.avatar, '') AS avatar,
           CASE WHEN cm.role = 'admin' THEN 1 ELSE 0 END AS admin
      FROM conv_mem cm
      LEFT JOIN users u ON u.id = cm.user_id
     WHERE cm.conv_id IN (SELECT id FROM my)
  )
  SELECT coalesce(jsonb_agg(jsonb_build_object(
           'id', c.id,
           'kind', c.kind,
           'title', c.title,
           'owner_id', c.owner_id,
           'announcement', c.announcement,
           'bg', c.bg,
           'mute_all', c.mute_all,
           'updated_at', to_char(c.updated_at, 'YYYY-MM-DD HH24:MI:SS'),
           'last_text', ll.text,
           'last_kind', ll.kind,
           'last_at', to_char(coalesce(la.created_at, c.updated_at), 'YYYY-MM-DD HH24:MI:SS'),
           'members', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                         'id', mm.user_id, 'username', mm.username,
                         'avatar', mm.avatar, 'admin', mm.admin) ORDER BY mm.user_id), '[]'::jsonb)
                         FROM mem mm WHERE mm.conv_id = c.id),
           'peer_id', (SELECT mm.user_id FROM mem mm
                        WHERE mm.conv_id = c.id AND mm.user_id <> uid ORDER BY mm.user_id LIMIT 1),
           'peer_name', (SELECT mm.username FROM mem mm
                        WHERE mm.conv_id = c.id AND mm.user_id <> uid ORDER BY mm.user_id LIMIT 1),
           'peer_avatar', (SELECT mm.avatar FROM mem mm
                        WHERE mm.conv_id = c.id AND mm.user_id <> uid ORDER BY mm.user_id LIMIT 1)
         ) ORDER BY c.updated_at DESC), '[]'::jsonb)
    FROM my c
    LEFT JOIN last_live ll ON ll.conv_id = c.id
    LEFT JOIN last_any la ON la.conv_id = c.id;
$fn$;

-- ── boot ────────────────────────────────────────────────────────────────────
-- 客户端签名：boot(since) → { me, chats, messages, requests, remarks, blocks, friends, release }
-- requests / pending、blocks / blocked 同时输出：DECISIONS 第二节写的 pending/blocked，
-- 客户端解析的是 requests/blocks，两个都给，谁都不用改。
CREATE OR REPLACE FUNCTION boot(since bigint DEFAULT 0, token text DEFAULT NULL)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public
AS $fn$
DECLARE
  uid bigint;
  uname text;
  req jsonb;
  rmk jsonb;
  blk jsonb;
  frs jsonb;
BEGIN
  uid := schat_uid(token);
  IF uid IS NULL THEN
    RETURN jsonb_build_object('error', '请先登录');
  END IF;

  SELECT coalesce(u.username, '') INTO uname FROM users u WHERE u.id = uid;

  SELECT coalesce(jsonb_agg(jsonb_build_object(
           'id', r.id, 'from_id', r.from_id, 'note', r.note,
           'created_at', to_char(r.created_at, 'YYYY-MM-DD HH24:MI:SS'),
           'username', coalesce(u.username, ''), 'avatar', coalesce(u.avatar, ''))
           ORDER BY r.id DESC), '[]'::jsonb)
    INTO req
    FROM friend_req r
    LEFT JOIN users u ON u.id = r.from_id
   WHERE r.to_id = uid AND r.status = 'pending';

  SELECT coalesce(jsonb_object_agg(rm.target_id::text, rm.name), '{}'::jsonb)
    INTO rmk
    FROM remarks rm
   WHERE rm.user_id = uid;

  SELECT coalesce(jsonb_agg(b.blocked_id), '[]'::jsonb) INTO blk
    FROM blocks b WHERE b.user_id = uid;

  SELECT coalesce(jsonb_agg(jsonb_build_object(
           'id', u.id, 'username', coalesce(u.username, ''),
           'avatar', coalesce(u.avatar, ''),
           'remark', coalesce((SELECT rm.name FROM remarks rm
                                WHERE rm.user_id = uid AND rm.target_id = u.id), ''))
           ORDER BY u.username), '[]'::jsonb)
    INTO frs
    FROM friends f
    JOIN users u ON u.id = f.friend_id
   WHERE f.user_id = uid;

  RETURN jsonb_build_object(
    'schema', 'chat-2026-10-23',
    'me', jsonb_build_object('id', uid, 'username', uname),
    'chats', schat_chats(uid),
    'messages', schat_messages(uid, since, 0, 0),
    'requests', req,
    'pending', req,
    'remarks', rmk,
    'blocks', blk,
    'blocked', blk,
    'friends', frs,
    -- 发版信息：等静态托管上线后改成读 version.json，现在先对齐现网返回值
    'release', jsonb_build_object(
      'versionCode', 52,
      'versionName', 'Beta 3.3',
      'url', 'backend/uploads/attachments/SChat-bate3.3.apk.bin',
      'size', 2248665,
      'notes', '')
  );
END
$fn$;

-- ── poll ────────────────────────────────────────────────────────────────────
-- 客户端签名：poll(since, conv?, full?) → { messages, recalled, chats? }
-- recalled 只在带了 conv 且确实是成员时返回（和现网一致），否则空数组。
-- 注意：full 在 PostgreSQL 里是保留字，函数参数必须写成 "full"，否则
--   `IF full <> 0` 会被当成 FULL JOIN 的语法，报 42601（已踩过）。
--   对客户端无影响：PostgREST 的 JSON 键仍然是 full。
CREATE OR REPLACE FUNCTION poll(
  since bigint DEFAULT 0, conv bigint DEFAULT 0, "full" integer DEFAULT 0, token text DEFAULT NULL)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public
AS $fn$
DECLARE
  uid bigint;
  out jsonb;
  rec jsonb;
BEGIN
  uid := schat_uid(token);
  IF uid IS NULL THEN
    RETURN jsonb_build_object('error', '请先登录');
  END IF;

  out := jsonb_build_object('messages', schat_messages(uid, since, 0, 0), 'recalled', '[]'::jsonb);

  IF conv > 0 AND EXISTS (SELECT 1 FROM conv_mem m WHERE m.conv_id = conv AND m.user_id = uid) THEN
    SELECT coalesce(jsonb_agg(x.id ORDER BY x.id DESC), '[]'::jsonb) INTO rec
      FROM (SELECT m.id FROM msgs m
             WHERE m.conv_id = conv AND m.recalled_at IS NOT NULL
             ORDER BY m.id DESC LIMIT 200) x;
    out := jsonb_set(out, '{recalled}', rec);
  END IF;

  IF "full" > 0 THEN
    out := jsonb_set(out, '{chats}', schat_chats(uid));
  END IF;

  RETURN out;
END
$fn$;

-- ── 授权 ────────────────────────────────────────────────────────────────────
-- 表仍然零 GRANT；只有这三个对外函数可执行。
GRANT EXECUTE ON FUNCTION boot(bigint, text) TO anon, authenticated;
GRANT EXECUTE ON FUNCTION poll(bigint, bigint, integer, text) TO anon, authenticated;
GRANT EXECUTE ON FUNCTION schat_uid(text) TO anon, authenticated;
