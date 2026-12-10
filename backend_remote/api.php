<?php
/**
 * Askboard API v2 —— 单文件纯 PHP REST 接口
 * 适配 InfinityFree 免费套餐（PHP 8.3 + MySQL 8.0）
 * 全部使用预处理语句，天然防 SQL 注入。
 *
 * 路由（PATH_INFO / ?r= 回退）：
 *   GET  boards                     版块列表
 *   GET  posts                      帖子列表  ?board=slug&q=&sort=new|top&page=1
 *   GET  posts/{id}                 帖子详情 + 评论
 *   POST posts                      发帖（需登录）  body: {board,title,body,tags}
 *   POST comments                   评论（需登录）  body: {post_id,body,parent_id?}
 *   GET  search?q=关键词            搜索帖子
 *   GET  notifications              通知列表（需登录）
 *   POST notifications/read         标记已读（需登录）
 *   POST notifications/read-all     全部已读（需登录）
 *   POST vote                       投票  body: {type,id,dir}
 *   POST board-requests             提交版块申请（需登录）
 *   GET  board-requests             版块申请列表（管理员）
 *   POST board-approve              批准版块（管理员）
 *   POST board-reject               驳回版块（管理员）body: {id,reason}
 *   GET  admin-users                用户列表（管理员）
 *   POST admin-role                 修改用户角色（管理员）
 *   GET  user?id=N                  用户公开主页
 *   GET  user-posts?id=N            用户帖子列表
 *   GET  storage-quota              存储用量
 *   POST upload-attachment          附件上传（需登录）
 */

require_once __DIR__ . '/config.php';

if (session_status() === PHP_SESSION_NONE) {
    session_start();
}

// CORS
header('Access-Control-Allow-Origin: ' . CORS_ORIGIN);
header('Access-Control-Allow-Credentials: true');
header('Access-Control-Allow-Methods: GET, POST, PUT, DELETE, OPTIONS');
header('Access-Control-Allow-Headers: Content-Type');
if ($_SERVER['REQUEST_METHOD'] === 'OPTIONS') {
    exit;
}
header('Content-Type: application/json; charset=utf-8');

// 任何未捕获异常都回 JSON 500，而不是 PHP 的 HTML 致命错误页
// （前端 r.json() 遇到 HTML 只会报「请求失败」，语义全丢）
set_exception_handler(function (Throwable $e) {
    error_log('[api] ' . $e->getMessage() . ' @ ' . $e->getFile() . ':' . $e->getLine());
    json_out(['error' => '服务器内部错误，请稍后重试'], 500);
});

$method   = $_SERVER['REQUEST_METHOD'];
$path     = trim($_SERVER['PATH_INFO'] ?? '', '/');
if ($path === '' && isset($_GET['r'])) {
    $path = trim($_GET['r'], '/');
}
$segments = $path !== '' ? explode('/', $path) : [];
$resource = $segments[0] ?? '';
$id       = isset($segments[1]) ? (int) $segments[1] : null;

// ---------- 连接数据库 ----------
try {
    $pdo = db();
} catch (Throwable $e) {
    error_log('[api] db connect failed: ' . $e->getMessage());
    json_out(['error' => '数据库连不上'], 500);
}

// 确保附件上传目录存在
$attDir = __DIR__ . '/uploads/attachments';
if (!is_dir($attDir)) {
    @mkdir($attDir, 0755, true);
}

// ============================================================
// 公共函数
// ============================================================

/** 当前用户是否为管理员 */
function is_admin(PDO $pdo): bool {
    // 同一请求内最多被调十几次；DB 在另一台主机上，每次查询都是一个网络往返
    static $cached = null;
    if ($cached !== null) return $cached;
    $result = false;
    if (is_founder_session()) {
        $result = true;
    } elseif (!empty($_SESSION['user_id'])) {
        $s = $pdo->prepare("SELECT role FROM users WHERE id = ?");
        $s->execute([$_SESSION['user_id']]);
        $u = $s->fetch();
        $result = ($u && $u['role'] === 'admin');
    }
    return $cached = $result;
}

/** 目标 id 是否为创建者在 users 表里的真实行（ensure_post_author 懒建，email = FOUNDER_EMAIL） */
function is_founder_row(PDO $pdo, int $target): bool {
    if ($target <= 0) return false;
    $s = $pdo->prepare("SELECT email FROM users WHERE id = ?");
    $s->execute([$target]);
    return $s->fetchColumn() === FOUNDER_EMAIL;
}

/** 写入通知 */
function add_notification(PDO $pdo, int $userId, string $type, string $title, string $body = '', string $link = '', ?int $fromUser = null): void {
    $ins = $pdo->prepare("INSERT INTO notifications (user_id, type, title, body, link, from_user) VALUES (?, ?, ?, ?, ?, ?)");
    $ins->execute([$userId, $type, $title, $body, $link, $fromUser]);
}

/** 获取当前用户 ID（创建者返回 0） */
function current_uid(): int {
    if (is_founder_session()) return 0;
    return (int) ($_SESSION['user_id'] ?? 0);
}

// 帖子列表/详情共用的 SELECT 片段
// created_at 用 UNIX_TIMESTAMP 转成 UTC 时间戳，前端直接用 new Date(ts*1000) 避免时区偏移
// is_founder: 通过 email 匹配判断是否为论坛创建者
const POST_SELECT = "
    SELECT p.id, p.title, p.body, p.tags, p.votes, p.comment_count,
           UNIX_TIMESTAMP(p.created_at) AS created_at, p.user_id, p.attachment,
           b.name AS board_name, b.slug AS board_slug, u.username AS author, u.avatar AS author_avatar, u.role AS author_role,
           (u.email = ?) AS is_founder
    FROM posts p
    JOIN boards b ON b.id = p.board_id
    JOIN users  u ON u.id = p.user_id";

// 仅管理员可见的版块
const ADMIN_ONLY_BOARDS = ['setadmin', 'approve-board', 'notice'];

// ============================================================
// 路由分发
// ============================================================

