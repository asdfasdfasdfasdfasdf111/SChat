-- 013_p2p_call.sql — P2P 快传通道 + 附件 5 天保存 + 视频通话信令
--
-- 三块东西：
--   ① P2P tracker（seed / want / seeds / wants / done）
--      老站 touch.php 有这套（action=seed|want|wants|seeds），新站一直缺，
--      所以 Android 的 announceSeed 打 /api?action=seed 是坏的。
--      这里补齐，并加一条「对面接受了就删通道」的 seed_done。
--   ② blobs 5 天保存：加 expires_at + blob_gc()，过期即删字节，消息里的引用变失效。
--   ③ 视频通话信令：call_signal 表 + call_push / call_pull / call_end。
--      只传 SDP / ICE，不传音视频流；媒体走 WebRTC 点对点。
--
-- 全部 SECURITY DEFINER + search_path=public，与 009/011/012 一致。

-- ═══════════════════════════════════════════════ ① P2P tracker

-- 做种登记：我有 hash 这份文件，地址是 addr。
-- TTL 10 分钟（查询时判断，不靠定时任务），重新通告就 upsert。
CREATE OR REPLACE FUNCTION seed_put(token text, hash text, addr text)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); h text; a text;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  h := lower(regexp_replace(coalesce(seed_put.hash,''), '[^a-f0-9]', '', 'g'));
  a := left(btrim(coalesce(seed_put.addr,'')), 120);
  IF length(h) < 16 OR a = '' THEN RETURN jsonb_build_object('error','参数不全'); END IF;

  INSERT INTO seeds(hash, user_id, addr, updated_at)
       VALUES (h, me, a, now())
  ON CONFLICT (hash, user_id)
  DO UPDATE SET addr = EXCLUDED.addr, updated_at = now();
  RETURN jsonb_build_object('ok', true);
END $$;

-- 下载方登记「我要 hash，来连我这个地址」——给做种方做打洞用。
CREATE OR REPLACE FUNCTION want_put(token text, hash text, addr text)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); h text; a text;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  h := lower(regexp_replace(coalesce(want_put.hash,''), '[^a-f0-9]', '', 'g'));
  a := left(btrim(coalesce(want_put.addr,'')), 120);
  IF length(h) < 16 OR a = '' THEN RETURN jsonb_build_object('error','参数不全'); END IF;

  INSERT INTO wants(hash, user_id, addr, created_at)
       VALUES (h, me, a, now())
  ON CONFLICT (hash, user_id)
  DO UPDATE SET addr = EXCLUDED.addr, created_at = now();
  RETURN jsonb_build_object('ok', true);
END $$;

-- 做种方取走下载方的地址（2 分钟内有效），取走即删——信令只该被消费一次。
CREATE OR REPLACE FUNCTION wants_get(token text, hash text)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); h text; out jsonb;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  h := lower(regexp_replace(coalesce(wants_get.hash,''), '[^a-f0-9]', '', 'g'));

  SELECT coalesce(jsonb_agg(jsonb_build_object('addr', w.addr, 'user_id', w.user_id)), '[]'::jsonb)
    INTO out
    FROM wants w
   WHERE w.hash = h
     AND w.created_at > now() - interval '2 minutes';

  DELETE FROM wants w
   WHERE w.hash = h
     AND w.created_at > now() - interval '2 minutes';
  -- 顺手清过期
  DELETE FROM wants w WHERE w.created_at < now() - interval '10 minutes';

  RETURN jsonb_build_object('ok', true, 'peers', coalesce(out, '[]'::jsonb));
END $$;

-- 下载方取走做种方地址（10 分钟内有效）。
CREATE OR REPLACE FUNCTION seeds_get(token text, hash text)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); h text; out jsonb;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  h := lower(regexp_replace(coalesce(seeds_get.hash,''), '[^a-f0-9]', '', 'g'));

  SELECT coalesce(jsonb_agg(jsonb_build_object('addr', s.addr, 'user_id', s.user_id)), '[]'::jsonb)
    INTO out
    FROM seeds s
   WHERE s.hash = h
     AND s.updated_at > now() - interval '10 minutes';

  DELETE FROM seeds s WHERE s.updated_at < now() - interval '1 hour';

  RETURN jsonb_build_object('ok', true, 'peers', coalesce(out, '[]'::jsonb));
