-- 016 的最小版本：在线上现有 send 的基础上只加 quote_id。
-- 不采用仓库 016_quote_reply.sql 的整函数替换，原因见回复。
CREATE OR REPLACE FUNCTION public.send(
  token text, conv_id bigint, kind text DEFAULT 'text', text text DEFAULT '',
  file_name text DEFAULT '', file_size bigint DEFAULT 0, file_hash text DEFAULT '',
  client_id text DEFAULT '', file_path text DEFAULT '', quote_id bigint DEFAULT 0
)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path TO public
AS $fn$
DECLARE
  me     bigint := schat_uid(send.token);
  v_seq  bigint;
  v_id   bigint;
  v_dup  bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error', '请先登录'); END IF;
  IF NOT EXISTS (SELECT 1 FROM conv_mem m WHERE m.conv_id = send.conv_id AND m.user_id = me) THEN
    RETURN jsonb_build_object('error', '不在这个会话里');
  END IF;

  IF coalesce(send.client_id, '') <> '' THEN
    SELECT m.id INTO v_dup FROM msgs m
     WHERE m.conv_id = send.conv_id AND m.from_id = me AND m.client_id = send.client_id
     LIMIT 1;
    IF v_dup IS NOT NULL THEN
      RETURN jsonb_build_object('ok', true, 'id', v_dup, 'duplicate', true);
    END IF;
  END IF;

  UPDATE convs c SET last_seq = c.last_seq + 1, updated_at = now()
   WHERE c.id = send.conv_id RETURNING c.last_seq INTO v_seq;
  IF v_seq IS NULL THEN RETURN jsonb_build_object('error', '会话不存在'); END IF;

  BEGIN
    INSERT INTO msgs (conv_id, seq, from_id, kind, text, file_name, file_size, file_hash, client_id, file_path, quote_id)
    VALUES (send.conv_id, v_seq, me, coalesce(nullif(send.kind,''),'text'),
            coalesce(send.text,''), coalesce(send.file_name,''), coalesce(send.file_size,0),
            coalesce(send.file_hash,''), coalesce(send.client_id,''), coalesce(send.file_path,''),
            coalesce(send.quote_id,0))
    RETURNING id INTO v_id;
  EXCEPTION WHEN unique_violation THEN
    SELECT m.id, m.seq INTO v_id, v_seq FROM msgs m
     WHERE m.from_id = me AND m.client_id = send.client_id LIMIT 1;
    IF v_id IS NULL THEN RAISE; END IF;
    RETURN jsonb_build_object('ok', true, 'id', v_id, 'seq', v_seq, 'duplicate', true);
  END;

  RETURN jsonb_build_object('ok', true, 'id', v_id, 'seq', v_seq);
END;
$fn$;
