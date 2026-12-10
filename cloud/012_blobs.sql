-- 012_blobs.sql — 图片/附件存储（迁移后原来打 /backend/api.php?r=upload-attachment，
-- 新站没有这个端点，两端发图都会 502）
--
-- 做法：把附件字节存进 bytea，网关按 id 提供 /dl/blob/<id>。
-- 客户端不需要改：它上传后拿到 {path, size}，把 path 当图片 URL 用。
--
-- SECURITY DEFINER + search_path=public，与 009/011 一致。
-- 单文件上限 8 MiB，超过直接拒绝（客户端本来也会压图）。

CREATE TABLE IF NOT EXISTS blobs (
  id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  owner_id   BIGINT NOT NULL,
  mime       TEXT NOT NULL DEFAULT 'application/octet-stream',
  name       TEXT NOT NULL DEFAULT '',
  size       BIGINT NOT NULL DEFAULT 0,
  sha256     TEXT NOT NULL DEFAULT '',
  data       BYTEA NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS blobs_created ON blobs(created_at DESC);

-- 存一个附件，返回 id（网关据此拼出绝对 URL）
CREATE OR REPLACE FUNCTION blob_put(
  token text, name text, mime text, data text   -- data 是 base64
) RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE me bigint := schat_uid(token); raw bytea; new_id bigint;
BEGIN
  IF me IS NULL THEN RETURN jsonb_build_object('error','请先登录'); END IF;
  IF data IS NULL OR data = '' THEN RETURN jsonb_build_object('error','空文件'); END IF;
  raw := decode(data, 'base64');
  IF octet_length(raw) = 0 THEN RETURN jsonb_build_object('error','空文件'); END IF;
  IF octet_length(raw) > 8 * 1024 * 1024 THEN RETURN jsonb_build_object('error','文件太大（上限 8MB）'); END IF;
  INSERT INTO blobs(owner_id, mime, name, size, sha256, data)
    VALUES (me, coalesce(blob_put.mime,'application/octet-stream'),
            left(coalesce(blob_put.name,''), 200), octet_length(raw),
            encode(digest(raw, 'sha256'), 'hex'), raw)
    RETURNING id INTO new_id;
  RETURN jsonb_build_object('ok', true, 'id', new_id, 'size', octet_length(raw));
END $$;

-- 取元信息（网关先看大小再决定怎么发）
CREATE OR REPLACE FUNCTION blob_info(id bigint)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE r record;
BEGIN
  SELECT b.id, b.mime, b.name, b.size, b.sha256 INTO r FROM blobs b WHERE b.id = blob_info.id;
  IF r IS NULL THEN RETURN jsonb_build_object('error','不存在'); END IF;
  RETURN jsonb_build_object('id', r.id, 'mime', r.mime, 'name', r.name,
                            'size', r.size, 'sha256', r.sha256);
END $$;

-- 取字节的 base64（网关转成二进制回给客户端）
CREATE OR REPLACE FUNCTION blob_get(id bigint)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
#variable_conflict use_column
DECLARE r record;
BEGIN
  SELECT b.mime, b.name, b.size, encode(b.data, 'base64') AS b64 INTO r FROM blobs b WHERE b.id = blob_get.id;
  IF r IS NULL THEN RETURN jsonb_build_object('error','不存在'); END IF;
  RETURN jsonb_build_object('mime', r.mime, 'name', r.name, 'size', r.size, 'b64', r.b64);
END $$;

REVOKE ALL ON FUNCTION blob_put(text,text,text,text)   FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION blob_info(bigint)               FROM PUBLIC, authenticated, service_role;
REVOKE ALL ON FUNCTION blob_get(bigint)                FROM PUBLIC, authenticated, service_role;
GRANT EXECUTE ON FUNCTION blob_put(text,text,text,text) TO anon, authenticated;
GRANT EXECUTE ON FUNCTION blob_info(bigint)             TO anon, authenticated;
GRANT EXECUTE ON FUNCTION blob_get(bigint)              TO anon, authenticated;

-- 表存的是用户图片，按既有安全模型：RLS 打开、零 POLICY、零 GRANT。
-- 只有 SECURITY DEFINER 的 blob_* 能碰它，PostgREST 侧直读会被策略挡掉。
-- （011 当时就是漏了这一段，别在新表上重复同一处。）
ALTER TABLE blobs ENABLE ROW LEVEL SECURITY;
