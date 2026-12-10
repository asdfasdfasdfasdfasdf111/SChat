<?php
/**
 * SChat 聊天后端：会话 / 群 / 消息。
 * 复用 config.php 的 PDO、session 与 json_out；不改动论坛现有接口。
 *
 *   GET  ?action=ping                  匿名自检（不需要登录，用来确认文件换成了这一份）
 *   GET  ?action=chats                 我的会话列表（含成员与对端用户名）
 *   GET  ?action=users[&q=]             可聊天用户目录
 *   GET  ?action=sync&since=<id>       增量消息
 *   POST ?action=send                  {conv_id, kind, text, file_path, file_name, file_size}
 *   POST ?action=start                 {user_id}  一对一会话（无则新建）
 *   POST ?action=group                 {title, members:"2,3"}  群聊
 *
 * 这一版故意长得很普通：不建表、不收上传、不直接读写文件，结构上和 auth.php 同构。
 *   - 表结构用 backend/chat_schema.sql 在 phpMyAdmin 里导入一次；
 *   - 附件上传走 api.php?r=upload-attachment（那里有扩展名白名单）；
 *   - 附件下载走 backend/uploads/attachments/ 下的静态路径。
 */
require_once __DIR__ . '/config.php';
header('Content-Type: application/json; charset=utf-8');

$action = $_GET['action'] ?? '';

// 匿名自检：部署后第一件事就是打开这个地址，看见 build 才知道换的是这一份。
if ($action === 'ping') {
    json_out(['ok' => true, 'build' => 'chat-2026-10-21', 'php' => PHP_VERSION]);
}

$pdo = db();
if (!$pdo) { json_out(['error' => '数据库不可用'], 500); }

$method = $_SERVER['REQUEST_METHOD'] ?? 'GET';
$uid = require_login();

function chat_member(PDO $pdo, int $uid, int $conv): bool {
    $st = $pdo->prepare('SELECT 1 FROM chat_members WHERE conv_id = ? AND user_id = ?');
    $st->execute([$conv, $uid]);
    return (bool) $st->fetchColumn();
}

if ($action === 'chats') {
    $st = $pdo->prepare(
        "SELECT c.id, c.kind, c.title, c.owner_id, c.updated_at,
            (SELECT m.text FROM chat_messages m WHERE m.conv_id = c.id AND m.deleted = 0 ORDER BY m.id DESC LIMIT 1) AS last_text,
            (SELECT m.kind FROM chat_messages m WHERE m.conv_id = c.id AND m.deleted = 0 ORDER BY m.id DESC LIMIT 1) AS last_kind,
            (SELECT m.created_at FROM chat_messages m WHERE m.conv_id = c.id ORDER BY m.id DESC LIMIT 1) AS last_at
         FROM chat_conversations c
         JOIN chat_members mm ON mm.conv_id = c.id AND mm.user_id = ?
         ORDER BY c.updated_at DESC LIMIT 200"
    );
    $st->execute([$uid]);
    $rows = $st->fetchAll(PDO::FETCH_ASSOC);

    // 成员与对端用户名：客户端靠它们画出头像、标题、成员数。
    // 一次查询覆盖全部会话，避免 N+1。
    $members = [];
    $ids = array_map(fn($r) => (int) $r['id'], $rows);
    if ($ids) {
        $in = implode(',', array_fill(0, count($ids), '?'));
        $ms = $pdo->prepare(
            "SELECT cm.conv_id, cm.user_id, u.username, u.avatar
             FROM chat_members cm
             LEFT JOIN users u ON u.id = cm.user_id
             WHERE cm.conv_id IN ($in)
             ORDER BY cm.joined_at ASC, cm.user_id ASC"
        );
        $ms->execute($ids);
        foreach ($ms->fetchAll(PDO::FETCH_ASSOC) as $m) {
            $members[(int) $m['conv_id']][] = [
                'id' => (int) $m['user_id'],
                'username' => (string) ($m['username'] ?? ''),
                'avatar' => (string) ($m['avatar'] ?? ''),
            ];
        }
    }

    $out = [];
    foreach ($rows as $r) {
        $list = $members[(int) $r['id']] ?? [];
        $peer = [];
        foreach ($list as $m) {
            if ($m['id'] !== $uid) { $peer = $m; break; }
        }
        $r['members'] = $list;
        $r['peer_id'] = $peer ? (int) $peer['id'] : 0;
        $r['peer_name'] = $peer ? (string) $peer['username'] : '';
        $r['peer_avatar'] = $peer ? (string) $peer['avatar'] : '';
        $out[] = $r;
    }
    json_out(['chats' => $out]);
}

// 联系人目录：新建直聊和建群都要先挑人，而它们挑的必须是真实用户。
if ($action === 'users') {
    $q = trim((string) ($_GET['q'] ?? ''));
    if ($q !== '') {
        $st = $pdo->prepare(
            'SELECT id, username, avatar FROM users
             WHERE id <> ? AND username LIKE ?
             ORDER BY username ASC LIMIT 100'
        );
        $st->execute([$uid, '%' . $q . '%']);
    } else {
        $st = $pdo->prepare(
            'SELECT id, username, avatar FROM users
             WHERE id <> ?
             ORDER BY username ASC LIMIT 200'
        );
        $st->execute([$uid]);
    }
    json_out(['users' => $st->fetchAll(PDO::FETCH_ASSOC)]);
}