// ---- 版块列表 ----
if ($resource === 'boards' && $method === 'GET') {
    $admin = is_admin($pdo);
    $sql = "SELECT id, slug, name, description, icon, sort_order FROM boards";
    if (!$admin) {
        $ph = str_repeat('?,', count(ADMIN_ONLY_BOARDS) - 1) . '?';
        $sql .= " WHERE slug NOT IN ($ph)";
    }
    $sql .= " ORDER BY sort_order";
    $stmt = $pdo->prepare($sql);
    $stmt->execute($admin ? [] : ADMIN_ONLY_BOARDS);
    json_out(['data' => $stmt->fetchAll()]);
}

// ---- 帖子 ----
elseif ($resource === 'posts') {
    // 详情
    if ($id !== null && $method === 'GET') {
        $stmt = $pdo->prepare(POST_SELECT . " WHERE p.id = ?");
        $stmt->execute([FOUNDER_EMAIL, $id]);
        $post = $stmt->fetch();
        if (!$post) json_out(['error' => '帖子不存在'], 404);
        $c = $pdo->prepare("
            SELECT c.id, c.body, c.votes, UNIX_TIMESTAMP(c.created_at) AS created_at, c.user_id, c.parent_id,
                   u.username AS author, u.avatar AS author_avatar, u.role AS author_role,
                   (u.email = ?) AS is_founder
            FROM comments c JOIN users u ON u.id = c.user_id
            WHERE c.post_id = ? ORDER BY c.created_at ASC LIMIT 300");
        $c->execute([FOUNDER_EMAIL, $id]);
        $post['comments'] = $c->fetchAll();
        json_out($post);
    }
    // 列表
    elseif ($id === null && $method === 'GET') {
        $board = $_GET['board'] ?? '';
        $q     = trim($_GET['q'] ?? '');
        $sort  = $_GET['sort'] ?? 'new';
        $page  = max(1, (int) ($_GET['page'] ?? 1));
        $where  = [];
        $params = [];
        if ($board !== '' && $board !== 'all') {
            $where[] = 'b.slug = ?';
            $params[] = $board;
        }
        if ($q !== '') {
            $where[] = '(p.title LIKE ? OR p.body LIKE ?)';
            $params[] = "%$q%";
            $params[] = "%$q%";
        }
        $wsql = $where ? ('WHERE ' . implode(' AND ', $where)) : '';
        $order = ($sort === 'top') ? 'ORDER BY p.votes DESC, p.created_at DESC' : 'ORDER BY p.created_at DESC';
        $pageSize = 20;
        $offset   = ($page - 1) * $pageSize;
        $cnt = $pdo->prepare("SELECT COUNT(*) FROM posts p JOIN boards b ON b.id = p.board_id $wsql");
        $cnt->execute($params);
        $total = (int) $cnt->fetchColumn();
        $sql = POST_SELECT . " $wsql $order LIMIT ? OFFSET ?";
        $stmt = $pdo->prepare($sql);
        $i = 1;
        $stmt->bindValue($i++, FOUNDER_EMAIL);
        foreach ($params as $p) $stmt->bindValue($i++, $p);
        $stmt->bindValue($i++, $pageSize, PDO::PARAM_INT);
        $stmt->bindValue($i++, $offset, PDO::PARAM_INT);
        $stmt->execute();
        json_out(['data' => $stmt->fetchAll(), 'page' => $page, 'pageSize' => $pageSize, 'total' => $total]);
    }
    // 发帖
    elseif ($id === null && $method === 'POST') {
        $uid = require_login();
        $uid = ensure_post_author($pdo, $uid);
        $d   = get_input();
        $title = trim($d['title'] ?? '');
        $body  = trim($d['body'] ?? '');
        $slug  = trim($d['board'] ?? 'all');
        $tags  = trim($d['tags'] ?? '');
        $attachment = trim($d['attachment'] ?? '');
        if ($title === '' || $body === '') json_out(['error' => '标题和正文不能为空'], 400);
        $b = $pdo->prepare("SELECT id FROM boards WHERE slug = ?");
        $b->execute([$slug === '' ? 'all' : $slug]);
        $board = $b->fetch();
        if (!$board) json_out(['error' => '版块不存在'], 404);
        if (in_array($slug, ADMIN_ONLY_BOARDS, true) && !is_admin($pdo)) {
            json_out(['error' => '该版块仅管理员可发布'], 403);
        }
        if ($attachment !== '' && !preg_match('#^backend/uploads/attachments/[A-Za-z0-9._-]+$#', $attachment)) {
            $attachment = '';
        }
        $ins = $pdo->prepare("INSERT INTO posts (board_id, user_id, title, body, tags, attachment) VALUES (?, ?, ?, ?, ?, ?)");
        $ins->execute([$board['id'], $uid, $title, $body, $tags, $attachment ?: null]);
        json_out(['id' => $pdo->lastInsertId(), 'ok' => true], 201);
    }
    // 编辑帖子（管理员或作者）
    elseif ($id !== null && $method === 'PUT') {
        $uid = require_login();
        $d = get_input();
        $title = trim($d['title'] ?? '');
        $body = trim($d['body'] ?? '');
        $tags = trim($d['tags'] ?? '');
        $chk = $pdo->prepare("SELECT user_id FROM posts WHERE id = ?");
        $chk->execute([$id]);
        $post = $chk->fetch();
        if (!$post) json_out(['error' => '帖子不存在'], 404);
        if ((int)$post['user_id'] !== $uid && !is_admin($pdo)) json_out(['error' => '无权编辑'], 403);
        $sets = []; $params = [];
        if ($title !== '') { $sets[] = 'title = ?'; $params[] = $title; }
        if ($body !== '') { $sets[] = 'body = ?'; $params[] = $body; }
        if ($tags !== '') { $sets[] = 'tags = ?'; $params[] = $tags; }
        if (empty($sets)) json_out(['error' => '无更新内容'], 400);
        $params[] = $id;
        $pdo->prepare("UPDATE posts SET " . implode(', ', $sets) . " WHERE id = ?")->execute($params);
        json_out(['ok' => true]);
    }
    // 删除帖子（管理员或作者）
    elseif ($id !== null && $method === 'DELETE') {
        $uid = require_login();
        $chk = $pdo->prepare("SELECT user_id FROM posts WHERE id = ?");
        $chk->execute([$id]);
        $post = $chk->fetch();
        if (!$post) json_out(['error' => '帖子不存在'], 404);
        if ((int)$post['user_id'] !== $uid && !is_admin($pdo)) json_out(['error' => '无权删除'], 403);
        $pdo->prepare("DELETE FROM comments WHERE post_id = ?")->execute([$id]);
        $pdo->prepare("DELETE FROM posts WHERE id = ?")->execute([$id]);
        json_out(['ok' => true]);
    }
    else {
        json_out(['error' => '方法不被允许'], 405);
    }
}

// ---- 评论 ----
elseif ($resource === 'comments' && $method === 'POST') {
    $uid = require_login();
    $uid = ensure_post_author($pdo, $uid);
    $d   = get_input();
    $postId   = (int) ($d['post_id'] ?? 0);
    $body     = trim($d['body'] ?? '');
    $parentId = isset($d['parent_id']) ? (int) $d['parent_id'] : null;
    if ($postId <= 0 || $body === '') json_out(['error' => '参数不正确'], 400);
    $chk = $pdo->prepare("SELECT id, user_id, title FROM posts WHERE id = ?");
    $chk->execute([$postId]);
    $post = $chk->fetch();
    if (!$post) json_out(['error' => '帖子不存在'], 404);
    if ($parentId && $parentId > 0) {
        $pc = $pdo->prepare("SELECT id FROM comments WHERE id = ? AND post_id = ?");
        $pc->execute([$parentId, $postId]);
        if (!$pc->fetch()) $parentId = null;
    } else {
        $parentId = null;
    }
    $ins = $pdo->prepare("INSERT INTO comments (post_id, user_id, body, parent_id) VALUES (?, ?, ?, ?)");
    $ins->execute([$postId, $uid, $body, $parentId]);
    $pdo->prepare("UPDATE posts SET comment_count = comment_count + 1 WHERE id = ?")->execute([$postId]);
    // 通知：评论了谁的帖子
    $postOwnerId = (int) $post['user_id'];
    if ($postOwnerId > 0 && $postOwnerId !== $uid) {
        $fromUser = $pdo->prepare("SELECT username FROM users WHERE id = ?");
        $fromUser->execute([$uid]);
        $fname = $fromUser->fetchColumn() ?: '某用户';
        add_notification($pdo, $postOwnerId, 'comment',
            $fname . ' 评论了你的帖子「' . $post['title'] . '」',
            mb_substr($body, 0, 100),
            'thread.html?id=' . $postId,
            $uid
        );
    }
    json_out(['id' => $pdo->lastInsertId(), 'ok' => true], 201);
}

// ---- 编辑评论（管理员或作者） ----
elseif ($resource === 'comments' && $id !== null && $method === 'PUT') {
    $uid = require_login();
    $d = get_input();
    $body = trim($d['body'] ?? '');
    if ($body === '') json_out(['error' => '内容不能为空'], 400);
    $chk = $pdo->prepare("SELECT user_id FROM comments WHERE id = ?");
    $chk->execute([$id]);
    $row = $chk->fetch();
    if (!$row) json_out(['error' => '评论不存在'], 404);
    if ((int)$row['user_id'] !== $uid && !is_admin($pdo)) json_out(['error' => '无权编辑'], 403);
    $pdo->prepare("UPDATE comments SET body = ? WHERE id = ?")->execute([$body, $id]);
    json_out(['ok' => true]);
}

// ---- 删除评论（管理员或作者） ----
elseif ($resource === 'comments' && $id !== null && $method === 'DELETE') {
    $uid = require_login();
    $chk = $pdo->prepare("SELECT user_id, post_id FROM comments WHERE id = ?");
    $chk->execute([$id]);
    $row = $chk->fetch();
    if (!$row) json_out(['error' => '评论不存在'], 404);
    if ((int)$row['user_id'] !== $uid && !is_admin($pdo)) json_out(['error' => '无权删除'], 403);
    $pdo->prepare("DELETE FROM comments WHERE id = ?")->execute([$id]);
    $pdo->prepare("UPDATE posts SET comment_count = GREATEST(comment_count - 1, 0) WHERE id = ?")->execute([$row['post_id']]);
    json_out(['ok' => true]);
}

// ---- 通知列表 ----
elseif ($resource === 'notifications' && $method === 'GET') {
    // require_login()：匿名 → 401；创建者 → 0。
    $uid = require_login();
    // ⚠️ 创建者是虚拟账号（uid=0，不在 users 表），这里必须映射到它的真实行，
    // 否则会走"查全站"分支 —— 结果馆主的通知栏里混进**所有人**的通知
    // （用户 2026-10-11 报告：我这个版主会收到所有人的通知）。
    if ($uid === 0) $uid = ensure_post_author($pdo, 0);
    $stmt = $pdo->prepare("SELECT *, UNIX_TIMESTAMP(created_at) AS created_at FROM notifications WHERE user_id = ? ORDER BY created_at DESC LIMIT 50");
    $stmt->execute([$uid]);
    $rows = $stmt->fetchAll();
    $unread = 0;
    foreach ($rows as $r) {
        if (!$r['is_read']) $unread++;
    }
    json_out(['unread' => $unread, 'items' => $rows]);
}

// ---- 标记所有通知已读 ----
// 必须排在 notifications/{id} 之前：$resource 只取第一段，'read-all' 会被
// (int)'read-all' === 0 的 {id} 分支抢先命中，导致「全部已读」永远标不上。
elseif ($resource === 'notifications' && $method === 'POST' && ($segments[1] ?? '') === 'read-all') {
    $uid = require_login();
    if ($uid === 0) $uid = ensure_post_author($pdo, 0);   // 原来是 UPDATE 全表 → 把所有人的通知都标已读
    $pdo->prepare("UPDATE notifications SET is_read = 1 WHERE user_id = ?")->execute([$uid]);
    json_out(['ok' => true]);
}

// ---- 标记单条通知已读 ----
elseif ($resource === 'notifications' && $method === 'POST' && $id !== null && $id > 0) {
    $uid = require_login();
    if ($uid === 0) $uid = ensure_post_author($pdo, 0);   // 创建者 → 真实行，禁止无归属地改别人的
    $pdo->prepare("UPDATE notifications SET is_read = 1 WHERE id = ? AND user_id = ?")->execute([$id, $uid]);
    json_out(['ok' => true]);
}

// ---- 存储用量 ----
elseif ($resource === 'storage-quota' && $method === 'GET') {
    $used = 0;
    $count = 0;
    if (is_dir($attDir)) {
        foreach (new RecursiveIteratorIterator(new RecursiveDirectoryIterator($attDir, FilesystemIterator::SKIP_DOTS)) as $f) {
            $used += $f->getSize();
            $count++;
        }
    }
    json_out(['used' => $used, 'max' => (int) (4.9 * 1024 * 1024 * 1024), 'count' => $count]);
}

// ---- 投票 ----
elseif ($resource === 'vote' && $method === 'POST') {
    // 创建者 uid=0 不是合法外键，必须映射到 users 表里的真实行，
    // 否则 INSERT votes(user_id=0) 触发外键约束 → 500（馆主点赞直接不可用）
    $uid = ensure_post_author($pdo, require_login());
    $d = get_input();
    $type = $d['type'] ?? '';
    $targetId = (int) ($d['id'] ?? 0);
    $dir = (int) ($d['dir'] ?? 1);
    if ($type !== 'post' && $type !== 'comment') json_out(['error' => '类型不正确'], 400);
    if ($dir !== 1 && $dir !== -1) json_out(['error' => '投票方向不正确'], 400);
    if ($targetId <= 0) json_out(['error' => '参数不正确'], 400);
    $table = $type === 'post' ? 'posts' : 'comments';
    $chk = $pdo->prepare("SELECT id, user_id FROM $table WHERE id = ?");
    $chk->execute([$targetId]);
    $target = $chk->fetch();
    if (!$target) json_out(['error' => '目标不存在'], 404);
    // 检查是否已投票
    $existing = $pdo->prepare("SELECT id, dir FROM votes WHERE user_id = ? AND target_type = ? AND target_id = ?");
    $existing->execute([$uid, $type, $targetId]);
    $vote = $existing->fetch();
    if ($vote) {
        if ($vote['dir'] == $dir) {
            // 取消投票
            $pdo->prepare("DELETE FROM votes WHERE id = ?")->execute([$vote['id']]);
            $delta = $dir > 0 ? -1 : 1;
        } else {
            // 改票
            $pdo->prepare("UPDATE votes SET dir = ? WHERE id = ?")->execute([$dir, $vote['id']]);
            $delta = $dir > 0 ? 2 : -2;
        }
    } else {
        $pdo->prepare("INSERT INTO votes (user_id, target_type, target_id, dir) VALUES (?, ?, ?, ?)")
            ->execute([$uid, $type, $targetId, $dir]);
        $delta = $dir > 0 ? 1 : -1;
        // 通知：点赞
        if ($dir > 0 && (int)$target['user_id'] > 0 && (int)$target['user_id'] !== $uid) {
            $fromUser = $pdo->prepare("SELECT username FROM users WHERE id = ?");
            $fromUser->execute([$uid]);
            $fname = $fromUser->fetchColumn() ?: '某用户';
            add_notification($pdo, (int)$target['user_id'], 'vote',
                $fname . ' 赞了你的' . ($type === 'post' ? '帖子' : '评论'),
                '', ($type === 'post' ? 'thread.html?id=' . $targetId : ''), $uid);
        }
    }
    $pdo->prepare("UPDATE $table SET votes = votes + ? WHERE id = ?")->execute([$delta, $targetId]);
    $s = $pdo->prepare("SELECT votes FROM $table WHERE id = ?");
    $s->execute([$targetId]);
    json_out(['votes' => (int) $s->fetchColumn()]);
}

// ---- 搜索 ----
elseif ($resource === 'search' && $method === 'GET') {
    $q = trim($_GET['q'] ?? '');
    if ($q === '') json_out(['data' => []]);
    $stmt = $pdo->prepare(POST_SELECT . " WHERE p.title LIKE ? OR p.body LIKE ? ORDER BY p.created_at DESC LIMIT 30");
    $stmt->execute([FOUNDER_EMAIL, "%$q%", "%$q%"]);
    json_out(['data' => $stmt->fetchAll()]);
}

// ---- 用户公开主页 ----
elseif ($resource === 'user' && $method === 'GET') {
    $uid = (int) ($_GET['id'] ?? 0);
    if ($uid <= 0) json_out(['error' => '用户 ID 不正确'], 400);
    $s = $pdo->prepare("SELECT id, username, role, avatar, bio, UNIX_TIMESTAMP(created_at) AS created_at FROM users WHERE id = ?");
    $s->execute([$uid]);
    $u = $s->fetch();
    if (!$u) json_out(['error' => '用户不存在'], 404);
    unset($u['email']);
    $cnt = $pdo->prepare("SELECT COUNT(*) FROM posts WHERE user_id = ?");
    $cnt->execute([$uid]);
    $u['post_count'] = (int) $cnt->fetchColumn();
    json_out($u);
}

// ---- 用户帖子列表 ----
elseif ($resource === 'user-posts' && $method === 'GET') {
    $uid = (int) ($_GET['id'] ?? 0);
    if ($uid <= 0) json_out(['error' => '用户 ID 不正确'], 400);
    $stmt = $pdo->prepare(POST_SELECT . " WHERE p.user_id = ? ORDER BY p.created_at DESC LIMIT 20");
    $stmt->execute([FOUNDER_EMAIL, $uid]);
    json_out(['data' => $stmt->fetchAll()]);
}

// ---- 附件上传 ----
elseif ($resource === 'upload-attachment' && $method === 'POST') {
    $uid = require_login();
    $used = 0;
    if (is_dir($attDir)) {
        foreach (new RecursiveIteratorIterator(new RecursiveDirectoryIterator($attDir, FilesystemIterator::SKIP_DOTS)) as $f) {
            $used += $f->getSize();
        }
    }
    $MAX = 4.9 * 1024 * 1024 * 1024;
    if ($used > $MAX) json_out(['error' => '服务器已满，请使用网盘链接分享文件'], 507);
    if (empty($_FILES['file']) || $_FILES['file']['error'] !== UPLOAD_ERR_OK) json_out(['error' => '未收到文件'], 400);
    $f = $_FILES['file'];
    if ($f['size'] > 10 * 1024 * 1024) json_out(['error' => '附件不能超过 10MB'], 400);
    if ($used + $f['size'] > $MAX) json_out(['error' => '服务器已满，请使用网盘链接分享文件'], 507);
    // 扩展名白名单：附件目录在 web 根内，绝不能落 .php/.phtml/.svg 这类
    // 会被宿主执行或可执行脚本的类型（那是直接 RCE / 存储型 XSS）
    $ext = strtolower(preg_replace('/[^A-Za-z0-9]/', '', pathinfo($f['name'], PATHINFO_EXTENSION)));
    $ALLOWED_EXT = [
        'jpg','jpeg','png','gif','webp','bmp','pdf','txt','md','csv','json','log',
        'zip','gz','7z','rar','tar','tgz','xz','bz2','mp3','mp4','mov','avi','mkv','webm',
        'apk','exe','dmg','ipa','iso','jar','bin','xap','appx','cab','msi','deb','rpm',
        'doc','docx','xls','xlsx','ppt','pptx'
    ];
    if ($ext !== '' && !in_array($ext, $ALLOWED_EXT, true)) {
        json_out(['error' => '不支持的文件类型 .' . $ext . '（请先打包成 zip 或 gz 再上传）'], 400);
    }
    $base = preg_replace('/[^A-Za-z0-9._-]/', '', pathinfo($f['name'], PATHINFO_FILENAME));
    if ($base === '') $base = 'attachment';
    $fname = 'p' . $uid . '_' . time() . '_' . $base . ($ext ? '.' . $ext : '');
    if (!move_uploaded_file($f['tmp_name'], $attDir . '/' . $fname)) json_out(['error' => '文件保存失败'], 500);
    json_out(['ok' => true, 'path' => 'backend/uploads/attachments/' . $fname, 'name' => $f['name'], 'size' => $f['size'], 'used' => $used + $f['size'], 'max' => $MAX]);
}

// ---- 版块申请（用户提交） ----
elseif ($resource === 'board-requests' && $method === 'POST') {
    $uid = ensure_post_author($pdo, require_login());   // 创建者需真实 users 行，否则外键 500
    $d   = get_input();
    $name = trim($d['name'] ?? '');
    $slug = trim($d['slug'] ?? '');
    $desc = trim($d['description'] ?? '');
    $icon = trim($d['icon'] ?? '💬');
    if ($name === '' || $slug === '') json_out(['error' => '版块名称和标识不能为空'], 400);
    if (!preg_match('/^[a-z0-9-]{2,32}$/', $slug)) json_out(['error' => '标识只能用小写字母、数字和短横线（2-32 位）'], 400);
    $dup = $pdo->prepare("SELECT id FROM boards WHERE slug = ? UNION SELECT id FROM board_requests WHERE slug = ?");
    $dup->execute([$slug, $slug]);
    if ($dup->fetch()) json_out(['error' => '该版块标识已存在或正在审核中'], 409);
    $ins = $pdo->prepare("INSERT INTO board_requests (name, slug, description, icon, user_id, status) VALUES (?, ?, ?, ?, ?, 'pending')");
    $ins->execute([$name, $slug, $desc, $icon, $uid]);
    // 通知所有管理员
    $admins = $pdo->prepare("SELECT id FROM users WHERE role = 'admin'");
    $admins->execute();
    $fromName = $pdo->prepare("SELECT username FROM users WHERE id = ?");
    $fromName->execute([$uid]);
    $fname = $fromName->fetchColumn() ?: '某用户';
    while ($a = $admins->fetch()) {
        add_notification($pdo, (int)$a['id'], 'board_request',
            $fname . ' 申请了新版块「' . $name . '」',
            $desc,
            'admin.html#approve-board',
            $uid
        );
    }
    json_out(['id' => $pdo->lastInsertId(), 'ok' => true, 'message' => '提交成功！待管理员审核'], 201);
}

// ---- 版块申请列表（管理员） ----
elseif ($resource === 'board-requests' && $method === 'GET') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可访问'], 403);
    $status = trim($_GET['status'] ?? 'pending');
    if (!in_array($status, ['pending', 'approved', 'rejected', 'all'], true)) $status = 'pending';
    if ($status === 'all') {
        $stmt = $pdo->query("SELECT r.id, r.name, r.slug, r.description, r.icon, r.user_id, r.status, UNIX_TIMESTAMP(r.created_at) AS created_at, u.username AS requester FROM board_requests r JOIN users u ON u.id = r.user_id ORDER BY r.created_at DESC");
    } else {
        $stmt = $pdo->prepare("SELECT r.id, r.name, r.slug, r.description, r.icon, r.user_id, r.status, UNIX_TIMESTAMP(r.created_at) AS created_at, u.username AS requester FROM board_requests r JOIN users u ON u.id = r.user_id WHERE r.status = ? ORDER BY r.created_at DESC");
        $stmt->execute([$status]);
    }
    json_out(['data' => $stmt->fetchAll()]);
}

