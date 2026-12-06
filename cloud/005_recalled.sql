-- 005_recalled.sql
-- 收尾两项：poll 的 recalled 恒存在（且跨会话可用），以及客户端单独调用的 action=recalls。
-- 已在 wbapp_YF0Flrjv46w70IYdZPd0YY 上执行过；三个语句请逐条执行（云控制台不接受一次多条）。

-- 1) 撤回清单本体：只算「我参与的会话」，conv>0 时限定该会话。
--    不能按 id > since 过滤 —— 撤回的是旧消息，它的 id 往往小于游标，
--    按 id 过滤会让对端永远收不到撤回。现网 backend-chat-live.php:2016 同样只看会话、
--    取最近 200 条，这里的语义与它一致。
CREATE OR REPLACE FUNCTION schat_recalled(uid bigint, conv bigint DEFAULT 0)
RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = public
AS $fn$
  SELECT coalesce(jsonb_agg(x.id ORDER BY x.id DESC), '[]'::jsonb)
    FROM (SELECT m.id
            FROM msgs m
            JOIN conv_mem mm ON mm.conv_id = m.conv_id AND mm.user_id = uid
           WHERE m.recalled_at IS NOT NULL
             AND (conv = 0 OR m.conv_id = conv)
           ORDER BY m.id DESC
           LIMIT 200) x;
$fn$;

-- 2) poll 里 recalled 从「只有 conv>0 才填」改成恒返回数组。
--    客户端 ChatApi.poll 用的是 root.optJSONArray("recalled")，缺键时退化成空列表，
--    所以之前 conv=0 的轮询永远拿不到撤回 —— 现在不会了。
CREATE OR REPLACE FUNCTION poll(
  since bigint DEFAULT 0, conv bigint DEFAULT 0, "full" integer DEFAULT 0, token text DEFAULT NULL)
RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public
AS $fn$
DECLARE
  uid bigint;
  out jsonb;
BEGIN
  uid := schat_uid(token);
  IF uid IS NULL THEN
    RETURN jsonb_build_object('error', '请先登录', 'recalled', '[]'::jsonb, 'messages', '[]'::jsonb);
  END IF;

  out := jsonb_build_object(
    'messages', schat_messages(uid, since, 0, 0),
    'recalled', schat_recalled(uid, conv));

  IF "full" > 0 THEN
    out := jsonb_set(out, '{chats}', schat_chats(uid));
  END IF;

  RETURN out;
END
$fn$;

-- 3) 客户端还有一条独立的 recalls(conv) 调用（ChatApi.kt:172），给它一个同形状的入口。
CREATE OR REPLACE FUNCTION recalls(conv bigint DEFAULT 0, token text DEFAULT NULL)
RETURNS jsonb
LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = public
AS $fn$
DECLARE
  uid bigint;
BEGIN
  uid := schat_uid(token);
  IF uid IS NULL THEN
    RETURN jsonb_build_object('error', '请先登录');
  END IF;
  RETURN jsonb_build_object('recalled', schat_recalled(uid, conv));
END
$fn$;

GRANT EXECUTE ON FUNCTION schat_recalled(bigint, bigint) TO anon, authenticated;
GRANT EXECUTE ON FUNCTION recalls(bigint, text) TO anon, authenticated;

-- 关于 messages.p2p：这一列为空串的情况不是 bug，见 002 里的注释 ——
-- 列本身早在 002 就补上了，schat_messages 也一直在输出 'p2p' 键（可为空串）。
-- 局域网/IPv6 直连地址由客户端上报，服务端只负责原样存回，不做解析。
