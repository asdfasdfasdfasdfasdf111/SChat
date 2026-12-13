-- ================================================================
-- 016：send 支持 quote_id（引用回复）
-- msgs 表已有 quote_id 列（002 加的），但 send 函数不写它。
-- 客户端（9.8.6+）开始实现引用回复，这里给 send 加参数。
-- ================================================================

CREATE OR REPLACE FUNCTION send(
  token     text,
  conv_id   bigint,
  kind      text    DEFAULT 'text',
  text      text    DEFAULT '',
  file_name text    DEFAULT '',
  file_size bigint  DEFAULT 0,
  file_hash text    DEFAULT '',
  client_id text    DEFAULT '',
  quote_id  bigint  DEFAULT 0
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
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  IF send.conv_id <= 0 THEN RETURN jsonb_build_object('error','缺少 conv_id'); END IF;
  IF NOT EXISTS (SELECT 1 FROM conv_mem cm WHERE cm.conv_id = send.conv_id AND cm.user_id = me)
     THEN RETURN jsonb_build_object('error','你不在该会话中'); END IF;
  -- kind 只允许这几种
  IF send.kind NOT IN ('text','photo','image','file','video','voice') THEN
    RETURN jsonb_build_object('error','不支持的消息类型');
  END IF;

  -- 幂等：同一个 client_id 只发一次（重试时防重复）
  SELECT id INTO v_dup FROM msgs
   WHERE conv_id = send.conv_id AND client_id = send.client_id AND from_id = me
   LIMIT 1;
  IF v_dup IS NOT NULL THEN
    RETURN jsonb_build_object('ok', true, 'id', v_dup, 'seq', 0, 'dup', true);
  END IF;

  SELECT coalesce(max(seq),0) + 1 INTO v_seq FROM msgs WHERE conv_id = send.conv_id;

  INSERT INTO msgs (conv_id, seq, from_id, kind, text, file_name, file_size, file_hash, client_id, quote_id)
  VALUES (send.conv_id, v_seq, me, coalesce(nullif(send.kind,''),'text'),
          coalesce(send.text,''), coalesce(send.file_name,''),
          coalesce(send.file_size,0), coalesce(send.file_hash,''), coalesce(send.client_id,''),
          coalesce(send.quote_id,0))
  RETURNING id INTO v_id;

  UPDATE convs SET last_seq = v_seq, updated_at = now() WHERE id = send.conv_id;
  RETURN jsonb_build_object('ok', true, 'id', v_id, 'seq', v_seq);
END;
$fn$;
