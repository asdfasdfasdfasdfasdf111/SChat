-- 008_import_bulk.sql — 老库批量导入（SChat）
--
-- 目的：把老库导出（users / convs / members / msgs / remarks / friends）一次搬进新库，
-- 全程一个事务（函数体本身就是一个事务），中途任何一条硬错误整体回滚，不会留半套数据。
--
-- 三条映射 + 一条幂等：
--   · old_uid  → 新 id：走 user_map，缺的用户就地调 auth_migrate 建（逻辑只有一份，不复制）
--   · old_conv → 新 id：走 conv_map(old_id PK, new_id UNIQUE)
--   · msg 的 quote_id 指的是**同一会话内旧库的 seq**（payload 里没有旧 msg id，
--     只有 seq 能表达引用关系）；先按 0 插入，再按 (conv_id, seq) 回填成新 id
--   · 幂等：用户/会话靠上面的 map 短路；成员/好友靠 ON CONFLICT DO NOTHING；
--     消息靠 001 就有的唯一索引 msgs_conv_seq(conv_id, seq)；备注靠 DO UPDATE + IS DISTINCT FROM
--     ⇒ 同一份 payload 跑第二遍，所有计数都是 0，行数一个不变
--
-- 安全：
--   · 表依旧零 GRANT、零 POLICY（conv_map / schat_secret 也开 RLS 且不给 policy）
--   · EXECUTE 只给 anon，并且必须带迁移口令（sha256 存在 schat_secret，库里只有哈希）
--
-- 执行顺序：001 → 002 → 003 → 005 → 006 → 007 → 008（本文件）。