// ---- 批准版块 ----
elseif ($resource === 'board-approve' && $method === 'POST') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    $adminUid = ensure_post_author($pdo, current_uid());   // from_user 外键不接受 0
    $d  = get_input();
    $rid = (int) ($d['id'] ?? 0);
    if ($rid <= 0) json_out(['error' => '申请 ID 不正确'], 400);
    $s = $pdo->prepare("SELECT * FROM board_requests WHERE id = ? AND status = 'pending'");
    $s->execute([$rid]);
    $req = $s->fetch();
    if (!$req) json_out(['error' => '申请不存在或已处理'], 404);
    // 检查 slug 冲突
    $dup = $pdo->prepare("SELECT id FROM boards WHERE slug = ?");
    $dup->execute([$req['slug']]);
    if ($dup->fetch()) {
        $pdo->prepare("UPDATE board_requests SET status = 'approved' WHERE id = ?")->execute([$rid]);
        json_out(['ok' => true, 'message' => '该标识已存在对应版块，申请已标记为已批准']);
    }
    $maxOrder = (int) $pdo->query("SELECT COALESCE(MAX(sort_order), 0) + 1 FROM boards")->fetchColumn();
    $pdo->prepare("INSERT INTO boards (slug, name, description, icon, sort_order) VALUES (?, ?, ?, ?, ?)")
        ->execute([$req['slug'], $req['name'], $req['description'], $req['icon'], $maxOrder]);
    $pdo->prepare("UPDATE board_requests SET status = 'approved' WHERE id = ?")->execute([$rid]);
    // 通知申请者
    if ((int)$req['user_id'] > 0) {
        add_notification($pdo, (int)$req['user_id'], 'board_approved',
            '你申请的版块「' . $req['name'] . '」已批准',
            '版块已创建，快去看看吧！',
            'boards.html',
            $adminUid
        );
    }
    json_out(['ok' => true, 'message' => '已批准并创建版块「' . $req['name'] . '」']);
}