if ($action === 'sync') {
    $since = (int) ($_GET['since'] ?? 0);
    $st = $pdo->prepare(
        "SELECT m.id, m.conv_id, m.user_id, u.username, m.kind, m.text,
                m.file_name, m.file_size, m.file_path, m.created_at
         FROM chat_messages m
         JOIN chat_members mm ON mm.conv_id = m.conv_id AND mm.user_id = ?
         LEFT JOIN users u ON u.id = m.user_id
         WHERE m.id > ? AND m.deleted = 0
         ORDER BY m.id ASC LIMIT 500"
    );
    $st->execute([$uid, $since]);
    json_out(['messages' => $st->fetchAll(PDO::FETCH_ASSOC)]);
}

if ($action === 'send') {
    $d = get_input();
    $conv = (int) ($d['conv_id'] ?? 0);
    if ($conv <= 0 || !chat_member($pdo, $uid, $conv)) json_out(['error' => '会话不存在'], 403);
    $kind = in_array($d['kind'] ?? 'text', ['text', 'photo', 'file', 'voice'], true) ? $d['kind'] : 'text';
    $text = trim((string) ($d['text'] ?? ''));
    $path = trim((string) ($d['file_path'] ?? ''));
    $name = trim((string) ($d['file_name'] ?? ''));
    $size = (int) ($d['file_size'] ?? 0);
    if ($kind === 'text' && $text === '') json_out(['error' => '消息为空'], 400);
    if (in_array($kind, ['photo', 'file'], true) && $path === '') json_out(['error' => '缺少文件'], 400);
    $now = date('Y-m-d H:i:s');
    $st = $pdo->prepare('INSERT INTO chat_messages (conv_id, user_id, kind, text, file_name, file_size, file_path, created_at) VALUES (?,?,?,?,?,?,?,?)');
    $st->execute([$conv, $uid, $kind, $text, $name, $size, $path, $now]);
    // 必须在 UPDATE 之前取：UPDATE 会把 lastInsertId 冲成 0。
    $newId = (int) $pdo->lastInsertId();
    $pdo->prepare('UPDATE chat_conversations SET updated_at = ? WHERE id = ?')->execute([$now, $conv]);
    $me = $pdo->prepare('SELECT username FROM users WHERE id = ?');
    $me->execute([$uid]);
    json_out(['message' => [
        'id' => $newId, 'conv_id' => $conv, 'user_id' => $uid,
        'username' => (string) $me->fetchColumn(),
        'kind' => $kind, 'text' => $text, 'file_name' => $name, 'file_size' => $size,
        'file_path' => $path, 'created_at' => $now,
    ]]);
}

if ($action === 'start') {
    $d = get_input();
    $other = (int) ($d['user_id'] ?? 0);
    if ($other <= 0 || $other === $uid) json_out(['error' => '用户无效'], 400);
    $st = $pdo->prepare(
        "SELECT c.id FROM chat_conversations c
         JOIN chat_members a ON a.conv_id = c.id AND a.user_id = ?
         JOIN chat_members b ON b.conv_id = c.id AND b.user_id = ?
         WHERE c.kind = 'direct' LIMIT 1"
    );
    $st->execute([$uid, $other]);
    $id = (int) $st->fetchColumn();
    if (!$id) {
        $now = date('Y-m-d H:i:s');
        $pdo->prepare("INSERT INTO chat_conversations (kind, title, owner_id, created_at, updated_at) VALUES ('direct','',?,?,?)")
            ->execute([$uid, $now, $now]);
        $id = (int) $pdo->lastInsertId();
        $ins = $pdo->prepare('INSERT INTO chat_members (conv_id, user_id, joined_at) VALUES (?,?,?)');
        $ins->execute([$id, $uid, $now]);
        $ins->execute([$id, $other, $now]);
    }
    json_out(['conv_id' => $id]);
}

if ($action === 'group') {
    $d = get_input();
    $title = trim((string) ($d['title'] ?? ''));
    if ($title === '') json_out(['error' => '群名不能为空'], 400);
    $members = array_filter(array_map('intval', explode(',', (string) ($d['members'] ?? ''))));
    $members = array_values(array_unique(array_diff($members, [$uid])));
    if (!$members) json_out(['error' => '至少一位成员'], 400);
    $now = date('Y-m-d H:i:s');
    $pdo->prepare("INSERT INTO chat_conversations (kind, title, owner_id, created_at, updated_at) VALUES ('group',?,?,?,?)")
        ->execute([mb_substr($title, 0, 64), $uid, $now, $now]);
    $id = (int) $pdo->lastInsertId();
    $ins = $pdo->prepare('INSERT INTO chat_members (conv_id, user_id, joined_at) VALUES (?,?,?)');
    $ins->execute([$id, $uid, $now]);
    foreach ($members as $m) $ins->execute([$id, $m, $now]);
    $pdo->prepare('INSERT INTO chat_messages (conv_id, user_id, kind, text, created_at) VALUES (?,?,?,?,?)')
        ->execute([$id, $uid, 'system', '群聊已创建', $now]);
    json_out(['conv_id' => $id]);
}

json_out(['error' => '未知操作'], 404);
