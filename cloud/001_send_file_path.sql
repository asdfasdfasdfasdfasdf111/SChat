-- 001_send_file_path.sql
-- 目的：send() 之前没有 file_path 参数，客户端上传图片后拿到的
--   https://schat.app.workbuddy.host/dl/blob/N 传进 send 会被丢弃，
--   于是 msgs.file_path 恒为空，iOS/安卓/WP 客户端都无法渲染图片。
--   表里早就有 file_path 列（002 迁移加的），schat_messages 也会返回它，
--   只差这个写入路径。
-- 幂等：CREATE OR REPLACE，可重复执行。

-- 旧签名先删掉，避免 DEFAULT 参数造成重载歧义
DROP FUNCTION IF EXISTS send(text,bigint,text,text,text,bigint,text,text);

CREATE OR REPLACE FUNCTION send(
  token     text,
  conv_id   bigint,
  kind      text    DEFAULT 'text',
  text      text    DEFAULT '',
  file_name text    DEFAULT '',
  file_size bigint  DEFAULT 0,
  file_hash text    DEFAULT '',
  client_id text    DEFAULT '',
  file_path text    DEFAULT ''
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
    INSERT INTO msgs (conv_id, seq, from_id, kind, text, file_name, file_size, file_hash, client_id, file_path)
    VALUES (send.conv_id, v_seq, me, coalesce(nullif(send.kind,''),'text'),
            coalesce(send.text,''), coalesce(send.file_name,''),
            coalesce(send.file_size,0), coalesce(send.file_hash,''), coalesce(send.client_id,''),
            coalesce(send.file_path,''))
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
