<?php
/**
 * Askboard 鉴权接口（纯 PHP 会话，无需 JWT / Composer）
 *   POST /auth.php?action=register   {username,email,password}
 *   POST /auth.php?action=login      {login,password}        // login = 用户名或邮箱
 *   POST /auth.php?action=logout
 *   GET  /auth.php?action=me
 *   POST /auth.php?action=forgot   {email}                 —— 发送找回密码验证码
 *   POST /auth.php?action=reset    {email,code,password}   —— 用验证码重置密码
 *   POST /auth.php?action=profile  {username,bio,avatar}   —— 修改个人资料（需登录）
 *   POST /auth.php?action=avatar   multipart: file         —— 上传头像（自动裁剪压缩 512×512，需登录）
 *
 * 说明：InfinityFree 免费套餐禁用 PHP mail()，找回密码邮件需接第三方 SMTP（见 mailer.php）。
 *      注册即可登录（无邮件验证）。密码用 password_hash() 存储。
 */

require_once __DIR__ . '/config.php';
require_once __DIR__ . '/mailer.php';

if (session_status() === PHP_SESSION_NONE) {
    session_start();
}

header('Access-Control-Allow-Origin: ' . CORS_ORIGIN);
header('Access-Control-Allow-Credentials: true');
header('Access-Control-Allow-Methods: GET, POST, OPTIONS');
header('Access-Control-Allow-Headers: Content-Type');
if ($_SERVER['REQUEST_METHOD'] === 'OPTIONS') {
    exit;
}
header('Content-Type: application/json; charset=utf-8');

$action = $_GET['action'] ?? ($_POST['action'] ?? '');
$method = $_SERVER['REQUEST_METHOD'];

try {
    $pdo = db();
} catch (Throwable $e) {
    json_out(['error' => '数据库连不上'], 500);
}

// 当前用户
if ($action === 'me') {
    // 配置创建者（虚拟账号，不查数据库）
    if (is_founder_session()) {
        $p = founder_profile();
        json_out(['user' => [
            'id' => 0, 'username' => $p['username'], 'email' => FOUNDER_EMAIL,
            'role' => 'admin', 'is_founder' => 1, 'avatar' => $p['avatar'], 'bio' => $p['bio'],
        ]]);
    }
    if (!empty($_SESSION['user_id'])) {
        $u = null;
        try {
            $s = $pdo->prepare("SELECT id, username, email, role, avatar, bio FROM users WHERE id = ?");
            $s->execute([$_SESSION['user_id']]);
            $u = $s->fetch();
        } catch (Throwable $e) {
            // 老库没跑过 bio 列的 ALTER：回退到不含 bio 的查询
            $s = $pdo->prepare("SELECT id, username, email, role, avatar FROM users WHERE id = ?");
            $s->execute([$_SESSION['user_id']]);
            $u = $s->fetch();
            if ($u) {
                $u['bio'] = '';
            }
        }
        if ($u) {
            $u['is_founder'] = 0;
        }
        json_out(['user' => $u]);
    }
    json_out(['user' => null]);
}