-- ---------------------------------------------------------------- conv_map
-- 老会话 id → 新会话 id。old_id 主键保证「一个老会话只建一次」；
-- new_id 唯一保证「一个新会话不被两个老会话认领」。
CREATE TABLE IF NOT EXISTS conv_map (
  old_id     BIGINT PRIMARY KEY,
  new_id     BIGINT NOT NULL UNIQUE REFERENCES convs(id) ON DELETE CASCADE,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

ALTER TABLE conv_map ENABLE ROW LEVEL SECURITY;
-- 同样不建 policy、不 GRANT：只有函数能读写。

-- ---------------------------------------------------------------- msgs.import_quote
-- 迁移期中转列：存旧库里被引用那条消息的 seq。回填出 quote_id 之后就没用了，
-- 但保留下来让「重跑」也能把漏掉/新到的引用补齐（对外 JSON 不读它，客户端无感）。
ALTER TABLE msgs ADD COLUMN IF NOT EXISTS import_quote BIGINT NOT NULL DEFAULT 0;

-- ---------------------------------------------------------------- schat_secret
-- 只存哈希。换口令 = update 这一行，SQL 文件里永远不会出现明文。
CREATE TABLE IF NOT EXISTS schat_secret (
  name       TEXT PRIMARY KEY,
  val_hash   TEXT NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

ALTER TABLE schat_secret ENABLE ROW LEVEL SECURITY;

-- 口令哈希（sha256 hex）。明文口令不在仓库里。
INSERT INTO schat_secret (name, val_hash)
VALUES ('import_bulk', '50ced5bc496c39bd7abd8b245e0272fa8bd0113678ccf89f036214939418be67')
ON CONFLICT (name) DO UPDATE SET val_hash = EXCLUDED.val_hash;

-- ---------------------------------------------------------------- 三个小工具
-- 老库导出的字段经常是「字符串型的数字/时间」，还可能夹 '0000-00-00 00:00:00'。
-- 直接 ::bigint / ::timestamptz 一遇到脏值就整批回滚，所以统一走容错版：坏值 → NULL。
CREATE OR REPLACE FUNCTION schat_big(txt text)
RETURNS bigint
LANGUAGE plpgsql IMMUTABLE SET search_path = public
AS $fn$
BEGIN
  IF txt IS NULL OR btrim(txt) = '' THEN
    RETURN NULL;
  END IF;
  BEGIN
    RETURN btrim(txt)::bigint;
  EXCEPTION WHEN others THEN
    RETURN NULL;
  END;
END
$fn$;

CREATE OR REPLACE FUNCTION schat_ts(txt text)
RETURNS timestamptz
LANGUAGE plpgsql STABLE SET search_path = public
AS $fn$
BEGIN
  IF txt IS NULL OR btrim(txt) = '' THEN
    RETURN NULL;
  END IF;
  BEGIN
    RETURN btrim(txt)::timestamptz;
  EXCEPTION WHEN others THEN
    RETURN NULL;
  END;
END
$fn$;

CREATE OR REPLACE FUNCTION schat_arr(j jsonb)
RETURNS jsonb
LANGUAGE sql IMMUTABLE SET search_path = public
AS $fn$
  SELECT CASE WHEN j IS NULL OR jsonb_typeof(j) <> 'array' THEN '[]'::jsonb ELSE j END
$fn$;

-- ---------------------------------------------------------------- import_bulk
-- import_bulk(payload, import_key) → {ok, users, convs, members, msgs, remarks, friends,
--                                     quotes, warnings[]} | {error:'bad_key'|'payload_invalid'}
--
-- payload（键都可缺省）：
--   users:   [{old_uid, username, email, avatar, bio, pass_hash, created_at}]
--   convs:   [{old_id, kind, title, owner_uid, created_at}]
--   members: [{old_conv, old_uid, role}]
--   msgs:    [{old_conv, old_uid, seq, kind, text, file_name, file_size, file_hash, p2p,
--              quote_id, created_at}]
--   remarks: [{uid, peer_uid, name}]
--   friends: [{uid, peer_uid}]
--
-- 计数口径：都是**本次真正写进去的行数**（第二遍跑应该全是 0）。
--   members 含「会话主人的 membership 兜底」那几行 —— 它们也写进了 conv_mem。
CREATE OR REPLACE FUNCTION import_bulk(
  payload jsonb,
  import_key text DEFAULT ''
)
RETURNS jsonb
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public
AS $fn$
#variable_conflict use_variable
DECLARE
  n_users    int := 0;
  n_convs    int := 0;
  n_members  int := 0;
  n_msgs     int := 0;
  n_remarks  int := 0;
  n_friends  int := 0;
  n_quotes   int := 0;
  n_tmp      int;
  warnings   jsonb := '[]'::jsonb;
  r          record;
  res        jsonb;
  v_old      bigint;
  v_conv     bigint;
  v_uid      bigint;
BEGIN
  -- ① 口令：库里只有 sha256，比对失败一律 bad_key（不回显任何东西）
  IF coalesce(import_key, '') = ''
     OR encode(sha256(convert_to(import_key, 'UTF8')), 'hex')
        <> coalesce((SELECT s.val_hash FROM schat_secret s WHERE s.name = 'import_bulk'), '')
  THEN
    RETURN jsonb_build_object('error', 'bad_key');
  END IF;

  IF payload IS NULL OR jsonb_typeof(payload) <> 'object' THEN
    RETURN jsonb_build_object('error', 'payload_invalid');
  END IF;

  -- ② 用户：直接复用 auth_migrate（old_uid 幂等 + 同名认领 + email 撞了丢弃重试，全在它里面）
  FOR r IN SELECT * FROM jsonb_array_elements(schat_arr(payload -> 'users')) AS t(elem) LOOP
    v_old := schat_big(r.elem ->> 'old_uid');
    res := auth_migrate(
             btrim(coalesce(r.elem ->> 'username', '')),
             v_old,
             jsonb_build_object(
               'pass_hash', coalesce(r.elem ->> 'pass_hash', ''),
               'avatar',    coalesce(r.elem ->> 'avatar', ''),
               'bio',       coalesce(r.elem ->> 'bio', ''),
               'email',     coalesce(r.elem ->> 'email', '')));

    IF res ? 'error' THEN
      IF jsonb_array_length(warnings) < 20 THEN
        warnings := warnings || jsonb_build_array(
          format('user old_uid=%s: %s', coalesce(r.elem ->> 'old_uid', '?'), res ->> 'error'));
      END IF;
      CONTINUE;
    END IF;

    IF coalesce((res ->> 'created')::boolean, false) THEN
      n_users := n_users + 1;
      -- auth_migrate 不收 created_at，新建的号在这里回填（认领的老号不动）
      IF schat_ts(r.elem ->> 'created_at') IS NOT NULL THEN
        UPDATE users u SET created_at = schat_ts(r.elem ->> 'created_at')
         WHERE u.id = (res ->> 'new_id')::bigint;
      END IF;
    END IF;
  END LOOP;

  -- ③ 会话：先看 conv_map，没有才建，建完立刻落映射（同一个事务里，重复 old_id 也只会建一次）
  FOR r IN SELECT * FROM jsonb_array_elements(schat_arr(payload -> 'convs')) AS t(elem) LOOP
    v_old := schat_big(r.elem ->> 'old_id');
    IF v_old IS NULL THEN
      CONTINUE;
    END IF;
    IF EXISTS (SELECT 1 FROM conv_map cm WHERE cm.old_id = v_old) THEN
      CONTINUE;
    END IF;

    v_uid := NULL;
    SELECT um.new_id INTO v_uid FROM user_map um
     WHERE um.old_uid = schat_big(r.elem ->> 'owner_uid');
    IF v_uid IS NULL THEN
      IF jsonb_array_length(warnings) < 20 THEN
        warnings := warnings || jsonb_build_array(
          format('conv old_id=%s: owner_uid=%s 未映射，跳过',
                 v_old, coalesce(r.elem ->> 'owner_uid', '?')));
      END IF;
      CONTINUE;
    END IF;

    -- convs 没有 created_at（001 里只有 updated_at），老库的建群时间落到 updated_at，
    -- 真正的「最后活跃」后面第 ⑧ 步会用最后一条消息的时间盖掉。
    INSERT INTO convs (kind, title, owner_id, updated_at)
    VALUES (CASE WHEN r.elem ->> 'kind' IN ('direct', 'group')
                 THEN r.elem ->> 'kind' ELSE 'direct' END,
            coalesce(r.elem ->> 'title', ''),
            v_uid,
            coalesce(schat_ts(r.elem ->> 'created_at'), now()))
    RETURNING id INTO v_conv;

    INSERT INTO conv_map (old_id, new_id) VALUES (v_old, v_conv)
    ON CONFLICT (old_id) DO NOTHING;

    n_convs := n_convs + 1;
  END LOOP;

  -- ④ 成员：按 conv_map / user_map 翻译；重跑全被 PK 挡掉
  INSERT INTO conv_mem (conv_id, user_id, role, joined_at)
  SELECT cm.new_id, um.new_id,
         CASE WHEN coalesce(m.elem ->> 'role', '') IN ('owner', 'admin')
              THEN m.elem ->> 'role' ELSE 'member' END,
         now()
    FROM jsonb_array_elements(schat_arr(payload -> 'members')) AS m(elem)
    JOIN conv_map cm ON cm.old_id = schat_big(m.elem ->> 'old_conv')
    JOIN user_map um ON um.old_uid = schat_big(m.elem ->> 'old_uid')
  ON CONFLICT (conv_id, user_id) DO NOTHING;
  GET DIAGNOSTICS n_members = ROW_COUNT;

  -- ④b 主人兜底：老库导出里 owner 偶尔不在 members 里，缺了他 boot 就看不到这个会话
  INSERT INTO conv_mem (conv_id, user_id, role, joined_at)
  SELECT c.id, c.owner_id, 'owner', now()
    FROM convs c
    JOIN conv_map cm ON cm.new_id = c.id
  ON CONFLICT (conv_id, user_id) DO NOTHING;
  GET DIAGNOSTICS n_tmp = ROW_COUNT;
  n_members := n_members + n_tmp;

  -- ⑤ 消息：seq 是会话内唯一键（001 的 msgs_conv_seq），所以幂等天生成立。
  --    quote_id 先写 0，旧引用存进 import_quote，下一步统一回填。
  INSERT INTO msgs (conv_id, seq, from_id, kind, text, file_name, file_size,
                    file_hash, p2p, quote_id, import_quote, created_at)
  SELECT cm.new_id,
         s.seq,
         um.new_id,
         CASE WHEN s.kind IN ('text', 'photo', 'file', 'voice', 'system')
              THEN s.kind ELSE 'text' END,
         s.body,
         coalesce(s.file_name, ''),
         coalesce(s.file_size, 0),
         coalesce(s.file_hash, ''),
         coalesce(s.p2p, ''),
         0,
         coalesce(s.quote, 0),
         coalesce(schat_ts(s.created_at), now())
    FROM (
      SELECT schat_big(e ->> 'old_conv')  AS old_conv,
             schat_big(e ->> 'old_uid')   AS old_uid,
             schat_big(e ->> 'seq')       AS seq,
             e ->> 'kind'                 AS kind,
             e ->> 'text'                 AS body,
             e ->> 'file_name'            AS file_name,
             schat_big(e ->> 'file_size') AS file_size,
             e ->> 'file_hash'            AS file_hash,
             e ->> 'p2p'                  AS p2p,
             schat_big(e ->> 'quote_id')  AS quote,
             e ->> 'created_at'           AS created_at
        FROM jsonb_array_elements(schat_arr(payload -> 'msgs')) AS t(e)
    ) s
    JOIN conv_map cm ON cm.old_id = s.old_conv
    JOIN user_map um ON um.old_uid = s.old_uid
   WHERE s.seq IS NOT NULL AND s.seq > 0
  ON CONFLICT (conv_id, seq) DO NOTHING;
  GET DIAGNOSTICS n_msgs = ROW_COUNT;

  -- ⑤b 回填引用：只处理「有旧引用、还没落到新 id」的行，重跑是空操作
  UPDATE msgs m
     SET quote_id = q.id
    FROM msgs q
   WHERE m.import_quote > 0
     AND m.quote_id = 0
     AND q.conv_id = m.conv_id
     AND q.seq = m.import_quote;
  GET DIAGNOSTICS n_quotes = ROW_COUNT;

  -- ⑥ 备注：有变化才 update（IS DISTINCT FROM），所以重跑计数为 0
  --    注意别名不能叫 r：r 是上面循环用的 record 变量，plpgsql 会把 r.elem 解析成
  --    「记录变量 r 的 elem 字段」（此时 r 还停在上一个循环的最后一行），条件静默变 NULL，
  --    JOIN 全空、一行都不插，而且不报错 —— 这类影子变量坑比语法错误难查得多。
  INSERT INTO remarks AS rm (user_id, target_id, name)
  SELECT a.new_id, b.new_id, coalesce(v.elem ->> 'name', '')
    FROM jsonb_array_elements(schat_arr(payload -> 'remarks')) AS v(elem)
    JOIN user_map a ON a.old_uid = schat_big(v.elem ->> 'uid')
    JOIN user_map b ON b.old_uid = schat_big(v.elem ->> 'peer_uid')
  ON CONFLICT (user_id, target_id) DO UPDATE SET name = EXCLUDED.name
   WHERE rm.name IS DISTINCT FROM EXCLUDED.name;
  GET DIAGNOSTICS n_remarks = ROW_COUNT;

  -- ⑦ 好友：PK 去重；自己加自己直接丢掉
  INSERT INTO friends (user_id, friend_id)
  SELECT a.new_id, b.new_id
    FROM jsonb_array_elements(schat_arr(payload -> 'friends')) AS f(elem)
    JOIN user_map a ON a.old_uid = schat_big(f.elem ->> 'uid')
    JOIN user_map b ON b.old_uid = schat_big(f.elem ->> 'peer_uid')
   WHERE a.new_id <> b.new_id
  ON CONFLICT DO NOTHING;
  GET DIAGNOSTICS n_friends = ROW_COUNT;

  -- ⑧ 收尾：会话的 last_seq / updated_at 跟着消息走，否则新发的消息 seq 会和历史撞
  UPDATE convs c
     SET last_seq = greatest(c.last_seq,
                             coalesce((SELECT max(m.seq) FROM msgs m WHERE m.conv_id = c.id), 0)),
         updated_at = greatest(c.updated_at,
                             coalesce((SELECT max(m.created_at) FROM msgs m WHERE m.conv_id = c.id),
                                      c.updated_at))
   WHERE c.id IN (SELECT cm.new_id FROM conv_map cm);

  RETURN jsonb_build_object(
    'ok', true,
    'users', n_users,
    'convs', n_convs,
    'members', n_members,
    'msgs', n_msgs,
    'remarks', n_remarks,
    'friends', n_friends,
    'quotes', n_quotes,
    'warnings', warnings);
END
$fn$;

-- ---------------------------------------------------------------- 授权
-- 跟 006/007 一样：PUBLIC / authenticated / service_role 全收回，只留 anon
-- （这个环境的 DEFAULT PRIVILEGES 会自动给后两个，光 revoke PUBLIC 不够）。
REVOKE ALL ON FUNCTION import_bulk(jsonb, text) FROM PUBLIC, authenticated, service_role;
GRANT EXECUTE ON FUNCTION import_bulk(jsonb, text) TO anon;

-- 三个小工具是纯内部件（只在 SECURITY DEFINER 里、以属主身份调用），
-- 一并收回，避免给 anon 多开三个无意义的面。
REVOKE ALL ON FUNCTION schat_big(text)  FROM PUBLIC, anon, authenticated, service_role;
REVOKE ALL ON FUNCTION schat_ts(text)   FROM PUBLIC, anon, authenticated, service_role;
REVOKE ALL ON FUNCTION schat_arr(jsonb) FROM PUBLIC, anon, authenticated, service_role;

-- 自查：SELECT proname, proacl FROM pg_proc
--        WHERE proname IN ('import_bulk','schat_big','schat_ts','schat_arr');