// ---- 驳回版块 ----
elseif ($resource === 'board-reject' && $method === 'POST') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    $adminUid = ensure_post_author($pdo, current_uid());   // from_user 外键不接受 0
    $d  = get_input();
    $rid = (int) ($d['id'] ?? 0);
    $reason = trim($d['reason'] ?? '');
    if ($rid <= 0) json_out(['error' => '申请 ID 不正确'], 400);
    $s = $pdo->prepare("SELECT id, name, user_id FROM board_requests WHERE id = ? AND status = 'pending'");
    $s->execute([$rid]);
    $req = $s->fetch();
    if (!$req) json_out(['error' => '申请不存在或已处理'], 404);
    $pdo->prepare("UPDATE board_requests SET status = 'rejected', reject_reason = ? WHERE id = ?")->execute([$reason, $rid]);
    // 通知申请者
    if ((int)$req['user_id'] > 0) {
        add_notification($pdo, (int)$req['user_id'], 'board_rejected',
            '你申请的版块「' . $req['name'] . '」被驳回',
            $reason ?: '未说明理由',
            'admin.html',
            $adminUid
        );
    }
    json_out(['ok' => true, 'message' => '已驳回申请「' . $req['name'] . '」']);
}

// ---- 管理员：用户列表 ----
elseif ($resource === 'admin-users' && $method === 'GET') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可访问'], 403);
    $p = founder_profile();
    $founderRow = ['id' => 0, 'username' => $p['username'], 'email' => FOUNDER_EMAIL, 'role' => 'founder', 'created_at' => ''];
    $stmt = $pdo->prepare("SELECT id, username, email, role, UNIX_TIMESTAMP(created_at) AS created_at FROM users WHERE email <> ? ORDER BY created_at ASC");
    $stmt->execute([FOUNDER_EMAIL]);
    json_out(['data' => array_merge([$founderRow], $stmt->fetchAll())]);
}