// 上传头像（需登录）：multipart 文件，服务端居中裁剪 + 压缩为 512×512 PNG
// 前端已用 canvas 预压缩一次，这里再兜底压一道，保证任何来源的图都不超尺寸。
if ($action === 'avatar' && $method === 'POST') {
    $uid = require_login();
    if (empty($_FILES['file']) || !is_array($_FILES['file']) || $_FILES['file']['error'] !== UPLOAD_ERR_OK) {
        json_out(['error' => '上传失败，请重试'], 400);
    }
    if ($_FILES['file']['size'] > 8 * 1024 * 1024) {
        json_out(['error' => '图片不能超过 8MB'], 400);
    }
    $tmp  = $_FILES['file']['tmp_name'];
    $info = @getimagesize($tmp);
    if (!$info) {
        json_out(['error' => '不是有效的图片文件'], 400);
    }
    $map = [IMAGETYPE_JPEG => 'jpeg', IMAGETYPE_PNG => 'png', IMAGETYPE_GIF => 'gif', IMAGETYPE_WEBP => 'webp'];
    if (!isset($map[$info[2]])) {
        json_out(['error' => '仅支持 JPG / PNG / GIF / WebP 图片'], 400);
    }
    if (!function_exists('imagecreatetruecolor')) {
        json_out(['error' => '服务器不支持图片处理（GD 未启用）'], 500);
    }
    $create = 'imagecreatefrom' . $map[$info[2]];
    $src = @$create($tmp);
    if (!$src) {
        json_out(['error' => '图片读取失败'], 400);
    }
    // 居中裁正方形，再缩放到 512×512（保留 PNG 透明）
    $sw = imagesx($src);
    $sh = imagesy($src);
    $side = min($sw, $sh);
    $sx = intdiv($sw - $side, 2);
    $sy = intdiv($sh - $side, 2);
    $dst = imagecreatetruecolor(512, 512);
    $white = imagecolorallocate($dst, 255, 255, 255);
    imagefill($dst, 0, 0, $white);
    imagecopyresampled($dst, $src, 0, 0, $sx, $sy, 512, 512, $side, $side);
    $dir = __DIR__ . '/uploads/avatars';
    if (!is_dir($dir) && !@mkdir($dir, 0755, true)) {
        json_out(['error' => '服务器无法创建上传目录'], 500);
    }
    $fname = 'u' . $uid . '_' . time() . '.jpg';
    if (!imagejpeg($dst, $dir . '/' . $fname, 75)) {
        json_out(['error' => '图片保存失败'], 500);
    }
    imagedestroy($src);
    imagedestroy($dst);
    if (is_founder_session()) {
        $p = founder_profile();
        if (preg_match('#^backend/uploads/avatars/founder_\d+\.(png|jpg)$#', $p['avatar'])) {
            @unlink(__DIR__ . '/../' . $p['avatar']);
        }
        $rel = 'backend/uploads/avatars/founder_' . time() . '.jpg';
        rename($dir . '/' . $fname, $dir . '/' . basename($rel));
        $p['avatar'] = $rel;
        founder_save_profile($p);
        // ⚠️ 帖子/评论的头像读的是 users 表那行（POST_SELECT 里的 u.avatar），
        // 而创建者是虚拟账号、头像存在 founder.json —— 不同步的话，换完头像
        // 旧帖仍挂着旧图（用户 2026-10-11 报告：「修改完头像，帖子里没有发生变化」）。
        // ensure_post_author() 会把 username/avatar/role 刷进 users 那行，这里立刻调一次。
        ensure_post_author($pdo, 0);
        json_out(['ok' => true, 'avatar' => $rel]);
    }
    $old = $pdo->prepare("SELECT avatar FROM users WHERE id = ?");
    $old->execute([$uid]);
    $prev = (string) $old->fetchColumn();
    if (preg_match('#^backend/uploads/avatars/u' . (int) $uid . '_\d+\.(png|jpg)$#', $prev)) {
        @unlink(__DIR__ . '/../' . $prev);
    }
    $rel = 'backend/uploads/avatars/' . $fname;
    $pdo->prepare('UPDATE users SET avatar = ? WHERE id = ?')->execute([$rel, $uid]);
    json_out(['ok' => true, 'avatar' => $rel]);
}

