<?php
/**
 * 邮件发送（零依赖，纯 PHP）
 * ------------------------------------------------------------------
 * 两种模式（由 config.php 的 MAIL_DRIVER 控制）：
 *   'log'   —— 不真正发信，把邮件内容追加写入 backend/mail.log，
 *             并在 forgot 接口返回 dev_code，方便本地 / 未配置 SMTP 时跑通流程。
 *   'smtp'  —— 通过第三方 SMTP 中继真实发信（STARTTLS，端口 587）。
 *             适合 Brevo / SendGrid / 腾讯企业邮 等。需 openssl 扩展（InfinityFree 自带）。
 */

require_once __DIR__ . '/config.php';

/**
 * 发送邮件
 * @return bool
 * @throws Exception
 */
function sendMail(string $to, string $subject, string $body): bool
{
    $driver = defined('MAIL_DRIVER') ? MAIL_DRIVER : 'log';
    if ($driver === 'brevo') {
        return brevo_send($to, $subject, $body);
    }
    if ($driver === 'smtp') {
        return smtp_send($to, $subject, $body);
    }
    // log 模式：写入 mail.log（注意：.htaccess 已禁止外网访问该文件）
    $log = __DIR__ . '/mail.log';
    $ts  = date('Y-m-d H:i:s');
    file_put_contents($log, "[$ts] To: $to | $subject\n$body\n------\n", FILE_APPEND | LOCK_EX);
    return true;
}

/**
 * Brevo v3 SMTP/Email API（HTTPS，零依赖，curl 直发）
 * 文档：POST https://api.brevo.com/v3/smtp/email
 * 未配置 Key 时自动退回 log 模式，避免静默失败。
 */
function brevo_send(string $to, string $subject, string $body): bool
{
    $key  = defined('MAIL_BREVO_KEY') ? MAIL_BREVO_KEY : '';
    $from = defined('MAIL_FROM') ? MAIL_FROM : 'noreply@example.com';
    $name = defined('MAIL_FROM_NAME') ? MAIL_FROM_NAME : 'Askboard';

    if ($key === '') {
        // 没填 Key：退回写 log，流程不中断
        $log = __DIR__ . '/mail.log';
        file_put_contents($log, "[BREVO未配置] To: $to | $subject\n$body\n------\n", FILE_APPEND | LOCK_EX);
        return true;
    }

    $payload = json_encode([
        'sender'      => ['name' => $name, 'email' => $from],
        'to'          => [['email' => $to]],
        'subject'     => $subject,
        'textContent' => $body,
    ], JSON_UNESCAPED_UNICODE);

    $ch = curl_init('https://api.brevo.com/v3/smtp/email');
    curl_setopt_array($ch, [
        CURLOPT_RETURNTRANSFER => true,
        CURLOPT_POST           => true,
        CURLOPT_TIMEOUT        => 12,
        CURLOPT_HTTPHEADER     => [
            'accept: application/json',
            'api-key: ' . $key,
            'Content-Type: application/json',
        ],
        CURLOPT_POSTFIELDS     => $payload,
    ]);
    $resp = curl_exec($ch);
    $code = (int) curl_getinfo($ch, CURLINFO_HTTP_CODE);
    $err  = curl_error($ch);
    curl_close($ch);

    if ($resp === false || $code >= 400) {
        // HTTP 码必须出现在消息里：广播发送靠识别「429」决定是否退避重试
        throw new Exception('Brevo 发信失败：HTTP ' . $code . ' ' . ($err ?: ($resp ?: '')));
    }
    return true;
}

/**
 * 纯 PHP SMTP 发送（STARTTLS / AUTH LOGIN）
 * 足够覆盖主流 SMTP 中继；如你的服务商要求 PLAIN 或不同流程，可在此调整。
 */
function smtp_send(string $to, string $subject, string $body): bool
{
    $host = MAIL_HOST;
    $port = (int) MAIL_PORT;
    $user = MAIL_USER;
    $pass = MAIL_PASS;
    $from = MAIL_FROM;
    $fromName = MAIL_FROM_NAME;

    $sock = @stream_socket_client("tcp://$host:$port", $errno, $errstr, 10);
    if (!$sock) {
        throw new Exception("SMTP 连接失败 ($errno): $errstr");
    }

    $smtp = function ($cmd, $expect = null) use ($sock) {
        if ($cmd !== null) {
            fwrite($sock, $cmd . "\r\n");
        }
        $line = fgets($sock, 515);
        if ($line === false) {
            throw new Exception('SMTP 无响应');
        }
        $code = substr($line, 0, 3);
        while (substr($line, 3, 1) === '-') {
            $line = fgets($sock, 515);
        }
        if ($expect !== null && (int) $code !== (int) $expect) {
            throw new Exception("SMTP 错误 $code: " . trim($line));
        }
        return $code;
    };

    try {
        $smtp(null);                                   // 服务器问候
        $smtp('EHLO ' . gethostname(), 250);
        if ($port === 587) {                           // 升级到 TLS
            $smtp('STARTTLS', 220);
            if (!@stream_socket_enable_crypto($sock, true, STREAM_CRYPTO_METHOD_TLS_CLIENT)) {
                throw new Exception('SMTP TLS 握手失败');
            }
            $smtp('EHLO ' . gethostname(), 250);
        }
        $smtp('AUTH LOGIN', 334);
        $smtp(base64_encode($user), 334);
        $smtp(base64_encode($pass), 235);
        $smtp("MAIL FROM:<$from>", 250);
        $smtp("RCPT TO:<$to>", 250);
        $smtp('DATA', 354);
        $msg  = "From: =?UTF-8?B?" . base64_encode($fromName) . "?= <$from>\r\n";
        $msg .= "To: <$to>\r\n";
        $msg .= "Subject: =?UTF-8?B?" . base64_encode($subject) . "?=\r\n";
        $msg .= "MIME-Version: 1.0\r\n";
        $msg .= "Content-Type: text/plain; charset=UTF-8\r\n";
        $msg .= "\r\n" . $body . "\r\n.\r\n";
        $smtp($msg, 250);
        $smtp('QUIT');
    } finally {
        @fclose($sock);
    }
    return true;
}