// ---- 管理员：修改用户角色 ----
elseif ($resource === 'admin-role' && $method === 'POST') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    $adminUid = ensure_post_author($pdo, current_uid());   // from_user 外键不接受 0
    $d      = get_input();
    $target = (int) ($d['id'] ?? 0);
    $role   = trim($d['role'] ?? '');
    if ($target < 0) json_out(['error' => '用户 ID 不正确'], 400);
    if ($target === 0) json_out(['error' => '论坛创建者的身份固定在配置里，不可修改'], 400);
    if (is_founder_row($pdo, $target)) json_out(['error' => '不可修改论坛创建者的角色'], 400);
    if (!in_array($role, ['admin', 'member'], true)) json_out(['error' => '角色只能为 admin 或 member'], 400);
    $chk = $pdo->prepare("SELECT id, username FROM users WHERE id = ?");
    $chk->execute([$target]);
    $u = $chk->fetch();
    if (!$u) json_out(['error' => '用户不存在'], 404);
    $pdo->prepare("UPDATE users SET role = ? WHERE id = ?")->execute([$role, $target]);
    // 通知目标用户
    $action = $role === 'admin' ? '设为管理员' : '取消管理员';
    add_notification($pdo, $target, $role === 'admin' ? 'admin_set' : 'admin_unset',
        '你已被' . $action,
        '',
        '',
        $adminUid
    );
    json_out(['ok' => true, 'username' => $u['username'], 'role' => $role]);
}