// 注册：发送邮箱验证码（6 位，10 分钟内有效；注册专用，复用 password_resets 表）
if ($action === 'sendCode' && $method === 'POST') {
    $d     = get_input();
    $email = trim($d['email'] ?? '');
    if (!filter_var($email, FILTER_VALIDATE_EMAIL)) {
        json_out(['error' => '请输入正确的邮箱'], 400);
    }
    // 频率限制：同一邮箱 15 分钟内最多 5 次
    $recent = $pdo->prepare("SELECT COUNT(*) FROM password_resets WHERE email = ? AND created_at > (NOW() - INTERVAL 15 MINUTE)");
    $recent->execute([$email]);
    if ((int) $recent->fetchColumn() >= 5) {
        json_out(['error' => '请求过于频繁，请稍后再试'], 429);
    }
    $code = (string) random_int(100000, 999999);
    $mailOk = false;
    // 来源区分：客户端会在请求头里带 X-Client: schat（Android/WP/网页版都带），
    // 论坛网页不带。两边的验证码邮件不应该长得一样。
    $fromChat = strtolower($_SERVER['HTTP_X_CLIENT'] ?? '') === 'schat'
        || stripos($_SERVER['HTTP_USER_AGENT'] ?? '', 'SChat') !== false;

    if ($fromChat) {
        $mailSubject = 'SChat 验证码';
        $mailBody = "你在 SChat 的验证码是：$code\n"
                  . "10 分钟内有效，请勿转发给他人。\n\n"
                  . "如果不是你本人操作，忽略这封邮件即可。\n\n"
                  . "——\nSChat：H+ 论坛的聊天客户端";
    } else {
        $mailSubject = '注册验证码';
        $mailBody = "你的 H+蜂窝网络基地 注册验证码是：$code\n"
                  . "10 分钟内有效，请勿泄露给他人。\n\n"
                  . "——\n我们为macOS制作了一款轻量化的MC启动器，您可以看看~\n"
                  . "QQ群：818332943\nhttps://h-plus.gt.tc/tp.jpg";
    }

    try {
        $mailOk = sendMail($email, $mailSubject, $mailBody);
    } catch (\Throwable $e) {
        // 发信失败不阻塞流程，验证码照写，后面返回 dev_code
    }
    $hash = password_hash($code, PASSWORD_DEFAULT);
    // 只清理已过期行：早先这里删掉该邮箱全部行，使上面的「15 分钟最多 5 次」
    // 计数恒为 0/1，限频形同不存在（可无限发信）。旧码本就取最新一条，无需删。
    $pdo->prepare("DELETE FROM password_resets WHERE email = ? AND expires_at <= NOW()")->execute([$email]);
    $pdo->prepare("INSERT INTO password_resets (email, code_hash, expires_at) VALUES (?, ?, (NOW() + INTERVAL 10 MINUTE))")
        ->execute([$email, $hash]);
    $devCode = (defined('MAIL_DRIVER') && MAIL_DRIVER === 'log') ? $code : '';
    json_out([
        'ok'       => true,
        'message'  => '验证码已发送（10 分钟内有效）。',
        'dev_code' => $devCode,
    ]);
}