END $$;

-- **对面接受了就删通道**：接收方拿到完整文件后调它，
-- 这个 hash 的 seed / want 记录一起删掉，通道立刻消失。
-- 只删自己的还是全删？——全删。P2P 的语义是「这份文件已经在两端各有一份了」，
-- 留着 tracker 记录只会让别人继续来拉，没有意义。
CREATE OR REPLACE FUNCTION seed_done(token text, hash text)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); h text; n_seed int; n_want int;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  h := lower(regexp_replace(coalesce(seed_done.hash,''), '[^a-f0-9]', '', 'g'));
  IF length(h) < 16 THEN RETURN jsonb_build_object('error','参数不全'); END IF;

  DELETE FROM seeds s WHERE s.hash = h;  GET DIAGNOSTICS n_seed = ROW_COUNT;
  DELETE FROM wants w WHERE w.hash = h;  GET DIAGNOSTICS n_want = ROW_COUNT;
  RETURN jsonb_build_object('ok', true, 'seeds', n_seed, 'wants', n_want);
END $$;

-- ═══════════════════════════════════════════════ ② blobs 5 天保存

-- 012 建的 blobs 没有过期时间。这里补上：默认存 5 天。
ALTER TABLE blobs ADD COLUMN IF NOT EXISTS expires_at TIMESTAMPTZ;
UPDATE blobs SET expires_at = created_at + interval '5 days' WHERE expires_at IS NULL;
ALTER TABLE blobs ALTER COLUMN expires_at SET DEFAULT (now() + interval '5 days');
CREATE INDEX IF NOT EXISTS blobs_expires ON blobs(expires_at);

-- 清理过期附件：删字节，消息里的引用随之失效（客户端显示「文件已过期」）。
CREATE OR REPLACE FUNCTION blob_gc()
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE n int;
BEGIN
  DELETE FROM blobs b WHERE b.expires_at IS NOT NULL AND b.expires_at < now();
  GET DIAGNOSTICS n = ROW_COUNT;
  RETURN jsonb_build_object('ok', true, 'removed', n);
END $$;

-- 续期：同一条消息被重新查看时不必续，但上传方可以主动延长（预留）。
CREATE OR REPLACE FUNCTION blob_touch(token text, id bigint)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token);
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  UPDATE blobs b SET expires_at = now() + interval '5 days'
   WHERE b.id = blob_touch.id AND b.owner_id = me;
  IF NOT FOUND THEN RETURN jsonb_build_object('error','不存在或不是你的'); END IF;
  RETURN jsonb_build_object('ok', true);
END $$;

-- ═══════════════════════════════════════════════ ③ 视频通话信令

-- 只放 SDP / ICE / 呼叫控制，不放媒体。行级 TTL 2 分钟（信令是实时的，过期就没用）。
CREATE TABLE IF NOT EXISTS call_signal (
  id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  conv_id    BIGINT NOT NULL,
  from_id    BIGINT NOT NULL,
  to_id      BIGINT NOT NULL DEFAULT 0,      -- 0 = 发给会话里所有人
  kind       TEXT   NOT NULL,                -- offer / answer / ice / invite / accept / decline / hangup
  payload    JSONB  NOT NULL DEFAULT '{}'::jsonb,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS call_signal_conv ON call_signal(conv_id, id);
CREATE INDEX IF NOT EXISTS call_signal_time ON call_signal(created_at);

-- 推一条信令。必须是会话成员。
CREATE OR REPLACE FUNCTION call_push(token text, conv_id bigint, to_id bigint, kind text, payload jsonb)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); new_id bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  IF NOT EXISTS (SELECT 1 FROM conv_mem m WHERE m.conv_id = call_push.conv_id AND m.user_id = me) THEN
    RETURN jsonb_build_object('error','不在这个会话里');
  END IF;
  INSERT INTO call_signal(conv_id, from_id, to_id, kind, payload)
       VALUES (call_push.conv_id, me, coalesce(call_push.to_id, 0), call_push.kind,
               coalesce(call_push.payload, '{}'::jsonb))
    RETURNING id INTO new_id;
  RETURN jsonb_build_object('ok', true, 'id', new_id);
