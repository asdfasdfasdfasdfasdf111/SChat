-- SChat 云环境 · 种子数据（可复现验证用）
-- 跑法：mode=write 一次执行整块；然后
--   SELECT boot(0, 'tok_amani');
--   SELECT poll(0, 1, 1, 'tok_amani');
--
-- 数据构成（与 DECISIONS.md 第六节第 2 条对齐）：
--   3 个用户 amani(1) / botree(2) / cactus(3)
--   2 个会话：1=direct(amani↔botree)，2=group「登山小队」(amani/botree/cactus)
--   6 行消息，其中 id=6 已撤回 → boot/poll 只回 5 条（等价现网 deleted=0 的语义），
--   同时让 poll 的 recalled 有内容可看。
--   另外补了 friends / remarks / friend_req / blocks 各一条，让 boot 的
--   friends / remarks / requests / blocks 四个键都不是空数组 —— 空数组看不出类型对不对。
-- 会话 token：tok_amani / tok_botree / tok_cactus（阶段一 sessions 表里的凭据）。
DO $seed$
BEGIN
  DELETE FROM sessions;
  DELETE FROM remarks;
  DELETE FROM friend_req;
  DELETE FROM blocks;
  DELETE FROM friends;
  DELETE FROM msgs;
  DELETE FROM conv_mem;
  DELETE FROM conv_user;
  DELETE FROM convs;
  DELETE FROM users;

  INSERT INTO users (id, auth_uid, username, email, avatar, bio, created_at) VALUES
    (1, 'auth_uid_amani',  'amani',  'amani@example.com',  '', '爱爬山',     '2026-12-01 09:00:00+08'),
    (2, 'auth_uid_botree', 'botree', 'botree@example.com', '', '周末在山上', '2026-12-01 09:05:00+08'),
    (3, 'auth_uid_cactus', 'cactus', 'cactus@example.com', '', '新来的',     '2026-12-01 09:10:00+08');

  INSERT INTO convs (id, kind, title, owner_id, last_seq, updated_at, announcement, bg, mute_all) VALUES
    (1, 'direct', '',          1, 4, '2026-12-05 21:08:00+08', '', '', 0),
    (2, 'group',  '登山小队',  2, 2, '2026-12-05 21:07:00+08', '周六八点集合，别迟到', '', 0);

  INSERT INTO conv_mem (conv_id, user_id, role, joined_at) VALUES
    (1, 1, 'member', '2026-12-01 10:00:00+08'),
    (1, 2, 'member', '2026-12-01 10:00:00+08'),
    (2, 1, 'member', '2026-12-05 20:00:00+08'),
    (2, 2, 'admin',  '2026-12-05 20:00:00+08'),
    (2, 3, 'member', '2026-12-05 20:10:00+08');

  INSERT INTO conv_user (user_id, conv_id, last_read_seq) VALUES
    (1, 1, 2), (2, 1, 3), (1, 2, 1), (2, 2, 2), (3, 2, 0);

  INSERT INTO msgs (id, conv_id, seq, from_id, kind, text, client_id, created_at) VALUES
    (1, 1, 1, 1, 'text', '在吗？',         'cli-1', '2026-12-05 21:00:00+08'),
    (2, 1, 2, 2, 'text', '在',             'cli-2', '2026-12-05 21:01:00+08'),
    (3, 1, 3, 1, 'text', '周末去爬山？',   'cli-3', '2026-12-05 21:04:00+08'),
    (4, 2, 1, 2, 'text', '周六八点集合',   'cli-4', '2026-12-05 21:06:00+08'),
    (5, 2, 2, 1, 'text', '收到',           'cli-5', '2026-12-05 21:07:00+08');

  -- 引用消息：客户端会读 quote_text / quote_who
  UPDATE msgs SET quote_id = 4 WHERE id = 5;

  -- 已撤回：不进 messages，只在 poll 的 recalled 里出现
  INSERT INTO msgs (id, conv_id, seq, from_id, kind, text, client_id, recalled_at, created_at) VALUES
    (6, 1, 4, 2, 'text', '发错了', 'cli-6', '2026-12-05 21:09:00+08', '2026-12-05 21:08:00+08');

  INSERT INTO friends (user_id, friend_id, created_at) VALUES
    (1, 2, '2026-12-02 10:00:00+08'),
    (2, 1, '2026-12-02 10:00:00+08');

  INSERT INTO remarks (user_id, target_id, name) VALUES (1, 2, '老李');

  INSERT INTO friend_req (id, from_id, to_id, note, status, created_at) VALUES
    (1, 3, 1, '我是仙人掌', 'pending', '2026-12-05 19:00:00+08');

  -- cactus 被 amani 拉黑：用来验证「被拉黑的人的消息不出现」
  INSERT INTO blocks (user_id, blocked_id, created_at) VALUES (1, 3, '2026-12-05 19:30:00+08');

  INSERT INTO sessions (token, user_id) VALUES
    ('tok_amani', 1), ('tok_botree', 2), ('tok_cactus', 3);

  PERFORM setval(pg_get_serial_sequence('users', 'id')::regclass, (SELECT max(id) FROM users));
  PERFORM setval(pg_get_serial_sequence('convs', 'id')::regclass, (SELECT max(id) FROM convs));
  PERFORM setval(pg_get_serial_sequence('msgs', 'id')::regclass, (SELECT max(id) FROM msgs));
  PERFORM setval(pg_get_serial_sequence('friend_req', 'id')::regclass, (SELECT max(id) FROM friend_req));
END
$seed$;