// 注册
if ($action === 'register' && $method === 'POST') {
    $d        = get_input();
    $username = trim($d['username'] ?? '');
    $email    = trim($d['email'] ?? '');
    $password = $d['password'] ?? '';
    $code     = trim($d['code'] ?? '');
    if ($username === '' || $email === '' || $password === '' || $code === '') {
        json_out(['error' => '请填写用户名、邮箱、密码和验证码'], 400);
    }
    if (!filter_var($email, FILTER_VALIDATE_EMAIL)) {
        json_out(['error' => '邮箱格式不正确'], 400);
    }
    if (mb_strlen($username) > 32) {
        json_out(['error' => '用户名最多 32 个字符'], 400);
    }
    if (!preg_match('/^\d{6}$/', $code)) {
        json_out(['error' => '验证码为 6 位数字'], 400);
    }
    if (mb_strlen($password) < 6) {
        json_out(['error' => '密码至少 6 位'], 400);
    }
    // 禁止抢注配置创建者的用户名 / 邮箱
    if (strcasecmp($username, FOUNDER_USERNAME) === 0 || strcasecmp($email, FOUNDER_EMAIL) === 0) {
        json_out(['error' => '该用户名或邮箱已被占用'], 409);
    }
    $chk = $pdo->prepare("SELECT id FROM users WHERE username = ? OR email = ?");
    $chk->execute([$username, $email]);
    if ($chk->fetch()) {
        json_out(['error' => '用户名或邮箱已被注册'], 409);
    }
    // 校验验证码
    $row = $pdo->prepare("SELECT code_hash FROM password_resets WHERE email = ? AND expires_at > NOW() ORDER BY id DESC LIMIT 1");
    $row->execute([$email]);
    $r = $row->fetch();
    if (!$r || !password_verify($code, $r['code_hash'])) {
        json_out(['error' => '验证码错误或已过期'], 400);
    }
    // 验证码正确后立即作废，防止重放
    $pdo->prepare("DELETE FROM password_resets WHERE email = ?")->execute([$email]);
    $hash = password_hash($password, PASSWORD_DEFAULT);
    $ins  = $pdo->prepare("INSERT INTO users (username, email, password) VALUES (?, ?, ?)");
    $ins->execute([$username, $email, $hash]);
    $uid  = $pdo->lastInsertId();
    $_SESSION['user_id'] = $uid;
    json_out(['user' => ['id' => $uid, 'username' => $username, 'email' => $email, 'role' => 'member']], 201);
}

// 登录
if ($action === 'login' && $method === 'POST') {
    $d       = get_input();
    $login   = trim($d['login'] ?? '');
    $password = $d['password'] ?? '';
    if ($login === '' || $password === '') {
        json_out(['error' => '请输入账号和密码'], 400);
    }
    // 1) 配置创建者账号（不查数据库）：用户名或邮箱 + 盐 + bcrypt 哈希验证
    if (($login === FOUNDER_USERNAME || $login === FOUNDER_EMAIL)
        && password_verify(FOUNDER_SALT . (string) $password, FOUNDER_PASSWORD_HASH)) {
        $_SESSION['is_founder'] = 1;
        $_SESSION['user_id'] = 0;   // 0 = 配置创建者（虚拟账号）
        $p = founder_profile();
        json_out(['user' => [
            'id' => 0, 'username' => $p['username'], 'email' => FOUNDER_EMAIL,
            'role' => 'admin', 'is_founder' => 1, 'avatar' => $p['avatar'], 'bio' => $p['bio'],
        ]]);
    }
    // 2) 数据库用户
    $s = $pdo->prepare("SELECT id, username, email, role, password, banned, scheduled_deletion_at FROM users WHERE username = ? OR email = ?");
    $s->execute([$login, $login]);
    $u = $s->fetch();
    if (!$u || !password_verify($password, $u['password'])) {
        json_out(['error' => '账号或密码错误'], 401);
    }
    if (!empty($u['banned'])) {
        json_out(['error' => '账号已被禁言，请联系管理员'], 403);
    }
    if (!empty($u['scheduled_deletion_at'])) {
        $pdo->prepare("UPDATE users SET scheduled_deletion_at = NULL WHERE id = ?")->execute([$u['id']]);
    }
    $_SESSION['user_id'] = $u['id'];
    json_out(['user' => ['id' => $u['id'], 'username' => $u['username'], 'email' => $u['email'], 'role' => $u['role']]]);
}

// 登出
if ($action === 'logout' && $method === 'POST') {
    session_destroy();
    json_out(['ok' => true]);
}

// 设置/修改密码（需登录；用户在 setpwd.html 自设或更新密码）
if ($action === 'setpwd' && $method === 'POST') {
    $uid = require_login();
    if (is_founder_session()) {
        json_out(['error' => '创建者密码保存在 backend/config.php 里，请直接修改配置文件'], 400);
    }
    $d = get_input();
    $pw = $d['password'] ?? '';
    if (mb_strlen($pw) < 6) {
        json_out(['error' => '密码至少 6 位'], 400);
    }
    $pdo->prepare('UPDATE users SET password = ? WHERE id = ?')
        ->execute([password_hash($pw, PASSWORD_DEFAULT), $uid]);
    json_out(['ok' => true]);
}