END $$;

-- 拉信令：给我这个会话里 after_id 之后、发给我的（或广播的）那些。
CREATE OR REPLACE FUNCTION call_pull(token text, conv_id bigint, after_id bigint DEFAULT 0)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); out jsonb;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  IF NOT EXISTS (SELECT 1 FROM conv_mem m WHERE m.conv_id = call_pull.conv_id AND m.user_id = me) THEN
    RETURN jsonb_build_object('error','不在这个会话里');
  END IF;

  SELECT coalesce(jsonb_agg(jsonb_build_object(
           'id', c.id, 'from', c.from_id, 'kind', c.kind, 'payload', c.payload,
           'at', to_char(c.created_at, 'YYYY-MM-DD"T"HH24:MI:SSOF')) ORDER BY c.id), '[]'::jsonb)
    INTO out
    FROM call_signal c
   WHERE c.conv_id = call_pull.conv_id
     AND c.id > coalesce(call_pull.after_id, 0)
     AND (c.to_id = me OR c.to_id = 0)
     AND c.created_at > now() - interval '2 minutes';

  -- 顺手清过期信令
  DELETE FROM call_signal c WHERE c.created_at < now() - interval '10 minutes';

  RETURN jsonb_build_object('ok', true, 'items', coalesce(out, '[]'::jsonb));
END $$;

-- 挂断 / 取消：把这个会话里我发的、还没被拉走的信令删掉（通道立即消失）。
CREATE OR REPLACE FUNCTION call_end(token text, conv_id bigint)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); n int;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  DELETE FROM call_signal c
   WHERE c.conv_id = call_end.conv_id
     AND (c.from_id = me OR c.to_id = me);
  GET DIAGNOSTICS n = ROW_COUNT;
  RETURN jsonb_build_object('ok', true, 'removed', n);
END $$;

-- ═══════════════════════════════════════════════ 授权
REVOKE ALL ON FUNCTION seed_put(text,text,text)          FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION want_put(text,text,text)          FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION wants_get(text,text)              FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION seeds_get(text,text)              FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION seed_done(text,text)              FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION blob_gc()                         FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION blob_touch(text,bigint)           FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION call_push(text,bigint,bigint,text,jsonb) FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION call_pull(text,bigint,bigint)     FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION call_end(text,bigint)             FROM PUBLIC, authenticated, service_role;

GRANT EXECUTE ON FUNCTION seed_put(text,text,text)       TO anon, authenticated;
GRANT EXECUTE ON FUNCTION want_put(text,text,text)       TO anon, authenticated;
GRANT EXECUTE ON FUNCTION wants_get(text,text)           TO anon, authenticated;
GRANT EXECUTE ON FUNCTION seeds_get(text,text)           TO anon, authenticated;
GRANT EXECUTE ON FUNCTION seed_done(text,text)           TO anon, authenticated;
GRANT EXECUTE ON FUNCTION blob_gc()                      TO anon, authenticated;
GRANT EXECUTE ON FUNCTION blob_touch(text,bigint)        TO anon, authenticated;
GRANT EXECUTE ON FUNCTION call_push(text,bigint,bigint,text,jsonb) TO anon, authenticated;
GRANT EXECUTE ON FUNCTION call_pull(text,bigint,bigint)  TO anon, authenticated;
GRANT EXECUTE ON FUNCTION call_end(text,bigint)          TO anon, authenticated;

-- 表存的是用户间信令，按既有安全模型：RLS 打开、零 POLICY、零 GRANT。
-- 只有 SECURITY DEFINER 的 call_* 能碰它（seeds/wants 建表时已开，这里补 call_signal）。
ALTER TABLE call_signal ENABLE ROW LEVEL SECURITY;