// ---- 管理员：禁言用户 ----
elseif ($resource === 'user-ban' && $method === 'POST') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    $d = get_input();
    $target = (int) ($d['id'] ?? 0);
    if ($target <= 0) json_out(['error' => '不可禁言创建者'], 400);
    if (is_founder_row($pdo, $target)) json_out(['error' => '不可禁言论坛创建者'], 400);
    $pdo->prepare("UPDATE users SET banned = 1 WHERE id = ?")->execute([$target]);
    json_out(['ok' => true]);
}

// ---- 管理员：解禁用户 ----
elseif ($resource === 'user-unban' && $method === 'POST') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    $d = get_input();
    $target = (int) ($d['id'] ?? 0);
    if ($target <= 0) json_out(['error' => '用户 ID 不正确'], 400);
    if (is_founder_row($pdo, $target)) json_out(['error' => '不可操作论坛创建者'], 400);
    $pdo->prepare("UPDATE users SET banned = 0 WHERE id = ?")->execute([$target]);
    json_out(['ok' => true]);
}

// ---- 管理员：注销用户 ----
elseif ($resource === 'user-delete' && $method === 'POST') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    $d = get_input();
    $target = (int) ($d['id'] ?? 0);
    if ($target <= 0) json_out(['error' => '不可删除创建者'], 400);
    if (is_founder_row($pdo, $target)) json_out(['error' => '不可删除论坛创建者'], 400);
    $pdo->prepare("DELETE FROM comments WHERE user_id = ?")->execute([$target]);
    $pdo->prepare("DELETE FROM posts WHERE user_id = ?")->execute([$target]);
    $pdo->prepare("DELETE FROM users WHERE id = ?")->execute([$target]);
    json_out(['ok' => true]);
}

