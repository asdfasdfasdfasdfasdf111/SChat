<?php
/**
 * Askboard 后端配置 + 公共函数
 * 参考模版：mevdschee/php-crud-api（单文件、零依赖、PDO TreeQL 风格）
 * 目标平台：InfinityFree 免费套餐（PHP 8.3 + MySQL 8.0 / MariaDB 11.4，无 Composer）
 */

// ============================================================
// 数据库凭据 —— 在 VistaPanel → MySQL Databases 创建数据库后填写
// （InfinityFree 免费套餐不支持自定义环境变量，直接改这里即可）
// ============================================================
define('DB_HOST', 'sql205.infinityfree.com');              // InfinityFree MySQL 主机
define('DB_NAME', 'PUT_DB_NAME_HERE');   // 数据库名
define('DB_USER', 'PUT_DB_USER_HERE');            // 数据库用户名
define('DB_PASS', 'PUT_DB_PASSWORD_HERE');            // 数据库密码
define('DB_CHAR', 'utf8mb4');

// ============================================================
// 论坛创建者账号 —— 只存在这份配置里，完全不写数据库。
// 登录时直接和下面的用户名/密码比对；昵称、描述、头像
// 存在 backend/founder.json（也不进数据库）。
// 密码不存明文：FOUNDER_SALT 是 4 位终身随机盐（和密码一起
// 哈希，永不更换），FOUNDER_PASSWORD_HASH 是 salt+密码 的
// bcrypt 哈希。登录密码仍是 asd123。
// ============================================================
define('FOUNDER_USERNAME', 'swim111');
define('FOUNDER_SALT',     '91Px');
define('FOUNDER_PASSWORD_HASH', '$2y$12$qkpTI7db8GhJ2cnedJKqU.9Px.MLVJYgQxjdFHLo7i/O0PvRR21rq');
define('FOUNDER_EMAIL',    'swim111asd123@outlook.com');

// 同源部署一般无需跨域；若前后端不同域，改成你的前端 Origin
define('CORS_ORIGIN', '*');

// ============================================================
// 邮件发送（找回密码验证码）
//   免费套餐禁用 PHP mail() 且无邮箱账户，请用第三方 SMTP 中继（如 Brevo 免费档）。
//   未配置时默认 'log' 模式：验证码写入 backend/mail.log 并在接口返回 dev_code，方便本地跑通流程。
//   配置好 SMTP 后把 MAIL_DRIVER 改为 'smtp' 即可发送真实邮件。
// ============================================================
define('MAIL_DRIVER', 'brevo');                // 'log' | 'smtp' | 'brevo'（已切换到 Brevo HTTPS API）
define('MAIL_HOST',   'smtp.example.com');    // SMTP 主机，如 smtp.brevo.com
define('MAIL_PORT',   587);                   // 通常 587（STARTTLS）或 465（SSL）
define('MAIL_USER',   '');                    // SMTP 登录账号
define('MAIL_PASS',   '');                    // SMTP 密码 / API Key
define('MAIL_FROM',   'swim111asd123@outlook.com');  // Brevo 已验证的发件人邮箱
define('MAIL_FROM_NAME', 'H+蜂窝网络基地');

// ============================================================
// Brevo（原 Sendinblue）免费事务邮件 API —— 走 HTTPS（api.brevo.com/v3/smtp/email）
// 免费档 300 封/天、无需绑卡；在 https://app.brevo.com/ 获取 API Key，
// 并在「发件人」里添加并验证发件邮箱（否则调用返回 401）。
// 启用：把上方 MAIL_DRIVER 改为 'brevo'，并填好下面的 Key。
// （优先于 SMTP：HTTPS 端口 443 不被 InfinityFree 免费档封锁，SMTP 的 25/587 常被封。）
// ============================================================
define('MAIL_BREVO_KEY', 'PUT_YOUR_BREVO_KEY_HERE');   // Brevo API Key（已填入）

/**
 * 获取（并缓存）PDO 连接
 */
function db(): ?PDO
{
    static $pdo = null;
    if ($pdo) {
        return $pdo;
    }
    $dsn = 'mysql:host=' . DB_HOST . ';dbname=' . DB_NAME . ';charset=' . DB_CHAR;
    $pdo = new PDO($dsn, DB_USER, DB_PASS, [
        PDO::ATTR_ERRMODE            => PDO::ERRMODE_EXCEPTION,
        PDO::ATTR_DEFAULT_FETCH_MODE => PDO::FETCH_ASSOC,
        PDO::ATTR_EMULATE_PREPARES   => false,
    ]);
    return $pdo;
}

/**
 * 统一 JSON 输出（含 CORS 头）
 */
function json_out($data, int $code = 200): void
{
    http_response_code($code);
    header('Content-Type: application/json; charset=utf-8');
    header('Access-Control-Allow-Origin: ' . CORS_ORIGIN);
    header('Access-Control-Allow-Credentials: true');
    header('Access-Control-Allow-Methods: GET, POST, PUT, DELETE, OPTIONS');
    header('Access-Control-Allow-Headers: Content-Type');
    echo json_encode($data, JSON_UNESCAPED_UNICODE);
    exit;
}