// 修改个人资料（需登录）：头像 / 名称 / 描述
if ($action === 'profile' && $method === 'POST') {
    $uid      = require_login();
    $d        = get_input();
    $username = trim($d['username'] ?? '');
    $bio      = trim($d['bio'] ?? '');
    $avatar   = trim($d['avatar'] ?? '');
    if ($username === '' || mb_strlen($username) > 32) {
        json_out(['error' => '名称不能为空，且不超过 32 个字符'], 400);
    }
    if (mb_strlen($bio) > 255) {
        json_out(['error' => '描述不能超过 255 个字符'], 400);
    }
    if ($avatar !== '' && !filter_var($avatar, FILTER_VALIDATE_URL)
        && !preg_match('#^backend/uploads/avatars/[A-Za-z0-9._-]+$#', $avatar)) {
        json_out(['error' => '头像链接格式不正确（需以 http/https 开头，或为本站上传路径）'], 400);
    }
    if (mb_strlen($avatar) > 255) {
        json_out(['error' => '头像链接过长'], 400);
    }
    // 名称唯一性（只读查询）：不能和其他数据库用户重名
    //（排除自己 uid；也排除创建者发帖时懒创建的那行作者记录）
    $chk = $pdo->prepare("SELECT id FROM users WHERE username = ? AND id <> ? AND email <> ?");
    $chk->execute([$username, $uid, FOUNDER_EMAIL]);
    if ($chk->fetch()) {
        json_out(['error' => '该名称已被占用，昵称无法重复'], 409);
    }

    // ---- 创建者：存 founder.json，不写数据库 ----
    if (is_founder_session()) {
        $p = founder_profile();
        $p['username'] = $username;
        $p['bio'] = $bio;
        $p['avatar'] = $avatar;
        founder_save_profile($p);
        json_out(['ok' => true, 'user' => [
            'id' => 0, 'username' => $username, 'bio' => $bio,
            'avatar' => $avatar, 'is_founder' => 1,
        ]]);
    }

    // ---- 数据库用户：老库可能没有 bio 列，缺列时自动降级为只存名称/头像 ----
    $userCols = $pdo->query('SHOW COLUMNS FROM users')->fetchAll(PDO::FETCH_COLUMN);
    $hasBio = in_array('bio', $userCols, true);
    if ($hasBio) {
        $pdo->prepare('UPDATE users SET username = ?, bio = ?, avatar = ? WHERE id = ?')
            ->execute([$username, $bio, $avatar, $uid]);
    } else {
        $pdo->prepare('UPDATE users SET username = ?, avatar = ? WHERE id = ?')
            ->execute([$username, $avatar, $uid]);
    }
    json_out([
        'ok'   => true,
        'user' => ['id' => (int) $uid, 'username' => $username, 'bio' => $hasBio ? $bio : '', 'avatar' => $avatar],
    ]);
}