// ---- Logo 历史（仅管理员） ----
elseif ($resource === 'forum-logos' && $method === 'GET') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    $fs  = forum_settings();
    $cur = preg_replace('/\?.*$/', '', (string) ($fs['logo'] ?? ''));
    $his = array_values($fs['logo_history'] ?? []);
    if ($cur !== '' && !in_array($cur, $his, true)) array_unshift($his, $cur);   // 当前这张也列出来
    json_out(['data' => ['current' => $fs['logo'], 'history' => $his]]);
}

// ---- 全服通知：群发（仅管理员） ----
elseif ($resource === 'broadcast' && $method === 'POST') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    $d     = get_input();
    $title = trim((string) ($d['title'] ?? ''));
    $body  = trim((string) ($d['body'] ?? ''));
    $link  = trim((string) ($d['link'] ?? ''));
    // dry=1：只算收件人数，不写入（页面上先让管理员确认"将发给 N 人"）
    if (!empty($d['dry'])) {
        ensure_post_author($pdo, 0);
        $n = (int) $pdo->query("SELECT COUNT(*) FROM users")->fetchColumn();
        json_out(['ok' => true, 'dry' => true, 'count' => $n]);
    }
    // probe=1：在事务里跑**真实的 INSERT** 再回滚 —— 用于验证 SQL 正确性而不给全服推消息
    if (!empty($d['probe'])) {
        ensure_post_author($pdo, 0);
        $pdo->beginTransaction();
        $ins = $pdo->prepare("INSERT INTO notifications (user_id, type, title, body, link) SELECT id, 'system', ?, ?, ? FROM users");
        $ins->execute(['probe', '', '']);
        $n = $ins->rowCount();
        $pdo->rollBack();
        json_out(['ok' => true, 'probe' => true, 'count' => $n]);
    }
    if ($title === '') json_out(['error' => '请填写标题'], 400);
    if (mb_strlen($title) > 80) json_out(['error' => '标题最多 80 字'], 400);
    if (mb_strlen($body) > 500) json_out(['error' => '正文最多 500 字'], 400);
    if ($link !== '' && !preg_match('#^[A-Za-z0-9_\-./?=&#]+$#', $link)) json_out(['error' => '链接格式不正确'], 400);
    ensure_post_author($pdo, 0);   // 保证创建者那行也在 users 里，能收到广播
    // type='system'：前端 NOTIF_ICONS 里有对应图标；逐人一行，各人只看自己的
    $ins = $pdo->prepare("INSERT INTO notifications (user_id, type, title, body, link) SELECT id, 'system', ?, ?, ? FROM users");
    $ins->execute([$title, $body, $link]);

    // —— 邮件广播：与注册验证码同一条 sendMail 通道（Brevo），默认开启，nomail=1 可跳过 ——
    // Brevo 免费版 300 封/天，POST /v3/smtp/email 另有每秒限速（超限 429）：
    // 逐封发送、每封间隔 250ms，429 指数退避重试；接近 PHP 执行上限就停，报 partial。
    $mail = ['enabled' => false, 'sent' => 0, 'failed' => 0, 'skipped' => 0, 'partial' => false];
    if (empty($d['nomail'])) {
        require_once __DIR__ . '/mailer.php';
        @set_time_limit(0);
        $mail['enabled'] = true;
        $t0 = microtime(true);
        $fullLink = $link !== '' ? 'https://h-plus.gt.tc/' . ltrim($link, '/') : 'https://h-plus.gt.tc/';
        $mailBody = $title . "\n\n" . $body . "\n"
            . ($link !== '' ? "\n详情：$fullLink\n" : '')
            . "\n——\nH+蜂窝网络基地\nhttps://h-plus.gt.tc/\n（系统邮件，请勿直接回复）";
        $seen = [];
        $rs = $pdo->query("SELECT email FROM users WHERE email <> ''");
        while ($u = $rs->fetch(PDO::FETCH_ASSOC)) {
            if (microtime(true) - $t0 > 40) { $mail['partial'] = true; break; }
            $email = strtolower(trim((string) $u['email']));
            if (!filter_var($email, FILTER_VALIDATE_EMAIL) || substr($email, -15) === '@askboard.local' || isset($seen[$email])) {
                $mail['skipped']++;
                continue;
            }
            $seen[$email] = true;
            $ok = false;
            for ($try = 0; $try < 3; $try++) {
                try {
                    $ok = sendMail($email, '【H+ 全服通知】' . $title, $mailBody);
                    break;
                } catch (\Throwable $e) {
                    if (strpos($e->getMessage(), '429') === false) break;   // 非限速错误不重试
                    sleep(1 + $try);                                        // 限速：退避后重试
                }
            }
            $ok ? $mail['sent']++ : $mail['failed']++;
            usleep(250000);   // ≈4 封/秒，低于 Brevo 每秒限速
        }
    }
    json_out(['ok' => true, 'count' => $ins->rowCount(), 'mail' => $mail]);
}

// ---- 论坛设置：读取（公开，站点品牌要用） ----
elseif ($resource === 'forum-settings' && $method === 'GET') {
    json_out(['data' => forum_settings()]);
}