/**
 * 解析请求体：优先 JSON，回退到表单
 */
function get_input(): array
{
    $ct = $_SERVER['CONTENT_TYPE'] ?? '';
    if (stripos($ct, 'application/json') !== false) {
        $d = json_decode((string) file_get_contents('php://input'), true);
        return is_array($d) ? $d : [];
    }
    return $_POST;
}

/**
 * 当前会话是否为配置创建者（登录时与 FOUNDER_* 比对成功后置位）
 */
function is_founder_session(): bool
{
    if (session_status() === PHP_SESSION_NONE) {
        session_start();
    }
    return !empty($_SESSION['is_founder']);
}

/**
 * 创建者资料（昵称 / 描述 / 头像）—— 存 backend/founder.json，不进数据库。
 */
function founder_profile(): array
{
    $p = ['username' => FOUNDER_USERNAME, 'bio' => '', 'avatar' => ''];
    $file = __DIR__ . '/founder.json';
    if (is_file($file)) {
        $d = json_decode((string) file_get_contents($file), true);
        if (is_array($d)) {
            $p = array_merge($p, $d);
        }
    }
    return $p;
}

/**
 * 论坛品牌设置（名称后缀 / 头像）—— 存 backend/forum.json，不进数据库。
 * 名称拆成「固定前缀 + 后缀」：界面上只改「·立秋」这一段。
 */
function forum_settings(): array
{
    $d = ['name_suffix' => '立秋', 'logo' => 'tion.JPG', 'logo_history' => []];
    $file = __DIR__ . '/forum.json';
    if (is_file($file)) {
        $j = json_decode((string) file_get_contents($file), true);
        if (is_array($j)) {
            $d = array_merge($d, array_intersect_key($j, $d));
        }
    }
    return $d;
}

function forum_settings_save(array $d): bool
{
    return (bool) @file_put_contents(
        __DIR__ . '/forum.json',
        json_encode($d, JSON_UNESCAPED_UNICODE),
        LOCK_EX
    );
}

function founder_save_profile(array $p): void
{
    @file_put_contents(
        __DIR__ . '/founder.json',
        json_encode($p, JSON_UNESCAPED_UNICODE),
        LOCK_EX
    );
}

/**
 * 要求已登录，否则返回 401。
 * 返回用户 id；配置创建者返回 0（不在 users 表里）。
 */
function require_login(): int
{
    if (session_status() === PHP_SESSION_NONE) {
        session_start();
    }
    if (empty($_SESSION['user_id']) && empty($_SESSION['is_founder'])) {
        json_out(['error' => '请先登录'], 401);
    }
    return (int) ($_SESSION['user_id'] ?? 0);
}

/**
 * 发帖 / 评论需要 users 表存在作者行（外键关联 + 列表页 JOIN 作者名）。
 * 配置创建者（uid=0）首次发帖时，才会在 users 表懒补一行作者记录
 * （只用原有列，不改表结构；昵称/头像同步 founder.json 的最新值）。
 * 不发帖则数据库一行都不写。
 */
function ensure_post_author(PDO $pdo, int $uid): int
{
    if ($uid !== 0) {
        return $uid;
    }
    $p = founder_profile();
    $s = $pdo->prepare('SELECT id FROM users WHERE email = ?');
    $s->execute([FOUNDER_EMAIL]);
    $row = $s->fetch();
    if ($row) {
        $id = (int) $row['id'];
        $pdo->prepare('UPDATE users SET username = ?, avatar = ?, role = ? WHERE id = ?')
            ->execute([$p['username'], $p['avatar'], 'admin', $id]);
        return $id;
    }
    $pdo->prepare("INSERT INTO users (username, email, password, role, avatar, created_at)
                   VALUES (?, ?, ?, 'admin', ?, NOW())")
        ->execute([$p['username'], FOUNDER_EMAIL, FOUNDER_PASSWORD_HASH, $p['avatar']]);
    return (int) $pdo->lastInsertId();
}
// ---- 一键发布（action=publish）--------------------------------------------
// CI 用这个 key 触发站点从 GitHub Release 拉包；GH_TOKEN 用于读私有仓库的 Release 资产。
// 换 key / 撤销 token 直接改这两行即可（改完 touch.php 不用动）。
// 初始化接口（?action=setup / chunktest）的口令：只认请求头 X-Setup-Key 或 POST 的 key 字段。
// 未定义时退回 PUBLISH_KEY；两者都没配则该接口关闭（不再有写死在源码里的 key）。
define('SETUP_KEY', 'PUT_SETUP_KEY_HERE');
define('PUBLISH_KEY', 'PUT_PUBLISH_KEY_HERE');
define('PUBLISH_REPO', 'asdfasdfasdfasdfasdf111/SChat');
define('GH_TOKEN', 'PUT_GH_TOKEN_HERE');
define('WP_CODE', 3);