// 找回密码：发送邮箱验证码（6 位，10 分钟有效）
if ($action === 'forgot' && $method === 'POST') {
    $d     = get_input();
    $email = trim($d['email'] ?? '');
    if (!filter_var($email, FILTER_VALIDATE_EMAIL)) {
        json_out(['error' => '请输入正确的邮箱'], 400);
    }
    // 频率限制：同一邮箱 15 分钟内最多 5 次
    $recent = $pdo->prepare("SELECT COUNT(*) FROM password_resets WHERE email = ? AND created_at > (NOW() - INTERVAL 15 MINUTE)");
    $recent->execute([$email]);
    if ((int) $recent->fetchColumn() >= 5) {
        json_out(['error' => '请求过于频繁，请稍后再试'], 429);
    }
    // 邮箱存在才发码（但不暴露是否注册，统一返回成功文案）
    $u = $pdo->prepare("SELECT id FROM users WHERE email = ?");
    $u->execute([$email]);
    $exists = (bool) $u->fetch();
    $devCode = '';
    if ($exists) {
        $code = (string) random_int(100000, 999999);
        $hash = password_hash($code, PASSWORD_DEFAULT);
        // 同上：只清过期行，保住限频计数
        $pdo->prepare("DELETE FROM password_resets WHERE email = ? AND expires_at <= NOW()")->execute([$email]);
        $pdo->prepare("INSERT INTO password_resets (email, code_hash, expires_at) VALUES (?, ?, (NOW() + INTERVAL 10 MINUTE))")
            ->execute([$email, $hash]);
        try {
            sendMail($email, '找回密码验证码', "你的 H+蜂窝网络基地 验证码是：$code\n10 分钟内有效，请勿泄露给他人。\n\n——\n我们为macOS制作了一款轻量化的MC启动器，您可以看看~\nQQ群：818332943\nhttps://h-plus.gt.tc/tp.jpg");
        } catch (\Throwable $e) {
            // 发信失败不阻塞流程
        }
        $devCode = (defined('MAIL_DRIVER') && MAIL_DRIVER === 'log') ? $code : '';
    }
    json_out([
        'ok'      => true,
        'message' => '若该邮箱已注册，验证码已发送（10 分钟内有效）。',
        'dev_code' => $devCode,   // 仅 log 模式返回，方便本地测试；生产环境为 ''
    ]);
}

// 用验证码重置密码
if ($action === 'reset' && $method === 'POST') {
    $d       = get_input();
    $email   = trim($d['email'] ?? '');
    $code    = trim($d['code'] ?? '');
    $password = $d['password'] ?? '';
    if (!filter_var($email, FILTER_VALIDATE_EMAIL)) {
        json_out(['error' => '请输入正确的邮箱'], 400);
    }
    if (!preg_match('/^\d{6}$/', $code)) {
        json_out(['error' => '验证码为 6 位数字'], 400);
    }
    if (mb_strlen($password) < 6) {
        json_out(['error' => '新密码至少 6 位'], 400);
    }
    $row = $pdo->prepare("SELECT id, code_hash FROM password_resets WHERE email = ? AND expires_at > NOW() ORDER BY id DESC LIMIT 1");
    $row->execute([$email]);
    $r = $row->fetch();
    if (!$r || !password_verify($code, $r['code_hash'])) {
        json_out(['error' => '验证码错误或已过期'], 400);
    }
    $pdo->prepare("UPDATE users SET password = ? WHERE email = ?")
        ->execute([password_hash($password, PASSWORD_DEFAULT), $email]);
    // 作废该邮箱所有验证码
    $pdo->prepare("DELETE FROM password_resets WHERE email = ?")->execute([$email]);
    json_out(['ok' => true, 'message' => '密码已重置，请用新密码登录。']);
}

// 用户自主注销（7天宽限期）
if ($action === 'deactivate' && $method === 'POST') {
    $uid = require_login();
    if ($uid === 0) json_out(['error' => '创建者不可注销'], 400);
    $pdo->prepare("UPDATE users SET scheduled_deletion_at = DATE_ADD(NOW(), INTERVAL 7 DAY) WHERE id = ?")->execute([$uid]);
    session_destroy();
    json_out(['ok' => true, 'message' => '账号已标记注销，7天内登录可撤销。']);
}

// 撤销注销
if ($action === 'reactivate' && $method === 'POST') {
    $uid = require_login();
    if ($uid === 0) json_out(['error' => '创建者不可操作'], 400);
    $pdo->prepare("UPDATE users SET scheduled_deletion_at = NULL WHERE id = ?")->execute([$uid]);
    json_out(['ok' => true, 'message' => '注销已撤销。']);
}

json_out(['error' => '未知操作'], 404);