// ---- 论坛设置：保存名称后缀（仅管理员） ----
elseif ($resource === 'forum-settings' && $method === 'POST') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    $d = get_input();
    if (!array_key_exists('name_suffix', $d) && empty($d['logo'])) json_out(['error' => '没有要保存的内容'], 400);
    $cur = forum_settings();
    // 选择历史里的某张 Logo：必须真在历史里且文件存在，防止任意路径注入
    if (!empty($d['logo'])) {
        $want = preg_replace('/\?.*$/', '', (string) $d['logo']);
        $hist = is_array($cur['logo_history'] ?? null) ? $cur['logo_history'] : [];
        $curPath = preg_replace('/\?.*$/', '', (string) ($cur['logo'] ?? ''));
        if ((!in_array($want, $hist, true) && $want !== $curPath) || !is_file(__DIR__ . '/../' . $want)) {
            json_out(['error' => '该 Logo 不在历史记录里'], 400);
        }
        $cur['logo'] = $want . '?v=' . time();
        if (!array_key_exists('name_suffix', $d)) {
            forum_settings_save($cur);
            json_out(['ok' => true, 'data' => $cur]);
        }
    }
    $v = trim((string) $d['name_suffix']);
    $v = preg_replace('/^[·・.\s]+/u', '', $v);      // 界面上的「·」由前端拼，库里只存后缀
    $cur['name_suffix'] = mb_substr($v, 0, 16);
    if (!forum_settings_save($cur)) json_out(['error' => '保存失败，请检查 backend 目录写权限'], 500);
    json_out(['ok' => true, 'data' => $cur]);
}

// ---- 论坛头像上传（仅管理员，multipart） ----
elseif ($resource === 'forum-logo' && $method === 'POST') {
    if (!is_admin($pdo)) json_out(['error' => '仅管理员可操作'], 403);
    if (empty($_FILES['file']) || !is_array($_FILES['file']) || $_FILES['file']['error'] !== UPLOAD_ERR_OK) {
        json_out(['error' => '未收到图片'], 400);
    }
    $f = $_FILES['file'];
    if ($f['size'] > 4 * 1024 * 1024) json_out(['error' => '图片不能超过 4MB'], 400);
    $info = @getimagesize($f['tmp_name']);
    $allow = [IMAGETYPE_JPEG, IMAGETYPE_PNG, IMAGETYPE_GIF, IMAGETYPE_WEBP];
    if (!$info || !in_array($info[2], $allow, true)) json_out(['error' => '只支持 JPG / PNG / GIF / WebP'], 400);
    $src = null;
    if ($info[2] === IMAGETYPE_JPEG) $src = @imagecreatefromjpeg($f['tmp_name']);
    elseif ($info[2] === IMAGETYPE_PNG) $src = @imagecreatefrompng($f['tmp_name']);
    elseif ($info[2] === IMAGETYPE_GIF) $src = @imagecreatefromgif($f['tmp_name']);
    elseif (function_exists('imagecreatefromwebp')) $src = @imagecreatefromwebp($f['tmp_name']);
    if (!$src) json_out(['error' => '图片解析失败'], 400);
    $dir = __DIR__ . '/uploads/forum';
    if (!is_dir($dir)) @mkdir($dir, 0755, true);
    $side = 256;
    $dst = imagecreatetruecolor($side, $side);
    imagealphablending($dst, false);
    imagesavealpha($dst, true);
    imagefilledrectangle($dst, 0, 0, $side, $side, imagecolorallocatealpha($dst, 0, 0, 0, 127));
    imagealphablending($dst, true);
    $w = imagesx($src); $h = imagesy($src);
    $min = min($w, $h);
    imagecopyresampled($dst, $src, 0, 0, (int)(($w - $min) / 2), (int)(($h - $min) / 2), $side, $side, $min, $min);
    // 压缩策略：256px 之后**不**一律用 PNG（无损，照片类 Logo 会大 5~10 倍）。
    // 采样判断是否真的有透明像素：有 → PNG（保透明）；没有 → JPEG q82，
    // 若仍 > 60KB 再降到 q70。与头像（JPEG q75）、附件（前端 JPEG q0.78）同一思路。
    $hasAlpha = false;
    if (in_array($info[2], [IMAGETYPE_PNG, IMAGETYPE_GIF, IMAGETYPE_WEBP], true)) {
        $sw = imagesx($src); $sh = imagesy($src);
        for ($i = 0; $i < 16 && !$hasAlpha; $i++) {
            for ($j = 0; $j < 16; $j++) {
                $c = imagecolorat($src, (int) ($sw * $i / 16), (int) ($sh * $j / 16));
                if ((($c >> 24) & 0x7F) > 0) { $hasAlpha = true; break; }
            }
        }
    }
    // 文件名带时间戳 → 每张 Logo 都留档，设置页可点历史缩略图切回去
    $stamp = time();
    $base  = $dir . '/logo_' . $stamp;
    if ($hasAlpha) {
        $ok   = imagepng($dst, $base . '.png', 9);
        $file = 'logo_' . $stamp . '.png';
    } else {
        $ok   = imagejpeg($dst, $base . '.jpg', 82);
        $file = 'logo_' . $stamp . '.jpg';
        if ($ok && is_file($base . '.jpg') && filesize($base . '.jpg') > 61440) {
            imagejpeg($dst, $base . '.jpg', 70);
        }
    }
    imagedestroy($src); imagedestroy($dst);
    if (!$ok) json_out(['error' => '保存失败'], 500);
    $rel  = 'backend/uploads/forum/' . $file;
    $cur  = forum_settings();
    $hist = is_array($cur['logo_history'] ?? null) ? $cur['logo_history'] : [];
    array_unshift($hist, $rel);
    $hist = array_values(array_unique($hist));
    while (count($hist) > 8) {                 // 只留最近 8 张，超出删文件（配额有限）
        $drop = array_pop($hist);
        if ($drop !== $rel) @unlink(__DIR__ . '/../' . $drop);
    }
    $cur['logo_history'] = $hist;
    $cur['logo'] = $rel . '?v=' . $stamp;
    forum_settings_save($cur);
    json_out(['ok' => true, 'data' => $cur]);
}

// ---- 兜底 ----
else {
    json_out(['error' => '未知资源'], 404);
}
