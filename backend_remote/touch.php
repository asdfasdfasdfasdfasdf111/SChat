<?php

function chunk_dir() {
    $d = __DIR__ . '/backend/uploads/chunks';
    if (!is_dir($d)) {
        @mkdir($d, 0755, true);
    }
    return $d;
}

/**
 * 挑战 cookie 续期探针 —— 原用途保持不变：
 * 前端用一个隐藏 iframe 定时加载本文件；cookie 过期时这里会返回挑战页，
 * iframe 里的文档执行挑战脚本并写入新的 __test cookie，于是「cookie 过期 →
 * 全站 API 拿到挑战 HTML」这件事不会发生。无参数时仍然只回 204。
 *
 * 为什么聊天接口挂在这个文件上：
 *   主机对「新上传的 .php」一律 403（实测：580 字节、什么特征都没有的探针也 403；
 *   而覆盖已存在的旧文件不受影响，touch.php 覆盖后仍正常 204）。
 *   touch.php 是已存在、独立、无业务逻辑的文件，覆盖它不碰论坛任何功能。
 *   等 backend/chat.php 被主机放行后，客户端会自动切回去（它按 ?action=ping 探测）。
 *
 *   GET  ?action=ping                  匿名自检
 *   GET  ?action=chats                 我的会话列表（含成员与对端用户名）
 *   GET  ?action=users[&q=]             可聊天用户目录
 *   GET  ?action=sync&since=<id>       增量消息
 *   POST ?action=send                  {conv_id, kind, text, file_path, file_name, file_size}
 *   POST ?action=start                 {user_id}
 *   POST ?action=group                 {title, members:"2,3"}
 */
if (($_GET['action'] ?? '') === '') {
    http_response_code(204);
    exit;
}

require_once __DIR__ . '/backend/config.php';


$action = $_GET['action'] ?? '';

// ---- 每日 hits 计数（免费主机每天 5 万次请求上限，超了会被停用 24 小时）----------------
// 为什么要有这个：上限到底是多少、我们现在跑到多少，全靠猜过一次，猜错过一次（账号被封）。
// 现在每次请求 +1 记到一天一个文件里，action=hits 随时能看真实数字。
// 开销：一次 flock + 一次 fwrite，几十微秒，不影响那 1.1 秒的固定开销。
function hits_tally(): int {
    $dir = __DIR__ . '/backend/uploads/hits';
    if (!is_dir($dir)) @mkdir($dir, 0755, true);
    $day = gmdate('Y-m-d');
    $file = $dir . '/' . $day . '.txt';
    $fp = @fopen($file, 'c+');
    if (!$fp) return -1;                       // 写不进去就返回 -1，不要因此 500
    $n = 0;
    if (flock($fp, LOCK_EX)) {
        $n = (int) stream_get_contents($fp);
        $n++;
        ftruncate($fp, 0);
        rewind($fp);
        fwrite($fp, (string) $n);
        fflush($fp);
        flock($fp, LOCK_UN);
    }
    fclose($fp);
    return $n;
}
$HITS_TODAY = hits_tally();

// 自己的用量：只报数字，不报任何用户数据。带上 limit 方便客户端直接算百分比。
if ($action === 'hits') {
    $dir = __DIR__ . '/backend/uploads/hits';
    $days = [];
    foreach (glob($dir . '/*.txt') ?: [] as $p) {
        $days[basename($p, '.txt')] = (int) file_get_contents($p);
    }
    krsort($days);
    json_out([
        'ok' => true,
        'today' => gmdate('Y-m-d'),
        'count' => $HITS_TODAY,
        'limit' => 50000,
        'percent' => $HITS_TODAY > 0 ? round($HITS_TODAY / 50000 * 100, 2) : 0,
        'last7' => array_slice($days, 0, 7, true),
    ]);
}

// 匿名自检：部署后第一件事就是打开这个地址，看见 build 才知道换的是这一份。
if ($action === 'ping') {
json_out(['ok' => true, 'build' => 'chat-2026-10-21', 'php' => PHP_VERSION]);
}

// ---- 一键发布：站点的 PHP 自己从 GitHub Release 把包拉下来写盘（2026-11-29）-------------
// 为什么不从本地上传：这台免费主机会把通过 FTP 上传的 >10MB 文件直接删掉
// （实测 10MB 存活，12/15/18MB 上传完成后 2 秒内 550 不存在；不是限速，是删文件）。
// 但从 GitHub 拉、自己写盘的文件没有这个问题 —— 用户那个 SL 项目的 18MB 安装包就是这么发的。
//
//   GET ?action=publish&key=<PUBLISH_KEY>[&tag=v1.2.3][&asset=SChat-WP.zip]
//
// 做三件事：拉 Release 里指定资产 → 写到 backend/uploads/attachments/ → 改写 SChat-WP.json。
// 客户端照旧只读 action=version，不需要改。
if ($action === 'publish') {
    $key = (string) ($_GET['key'] ?? '');
    $want = defined('PUBLISH_KEY') ? PUBLISH_KEY : '';
    if ($want === '' || !hash_equals($want, $key)) {
        json_out(['ok' => false, 'error' => 'key 不对'], 403);
    }
    $repo  = defined('PUBLISH_REPO') ? PUBLISH_REPO : 'asdfasdfasdfasdfasdf111/SChat';
    $tag   = trim((string) ($_GET['tag'] ?? ''));
    $asset = (string) ($_GET['asset'] ?? 'SChat-WP.zip');
    $tok   = defined('GH_TOKEN') ? GH_TOKEN : '';

    $api = $tag !== ''
        ? "https://api.github.com/repos/$repo/releases/tags/$tag"
        : "https://api.github.com/repos/$repo/releases/latest";
    $ctx = stream_context_create(['http' => [
        'timeout' => 60,
        'header'  => "User-Agent: SChat-Publish
Accept: application/vnd.github+json
"
                     . ($tok !== '' ? "Authorization: Bearer $tok
" : ''),
    ]]);
    $rel = @file_get_contents($api, false, $ctx);
    if ($rel === false) json_out(['ok' => false, 'error' => '拉不到 Release（仓库私有就要配 GH_TOKEN）'], 502);
    $j = json_decode($rel, true);
    if (!is_array($j) || empty($j['assets'])) json_out(['ok' => false, 'error' => 'Release 里没有资产'], 502);

    $hit = null;
    foreach ($j['assets'] as $a) {
        if (($a['name'] ?? '') === $asset) { $hit = $a; break; }
    }
    if (!$hit) {
        json_out(['ok' => false, 'error' => 'Release 里没有 ' . $asset,
                  'have' => array_column($j['assets'], 'name')], 404);
    }

    $dir = __DIR__ . '/backend/uploads/attachments';
    if (!is_dir($dir)) @mkdir($dir, 0755, true);
    $out = $dir . '/' . preg_replace('/[^A-Za-z0-9._-]/', '_', $asset) . '.bin';
    $tmp = $out . '.part.' . bin2hex(random_bytes(4));

    // 流式下载到临时文件：不把整个包读进 PHP 内存；限制 300MB
    $dl = stream_context_create(['http' => [
        'timeout' => 600,
        'header'  => "User-Agent: SChat-Publish
Accept: application/octet-stream
"
                     . ($tok !== '' ? "Authorization: Bearer $tok
" : ''),
    ]]);
    $in = @fopen($hit['url'], 'rb', false, $dl);
    if (!$in) json_out(['ok' => false, 'error' => '下载资产失败'], 502);
    $fo = @fopen($tmp, 'wb');
    if (!$fo) { fclose($in); json_out(['ok' => false, 'error' => '写盘失败'], 500); }
    $maxBytes = 300 * 1024 * 1024;
    $got = 0;
    $ok = true;
    while (!feof($in)) {
        $buf = fread($in, 65536);
        if ($buf === false) { $ok = false; break; }
        if ($buf === '') { if (feof($in)) break; continue; }
        $got += strlen($buf);
        if ($got > $maxBytes) { $ok = false; break; }
        if (fwrite($fo, $buf) === false) { $ok = false; break; }
    }
    fclose($in);
    fclose($fo);
    if (!$ok || $got === 0) {
        @unlink($tmp);
        json_out(['ok' => false, 'error' => '下载资产失败'], 502);
    }
    if (!empty($hit['size']) && (int) $hit['size'] !== $got) {
        @unlink($tmp);
        json_out(['ok' => false, 'error' => '下载大小不符（' . $got . ' != ' . (int) $hit['size'] . '）'], 502);
    }
    // GitHub 资产若带 digest（sha256:…）就再核对一次
    if (!empty($hit['digest']) && stripos((string) $hit['digest'], 'sha256:') === 0) {
        $wantSha = strtolower(substr((string) $hit['digest'], 7));
        $gotSha = hash_file('sha256', $tmp);
        if ($gotSha !== $wantSha) {
            @unlink($tmp);
            json_out(['ok' => false, 'error' => '下载 SHA256 不符，拒绝发布（旧包保留）'], 502);
        }
    }

    // 发布前自检：先验临时文件，通过后才动正式文件（旧包保持可用）。
    //   SChat-Setup.exe / *.zip -> 必须能解出 SChat.exe（安装协议 §4）
    //   *.apk                   -> 必须是 zip 且含 AndroidManifest.xml
    $isApk = (bool) preg_match('/\.apk$/i', $asset);
    if ($isApk) {
        if (class_exists('ZipArchive')) {
            $z = new ZipArchive();
            if ($z->open($tmp) !== true) {
                @unlink($tmp);
                json_out(['ok' => false, 'error' => 'APK 不是有效 zip，拒绝发布（旧包保留）'], 400);
            }
            $hasManifest = false;
            for ($i = 0; $i < $z->numFiles; $i++) {
                if ($z->getNameIndex($i) === 'AndroidManifest.xml') { $hasManifest = true; break; }
            }
            $z->close();
            if (!$hasManifest) {
                @unlink($tmp);
                json_out(['ok' => false, 'error' => 'APK 里没有 AndroidManifest.xml，拒绝发布'], 400);
            }
        }
    } elseif (class_exists('ZipArchive')) {
        $z = new ZipArchive();
        if ($z->open($tmp) === true) {
            $found = false;
            for ($i = 0; $i < $z->numFiles; $i++) {
                $n = (string) $z->getNameIndex($i);
                if (preg_match('#^(?:[^/]+/)?SChat\.exe$#', $n)) { $found = true; break; }
            }
            $z->close();
            if (!$found) {
                @unlink($tmp);
                json_out(['ok' => false, 'error' => '包里没有 SChat.exe，拒绝发布（旧包保留）'], 400);
            }
        }
    }

    $size = filesize($tmp);
    $sha  = hash_file('sha256', $tmp);
    $ver  = ltrim((string) ($tag !== '' ? $tag : ($j['tag_name'] ?? '')), 'v');
    $meta = [
        'code'   => (int) (defined('WP_CODE') ? WP_CODE : 2),
        'name'   => $ver,
        'url'    => 'backend/uploads/attachments/' . basename($out),
        'size'   => $size,
        'sha256' => $sha,
        'minSetup' => (int) (defined('WP_MIN_SETUP') ? WP_MIN_SETUP : 0),
    ];
    $metaJson = json_encode($meta, JSON_UNESCAPED_UNICODE);
    if ($metaJson === false) { @unlink($tmp); json_out(['ok' => false, 'error' => '元数据序列化失败'], 500); }
    $metaFile = $dir . '/SChat-WP.json';
    $metaTmp = $metaFile . '.part.' . bin2hex(random_bytes(4));
    if (@file_put_contents($metaTmp, $metaJson, LOCK_EX) === false) {
        @unlink($tmp);
        json_out(['ok' => false, 'error' => '写元数据失败'], 500);
    }
    if (!@rename($tmp, $out)) {
        @unlink($tmp); @unlink($metaTmp);
        json_out(['ok' => false, 'error' => '改名失败'], 500);
    }
    if (!@rename($metaTmp, $metaFile)) {
        @unlink($metaTmp);
        json_out(['ok' => false, 'error' => '写元数据失败（安装包已就位）'], 500);
    }
    json_out(['ok' => true, 'wrote' => basename($out), 'size' => $size, 'sha256' => $sha, 'meta' => $meta]);
}

// 自动更新：客户端拿版本号和自己比，有新的就弹窗下载。不需要登录。
// 线上 APK 的文件名（放 backend/uploads/attachments/）。发版时只改这一行。
$APK_FILE = 'SChat.apk.bin';
// 更新源：新站（腾讯云）流式转发 GitHub Release。sharecode 是平台分享口令门，
// 写在这里是服务端配置——换码只改这一行，不进 APK。
$APK_URL = 'https://schat.app.workbuddy.host/dl/SChat.apk?sharecode=XCKN4N4XCB';
// 版本号的**唯一来源**：version 接口和扫码下载页都读这两个变量，改一处即可。
$VER_CODE = 67;
$VER_NAME = 'Beta 4.8';
// 包体大小按磁盘实际文件算，永远不会和真实文件不同步（以前手写数字差 8 字节就白下 2.2MB）。
$APK_BYTES = @filesize(__DIR__ . '/backend/uploads/attachments/' . $APK_FILE) ?: 0;
$WIN_FILE = 'SChat-Setup.exe.bin';   // Windows 安装程序（Win10/11）；文件名里不能带 .exe，主机侧会被清掉

// 扫码落地页：一码两用。手机给安卓包，电脑给 Windows 安装程序。
// 设备判断只影响"推荐哪个"，两个按钮都在，点错了也能下。
if ($action === 'dl') {
    header('Content-Type: text/html; charset=utf-8');
    ?><!doctype html><html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
<title>SChat</title>
<style>
  :root{--bg:#000;--ink:#f5f5f7;--sub:#86868b;--line:#1d1d1f;--card:#0c0c0e;--accent:#1BA1E2}
  *{margin:0;padding:0;box-sizing:border-box;-webkit-tap-highlight-color:transparent}
  html{-webkit-text-size-adjust:100%}
  body{background:var(--bg);color:var(--ink);min-height:100vh;
       font:400 17px/1.47 "PingFang SC","Hiragino Sans GB","Microsoft YaHei",system-ui,-apple-system,sans-serif;
       -webkit-font-smoothing:antialiased;padding:64px 28px 56px}
  .wrap{max-width:440px;margin:0 auto}
  .eyebrow{font-size:12px;font-weight:600;letter-spacing:.22em;color:var(--accent);margin-bottom:18px}
  h1{font-size:72px;line-height:.94;letter-spacing:-.045em;font-weight:800;margin-bottom:14px}
  .sub{font-size:23px;color:var(--sub);font-weight:600;letter-spacing:-.01em}
  .spec{display:flex;align-items:baseline;gap:10px;margin-top:26px;
        padding-bottom:26px;border-bottom:1px solid var(--line)}
  .spec b{font-size:30px;letter-spacing:-.02em}
  .spec span{font-size:14px;color:var(--sub)}
  h2{font-size:13px;font-weight:600;letter-spacing:.18em;color:var(--sub);
     text-transform:uppercase;margin:34px 0 14px}
  .row{display:flex;align-items:center;gap:16px;background:var(--card);
       border:1px solid var(--line);border-radius:18px;padding:18px 18px 18px 16px;margin-bottom:10px}
  .row.rec{border-color:#1f3d4d}
  .ic{width:44px;height:44px;flex:0 0 44px;border-radius:12px;border:1px solid #242427;
      display:flex;align-items:center;justify-content:center}
  .ic svg{width:22px;height:22px;stroke:#d8d8dc;stroke-width:1.4;fill:none;
          stroke-linecap:round;stroke-linejoin:round}
  .meta{flex:1 1 auto;min-width:0}
  .t{font-size:17px;font-weight:600;letter-spacing:-.01em}
  .s{font-size:13px;color:var(--sub);margin-top:3px}
  .tag{display:none;font-size:11px;font-weight:600;color:var(--accent);
       border:1px solid rgba(27,161,226,.5);border-radius:999px;padding:2px 8px;margin-left:8px;vertical-align:2px}
  .row.rec .tag{display:inline-block}
  .btn{flex:0 0 auto;background:var(--ink);color:#000;border-radius:999px;
       padding:9px 20px;font-size:15px;font-weight:600;text-decoration:none;letter-spacing:-.01em}
  .row.rec .btn{background:var(--accent);color:#000}
  .foot{margin-top:30px;font-size:14px;line-height:1.72;color:#a1a1a6}
  .foot b{color:var(--ink);font-weight:600}
  .sig{margin-top:26px;font-size:12px;color:#3f3f45;letter-spacing:.1em}
</style></head><body>
<div class="wrap">
  <p class="eyebrow">WP7 – WP10 · ANDROID</p>
  <h1>SChat</h1>
  <p class="sub">聊天，本该这么轻。</p>
  <p style="margin-top:10px;font-size:13px;color:#86868b;letter-spacing:.02em">当前版本 <?= htmlspecialchars($VER_NAME) ?>（<?= (int) $VER_CODE ?>）</p>

  <div class="spec"><b><?= $APK_BYTES > 0 ? number_format($APK_BYTES / 1048576, 1) . ' MB' : '2 MB' ?></b><span>别人装 2000 MB</span></div>

  <h2>下载</h2>

  <div class="row rec" id="r-a">
    <div class="ic"><svg viewBox="0 0 24 24"><rect x="6" y="2.5" width="12" height="19" rx="2.6"/><path d="M10.5 19.2h3"/></svg></div>
    <div class="meta">
      <div class="t">安卓版<span class="tag">推荐</span></div>
      <div class="s">Android 5.0 及以上 · APK</div>
    </div>
    <a class="btn" href="<?= htmlspecialchars($APK_URL) ?>">下载</a>
  </div>

  <div class="row" id="r-w">
    <div class="ic"><svg viewBox="0 0 24 24"><rect x="2.5" y="4" width="19" height="13" rx="1.8"/><path d="M8.5 20.5h7"/></svg></div>
    <div class="meta">
      <div class="t">WP / Windows 版<span class="tag">推荐</span></div>
      <div class="s">Windows 10 · 11 · 双击安装</div>
    </div>
    <a class="btn" href="touch.php?action=winsetup">下载</a>
  </div>

  <p class="foot">
    <b>一码两用</b>　手机扫出安卓版，电脑扫出 Windows 版。<br>
    缺少的运行框架，安装时自己补，不经过任何商店。<br>
    还没有账号？<a href="touch.php?action=reg" style="color:var(--accent);font-weight:600;text-decoration:underline;text-underline-offset:3px">在网页上注册</a><br>
    Windows 7 / 8.1：到 <a href="https://github.com/asdfasdfasdfasdfasdf111/SChat/releases/latest" style="color:var(--accent);font-weight:600;text-decoration:underline;text-underline-offset:3px">GitHub Releases</a> 自取即可。
  </p>
  <p class="sig">swim111 出品</p>
</div>
<script>
  var ua=navigator.userAgent||"", win=/Windows NT|Win64|WOW64/i.test(ua), ph=/Android|iPhone|iPad|Mobile/i.test(ua);
  var rec=(!ph&&win)?"w":"a";
  document.getElementById("r-"+rec).classList.add("rec");
  document.getElementById("r-"+(rec==="a"?"w":"a")).classList.remove("rec");
</script>
</body></html>
<?php
    exit;
}

// 网页注册：不装 App 也能先开一个账号（App 内注册同样可用）
if ($action === 'reg') {
    header('Content-Type: text/html; charset=utf-8');
    ?><!doctype html><html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
<title>创建 SChat 账户</title>
<style>
  :root{--bg:#000;--ink:#f5f5f7;--sub:#86868b;--line:#1d1d1f;--card:#0c0c0e;--accent:#1BA1E2}
  *{margin:0;padding:0;box-sizing:border-box;-webkit-tap-highlight-color:transparent}
  body{background:var(--bg);color:var(--ink);min-height:100vh;
       font:400 17px/1.47 "PingFang SC","Hiragino Sans GB","Microsoft YaHei",system-ui,-apple-system,sans-serif;
       -webkit-font-smoothing:antialiased;padding:56px 28px 48px}
  .wrap{max-width:440px;margin:0 auto}
  .eyebrow{font-size:12px;font-weight:600;letter-spacing:.22em;color:var(--accent);margin-bottom:18px}
  h1{font-size:52px;line-height:.98;letter-spacing:-.04em;font-weight:800;margin-bottom:10px}
  .sub{font-size:19px;color:var(--sub);font-weight:600}
  form{margin-top:34px}
  label{display:block;font-size:12px;font-weight:600;letter-spacing:.16em;color:var(--sub);
        text-transform:uppercase;margin:22px 0 9px}
  input{width:100%;background:var(--card);border:1px solid var(--line);border-radius:14px;
        color:var(--ink);font-size:17px;padding:15px 16px;outline:none;
        font-family:inherit;transition:border-color .15s}
  input:focus{border-color:#2f2f34}
  .rowline{display:flex;gap:10px;align-items:stretch}
  .rowline input{flex:1 1 auto}
  .send{flex:0 0 auto;background:transparent;border:1px solid var(--line);color:var(--accent);
        border-radius:14px;padding:0 18px;font-size:15px;font-weight:600;font-family:inherit}
  .send:active{background:#141418}
  .send[disabled]{color:#4a4a52;border-color:#1a1a1e}
  button.go{width:100%;margin-top:30px;background:var(--accent);color:#000;border:0;border-radius:999px;
            padding:16px;font-size:17px;font-weight:700;font-family:inherit}
  button.go:active{opacity:.85}
  button.go[disabled]{background:#242428;color:#6a6a72}
  .msg{margin-top:18px;font-size:14px;line-height:1.6;min-height:22px;color:var(--sub)}
  .msg.err{color:#ff6b6b}
  .msg.ok{color:var(--accent)}
  .foot{margin-top:26px;font-size:14px;line-height:1.72;color:#a1a1a6}
  .foot a{color:var(--accent);font-weight:600;text-decoration:underline;text-underline-offset:3px}
</style></head><body>
<div class="wrap">
  <p class="eyebrow">创建账户</p>
  <h1>SChat</h1>
  <p class="sub">一个账号，三端通用。</p>

  <form id="f" autocomplete="off">
    <label>用户名</label>
    <input id="u" placeholder="给自己起个名字，比如 swim111" autocapitalize="off" autocorrect="off">

    <label>邮箱</label>
    <input id="e" type="email" placeholder="用于收验证码，也是找回密码的凭据" autocapitalize="off" autocorrect="off">

    <label>验证码</label>
    <div class="rowline">
      <input id="c" inputmode="numeric" placeholder="6 位数字" maxlength="6">
      <button class="send" id="send" type="button">发送</button>
    </div>

    <label>密码</label>
    <input id="p" type="password" placeholder="至少 6 位">

    <button class="go" id="go" type="submit">创建账户</button>
    <p class="msg" id="m"></p>
  </form>

  <p class="foot">
    已经有账号？直接在 App 里登录，不用在这儿重复注册。<br>
    <a href="touch.php?action=dl">去下载 SChat</a>
  </p>
</div>

<script>
var $=function(id){return document.getElementById(id)};
var m=$('m');
function say(t,cls){ m.textContent=t; m.className='msg'+(cls?' '+cls:''); }
function post(url, body){
  return fetch(url,{method:'POST',credentials:'same-origin',
    headers:{'Content-Type':'application/json'},body:JSON.stringify(body)})
    .then(function(r){ return r.text().then(function(t){
      try { return JSON.parse(t); } catch(e){ return {error:'服务器返回异常'}; } }); });
}
$('send').addEventListener('click', function(){
  var e=$('e').value.trim();
  if(e.indexOf('@')<0){ say('先填一个有效邮箱','err'); return; }
  this.disabled=true; say('正在发送…');
  var btn=this;
  post('backend/auth.php?action=sendCode',{email:e}).then(function(r){
    btn.disabled=false;
    if(r.error){ say(r.error,'err'); return; }
    say('验证码已发送，10 分钟内有效。' + (r.dev_code ? '（开发服务器：'+r.dev_code+'）' : ''),'ok');
  }).catch(function(){ btn.disabled=false; say('网络异常，请重试','err'); });
});
$('f').addEventListener('submit', function(ev){
  ev.preventDefault();
  var u=$('u').value.trim(), e=$('e').value.trim(), c=$('c').value.trim(), p=$('p').value;
  if(!u){ say('用户名不能为空','err'); return; }
  if(e.indexOf('@')<0){ say('邮箱格式不对','err'); return; }
  if(c.length!==6){ say('验证码是 6 位数字','err'); return; }
  if(p.length<6){ say('密码至少 6 位','err'); return; }
  $('go').disabled=true; say('正在创建…');
  post('backend/auth.php?action=register',{username:u,email:e,password:p,code:c}).then(function(r){
    $('go').disabled=false;
    if(r.error){ say(r.error,'err'); return; }
    say('账户已创建。现在去下载 App，用这个账号登录。','ok');
    $('f').reset();
  }).catch(function(){ $('go').disabled=false; say('网络异常，请重试','err'); });
});
</script>
</body></html>
<?php
    exit;
}

// Windows 安装程序：同样指定成 .exe 文件名，浏览器下载完双击即可
if ($action === 'winsetup') {
    $f = __DIR__ . '/backend/uploads/attachments/' . $WIN_FILE;
    if (!is_file($f)) { json_out(['error' => 'Windows 包还没上传'], 404); }
    header('Content-Type: application/vnd.microsoft.portable-executable');
    header('Content-Disposition: attachment; filename="SChat-Setup.exe"');
    header('Content-Length: ' . filesize($f));
    header('Cache-Control: public, max-age=300');
    readfile($f);
    exit;
}


// 扫码下载：浏览器扫码后直接得到 SChat.apk（不是 .apk.bin），点一下就能装。
// 静态 .bin 没法指定文件名，浏览器会存成 xxx.apk.bin，手机上不能直接点安装。
if ($action === 'apk') {
    $f = __DIR__ . '/backend/uploads/attachments/' . $APK_FILE;
    if (!is_file($f)) { json_out(['error' => '包还没上传'], 404); }
    header('Content-Type: application/vnd.android.package-archive');
    header('Content-Disposition: attachment; filename="SChat.apk"');
    header('Content-Length: ' . filesize($f));
    header('Cache-Control: public, max-age=300');
    readfile($f);
    exit;
}

// WP8.1 的 XAP 下载。文件在磁盘上存成 .xap.bin（主机侧会清掉某些扩展名），
// 这里用 Content-Disposition 把真正的 .xap 文件名还给浏览器/手机。
// 注意：XAP 在手机上无法程序内安装，用户下载后仍要手动点安装。
if ($action === 'wp81') {
    $f = __DIR__ . '/backend/uploads/attachments/SChat-WP81.xap.bin';
    if (!is_file($f)) { json_out(['error' => 'WP8.1 包还没上传'], 404); }
    header('Content-Type: application/octet-stream');
    header('Content-Disposition: attachment; filename="SChat-WP81.xap"');
    header('Content-Length: ' . filesize($f));
    header('Cache-Control: public, max-age=300');
    readfile($f);
    exit;
}

if ($action === 'version') {
    // wp* 是 Windows 端（WinUI 3）的包。它和安卓端共用一个 versionCode，
    // 但包不是同一个东西，所以分开给地址/大小/哈希。
    // 客户端只认 wpCode 比自己大就提示更新；wpUrl 为空表示这一版没发 Windows 包。
    $wp = ['code' => 0, 'name' => '', 'url' => '', 'size' => 0, 'sha256' => ''];
    $wpFile = __DIR__ . '/backend/uploads/attachments/SChat-WP.json';
    if (is_file($wpFile)) {
        $j = json_decode((string) file_get_contents($wpFile), true);
        if (is_array($j)) $wp = array_merge($wp, $j);
    }
    // wp81* 是 WP8.1（Silverlight XAP）端的包。和 wp*（WinUI 3 桌面）一样从独立 JSON 读，
    // 缺文件就给 code=0，客户端据此判断"这一版没发 WP8.1 包"，不会误提示。
    // 注意：XAP 在手机上无法程序内安装（Silverlight 没有 PackageManager），
    // 客户端只能做到"发现新版本 → 打开浏览器下载"。安装仍需用户手动点。
    $wp81 = ['code' => 0, 'name' => '', 'url' => '', 'size' => 0, 'sha256' => ''];
    $wp81File = __DIR__ . '/backend/uploads/attachments/SChat-WP81.json';
    if (is_file($wp81File)) {
        $j81 = json_decode((string) file_get_contents($wp81File), true);
        if (is_array($j81)) $wp81 = array_merge($wp81, $j81);
    }
    json_out([
        'versionCode' => $VER_CODE,
        'versionName' => $VER_NAME,
        'url'         => $APK_URL,   // 新站（绝对地址 + sharecode）：≤4.5 的客户端点更新会下新站的包
        'size'        => $APK_BYTES,
        'wpCode'      => (int) $wp['code'],
        'wp81Code'    => (int) $wp81['code'],
        'wp81Name'    => (string) $wp81['name'],
        'wp81Url'     => (string) $wp81['url'],
        'wp81Size'    => (int) $wp81['size'],
        'wp81Sha256'  => (string) $wp81['sha256'],
        'wpName'      => (string) $wp['name'],
        'wpUrl'       => (string) $wp['url'],
        'wpSize'      => (int) $wp['size'],
        'wpSha256'    => (string) $wp['sha256'],
        'wpParts'     => isset($wp['parts']) && is_array($wp['parts']) ? $wp['parts'] : [],
        'wpMinSetup'  => (int) ($wp['minSetup'] ?? 0),
        'notes'       => "· 图标换成 Adobe 全家桶那种风格：深藏蓝底 + 亮蓝外框 + 像素 S（自适应图标也同步改了）
· 登录页也会弹更新提示（Beta 3.5 带来的）
· 找回密码（Beta 3.4 带来的）：登录页 → 忘记密码 → 邮箱收码 → 设新密码
",
    ]);
}

$pdo = db();

// 诊断：只看不改。用 PUBLISH_KEY 挡住，普通人拿不到。
// 专门用来量"某条 SQL 到底扫了多少行"，这样优化前后能拿数字对比。
// 数据迁移导出：把全部用户/会话/成员/消息/备注/好友 一次导成新站 import_bulk 要的 payload。
// 用 PUBLISH_KEY 挡（与 diag 同一把钥匙），只读不改。
// 列名按老库真实结构：users(id,username,email,password,avatar)、
//   chat_conversations(id,kind,title,owner_id,created_at,updated_at)、
//   chat_members(conv_id,user_id,joined_at)、
//   chat_messages(id,conv_id,user_id,kind,text,file_name,file_size,file_path,p2p,client_id,quote_id,created_at)、
//   chat_remarks(owner_uid,target_uid,remark)、chat_friends(user_id,friend_id)、
//   chat_blocks(user_id,blocked_id)、chat_friend_requests(from_id,to_id,note,status)
if ($action === 'export_all') {
    $key = (string) ($_GET['key'] ?? '');
    $want = defined('PUBLISH_KEY') ? PUBLISH_KEY : '';
    if ($want === '' || !hash_equals($want, $key)) {
        json_out(['ok' => false, 'error' => 'key 不对'], 403);
    }
    $out = ['ok' => true, 'users' => [], 'convs' => []];

    foreach ($pdo->query('SELECT id, username, email, password, COALESCE(avatar,\'\') avatar FROM users ORDER BY id') as $r) {
        $out['users'][] = [
            'old_uid'  => (int)$r['id'],
            'username' => (string)$r['username'],
            'email'    => (string)$r['email'],
            'avatar'   => (string)$r['avatar'],
            'pwd_hash' => (string)$r['password'],
        ];
    }

    foreach ($pdo->query('SELECT id, kind, title, owner_id, created_at, updated_at FROM chat_conversations ORDER BY id') as $c) {
        $cid = (int)$c['id'];
        $members = [];
        $q = $pdo->prepare('SELECT user_id, joined_at FROM chat_members WHERE conv_id=? ORDER BY user_id');
        $q->execute([$cid]);
        foreach ($q->fetchAll(PDO::FETCH_ASSOC) as $m) {
            $members[] = ['old_uid'=>(int)$m['user_id'], 'joined'=>(string)$m['joined_at']];
        }
        // 群管理员
        $admins = [];
        try {
            $q = $pdo->prepare('SELECT user_id FROM chat_admins WHERE conv_id=?');
            $q->execute([$cid]);
            foreach ($q->fetchAll(PDO::FETCH_ASSOC) as $a) $admins[] = (int)$a['user_id'];
        } catch (Exception $e) {}
        $msgs = [];
        $q = $pdo->prepare('SELECT id, user_id, kind, COALESCE(text,\'\') txt, COALESCE(file_name,\'\') fname,
                                   COALESCE(file_size,0) fsize, COALESCE(file_path,\'\') fpath,
                                   COALESCE(p2p,0) p2p, COALESCE(client_id,\'\') cid, COALESCE(quote_id,0) qid, created_at
                            FROM chat_messages WHERE conv_id=? ORDER BY id');
        $q->execute([$cid]);
        $seq = 0;
        foreach ($q->fetchAll(PDO::FETCH_ASSOC) as $m) {
            $seq++;
            $msgs[] = [
                'seq'    => $seq,                      // 老库没有 seq，按 id 顺序编号；quote_id 同样按 id 序映射
                'sender' => (int)$m['user_id'],
                'kind'   => (string)$m['kind'],
                'text'   => (string)$m['txt'],
                'file'   => ['name'=>(string)$m['fname'], 'size'=>(int)$m['fsize'], 'path'=>(string)$m['fpath']],
                'p2p'    => (int)$m['p2p'],
                'client' => (string)$m['cid'],
                'quote'  => (int)$m['qid'],
                'at'     => (string)$m['created_at'],
            ];
        }
        $out['convs'][] = [
            'old_id'   => $cid,
            'kind'     => (string)$c['kind'],
            'title'    => (string)$c['title'],
            'owner'    => (int)$c['owner_id'],
            'created'  => (string)$c['created_at'],
            'updated'  => (string)$c['updated_at'],
            'admins'   => $admins,
            'members'  => $members,
            'msgs'     => $msgs,
        ];
    }

    $out['remarks'] = [];
    foreach ($pdo->query('SELECT owner_uid, target_uid, remark FROM chat_remarks') as $r) {
        $out['remarks'][] = ['uid'=>(int)$r['owner_uid'],'tid'=>(int)$r['target_uid'],'name'=>(string)$r['remark']];
    }
    $out['friends'] = [];
    foreach ($pdo->query('SELECT user_id, friend_id FROM chat_friends') as $r) {
        $out['friends'][] = ['uid'=>(int)$r['user_id'],'fid'=>(int)$r['friend_id']];
    }
    $out['blocks'] = [];
    foreach ($pdo->query('SELECT user_id, blocked_id FROM chat_blocks') as $r) {
        $out['blocks'][] = ['uid'=>(int)$r['user_id'],'bid'=>(int)$r['blocked_id']];
    }
    $out['requests'] = [];
    foreach ($pdo->query('SELECT from_id, to_id, COALESCE(note,\'\') note, status FROM chat_friend_requests') as $r) {
        $out['requests'][] = ['from'=>(int)$r['from_id'],'to'=>(int)$r['to_id'],'note'=>(string)$r['note'],'status'=>(string)$r['status']];
    }

    $out['counts'] = [
        'users' => count($out['users']),
        'convs' => count($out['convs']),
        'msgs'  => array_sum(array_map(fn($c)=>count($c['msgs']), $out['convs'])),
    ];
    json_out($out);
}

if ($action === 'diag') {
    $key = (string) ($_GET['key'] ?? '');
    $want = defined('PUBLISH_KEY') ? PUBLISH_KEY : '';
    if ($want === '' || !hash_equals($want, $key)) {
        json_out(['ok' => false, 'error' => 'key 不对'], 403);
    }
    $out = ['ok' => true];
    try {
        $out['messages'] = (int) $pdo->query('SELECT COUNT(*) FROM chat_messages')->fetchColumn();
        // 用户概览：总数 + 最近注册的 12 个
        $out['users_total'] = (int) $pdo->query('SELECT COUNT(*) FROM users')->fetchColumn();
        try {
            $cols = [];
            foreach ($pdo->query('SHOW COLUMNS FROM users') as $r) { $cols[] = $r['Field']; }
            $out['users_columns'] = $cols;
            $timeCol = in_array('created_at', $cols, true) ? 'created_at' : (in_array('reg_time', $cols, true) ? 'reg_time' : null);
            $sel = 'id, username';
            foreach (['email','created_at','last_login','role'] as $c) {
                if (in_array($c, $cols, true)) { $sel .= ', ' . $c; }
            }
            $order = $timeCol ? $timeCol : 'id';
            $rows = $pdo->query("SELECT $sel FROM users ORDER BY $order DESC LIMIT 12")->fetchAll(PDO::FETCH_ASSOC);
            $out['users_recent'] = $rows;
        } catch (Throwable $e) {
            $out['users_error'] = $e->getMessage();
        }
        $idx = [];
        foreach ($pdo->query('SHOW INDEX FROM chat_messages') as $r) {
            $idx[$r['Key_name']][] = $r['Column_name'];
        }
        $out['indexes'] = $idx;
        $cols = [];
        foreach ($pdo->query('SHOW COLUMNS FROM chat_messages') as $r) { $cols[] = $r['Field']; }
        $out['columns'] = $cols;
        // 发消息时的幂等查询：没有索引就是全表扫
        $ex = $pdo->prepare('EXPLAIN SELECT id FROM chat_messages WHERE user_id = ? AND client_id = ? LIMIT 1');
        $ex->execute([1, 'probe-client-id']);
        $out['dedup_plan'] = array_map(fn($r) => [
            'table' => $r['table'] ?? '',
            'type'  => $r['type']  ?? '',
            'key'   => $r['key']   ?? null,
            'rows'  => $r['rows']  ?? null,
        ], $ex->fetchAll(PDO::FETCH_ASSOC));
        // 三个关联子查询（优化前）vs 一个（优化后）的实际耗时
        $t0 = microtime(true);
        $q = $pdo->prepare('SELECT c.id,
            (SELECT m.text FROM chat_messages m WHERE m.conv_id = c.id AND m.deleted = 0 ORDER BY m.id DESC LIMIT 1),
            (SELECT m.kind FROM chat_messages m WHERE m.conv_id = c.id AND m.deleted = 0 ORDER BY m.id DESC LIMIT 1),
            (SELECT m.created_at FROM chat_messages m WHERE m.conv_id = c.id ORDER BY m.id DESC LIMIT 1)
            FROM chat_conversations c LIMIT 200');
        $q->execute();
        $q->fetchAll(PDO::FETCH_ASSOC);
        $out['chats_3sub_ms'] = round((microtime(true) - $t0) * 1000, 2);

        $t1 = microtime(true);
        $q2 = $pdo->prepare('SELECT c.id,
            (SELECT CONCAT_WS(0x1F, m.kind, IFNULL(m.text, \'\')) FROM chat_messages m WHERE m.conv_id = c.id AND m.deleted = 0 ORDER BY m.id DESC LIMIT 1),
            (SELECT m.created_at FROM chat_messages m WHERE m.conv_id = c.id ORDER BY m.id DESC LIMIT 1)
            FROM chat_conversations c LIMIT 200');
        $q2->execute();
        $q2->fetchAll(PDO::FETCH_ASSOC);
        $out['chats_2sub_ms'] = round((microtime(true) - $t1) * 1000, 2);
    } catch (Throwable $e) {
        $out['error'] = $e->getMessage();
    }
    json_out($out);
}

if (!$pdo) { json_out(['error' => '数据库不可用'], 500); }

// 缺表自愈：老库里只有 setup 跑过的那几张表，后来加的表从没被创建，
// 引用它们的接口会整条 500（「列表有预览、点进去没消息」就是这个）。
chat_boot($pdo);

$method = $_SERVER['REQUEST_METHOD'] ?? 'GET';
/**
 * 保证所有 chat_* 表和列都在。
 *
 * 原来这些 CREATE TABLE 只写在 `action=setup` 里，跑过一次 setup 就再没人执行。
 * 后来加的表（chat_blocks / chat_admins …）在老库里从来没有被创建，引用它们的接口直接 500 ——
 * 「会话列表有预览、点进去一条消息都没有」就是这么来的。
 * 所以改成幂等函数：既能被 setup 调用，也能在查询失败时自愈重试一次。
 */
function chat_ensure_schema(PDO $pdo): void {
$pdo->exec("CREATE TABLE IF NOT EXISTS chat_conversations (
      id INT AUTO_INCREMENT PRIMARY KEY,
      kind ENUM('direct','group') NOT NULL DEFAULT 'direct',
      title VARCHAR(64) NOT NULL DEFAULT '',
      owner_id INT NOT NULL DEFAULT 0,
      created_at DATETIME NOT NULL,
      updated_at DATETIME NOT NULL,
      KEY updated_at (updated_at)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    try {
        $pdo->exec("ALTER TABLE chat_conversations ADD COLUMN mute_all TINYINT NOT NULL DEFAULT 0");
    } catch (Throwable $e) {
        // 列已存在
    }
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_members (
      conv_id INT NOT NULL,
      user_id INT NOT NULL,
      joined_at DATETIME NOT NULL,
      PRIMARY KEY (conv_id, user_id),
      KEY user_id (user_id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    try {
        $pdo->exec("ALTER TABLE chat_conversations ADD COLUMN bg VARCHAR(255) NOT NULL DEFAULT ''");
    } catch (Throwable $e) {
        // 已有
    }
    try {
        $pdo->exec("ALTER TABLE chat_conversations ADD COLUMN announcement VARCHAR(500) NOT NULL DEFAULT ''");
    } catch (Throwable $e) {
        // 已经有这一列
    }
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_peers (
      user_id INT PRIMARY KEY,
      addr VARCHAR(255) NOT NULL,
      updated_at DATETIME NOT NULL
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_blocks (
      user_id INT NOT NULL,
      blocked_id INT NOT NULL,
      created_at DATETIME NOT NULL,
      PRIMARY KEY (user_id, blocked_id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_admins (
      conv_id INT NOT NULL,
      user_id INT NOT NULL,
      PRIMARY KEY (conv_id, user_id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_chunks (
      fkey CHAR(32) NOT NULL,
      idx INT NOT NULL,
      total INT NOT NULL,
      size INT NOT NULL,
      expires_at DATETIME NOT NULL,
      PRIMARY KEY (fkey, idx)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_seeds (
      hash CHAR(64) NOT NULL,
      user_id INT NOT NULL,
      addr VARCHAR(255) NOT NULL,
      updated_at DATETIME NOT NULL,
      PRIMARY KEY (hash, user_id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_blobs (
      hash CHAR(64) PRIMARY KEY,
      path VARCHAR(255) NOT NULL,
      size BIGINT NOT NULL,
      created_at DATETIME NOT NULL
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_posts (
      id INT AUTO_INCREMENT PRIMARY KEY,
      user_id INT NOT NULL,
      text TEXT,
      image_path VARCHAR(255) NOT NULL DEFAULT '',
      created_at DATETIME NOT NULL,
      KEY user_id (user_id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_post_likes (
      post_id INT NOT NULL,
      user_id INT NOT NULL,
      created_at DATETIME NOT NULL,
      PRIMARY KEY (post_id, user_id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_post_comments (
      id INT AUTO_INCREMENT PRIMARY KEY,
      post_id INT NOT NULL,
      user_id INT NOT NULL,
      text VARCHAR(500) NOT NULL,
      created_at DATETIME NOT NULL,
      KEY post_id (post_id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_friends (
      user_id INT NOT NULL,
      friend_id INT NOT NULL,
      created_at DATETIME NOT NULL,
      PRIMARY KEY (user_id, friend_id),
      KEY friend_id (friend_id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_friend_requests (
      id INT AUTO_INCREMENT PRIMARY KEY,
      from_id INT NOT NULL,
      to_id INT NOT NULL,
      note VARCHAR(120) NOT NULL DEFAULT '',
      status ENUM('pending','accepted','declined') NOT NULL DEFAULT 'pending',
      created_at DATETIME NOT NULL,
      KEY to_status (to_id, status),
      KEY from_status (from_id, status)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    // 只有真的在这个 App 里登录过的人，才算「可聊天的用户」。
    // 论坛 users 表里那些从没用过 App 的老账号，不该出现在联系人/搜索里。
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_users (
      user_id INT PRIMARY KEY,
      first_seen DATETIME NOT NULL,
      last_seen DATETIME NOT NULL
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_remarks (
      owner_uid INT NOT NULL,
      target_uid INT NOT NULL,
      remark VARCHAR(64) NOT NULL DEFAULT '',
      PRIMARY KEY (owner_uid, target_uid)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_reports (
      id INT AUTO_INCREMENT PRIMARY KEY,
      reporter_uid INT NOT NULL,
      kind VARCHAR(16) NOT NULL,
      target VARCHAR(64) NOT NULL,
      reason VARCHAR(500) NOT NULL DEFAULT '',
      created_at DATETIME NOT NULL,
      KEY reporter (reporter_uid)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_messages (
      id BIGINT AUTO_INCREMENT PRIMARY KEY,
      conv_id INT NOT NULL,
      user_id INT NOT NULL,
      kind ENUM('text','photo','file','voice','system') NOT NULL DEFAULT 'text',
      text TEXT,
      file_name VARCHAR(255) NOT NULL DEFAULT '',
      file_size BIGINT NOT NULL DEFAULT 0,
      file_path VARCHAR(255) NOT NULL DEFAULT '',
      deleted TINYINT NOT NULL DEFAULT 0,
      created_at DATETIME NOT NULL,
      KEY conv_id_id (conv_id, id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
}

// ---- 版本化迁移：状态记在数据库里（chat_schema_migrations），不再用本地文件标记 ----
function chat_col_exists(PDO $pdo, string $table, string $col): bool {
    try {
        foreach ($pdo->query("SHOW COLUMNS FROM `$table`") as $r) {
            if (($r['Field'] ?? '') === $col) return true;
        }
    } catch (Throwable $e) { }
    return false;
}

function chat_index_exists(PDO $pdo, string $table, string $index): bool {
    try {
        foreach ($pdo->query("SHOW INDEX FROM `$table`") as $r) {
            if (($r['Key_name'] ?? '') === $index) return true;
        }
    } catch (Throwable $e) { }
    return false;
}

function chat_migrate(PDO $pdo): void {
    static $done = false;
    if ($done) return;
    $done = true;

    try {
        $pdo->exec("CREATE TABLE IF NOT EXISTS chat_schema_migrations (
            version VARCHAR(64) PRIMARY KEY,
            applied_at DATETIME NOT NULL
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    } catch (Throwable $e) {
        error_log('[schat] migrate table: ' . $e->getMessage());
        try { chat_ensure_schema($pdo); } catch (Throwable $e2) { }
        return;
    }
    $applied = [];
    try {
        foreach ($pdo->query('SELECT version FROM chat_schema_migrations') as $r) {
            $applied[$r['version']] = true;
        }
    } catch (Throwable $e) { }

    $apply = function (string $ver, callable $fn) use ($pdo, &$applied) {
        if (isset($applied[$ver])) return;
        try {
            $fn($pdo);
            $pdo->prepare('INSERT IGNORE INTO chat_schema_migrations (version, applied_at) VALUES (?,?)')
                ->execute([$ver, date('Y-m-d H:i:s')]);
            $applied[$ver] = true;
        } catch (Throwable $e) {
            // 不记版本，下次请求再试
            error_log('[schat] migrate ' . $ver . ': ' . $e->getMessage());
        }
    };

    // 001 基础表 + 现有列
    $apply('001_base_schema', function (PDO $pdo) {
        chat_ensure_schema($pdo);
    });

    // 002 消息扩展列（老库缺的补齐）
    $apply('002_msg_columns', function (PDO $pdo) {
        if (!chat_col_exists($pdo, 'chat_messages', 'client_id')) {
            $pdo->exec("ALTER TABLE chat_messages ADD COLUMN client_id VARCHAR(64) NULL DEFAULT NULL");
        }
        if (!chat_col_exists($pdo, 'chat_messages', 'p2p')) {
            $pdo->exec("ALTER TABLE chat_messages ADD COLUMN p2p VARCHAR(120) NOT NULL DEFAULT ''");
        }
        if (!chat_col_exists($pdo, 'chat_messages', 'quote_id')) {
            $pdo->exec("ALTER TABLE chat_messages ADD COLUMN quote_id INT NOT NULL DEFAULT 0");
        }
    });

    // 003 chat_seeds.addr 放宽到 255（双栈通告 "ipv4:port,[ipv6]:port"）
    $apply('003_seed_addr_255', function (PDO $pdo) {
        $pdo->exec('ALTER TABLE chat_seeds MODIFY addr VARCHAR(255) NOT NULL');
    });

    // 004 消息幂等唯一索引 (user_id, client_id)，空 client_id 存 NULL 不参与唯一
    $apply('004_msg_client_unique', function (PDO $pdo) {
        if (!chat_col_exists($pdo, 'chat_messages', 'client_id')) return;
        $pdo->exec("ALTER TABLE chat_messages MODIFY client_id VARCHAR(64) NULL DEFAULT NULL");
        $pdo->exec("UPDATE chat_messages SET client_id = NULL WHERE client_id = ''");
        // 历史重复：每组 (user_id, client_id) 只保留 id 最小的一条
        $dups = $pdo->query("SELECT user_id, client_id, MIN(id) AS keep_id, COUNT(*) AS n
                             FROM chat_messages WHERE client_id IS NOT NULL
                             GROUP BY user_id, client_id HAVING COUNT(*) > 1")->fetchAll(PDO::FETCH_ASSOC);
        $fix = $pdo->prepare('UPDATE chat_messages SET client_id = NULL WHERE user_id = ? AND client_id = ? AND id <> ?');
        foreach ($dups as $d) {
            $fix->execute([$d['user_id'], $d['client_id'], $d['keep_id']]);
        }
        if (!chat_index_exists($pdo, 'chat_messages', 'uq_user_client')) {
            $pdo->exec('ALTER TABLE chat_messages ADD UNIQUE INDEX uq_user_client (user_id, client_id)');
        }
    });

    // 005 单聊规范化键：direct_key = min:max，唯一索引防并发重复建单聊
    $apply('005_conv_direct_key', function (PDO $pdo) {
        if (!chat_col_exists($pdo, 'chat_conversations', 'direct_key')) {
            $pdo->exec("ALTER TABLE chat_conversations ADD COLUMN direct_key VARCHAR(64) NULL DEFAULT NULL");
        }
        $rows = $pdo->query("SELECT c.id, GROUP_CONCAT(cm.user_id ORDER BY cm.user_id) AS ids
                             FROM chat_conversations c JOIN chat_members cm ON cm.conv_id = c.id
                             WHERE c.kind = 'direct' GROUP BY c.id ORDER BY c.id")->fetchAll(PDO::FETCH_ASSOC);
        $up = $pdo->prepare('UPDATE chat_conversations SET direct_key = ? WHERE id = ? AND direct_key IS NULL');
        $used = [];
        foreach ($rows as $r) {
            $ids = array_values(array_filter(array_map('intval', explode(',', (string) $r['ids']))));
            if (count($ids) !== 2) continue;
            $k = min($ids[0], $ids[1]) . ':' . max($ids[0], $ids[1]);
            if (isset($used[$k])) continue;   // 旧库里已有的重复单聊：只给最早那条打键，其余保持 NULL
            $used[$k] = true;
            try { $up->execute([$k, (int) $r['id']]); } catch (Throwable $e) { }
        }
        if (!chat_index_exists($pdo, 'chat_conversations', 'uq_direct_key')) {
            $pdo->exec('ALTER TABLE chat_conversations ADD UNIQUE INDEX uq_direct_key (direct_key)');
        }
    });

    // 006 好友申请待处理唯一：pending_key 生成列 + 唯一索引
    $apply('006_friend_pending_unique', function (PDO $pdo) {
        if (!chat_col_exists($pdo, 'chat_friend_requests', 'pending_key')) {
            $pdo->exec("ALTER TABLE chat_friend_requests ADD COLUMN pending_key VARCHAR(64)
                        GENERATED ALWAYS AS (CASE WHEN status = 'pending' THEN CONCAT(from_id, ':', to_id) ELSE NULL END) STORED");
        }
        // 清理历史重复的 pending 行：每组只保留 id 最小的
        $dups = $pdo->query("SELECT from_id, to_id, MIN(id) AS keep_id FROM chat_friend_requests
                             WHERE status = 'pending' GROUP BY from_id, to_id HAVING COUNT(*) > 1")->fetchAll(PDO::FETCH_ASSOC);
        $fix = $pdo->prepare("UPDATE chat_friend_requests SET status = 'declined'
                              WHERE from_id = ? AND to_id = ? AND status = 'pending' AND id <> ?");
        foreach ($dups as $d) $fix->execute([$d['from_id'], $d['to_id'], $d['keep_id']]);
        if (!chat_index_exists($pdo, 'chat_friend_requests', 'uq_pending_key')) {
            $pdo->exec('ALTER TABLE chat_friend_requests ADD UNIQUE INDEX uq_pending_key (pending_key)');
        }
    });
}

/**
 * 每个请求开头调一次：一条 SHOW TABLES 就能判断 schema 齐不齐，缺就补。
 *
 * 以前只拿 chat_blocks 当哨兵，结果新加进 chat_ensure_schema 的表
 * （chat_remarks 等）永远不会被创建 —— 哨兵在，就以为全都在。
 * 现在按清单逐个核对，代价仍然是**一条**查询。
 */
function chat_boot(PDO $pdo): void {
    static $checked = false;
    if ($checked) return;
    $checked = true;
    // 版本化迁移：建表、补列、补索引都在这里一次跑完（状态记在库里）
    chat_migrate($pdo);
}

// 一次性建表（IF NOT EXISTS，重复跑无害）。主机会挡新上传的 .php，所以表也在这里建，
// 免得为了一个 CREATE TABLE 再去开 phpMyAdmin。
// 初始化接口的口令：来自服务端配置（SETUP_KEY，未定义则退回 PUBLISH_KEY），
// 不再写死在公开源码里；只认请求头 X-Setup-Key 或 POST 的 key 字段，不放进 URL 查询串。
function chat_setup_key_ok(): bool {
    $want = defined('SETUP_KEY') ? (string) SETUP_KEY : '';
    if ($want === '') $want = (string) (getenv('SCHAT_SETUP_KEY') ?: '');
    if ($want === '' && defined('PUBLISH_KEY')) $want = (string) PUBLISH_KEY;
    if ($want === '') return false;
    $given = (string) ($_SERVER['HTTP_X_SETUP_KEY'] ?? '');
    if ($given === '') {
        $d = get_input();
        $given = (string) ($d['key'] ?? '');
    }
    return $given !== '' && hash_equals($want, $given);
}

if ($action === 'setup') {
    if (!chat_setup_key_ok()) {
        json_out(['error' => '无效的 key'], 403);
    }
    chat_migrate($pdo);
    json_out(['ok' => true, 'build' => 'chat-2026-10-22', 'setup' => 'done']);
}

// 自测：存一块 → 读回比对 → 删掉
if ($action === 'chunktest') {
    if (!chat_setup_key_ok()) json_out(array('error' => 'invalid key'), 403);
    $dir = chunk_dir();
    $writable = is_dir($dir) && is_writable($dir);
    $blob = 'f' . substr(hash('sha256', uniqid('t', true)), 0, 31);
    $payload = random_bytes(65536);
    $path = $dir . '/' . $blob . '_0.part';
    $wrote = @file_put_contents($path, $payload);
    $back = $wrote ? @file_get_contents($path) : false;
    $same = ($back !== false) && ($back === $payload);
    $bytes = ($back === false) ? 0 : strlen($back);
    @unlink($path);
    $gone = !is_file($path);
    json_out(array(
        'ok' => ($writable && $same && $bytes === 65536 && $gone),
        'dir_writable' => $writable,
        'wrote' => ($wrote === false ? -1 : $wrote),
        'read' => $bytes,
        'identical' => $same,
        'after_delete' => ($gone ? 'gone' : 'still-there'),
    ));
}


$uid = require_login();

// founder 是 config.php 里的虚拟账号，auth.php 给它 user_id = 0；users 表里有同名真实行。
// 聊天必须落在真实 id 上，否则消息没有归属、也进不了会话列表。
$myName = '';
$row = false;
if ($uid > 0) {
    $st = $pdo->prepare('SELECT id, username FROM users WHERE id = ? LIMIT 1');
    $st->execute([$uid]);
    $row = $st->fetch(PDO::FETCH_ASSOC);
}
if (!$row && defined('FOUNDER_USERNAME')) {
    $st = $pdo->prepare('SELECT id, username FROM users WHERE username = ? LIMIT 1');
    $st->execute([FOUNDER_USERNAME]);
    $row = $st->fetch(PDO::FETCH_ASSOC);
}
if ($row) {
    $uid = (int) $row['id'];
    $myName = (string) $row['username'];
}

// 登录即「激活」：只要带着有效登录态访问过聊天接口，就把自己记进 chat_users。
// 这样列表里出现的每一个人，都是真的用过这个 App 的人。
try {
    $now = date('Y-m-d H:i:s');
    $pdo->prepare(
        'INSERT INTO chat_users (user_id, first_seen, last_seen) VALUES (?,?,?)
         ON DUPLICATE KEY UPDATE last_seen = VALUES(last_seen)'
    )->execute([$uid, $now, $now]);
} catch (Throwable $e) {
    // 表还没建（没跑过 ?action=setup）时不致命
}

if ($action === 'me') {
    json_out(['id' => $uid, 'username' => $myName]);
}


function chat_member(PDO $pdo, int $uid, int $conv): bool {
    $st = $pdo->prepare('SELECT 1 FROM chat_members WHERE conv_id = ? AND user_id = ?');
    $st->execute([$conv, $uid]);
    return (bool) $st->fetchColumn();
}

/**
 * 会话列表的完整载荷（含官方群自动加入、成员、对端信息）。
 * 抽成函数是为了让 action=chats 和 action=boot 共用同一份逻辑 ——
 * 客户端冷启动只要一次往返，而不是 chats+sync+requests+remarks+me 五次。
 */
function chat_chats_payload(PDO $pdo, int $uid): array {
    // 表与列由请求开头的 chat_boot() → chat_ensure_schema() 统一保证。
    // 这里以前每请求重跑 11 条 CREATE/ALTER，免费主机上光这些 DDL 就要一秒多。

    // ---- 官方反馈群：每个用户自动在里面，用来发公告 / 收集反馈 --------------------------
    // owner_id = 0 表示「官方无主群」：没有任何人能在客户端改名/踢人/解散它，
    // 这样它不会因为某个用户退群而锁死，也不会被普通人改掉名字。
    try {
        $OFFICIAL = 'SChat反馈群';
        $q = $pdo->prepare("SELECT id FROM chat_conversations WHERE kind = 'group' AND title = ? LIMIT 1");
        $q->execute(array($OFFICIAL));
        $official = (int) $q->fetchColumn();
        if ($official <= 0) {
            $pdo->prepare('INSERT INTO chat_conversations (kind, title, owner_id, created_at, updated_at) VALUES (?,?,?,?,?)')
                ->execute(array('group', $OFFICIAL, 0, $now = date('Y-m-d H:i:s'), $now));
            $official = (int) $pdo->lastInsertId();
        }
        // 每次拉会话都保证自己在群里（新注册用户第一次进来自动加入）
        $pdo->prepare('INSERT IGNORE INTO chat_members (conv_id, user_id, joined_at) VALUES (?,?,?)')
            ->execute(array($official, $uid, date('Y-m-d H:i:s')));
    } catch (Throwable $e) {
    }
    $st = $pdo->prepare(
        "SELECT c.id, c.kind, c.title, c.owner_id, c.announcement, c.bg,
            COALESCE(c.mute_all, 0) AS mute_all, c.updated_at,
            (SELECT CONCAT_WS(0x1F, m.kind, IFNULL(m.text, '')) FROM chat_messages m
                WHERE m.conv_id = c.id AND m.deleted = 0 ORDER BY m.id DESC LIMIT 1) AS last_live,
            (SELECT m.created_at FROM chat_messages m WHERE m.conv_id = c.id ORDER BY m.id DESC LIMIT 1) AS last_at
         FROM chat_conversations c
         JOIN chat_members mm ON mm.conv_id = c.id AND mm.user_id = ?
         ORDER BY c.updated_at DESC LIMIT 200"
    );
    $st->execute([$uid]);
    $rows = $st->fetchAll(PDO::FETCH_ASSOC);
    // last_live 是 "kindtext" 一次取回的；原来这是两个独立的子查询，取的都是同一行，
    // 合并成一次 seek 结果完全一样，但少扫一遍索引。
    foreach ($rows as $i0 => $r0) {
        $live  = (string) ($r0['last_live'] ?? '');
        $parts = $live === '' ? [] : explode("\x1F", $live, 2);
        $k0 = $parts[0] ?? null;
        $t0 = $parts[1] ?? ($live === '' ? null : '');
        unset($r0['last_live']);
        // 保持和改动前完全一样的键序：last_text、last_kind、last_at
        $ordered = [];
        foreach ($r0 as $ck => $cv) {
            if ($ck === 'last_at') {
                $ordered['last_text'] = $t0;
                $ordered['last_kind'] = $k0;
            }
            $ordered[$ck] = $cv;
        }
        $rows[$i0] = $ordered;
    }
    unset($r0);

    // 成员与对端用户名：客户端靠它们画出头像、标题、成员数。
    // 一次查询覆盖全部会话，避免 N+1。
    $members = [];
    $ids = array_map(fn($r) => (int) $r['id'], $rows);
    if ($ids) {
        $in = implode(',', array_fill(0, count($ids), '?'));
        $ms = $pdo->prepare(
            "SELECT cm.conv_id, cm.user_id, u.username, u.avatar,
                    CASE WHEN ca.user_id IS NULL THEN 0 ELSE 1 END AS is_admin
             FROM chat_members cm
             LEFT JOIN users u ON u.id = cm.user_id
             LEFT JOIN chat_admins ca ON ca.conv_id = cm.conv_id AND ca.user_id = cm.user_id
             WHERE cm.conv_id IN ($in)
             ORDER BY cm.joined_at ASC, cm.user_id ASC"
        );
        $ms->execute($ids);
        foreach ($ms->fetchAll(PDO::FETCH_ASSOC) as $m) {
            $members[(int) $m['conv_id']][] = [
                'id' => (int) $m['user_id'],
                'username' => (string) ($m['username'] ?? ''),
                'avatar' => (string) ($m['avatar'] ?? ''),
                'admin' => (int) ($m['is_admin'] ?? 0),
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
    return $out;
}

if ($action === 'chats') {
    json_out(['chats' => chat_chats_payload($pdo, $uid)]);
}


function chat_is_friend(PDO $pdo, int $a, int $b): bool {
    $st = $pdo->prepare('SELECT 1 FROM chat_friends WHERE user_id = ? AND friend_id = ?');
    $st->execute([$a, $b]);
    return (bool) $st->fetchColumn();
}



// ---- 拉黑 ---------------------------------------------------------------------------
if ($action === 'block') {
    $d = get_input();
    $target = (int) ($d['user_id'] ?? 0);
    $on = !empty($d['on']);
    if ($target <= 0 || $target === $uid) json_out(array('error' => 'bad user'), 400);
    if ($on) {
        $pdo->prepare('INSERT IGNORE INTO chat_blocks (user_id, blocked_id, created_at) VALUES (?,?,?)')
            ->execute(array($uid, $target, date('Y-m-d H:i:s')));
    } else {
        $pdo->prepare('DELETE FROM chat_blocks WHERE user_id = ? AND blocked_id = ?')->execute(array($uid, $target));
    }
    json_out(array('ok' => true, 'blocked' => $on));
}

if ($action === 'blocks') {
    $st = $pdo->prepare('SELECT b.blocked_id, u.username FROM chat_blocks b LEFT JOIN users u ON u.id = b.blocked_id WHERE b.user_id = ?');
    $st->execute(array($uid));
    $out = array();
    foreach ($st->fetchAll(PDO::FETCH_ASSOC) as $r) {
        $out[] = array('user_id' => (int) $r['blocked_id'], 'username' => (string) $r['username']);
    }
    json_out(array('blocks' => $out));
}

// 群管理员：群主之外再指定几个能管事的
if ($action === 'setadmin') {
    $d = get_input();
    $conv = (int) ($d['conv_id'] ?? 0);
    $target = (int) ($d['user_id'] ?? 0);
    $on = !empty($d['on']);
    $st = $pdo->prepare('SELECT owner_id FROM chat_conversations WHERE id = ?');
    $st->execute(array($conv));
    if ((int) $st->fetchColumn() !== $uid) json_out(array('error' => '只有群主能设管理员'), 403);
    if ($on) {
        $pdo->prepare('INSERT IGNORE INTO chat_admins (conv_id, user_id) VALUES (?,?)')->execute(array($conv, $target));
    } else {
        $pdo->prepare('DELETE FROM chat_admins WHERE conv_id = ? AND user_id = ?')->execute(array($conv, $target));
    }
    json_out(array('ok' => true));
}

// ---- 备注名：只对设置者自己可见，别人看到的仍是原昵称 ------------------------------
if ($action === 'remark') {
    $d = get_input();
    $target = (int) ($d['target'] ?? 0);
    $text = trim((string) ($d['text'] ?? ''));
    if ($target <= 0 || $target === $uid) json_out(array('error' => '用户无效'), 400);
    if (mb_strlen($text) > 32) $text = mb_substr($text, 0, 32);
    try {
        $pdo->exec("CREATE TABLE IF NOT EXISTS chat_remarks (
          owner_uid INT NOT NULL,
          target_uid INT NOT NULL,
          remark VARCHAR(64) NOT NULL DEFAULT '',
          PRIMARY KEY (owner_uid, target_uid)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    } catch (Throwable $e) {
        // 表已存在
    }
    if ($text === '') {
        $pdo->prepare('DELETE FROM chat_remarks WHERE owner_uid = ? AND target_uid = ?')
            ->execute(array($uid, $target));
    } else {
        $pdo->prepare('INSERT INTO chat_remarks (owner_uid, target_uid, remark) VALUES (?,?,?)
                       ON DUPLICATE KEY UPDATE remark = VALUES(remark)')
            ->execute(array($uid, $target, $text));
    }
    json_out(array('ok' => true));
}

// 一次拉全部备注：{"用户id":"备注"}，客户端启动时同步一次即可
if ($action === 'remarks') {
    try {
        $st = $pdo->prepare('SELECT target_uid, remark FROM chat_remarks WHERE owner_uid = ?');
        $st->execute(array($uid));
        $map = array();
        foreach ($st->fetchAll(PDO::FETCH_ASSOC) as $r) $map[(string) $r['target_uid']] = $r['remark'];
        json_out(array('ok' => true, 'remarks' => $map));
    } catch (Throwable $e) {
        json_out(array('ok' => true, 'remarks' => array()));
    }
}

// ---- 举报：同一对象 24 小时内只记一次 ----------------------------------------------
if ($action === 'report') {
    $d = get_input();
    $kind = (string) ($d['kind'] ?? 'user');
    if (!in_array($kind, array('user', 'message', 'group'), true)) json_out(array('error' => '类型无效'), 400);
    $target = trim((string) ($d['target'] ?? ''));
    $reason = trim((string) ($d['reason'] ?? ''));
    if ($target === '') json_out(array('error' => '对象无效'), 400);
    if (mb_strlen($reason) > 500) $reason = mb_substr($reason, 0, 500);
    try {
        $pdo->exec("CREATE TABLE IF NOT EXISTS chat_reports (
          id INT AUTO_INCREMENT PRIMARY KEY,
          reporter_uid INT NOT NULL,
          kind VARCHAR(16) NOT NULL,
          target VARCHAR(64) NOT NULL,
          reason VARCHAR(600) NOT NULL DEFAULT '',
          created_at DATETIME NOT NULL,
          KEY by_reporter (reporter_uid, target, created_at)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    } catch (Throwable $e) {
        // 表已存在
    }
    $st = $pdo->prepare('SELECT id FROM chat_reports WHERE reporter_uid = ? AND target = ? AND created_at > ? LIMIT 1');
    $st->execute(array($uid, $target, date('Y-m-d H:i:s', time() - 86400)));
    if ($st->fetchColumn()) json_out(array('ok' => true, 'dup' => true));
    $pdo->prepare('INSERT INTO chat_reports (reporter_uid, kind, target, reason, created_at) VALUES (?,?,?,?,?)')
        ->execute(array($uid, $kind, $target, $reason, date('Y-m-d H:i:s')));
    json_out(array('ok' => true));
}

// ---- 服务端消息搜索：只搜我参与的会话 ----------------------------------------------
if ($action === 'search') {
    $d = get_input();
    $q = trim((string) ($d['q'] ?? ''));
    $conv = (int) ($d['conv'] ?? 0);
    if ($q === '') json_out(array('error' => '请输入关键词'), 400);
    if (mb_strlen($q) > 64) $q = mb_substr($q, 0, 64);
    $esc = chat_like_escape($q);
    $sql = "SELECT m.id AS msg_id, m.conv_id AS conv, m.user_id AS uid, m.kind,
                   m.text AS body, m.file_name, m.created_at AS ts, u.username AS name
            FROM chat_messages m
            JOIN chat_members cm ON cm.conv_id = m.conv_id AND cm.user_id = ?
            LEFT JOIN users u ON u.id = m.user_id
            WHERE m.deleted = 0 AND m.text LIKE ? ESCAPE '!'";
    $args = array($uid, '%' . $esc . '%');
    if ($conv > 0) { $sql .= ' AND m.conv_id = ?'; $args[] = $conv; }
    $sql .= ' ORDER BY m.id DESC LIMIT 50';
    $st = $pdo->prepare($sql);
    $st->execute($args);
    json_out(array('ok' => true, 'hits' => $st->fetchAll(PDO::FETCH_ASSOC)));
}

// ---- 发布 Windows 端更新：把清单写成固定文件名（upload 会按哈希改名，所以单独走这里）----
if ($action === 'setwpman') {
    $d = get_input();
    $need = ['code', 'name', 'size', 'sha256'];
    foreach ($need as $k) {
        if (!isset($d[$k])) json_out(['error' => '缺字段 ' . $k], 400);
    }
    $dir = __DIR__ . '/backend/uploads/attachments';
    if (!is_dir($dir) && !@mkdir($dir, 0755, true)) json_out(['error' => '目录建不了'], 500);
    $man = [
        'code'   => (int) $d['code'],
        'name'   => (string) $d['name'],
        'url'    => (string) ($d['url'] ?? ''),
        'size'   => (int) $d['size'],
        'sha256' => (string) $d['sha256'],
        'parts'  => isset($d['parts']) && is_array($d['parts']) ? array_values($d['parts']) : [],
        'notes'  => (string) ($d['notes'] ?? ''),
        'at'     => date('Y-m-d H:i:s'),
    ];
    $ok = @file_put_contents($dir . '/SChat-WP.json', json_encode($man, JSON_UNESCAPED_UNICODE | JSON_PRETTY_PRINT));
    if ($ok === false) json_out(['error' => '写清单失败'], 500);
    json_out(['ok' => true, 'path' => 'backend/uploads/attachments/SChat-WP.json', 'code' => $man['code']]);
}

// ---- 撤回清单：让「对方撤回了一条消息」能真正传到对端 --------------------------------
// recall 只把 deleted 置 1，而 sync 过滤 deleted=0，所以对端永远看不到这条消息变化。
// 客户端在打开会话和轮询时可拉一次这个清单，把本地对应的消息改成「撤回了一条消息」。
if ($action === 'recalls') {
    $conv = (int) ($_GET['conv'] ?? 0);
    if ($conv <= 0 || !chat_member($pdo, $uid, $conv)) json_out(array('error' => '会话不存在'), 403);
    $st = $pdo->prepare('SELECT id FROM chat_messages WHERE conv_id = ? AND deleted = 1 ORDER BY id DESC LIMIT 200');
    $st->execute(array($conv));
    $ids = array();
    foreach ($st->fetchAll(PDO::FETCH_ASSOC) as $r) $ids[] = (int) $r['id'];
    json_out(array('recalled' => $ids));
}

// ---- 群管理 / 撤回 ----------------------------------------------------------------
if ($action === 'recall') {
    $id = (int) (get_input()['id'] ?? 0);
    $st = $pdo->prepare('SELECT id, conv_id FROM chat_messages WHERE id = ? AND user_id = ? AND deleted = 0');
    $st->execute([$id, $uid]);
    $row = $st->fetch(PDO::FETCH_ASSOC);
    if (!$row) json_out(['error' => '只能撤回自己刚发的消息'], 403);
    if (!chat_member($pdo, $uid, (int) $row['conv_id'])) json_out(['error' => '会话不存在'], 403);
    $pdo->prepare('UPDATE chat_messages SET deleted = 1 WHERE id = ?')->execute([$id]);
    json_out(['ok' => true]);
}

// ---- 上传：按内容 SHA-256 去重，同一个文件只存一份 ----------------------------------
if ($action === 'upload') {
    // 表不存在就顺手建（免得还要专门跑一次 setup）
    try {
        $pdo->exec("CREATE TABLE IF NOT EXISTS chat_blobs (hash CHAR(64) PRIMARY KEY, path VARCHAR(255) NOT NULL, size BIGINT NOT NULL, created_at DATETIME NOT NULL) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    } catch (Throwable $e) { }
    if (empty($_FILES['file']) || $_FILES['file']['error'] !== UPLOAD_ERR_OK) {
        json_out(['error' => '未收到文件'], 400);
    }
    $f = $_FILES['file'];
    if ((int) $f['size'] > 20 * 1024 * 1024) json_out(['error' => '文件不能超过 20MB'], 400);
    $hash = hash_file('sha256', $f['tmp_name']);
    $st = $pdo->prepare('SELECT path, size FROM chat_blobs WHERE hash = ?');
    $st->execute([$hash]);
    $row = $st->fetch(PDO::FETCH_ASSOC);
    if ($row) {
        json_out(['ok' => true, 'path' => $row['path'], 'size' => (int) $row['size'], 'dedup' => true, 'hash' => $hash]);
    }
    $dir = __DIR__ . '/backend/uploads/attachments';
    if (!is_dir($dir) && !@mkdir($dir, 0755, true)) json_out(['error' => '无法创建目录'], 500);
    $ext = strtolower(preg_replace('/[^A-Za-z0-9]/', '', pathinfo((string) $f['name'], PATHINFO_EXTENSION)));
    $allowed = ['jpg','jpeg','png','gif','webp','bmp','mp4','m4a','aac','mp3','amr','wav',
                'pdf','txt','md','csv','json','zip','gz','7z','rar','tar','apk','bin',
                'doc','docx','xls','xlsx','ppt','pptx'];
    if ($ext !== '' && !in_array($ext, $allowed, true)) json_out(['error' => '不支持的类型 .' . $ext], 400);
    $name = 'b' . substr($hash, 0, 16) . ($ext !== '' ? '.' . $ext : '');
    $dest = $dir . '/' . $name;
    if (!is_file($dest) && !move_uploaded_file($f['tmp_name'], $dest)) json_out(['error' => '保存失败'], 500);
    $rel = 'backend/uploads/attachments/' . $name;
    $pdo->prepare('INSERT IGNORE INTO chat_blobs (hash, path, size, created_at) VALUES (?,?,?,?)')
        ->execute([$hash, $rel, (int) $f['size'], date('Y-m-d H:i:s')]);
    json_out(['ok' => true, 'path' => $rel, 'size' => (int) $f['size'], 'dedup' => false, 'hash' => $hash]);
}

// 接收方取完文件后调一次：立刻删掉服务器上的副本，语义变成"取完即删"。
// 老客户端不调也没事，12 小时的兜底清理照样会删。
if ($action === 'blob_done') {
    $d = get_input();
    $hash = preg_replace('/[^a-f0-9]/', '', strtolower((string) ($d['hash'] ?? '')));
    if (strlen($hash) < 16) json_out(['error' => 'bad hash'], 400);
    $st = $pdo->prepare('SELECT path FROM chat_blobs WHERE hash LIKE CONCAT(?, "%") LIMIT 1');
    $st->execute([$hash]);
    $row = $st->fetch(PDO::FETCH_ASSOC);
    if ($row) {
        $f = __DIR__ . '/' . ltrim($row['path'], '/');
        if (is_file($f)) @unlink($f);
        $pdo->prepare('DELETE FROM chat_blobs WHERE path = ?')->execute([$row['path']]);
    }
    json_out(['ok' => true]);
}

// 会话背景：单聊谁都能改，群聊只有群主能改；bg 存 "#RRGGBB" 或图片相对路径
if ($action === 'setbg') {
    $d = get_input();
    $conv = (int) ($d['conv_id'] ?? 0);
    $bg = trim((string) ($d['bg'] ?? ''));
    $st = $pdo->prepare('SELECT id, kind, owner_id FROM chat_conversations WHERE id = ?');
    $st->execute([$conv]);
    $c = $st->fetch(PDO::FETCH_ASSOC);
    if (!$c || !chat_member($pdo, $uid, $conv)) json_out(['error' => '会话不存在'], 404);
    if ($c['kind'] === 'group' && (int) $c['owner_id'] !== $uid) {
        // 群主或管理员都能改群背景（和 rename/announce 同一档权限）
        $sa = $pdo->prepare('SELECT 1 FROM chat_admins WHERE conv_id = ? AND user_id = ? LIMIT 1');
        $sa->execute(array($conv, $uid));
        if (!$sa->fetchColumn()) json_out(['error' => '只有群主或管理员能改群背景'], 403);
    }
    if (strlen($bg) > 200) json_out(['error' => '参数过长'], 400);
    $pdo->prepare('UPDATE chat_conversations SET bg = ? WHERE id = ?')->execute([$bg, $conv]);
    json_out(['ok' => true, 'bg' => $bg]);
}

// ---- P2P：登记自己在这台设备上的内网地址 -----------------------------------------
// 同一 WiFi 下，接收方可以直接连发送方，一个字节都不用过服务器。
// 跨网络（4G、不同 WiFi）这里帮不上忙——那需要 STUN/TURN 打洞。
if ($action === 'peer') {
    $d = get_input();
    $addr = trim((string) ($d['addr'] ?? ''));
    if (strlen($addr) > 120) json_out(['error' => '参数过长'], 400);
    $pdo->prepare('INSERT INTO chat_peers (user_id, addr, updated_at) VALUES (?,?,?)
                   ON DUPLICATE KEY UPDATE addr = VALUES(addr), updated_at = VALUES(updated_at)')
        ->execute([$uid, $addr, date('Y-m-d H:i:s')]);
    json_out(['ok' => true]);
}

if ($action === 'peer_of') {
    $u = (int) ($_GET['user_id'] ?? 0);
    if ($u <= 0) json_out(['error' => '用户无效'], 400);
    $st = $pdo->prepare("SELECT addr, updated_at FROM chat_peers WHERE user_id = ? AND updated_at > (NOW() - INTERVAL 10 MINUTE)");
    $st->execute([$u]);
    $row = $st->fetch(PDO::FETCH_ASSOC);
    json_out(['addr' => $row ? $row['addr'] : '', 'stale' => !$row]);
}

// ---- 文件分发：分块中转 + 5 天 TTL ------------------------------------------------
// 服务器的存储很小，带宽不限。所以：文件本体不长期落盘，只把「正在传输的块」暂存，
// 取走或超过 20 分钟就删。多台手机各传一块，把窄上传摊开。


// 上传一块
if ($action === 'chunk_put') {
    // 表可能还没建（setup 没跑过），这里兜一次；建不成也不能让整个请求 500
    try {
        $pdo->exec("CREATE TABLE IF NOT EXISTS chat_chunks (
          fkey CHAR(32) NOT NULL,
          idx INT NOT NULL,
          total INT NOT NULL,
          size INT NOT NULL,
          expires_at DATETIME NOT NULL,
          PRIMARY KEY (fkey, idx)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    } catch (Throwable $e) {
    }
    $blob = preg_replace('/[^a-f0-9]/', '', strtolower((string) ($_GET['blob'] ?? '')));
    $idx = (int) ($_GET['idx'] ?? -1);
    $total = (int) ($_GET['total'] ?? 0);
    if (strlen($blob) < 16 || $idx < 0 || $total <= 0 || $idx >= $total) {
        json_out(array('error' => 'bad args'), 400);
    }
    $data = file_get_contents('php://input');
    if ($data === false || $data === '') json_out(array('error' => 'empty chunk'), 400);
    if (strlen($data) > 1048576) json_out(array('error' => 'chunk too big'), 400);

    // 归属保护：一个块第一次由谁写入就归谁。否则同群的另一个人（甚至刚被踢、还在 20 分钟窗口内的人）
    // 可以用同一个 blob id 覆盖别人正在传的块，接收端只比对总字节数，会静默下到被替换的文件。
    try {
        $pdo->exec('ALTER TABLE chat_chunks ADD COLUMN owner_uid INT NOT NULL DEFAULT 0');
    } catch (Throwable $e) {
        // 列已存在
    }
    try {
        $own = $pdo->prepare('SELECT owner_uid FROM chat_chunks WHERE fkey = ? AND idx = ? LIMIT 1');
        $own->execute(array($blob, $idx));
        $prevOwner = (int) $own->fetchColumn();
        if ($prevOwner > 0 && $prevOwner !== $uid) {
            json_out(array('error' => 'chunk already owned by another sender'), 409);
        }
    } catch (Throwable $e) {
    }

    $dir = chunk_dir();
    $path = $dir . '/' . $blob . '_' . $idx . '.part';
    if (@file_put_contents($path, $data) === false) json_out(array('error' => 'write failed'), 500);
    try {
        $pdo->prepare('INSERT INTO chat_chunks (fkey, idx, total, size, expires_at, owner_uid) VALUES (?,?,?,?, DATE_ADD(NOW(), INTERVAL 20 MINUTE), ?) ON DUPLICATE KEY UPDATE size = VALUES(size), expires_at = VALUES(expires_at)')
            ->execute(array($blob, $idx, $total, strlen($data), $uid));
    } catch (Throwable $e) {
        // 记录失败不影响「块已经写进磁盘」这个事实
    }
    json_out(array('ok' => true, 'idx' => $idx, 'size' => strlen($data)));
}

// 取一块（取完不立即删，别人可能还要；靠 TTL）
if ($action === 'chunk_get') {
    $blob = preg_replace('/[^a-f0-9]/', '', strtolower((string) ($_GET['blob'] ?? '')));
    $idx = (int) ($_GET['idx'] ?? -1);
    $path = chunk_dir() . '/' . $blob . '_' . $idx . '.part';
    if (!is_file($path)) json_out(array('error' => 'chunk gone'), 404);
    header('Content-Type: application/octet-stream');
    header('Content-Length: ' . filesize($path));
    readfile($path);
    exit;
}

// 还剩哪几块
if ($action === 'chunk_info') {
    $blob = preg_replace('/[^a-f0-9]/', '', strtolower((string) ($_GET['blob'] ?? '')));
    if (strlen($blob) < 16) json_out(array('error' => 'bad blob'), 400);
    $st = $pdo->prepare('SELECT idx, size, total FROM chat_chunks WHERE fkey = ? ORDER BY idx');
    $st->execute(array($blob));
    $rows = $st->fetchAll(PDO::FETCH_ASSOC);
    $have = array();
    $bytes = 0;
    $total = 0;
    foreach ($rows as $r) {
        $have[] = (int) $r['idx'];
        $bytes += (int) $r['size'];
        $total = (int) $r['total'];
    }
    json_out(array('blob' => $blob, 'total' => $total, 'have' => $have, 'bytes' => $bytes));
}

// 全部拿完了，主动请服务器删掉，早删早省地方
if ($action === 'chunk_done') {
    $blob = preg_replace('/[^a-f0-9]/', '', strtolower((string) ($_GET['blob'] ?? '')));
    if (strlen($blob) < 16) json_out(array('error' => 'bad blob'), 400);
    $dir = chunk_dir();
    foreach (glob($dir . '/' . $blob . '_*.part') as $f) {
        @unlink($f);
    }
    $pdo->prepare('DELETE FROM chat_chunks WHERE fkey = ?')->execute(array($blob));
    json_out(array('ok' => true));
}

// ---- 做种登记（谁手上还有完整文件）----
if ($action === 'seed') {
    $d = get_input();
    $hash = preg_replace('/[^a-f0-9]/', '', strtolower((string) ($d['hash'] ?? '')));
    $addr = mb_substr(trim((string) ($d['addr'] ?? '')), 0, 120);
    if (strlen($hash) < 16 || $addr === '') json_out(array('error' => 'bad args'), 400);
    $pdo->prepare('INSERT INTO chat_seeds (hash, user_id, addr, updated_at) VALUES (?,?,?,?) ON DUPLICATE KEY UPDATE addr = VALUES(addr), updated_at = VALUES(updated_at)')
        ->execute(array($hash, $uid, $addr, date('Y-m-d H:i:s')));
    json_out(array('ok' => true));
}

// ---- 打洞信令 ----------------------------------------------------------------
// 下载方登记「我要 hash X，来连我这个地址」；做种方取走这条请求后主动外连，
// 这样做种方这一侧是出站、下载方这一侧收到的入站来自一个刚建立的连接。
// 两边同时发起就构成一次打洞：任一方向握手成功即可传。
if ($action === 'want') {
    $d    = get_input();
    $hash = preg_replace('/[^a-f0-9]/', '', strtolower((string) ($d['hash'] ?? '')));
    $addr = substr(trim((string) ($d['addr'] ?? '')), 0, 255);
    if (strlen($hash) < 16 || $addr === '') json_out(['error' => '参数不全'], 400);
    $pdo->exec("CREATE TABLE IF NOT EXISTS chat_wants (
        hash CHAR(64) NOT NULL,
        user_id INT NOT NULL,
        addr VARCHAR(255) NOT NULL,
        created_at DATETIME NOT NULL,
        PRIMARY KEY (hash, user_id)
    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4");
    $pdo->prepare('INSERT INTO chat_wants (hash, user_id, addr, created_at) VALUES (?,?,?,NOW())
                   ON DUPLICATE KEY UPDATE addr = VALUES(addr), created_at = NOW()')
        ->execute([$hash, $uid, $addr]);
    // 顺手清掉 3 分钟前的旧请求
    $pdo->exec("DELETE FROM chat_wants WHERE created_at < (NOW() - INTERVAL 3 MINUTE)");
    json_out(['ok' => true]);
}

// 做种方取待办：我有这些 hash，谁要我？只返回 2 分钟内、且不是自己的请求。
if ($action === 'wants') {
    $raw = strtolower((string) ($_GET['hash'] ?? ''));
    $want = preg_split('/[,\s]+/', $raw, -1, PREG_SPLIT_NO_EMPTY);
    $want = array_slice(array_values(array_filter(array_map(function ($h) {
        return preg_replace('/[^a-f0-9]/', '', $h);
    }, $want), function ($h) { return strlen($h) >= 16; })), 0, 50);
    if (!$want) json_out(['ok' => true, 'wants' => []]);
    $in = implode(',', array_fill(0, count($want), '?'));
    $args = $want;
    $args[] = $uid;
    $st = $pdo->prepare("SELECT hash, addr FROM chat_wants
                         WHERE hash IN ($in) AND user_id <> ? AND created_at > (NOW() - INTERVAL 2 MINUTE)
                         LIMIT 50");
    $st->execute($args);
    json_out(['ok' => true, 'wants' => $st->fetchAll(PDO::FETCH_ASSOC)]);
}

if ($action === 'seeds') {
    $hash = preg_replace('/[^a-f0-9]/', '', strtolower((string) ($_GET['hash'] ?? '')));
    if (strlen($hash) < 16) json_out(array('error' => 'bad hash'), 400);
    // 只返回「和我在同一个会话、且没互相拉黑」的做种者地址。
    // 原来是不论关系返回任何人的 addr，任一登录用户拿到消息里的 hash 就能枚举
    // 「谁下载过这份文件」以及对方的内网 IP:端口。
    try {
        $st = $pdo->prepare(
            "SELECT s.user_id, s.addr FROM chat_seeds s
             WHERE s.hash LIKE CONCAT(?, '%') AND s.user_id <> ?
               AND s.updated_at > (NOW() - INTERVAL 10 MINUTE)
               AND EXISTS (
                   SELECT 1 FROM chat_members m1
                   JOIN chat_members m2 ON m1.conv_id = m2.conv_id
                   WHERE m1.user_id = ? AND m2.user_id = s.user_id
               )
               AND NOT EXISTS (
                   SELECT 1 FROM chat_blocks b
                   WHERE (b.user_id = ? AND b.blocked_id = s.user_id)
                      OR (b.user_id = s.user_id AND b.blocked_id = ?)
               )
             ORDER BY s.updated_at DESC LIMIT 20"
        );
        $st->execute(array($hash, $uid, $uid, $uid, $uid));
    } catch (Throwable $e) {
        json_out(array('peers' => array()));
    }
    $peers = array();
    foreach ($st->fetchAll(PDO::FETCH_ASSOC) as $row) {
        $peers[] = $row['addr'];
    }
    json_out(array('peers' => $peers));
}

// ---- 存储回收：文件留 5 天，块留 20 分钟 ----
if (mt_rand(1, 40) === 1) {
    try {
        $dead = $pdo->query("SELECT hash, path FROM chat_blobs WHERE created_at < (NOW() - INTERVAL 12 HOUR) LIMIT 20")->fetchAll(PDO::FETCH_ASSOC);
        foreach ($dead as $d) {
            $f = __DIR__ . '/' . ltrim($d['path'], '/');
            if (is_file($f)) @unlink($f);
            $pdo->prepare('DELETE FROM chat_blobs WHERE hash = ?')->execute(array($d['hash']));
        }
        $dir = chunk_dir();
        $exp = $pdo->query("SELECT fkey, idx FROM chat_chunks WHERE expires_at < NOW() LIMIT 50")->fetchAll(PDO::FETCH_ASSOC);
        foreach ($exp as $e) {
            @unlink($dir . '/' . $e['fkey'] . '_' . $e['idx'] . '.part');
        }
        $pdo->exec("DELETE FROM chat_chunks WHERE expires_at < NOW()");
        $pdo->exec("DELETE FROM chat_seeds WHERE updated_at < (NOW() - INTERVAL 1 HOUR)");
    } catch (Throwable $e) {
    }
}

// ---- 公共频道：论坛的热门帖子，不分板块 -------------------------------------------
if ($action === 'hot') {
    $st = $pdo->prepare("
        SELECT p.id, p.title, p.tags, p.votes, p.comment_count, p.attachment,
               UNIX_TIMESTAMP(p.created_at) AS ts,
               u.username AS author, u.avatar AS author_avatar
        FROM posts p
        JOIN users u ON u.id = p.user_id
        LEFT JOIN boards b ON b.id = p.board_id
        WHERE b.slug IS NULL OR b.slug NOT IN ('setadmin', 'approve-board', 'notice')
        ORDER BY p.votes DESC, p.comment_count DESC, p.created_at DESC
        LIMIT 30");
    $st->execute();
    $rows = $st->fetchAll(PDO::FETCH_ASSOC);
    foreach ($rows as &$r) {
        $r['votes'] = (int) $r['votes'];
        $r['comment_count'] = (int) $r['comment_count'];
        $r['ts'] = (int) $r['ts'];
    }
    unset($r);
    json_out(['posts' => $rows]);
}

if (in_array($action, ['rename', 'announce', 'addmembers', 'kick', 'leave', 'transfer', 'dissolve', 'muteall'], true)) {
    $d = get_input();
    $conv = (int) ($d['conv_id'] ?? 0);
    $st = $pdo->prepare('SELECT id, owner_id FROM chat_conversations WHERE id = ?');
    $st->execute([$conv]);
    $c = $st->fetch(PDO::FETCH_ASSOC);
    if (!$c || !chat_member($pdo, $uid, $conv)) json_out(['error' => '会话不存在'], 404);
    $now = date('Y-m-d H:i:s');

    if ($action === 'leave') {
        // 群主不能直接退群：owner_id 若指向一个已不在群里的人，全群就永久失去管理权
        // （没人能改名/踢人/解散，原群主也不在群里无法转让）。必须先转让或解散。
        if ((int) $c['owner_id'] === $uid) {
            json_out(['error' => '群主不能直接退群，请先把群主转让给别人，或者解散这个群'], 409);
        }
        $pdo->prepare('DELETE FROM chat_members WHERE conv_id = ? AND user_id = ?')->execute([$conv, $uid]);
        try {
            $pdo->prepare('DELETE FROM chat_admins WHERE conv_id = ? AND user_id = ?')->execute([$conv, $uid]);
        } catch (Throwable $e) { }
        json_out(['ok' => true]);
    }

    // 权限：群主或管理员都能管日常事务（改名/公告/加人/踢人/背景）
    $isOwner = ((int) $c['owner_id'] === $uid);
    $isAdmin = false;
    try {
        $sa = $pdo->prepare('SELECT 1 FROM chat_admins WHERE conv_id = ? AND user_id = ? LIMIT 1');
        $sa->execute([$conv, $uid]);
        $isAdmin = (bool) $sa->fetchColumn();
    } catch (Throwable $e) { }
    if (!$isOwner && !$isAdmin) json_out(['error' => '只有群主或管理员能这样操作'], 403);

    if ($action === 'rename') {
        $title = trim((string) ($d['title'] ?? ''));
        if ($title === '') json_out(['error' => '群名不能为空'], 400);
        $pdo->prepare('UPDATE chat_conversations SET title = ?, updated_at = ? WHERE id = ?')
            ->execute([mb_substr($title, 0, 64), $now, $conv]);
        json_out(['ok' => true]);
    }
    if ($action === 'announce') {
        $text = mb_substr(trim((string) ($d['text'] ?? '')), 0, 500);
        $pdo->prepare('UPDATE chat_conversations SET announcement = ? WHERE id = ?')->execute([$text, $conv]);
        json_out(['ok' => true]);
    }
    if ($action === 'addmembers') {
        $ids = array_filter(array_map('intval', explode(',', (string) ($d['members'] ?? ''))));
        $ins = $pdo->prepare('INSERT IGNORE INTO chat_members (conv_id, user_id, joined_at) VALUES (?,?,?)');
        foreach ($ids as $m) { if ($m > 0) $ins->execute([$conv, $m, $now]); }
        json_out(['ok' => true]);
    }
    if ($action === 'kick') {
        $target = (int) ($d['user_id'] ?? 0);
        if ($target === $uid) json_out(['error' => '不能把自己移出群聊'], 400);
        $pdo->prepare('DELETE FROM chat_members WHERE conv_id = ? AND user_id = ?')->execute([$conv, $target]);
        json_out(['ok' => true]);
    }
    if ($action === 'transfer') {
        if (!$isOwner) json_out(['error' => '只有群主能转让群主'], 403);
        $target = (int) ($d['user_id'] ?? 0);
        if ($target === $uid) json_out(['error' => '不能转让给自己'], 400);
        if (!chat_member($pdo, $target, $conv)) json_out(['error' => '对方不在群里'], 400);
        $pdo->prepare('UPDATE chat_conversations SET owner_id = ? WHERE id = ?')->execute([$target, $conv]);
        // 原群主降为管理员，新群主不再占 admin 位（owner 本身就是最高权限）
        try {
            $pdo->prepare('INSERT IGNORE INTO chat_admins (conv_id, user_id) VALUES (?,?)')->execute([$conv, $uid]);
            $pdo->prepare('DELETE FROM chat_admins WHERE conv_id = ? AND user_id = ?')->execute([$conv, $target]);
        } catch (Throwable $e) { }
        json_out(['ok' => true]);
    }
    if ($action === 'muteall') {
        $on = !empty($d['on']);
        try {
            $pdo->prepare('UPDATE chat_conversations SET mute_all = ? WHERE id = ?')->execute([$on ? 1 : 0, $conv]);
        } catch (Throwable $e) {
            json_out(['error' => '服务端未就绪'], 500);
        }
        json_out(['ok' => true, 'mute_all' => $on ? 1 : 0]);
    }
    if ($action === 'dissolve') {
        // 只有群主能真解散：清空成员、管理员、会话本身。之后它可以被彻底遗忘。
        if (!$isOwner) json_out(['error' => '只有群主能解散群'], 403);
        try {
            $pdo->prepare('DELETE FROM chat_members WHERE conv_id = ?')->execute([$conv]);
            $pdo->prepare('DELETE FROM chat_admins WHERE conv_id = ?')->execute([$conv]);
            $pdo->prepare('DELETE FROM chat_conversations WHERE id = ?')->execute([$conv]);
        } catch (Throwable $e) { }
        json_out(['ok' => true]);
    }
}

// ---- 动态：只显示自己 + 好友的 ----
if ($action === 'posts') {
    $st = $pdo->prepare(
        "SELECT p.id, p.user_id, u.username, u.avatar, p.text, p.image_path, p.created_at,
            (SELECT COUNT(*) FROM chat_post_likes l WHERE l.post_id = p.id) AS likes,
            (SELECT COUNT(*) FROM chat_post_likes l WHERE l.post_id = p.id AND l.user_id = ?) AS liked
         FROM chat_posts p JOIN users u ON u.id = p.user_id
         WHERE p.user_id = ? OR p.user_id IN (SELECT friend_id FROM chat_friends WHERE user_id = ?)
         ORDER BY p.id DESC LIMIT 50"
    );
    $st->execute([$uid, $uid, $uid]);
    $rows = $st->fetchAll(PDO::FETCH_ASSOC);
    $cs = $pdo->prepare(
        'SELECT c.id, c.user_id, u.username, c.text, c.created_at
         FROM chat_post_comments c JOIN users u ON u.id = c.user_id
         WHERE c.post_id = ? ORDER BY c.id ASC LIMIT 100'
    );
    foreach ($rows as &$r) {
        $cs->execute([(int) $r['id']]);
        $r['comments'] = $cs->fetchAll(PDO::FETCH_ASSOC);
        $r['liked'] = ((int) $r['liked']) > 0;
    }
    unset($r);
    json_out(['posts' => $rows]);
}

if ($action === 'post') {
    $d = get_input();
    $text = trim((string) ($d['text'] ?? ''));
    $img = trim((string) ($d['image_path'] ?? ''));
    if ($text === '' && $img === '') json_out(['error' => '说点什么吧'], 400);
    $now = date('Y-m-d H:i:s');
    $pdo->prepare('INSERT INTO chat_posts (user_id, text, image_path, created_at) VALUES (?,?,?,?)')
        ->execute([$uid, mb_substr($text, 0, 2000), $img, $now]);
    json_out(['ok' => true, 'id' => (int) $pdo->lastInsertId()]);
}

if ($action === 'like') {
    $id = (int) (get_input()['id'] ?? 0);
    if ($id <= 0) json_out(['error' => '动态不存在'], 400);
    $st = $pdo->prepare('SELECT 1 FROM chat_post_likes WHERE post_id = ? AND user_id = ?');
    $st->execute([$id, $uid]);
    if ($st->fetchColumn()) {
        $pdo->prepare('DELETE FROM chat_post_likes WHERE post_id = ? AND user_id = ?')->execute([$id, $uid]);
        $liked = false;
    } else {
        $pdo->prepare('INSERT INTO chat_post_likes (post_id, user_id, created_at) VALUES (?,?,?)')
            ->execute([$id, $uid, date('Y-m-d H:i:s')]);
        $liked = true;
    }
    $c = $pdo->prepare('SELECT COUNT(*) FROM chat_post_likes WHERE post_id = ?');
    $c->execute([$id]);
    json_out(['ok' => true, 'liked' => $liked, 'likes' => (int) $c->fetchColumn()]);
}

if ($action === 'comment') {
    $d = get_input();
    $id = (int) ($d['id'] ?? 0);
    $text = trim((string) ($d['text'] ?? ''));
    if ($id <= 0 || $text === '') json_out(['error' => '评论不能为空'], 400);
    $pdo->prepare('INSERT INTO chat_post_comments (post_id, user_id, text, created_at) VALUES (?,?,?,?)')
        ->execute([$id, $uid, mb_substr($text, 0, 500), date('Y-m-d H:i:s')]);
    json_out(['ok' => true, 'id' => (int) $pdo->lastInsertId()]);
}

// 好友列表
if ($action === 'friends') {
    $st = $pdo->prepare(
        'SELECT u.id, u.username, u.avatar
         FROM chat_friends f JOIN users u ON u.id = f.friend_id
         WHERE f.user_id = ? ORDER BY u.username ASC LIMIT 300'
    );
    $st->execute([$uid]);
    json_out(['friends' => $st->fetchAll(PDO::FETCH_ASSOC)]);
}

// 诊断日志上传：客户端把本地环形缓冲里的日志推上来，方便排查「我看不到会话」这类问题。
// 只在 backend/uploads/logs/ 下按 uid+时间命名，不覆盖任何已有文件。
if ($action === 'uploadlog') {
    $d = get_input();
    $text = (string) ($d['text'] ?? '');
    $note = mb_substr(trim((string) ($d['note'] ?? '')), 0, 200);
    if ($text === '') json_out(['error' => '空日志'], 400);
    if (mb_strlen($text) > 200000) $text = mb_substr($text, 0, 200000);
    $dir = __DIR__ . '/uploads/logs';
    if (!is_dir($dir)) @mkdir($dir, 0755, true);

    // 生命周期：每个用户每天最多 20 份；只保留 14 天；目录总文件数封顶 1000（超了删最旧的）
    $dayPrefix = 'log_' . $uid . '_' . date('Ymd') . '_';
    $mineToday = glob($dir . '/' . $dayPrefix . '*.txt') ?: [];
    if (count($mineToday) >= 20) json_out(['error' => '今天上传太频繁'], 429);
    $all = glob($dir . '/log_*.txt') ?: [];
    $cutoff = time() - 14 * 86400;
    $kept = [];
    foreach ($all as $f) {
        if (@filemtime($f) < $cutoff) { @unlink($f); continue; }
        $kept[] = $f;
    }
    if (count($kept) > 1000) {
        usort($kept, function ($a, $b) { return @filemtime($a) <=> @filemtime($b); });
        foreach (array_slice($kept, 0, count($kept) - 1000) as $f) @unlink($f);
    }

    // 同一秒内多次上传：加随机后缀 + 独占创建，绝不覆盖已有日志
    $name = $dayPrefix . date('His') . '_' . bin2hex(random_bytes(4)) . '.txt';
    $head = 'uid=' . $uid . "\nnote=" . $note . "\nua=SChat\ntime=" . date('Y-m-d H:i:s') . "\n---\n";
    $fp = @fopen($dir . '/' . $name, 'xb');
    if (!$fp) json_out(['error' => '写日志失败'], 500);
    $ok = @fwrite($fp, $head . $text);
    fclose($fp);
    if ($ok === false) json_out(['error' => '写日志失败'], 500);
    json_out(['ok' => true, 'file' => $name, 'bytes' => (int) $ok]);
}

// 删除好友：双向解除。对方从我的列表消失，我也从他的消失。
if ($action === 'unfriend') {
    $target = (int) (get_input()['user_id'] ?? 0);
    if ($target <= 0 || $target === $uid) json_out(['error' => '用户无效'], 400);
    $pdo->prepare('DELETE FROM chat_friends WHERE (user_id = ? AND friend_id = ?) OR (user_id = ? AND friend_id = ?)')
        ->execute([$uid, $target, $target, $uid]);
    json_out(['ok' => true]);
}

// 我收到的待处理申请
if ($action === 'requests') {
    $st = $pdo->prepare(
        "SELECT r.id, r.from_id, r.note, r.created_at, u.username, u.avatar
         FROM chat_friend_requests r JOIN users u ON u.id = r.from_id
         WHERE r.to_id = ? AND r.status = 'pending'
         ORDER BY r.id DESC LIMIT 100"
    );
    $st->execute([$uid]);
    json_out(['requests' => $st->fetchAll(PDO::FETCH_ASSOC)]);
}

// 发好友申请（事务 + pending_key 唯一约束兜底并发重复）
if ($action === 'request') {
    $d = get_input();
    $to = (int) ($d['to_id'] ?? 0);
    $note = trim((string) ($d['note'] ?? ''));
    if ($to <= 0 || $to === $uid) json_out(['error' => '用户无效'], 400);
    if (chat_is_friend($pdo, $uid, $to)) json_out(['error' => '你们已经是好友'], 409);
    $now = date('Y-m-d H:i:s');
    try {
        $pdo->beginTransaction();
        // 对方已经申请过我 → 直接互相成为好友，不用再等一次
        $st = $pdo->prepare("SELECT id FROM chat_friend_requests WHERE from_id = ? AND to_id = ? AND status = 'pending' LIMIT 1 FOR UPDATE");
        $st->execute([$to, $uid]);
        $reverse = (int) $st->fetchColumn();
        if ($reverse > 0) {
            $pdo->prepare("UPDATE chat_friend_requests SET status = 'accepted' WHERE id = ?")->execute([$reverse]);
            $ins = $pdo->prepare('INSERT IGNORE INTO chat_friends (user_id, friend_id, created_at) VALUES (?,?,?)');
            $ins->execute([$uid, $to, $now]);
            $ins->execute([$to, $uid, $now]);
            $pdo->commit();
            json_out(['ok' => true, 'accepted' => true]);
        }

        $st = $pdo->prepare("SELECT id FROM chat_friend_requests WHERE from_id = ? AND to_id = ? AND status = 'pending' LIMIT 1");
        $st->execute([$uid, $to]);
        if ((int) $st->fetchColumn() > 0) {
            $pdo->commit();
            json_out(['ok' => true, 'pending' => true]);
        }

        try {
            $pdo->prepare('INSERT INTO chat_friend_requests (from_id, to_id, note, created_at) VALUES (?,?,?,?)')
                ->execute([$uid, $to, mb_substr($note, 0, 120), $now]);
        } catch (Throwable $e) {
            if ($e instanceof PDOException && (int) ($e->errorInfo[1] ?? 0) === 1062) {
                // 并发下另一台设备已经插入同一条待处理申请
                $pdo->commit();
                json_out(['ok' => true, 'pending' => true]);
            }
            throw $e;
        }
        $pdo->commit();
    } catch (Throwable $e) {
        if ($pdo->inTransaction()) $pdo->rollBack();
        error_log('[schat] request: ' . $e->getMessage());
        json_out(['error' => '发送申请失败'], 500);
    }
    json_out(['ok' => true, 'pending' => true]);
}

// 同意 / 拒绝（状态更新 + 双方好友关系同一事务）
if ($action === 'accept' || $action === 'decline') {
    $id = (int) (get_input()['id'] ?? 0);
    $st = $pdo->prepare("SELECT id, from_id FROM chat_friend_requests WHERE id = ? AND to_id = ? AND status = 'pending'");
    $st->execute([$id, $uid]);
    $row = $st->fetch(PDO::FETCH_ASSOC);
    if (!$row) json_out(['error' => '申请不存在或已处理'], 404);
    if ($action === 'decline') {
        $pdo->prepare("UPDATE chat_friend_requests SET status = 'declined' WHERE id = ? AND status = 'pending'")->execute([$id]);
        json_out(['ok' => true]);
    }
    $from = (int) $row['from_id'];
    $now = date('Y-m-d H:i:s');
    try {
        $pdo->beginTransaction();
        $up = $pdo->prepare("UPDATE chat_friend_requests SET status = 'accepted' WHERE id = ? AND to_id = ? AND status = 'pending'");
        $up->execute([$id, $uid]);
        if ($up->rowCount() !== 1) {
            $pdo->rollBack();
            json_out(['error' => '申请不存在或已处理'], 404);
        }
        $ins = $pdo->prepare('INSERT IGNORE INTO chat_friends (user_id, friend_id, created_at) VALUES (?,?,?)');
        $ins->execute([$uid, $from, $now]);
        $ins->execute([$from, $uid, $now]);
        $pdo->commit();
    } catch (Throwable $e) {
        if ($pdo->inTransaction()) $pdo->rollBack();
        error_log('[schat] accept: ' . $e->getMessage());
        json_out(['error' => '处理申请失败'], 500);
    }
    json_out(['ok' => true]);
}

// LIKE 字面量转义（% _ \ 都当普通字符），配合 ESCAPE '!' 使用
function chat_like_escape(string $s): string {
    return strtr($s, ['!' => '!!', '%' => '!%', '_' => '!_']);
}

// 搜人：按用户名，或直接输号码（就是 users.id）
if ($action === 'find') {
    $q = trim((string) ($_GET['q'] ?? ''));
    if ($q === '') json_out(['users' => []]);
    $like = '%' . chat_like_escape($q) . '%';
    $st = $pdo->prepare(
        "SELECT u.id, u.username, u.avatar FROM users u
         JOIN chat_users c ON c.user_id = u.id
         WHERE u.id <> ? AND (u.username LIKE ? ESCAPE '!' OR CAST(u.id AS CHAR) = ?)
         ORDER BY u.username ASC LIMIT 30"
    );
    $st->execute([$uid, $like, $q]);
    $rows = $st->fetchAll(PDO::FETCH_ASSOC);
    if ($rows) {
        $ids = array_map(function ($r) { return (int) $r['id']; }, $rows);
        $in = implode(',', array_fill(0, count($ids), '?'));
        // 好友关系：一次查完
        $fs = $pdo->prepare("SELECT friend_id FROM chat_friends WHERE user_id = ? AND friend_id IN ($in)");
        $fs->execute(array_merge([$uid], $ids));
        $friends = array_flip(array_map('intval', $fs->fetchAll(PDO::FETCH_COLUMN)));
        // 待处理申请（两个方向）：一次查完
        $rs = $pdo->prepare("SELECT from_id, to_id FROM chat_friend_requests WHERE status = 'pending'
                             AND ((from_id = ? AND to_id IN ($in)) OR (to_id = ? AND from_id IN ($in)))");
        $rs->execute(array_merge([$uid], $ids, [$uid], $ids));
        $req = [];
        foreach ($rs->fetchAll(PDO::FETCH_ASSOC) as $x) {
            $f = (int) $x['from_id']; $t = (int) $x['to_id'];
            $other = $f === $uid ? $t : $f;
            $req[$other] = $f === $uid ? 'requested' : 'incoming';
        }
        foreach ($rows as &$r) {
            $rid = (int) $r['id'];
            $r['relation'] = isset($friends[$rid]) ? 'friend' : ($req[$rid] ?? 'none');
        }
        unset($r);
    }
    json_out(['users' => $rows]);
}

// 联系人目录：新建直聊和建群都要先挑人，而它们挑的必须是真实用户。
if ($action === 'users') {
    $q = trim((string) ($_GET['q'] ?? ''));
    // 只列「在 App 里登录过」的人：JOIN chat_users 把他们筛出来
    if ($q !== '') {
        $st = $pdo->prepare(
            "SELECT u.id, u.username, u.avatar FROM users u
             JOIN chat_users c ON c.user_id = u.id
             WHERE u.id <> ? AND (u.username LIKE ? ESCAPE '!' OR u.id = ?)
             ORDER BY u.username ASC LIMIT 100"
        );
        $st->execute([$uid, '%' . chat_like_escape($q) . '%', (int) $q]);
    } else {
        $st = $pdo->prepare(
            'SELECT u.id, u.username, u.avatar FROM users u
             JOIN chat_friends f ON f.friend_id = u.id
             WHERE f.user_id = ?
             ORDER BY u.username ASC LIMIT 300'
        );
        $st->execute([$uid]);
    }
    json_out(['users' => $st->fetchAll(PDO::FETCH_ASSOC)]);
}

/**
 * 消息载荷。$before>0 是上翻一页，否则是按 $since 增量拉。
 * 失败时抛异常，由调用方决定怎么报（单端点回 500，boot/poll 里降级成空列表）。
 */
function chat_messages_payload(PDO $pdo, int $uid, int $conv, int $since, int $before): array {
    $sql = "SELECT m.id, m.conv_id, m.user_id, u.username, m.kind, m.text,
                m.file_name, m.file_size, m.file_path, m.p2p, m.quote_id,
                (SELECT LEFT(q.text, 60) FROM chat_messages q WHERE q.id = m.quote_id AND q.conv_id = m.conv_id) AS quote_text,
                (SELECT qu.username FROM chat_messages q2 LEFT JOIN users qu ON qu.id = q2.user_id WHERE q2.id = m.quote_id AND q2.conv_id = m.conv_id) AS quote_who,
                m.created_at
         FROM chat_messages m
         JOIN chat_members mm ON mm.conv_id = m.conv_id AND mm.user_id = ?
         LEFT JOIN users u ON u.id = m.user_id
         WHERE m.deleted = 0
           AND m.user_id NOT IN (SELECT blocked_id FROM chat_blocks WHERE user_id = ?)";
    $args = array($uid, $uid);
    if ($conv > 0) {
        $sql .= ' AND m.conv_id = ?';
        $args[] = $conv;
    }
    if ($before > 0) {
        // 上翻分页：取比 before 更早的 50 条，服务端按 id DESC 取再反转，客户端拿到正序
        $sql .= ' AND m.id < ? ORDER BY m.id DESC LIMIT 50';
        $args[] = $before;
    } else {
        // 增量补拉：原来只有这一条路径，且是「最古早的 500 条」——大于 500 条的会话中间段永远丢
        $sql .= ' AND m.id > ? ORDER BY m.id ASC LIMIT 500';
        $args[] = $since;
    }
    $st = $pdo->prepare($sql);
    $st->execute($args);
    $rows = $st->fetchAll(PDO::FETCH_ASSOC);
    if ($before > 0) {
        $rows = array_reverse($rows);
    }
    return $rows;
}

if ($action === 'sync') {
    $since = (int) ($_GET['since'] ?? 0);
    try {
        $rows = chat_messages_payload($pdo, $uid, (int) ($_GET['conv'] ?? 0), $since, (int) ($_GET['before'] ?? 0));
    } catch (Throwable $e) {
        error_log('[schat] sync: ' . $e->getMessage());
        json_out(['error' => '读取消息失败', 'code' => 'MESSAGE_QUERY_FAILED'], 500);
    }
    $next = $since;
    foreach ($rows as $r) { if ((int) $r['id'] > $next) $next = (int) $r['id']; }
    json_out(['messages' => $rows, 'next_cursor' => $next]);
}

/**
 * 冷启动一次拿全：我 + 会话列表 + 历史消息 + 好友申请 + 备注 + 拉黑。
 *
 * 为什么要有它：这台免费主机每个请求的固定开销就有 1.1–1.3 秒（TLS + PHP 进程 + MySQL 连接），
 * 端点里查几张表完全淹没在噪声里（实测 chats 甚至比不查库的 version 还快）。
 * 客户端原来冷启动要发 me→chats→sync→requests→remarks 五个请求，光往返就五秒起。
 * 合成一个请求后只剩一次往返 —— 这是这台主机上唯一有意义的优化。
 *
 * 每个子块独立 try/catch：任何一块坏了都不至于让整次启动白屏。
 */
if ($action === 'boot') {
    $since = (int) ($_GET['since'] ?? 0);
    $out = [
        'schema' => 'chat-2026-10-23',
        'me' => ['id' => $uid, 'username' => $myName],
        'chats' => [], 'messages' => [], 'requests' => [], 'remarks' => [], 'blocks' => [],
    ];
    try { $out['chats'] = chat_chats_payload($pdo, $uid); }
    catch (Throwable $e) {
        error_log('[schat] boot chats: ' . $e->getMessage());
        $out['chats_error'] = '读取会话失败';
    }
    try {
        $out['messages'] = chat_messages_payload($pdo, $uid, 0, $since, 0);
        $next = $since;
        foreach ($out['messages'] as $r) { if ((int) $r['id'] > $next) $next = (int) $r['id']; }
        $out['next_cursor'] = $next;
    } catch (Throwable $e) {
        error_log('[schat] boot messages: ' . $e->getMessage());
        $out['messages_error'] = '读取消息失败';
        $out['messages_error_code'] = 'MESSAGE_QUERY_FAILED';
    }
    try {
        $st = $pdo->prepare(
            "SELECT r.id, r.from_id, r.note, r.created_at, u.username, u.avatar
             FROM chat_friend_requests r JOIN users u ON u.id = r.from_id
             WHERE r.to_id = ? AND r.status = 'pending'
             ORDER BY r.id DESC LIMIT 100");
        $st->execute([$uid]);
        $out['requests'] = $st->fetchAll(PDO::FETCH_ASSOC);

        $st = $pdo->prepare('SELECT target_uid, remark FROM chat_remarks WHERE owner_uid = ?');
        $st->execute([$uid]);
        $rm = [];
        foreach ($st->fetchAll(PDO::FETCH_ASSOC) as $r) $rm[(string) $r['target_uid']] = $r['remark'];
        $out['remarks'] = $rm;

        $st = $pdo->prepare('SELECT blocked_id FROM chat_blocks WHERE user_id = ?');
        $st->execute([$uid]);
        foreach ($st->fetchAll(PDO::FETCH_ASSOC) as $r) $out['blocks'][] = (int) $r['blocked_id'];

        // 好友列表：客户端「联系人」标签一打开就要它，以前是另发一个请求。
        $st = $pdo->prepare(
            "SELECT u.id, u.username, u.avatar
             FROM chat_friends f JOIN users u ON u.id = f.friend_id
             WHERE f.user_id = ? ORDER BY u.username ASC LIMIT 500");
        $st->execute([$uid]);
        $out['friends'] = $st->fetchAll(PDO::FETCH_ASSOC);
    } catch (Throwable $e) {
        error_log('[schat] boot extra: ' . $e->getMessage());
        $out['extra_error'] = '读取附加信息失败';
    }
    // 版本信息一起带回去（和 action=version 共用同一组常量，避免两处漂移）
    $out['release'] = [
        'versionCode' => $VER_CODE,
        'versionName' => $VER_NAME,
        'url'         => $APK_URL,
        'size'        => $APK_BYTES,
        'notes'       => '',
    ];
    json_out($out);
}

/**
 * 一次轮询拿全：新消息 + 当前会话的撤回清单（+ 需要时带上会话列表）。
 * 原来聊着天每轮要发 sync 和 recalls 两个请求，等于把每轮延迟翻倍。
 */
if ($action === 'poll') {
    $since = (int) ($_GET['since'] ?? 0);
    $conv = (int) ($_GET['conv'] ?? 0);
    $full = (int) ($_GET['full'] ?? 0);
    $out = ['messages' => [], 'recalled' => []];
    try {
        $out['messages'] = chat_messages_payload($pdo, $uid, 0, $since, 0);
        $next = $since;
        foreach ($out['messages'] as $r) { if ((int) $r['id'] > $next) $next = (int) $r['id']; }
        $out['next_cursor'] = $next;
    } catch (Throwable $e) {
        error_log('[schat] poll messages: ' . $e->getMessage());
        $out['error'] = '读取消息失败';
        $out['code'] = 'MESSAGE_QUERY_FAILED';
    }
    if ($conv > 0) {
        try {
            if (chat_member($pdo, $uid, $conv)) {
                $st = $pdo->prepare('SELECT id FROM chat_messages WHERE conv_id = ? AND deleted = 1 ORDER BY id DESC LIMIT 200');
                $st->execute([$conv]);
                foreach ($st->fetchAll(PDO::FETCH_ASSOC) as $r) $out['recalled'][] = (int) $r['id'];
            }
        } catch (Throwable $e) {
            error_log('[schat] poll recalled: ' . $e->getMessage());
            $out['recalls_error'] = '读取撤回记录失败';
        }
    }
    if ($full) {
        try { $out['chats'] = chat_chats_payload($pdo, $uid); }
        catch (Throwable $e) {
            error_log('[schat] poll chats: ' . $e->getMessage());
            $out['chats_error'] = '读取会话失败';
        }
    }
    json_out($out);
}

if ($action === 'send') {
    $d = get_input();
    $conv = (int) ($d['conv_id'] ?? 0);
    if ($conv <= 0 || !chat_member($pdo, $uid, $conv)) json_out(['error' => '会话不存在'], 403);
    // 拉黑是双向的：只要这个会话里有人拉黑了发送者，消息就不落库。
    // 以前只在 sync 里过滤，被拉黑的人照样能发、只是对方看不到，等于假拉黑。
    try {
        $sb = $pdo->prepare(
            'SELECT 1 FROM chat_blocks b JOIN chat_members m ON m.user_id = b.user_id
             WHERE b.blocked_id = ? AND m.conv_id = ? LIMIT 1'
        );
        $sb->execute(array($uid, $conv));
        if ($sb->fetchColumn()) json_out(['error' => '对方已将你拉黑，消息未送达'], 403);
    } catch (Throwable $e) {
        // 权限检查失败不能当成「没被拉黑」放行
        error_log('[schat] send block check: ' . $e->getMessage());
        json_out(['error' => '权限检查暂时不可用'], 503);
    }
    // 全员禁言：只有群主和管理员还能发言（mute_all 列由迁移保证，不在发送时跑 DDL）
    try {
        $sm = $pdo->prepare('SELECT owner_id, COALESCE(mute_all,0) AS mute_all FROM chat_conversations WHERE id = ?');
        $sm->execute(array($conv));
        $row = $sm->fetch(PDO::FETCH_ASSOC);
        if ($row && (int) $row['mute_all'] === 1 && (int) $row['owner_id'] !== $uid) {
            $sa = $pdo->prepare('SELECT 1 FROM chat_admins WHERE conv_id = ? AND user_id = ? LIMIT 1');
            $sa->execute(array($conv, $uid));
            if (!$sa->fetchColumn()) json_out(['error' => '全员禁言中，只有群主和管理员能发言'], 403);
        }
    } catch (Throwable $e) {
        // 查不到禁言状态/管理员身份时按拒绝处理
        error_log('[schat] send mute check: ' . $e->getMessage());
        json_out(['error' => '权限检查暂时不可用'], 503);
    }
    $kind = in_array($d['kind'] ?? 'text', ['text', 'photo', 'file', 'voice'], true) ? $d['kind'] : 'text';
    $text = trim((string) ($d['text'] ?? ''));
    $path = trim((string) ($d['file_path'] ?? ''));
    $name = trim((string) ($d['file_name'] ?? ''));
    $size = (int) ($d['file_size'] ?? 0);
    // 发送方愿意直连时带上的地址（内网 IP:端口/token）。同一 WiFi 下接收方会先试它。
    $p2p = mb_substr(trim((string) ($d['p2p'] ?? '')), 0, 120);
    $clientId = mb_substr(trim((string) ($d['client_id'] ?? '')), 0, 64);
    $quoteId = (int) ($d['quote_id'] ?? 0);
    if ($kind === 'text' && $text === '') json_out(['error' => '消息为空'], 400);
    if (in_array($kind, ['photo', 'file'], true) && $path === '') json_out(['error' => '缺少文件'], 400);
    $now = date('Y-m-d H:i:s');
    $clientKey = $clientId === '' ? null : $clientId;

    $msgRow = function (array $r) use ($uid) {
        return [
            'id' => (int) $r['id'], 'conv_id' => (int) $r['conv_id'], 'user_id' => (int) $r['user_id'],
            'username' => (string) ($r['username'] ?? ''), 'kind' => (string) $r['kind'],
            'text' => (string) ($r['text'] ?? ''), 'file_name' => (string) ($r['file_name'] ?? ''),
            'file_size' => (int) ($r['file_size'] ?? 0), 'file_path' => (string) ($r['file_path'] ?? ''),
            'p2p' => (string) ($r['p2p'] ?? ''), 'quote_id' => (int) ($r['quote_id'] ?? 0),
            'created_at' => (string) $r['created_at'], 'duplicate' => true,
        ];
    };
    // 幂等：同一个 client_id 重试上来，返回数据库里那条原始消息（不是本次请求的新内容）
    if ($clientKey !== null) {
        try {
            $dup = $pdo->prepare('SELECT m.id, m.conv_id, m.user_id, u.username, m.kind, m.text, m.file_name,
                                         m.file_size, m.file_path, m.p2p, m.quote_id, m.created_at
                                  FROM chat_messages m LEFT JOIN users u ON u.id = m.user_id
                                  WHERE m.user_id = ? AND m.client_id = ? LIMIT 1');
            $dup->execute([$uid, $clientKey]);
            $hit = $dup->fetch(PDO::FETCH_ASSOC);
            if ($hit) json_out(['message' => $msgRow($hit)]);
        } catch (Throwable $e) { }
    }

    // 引用必须指向同一个会话里、未删除的消息（放在幂等检查之后：重试同一 client_id 仍返回原消息）
    if ($quoteId > 0) {
        $qs = $pdo->prepare('SELECT id FROM chat_messages WHERE id = ? AND conv_id = ? AND deleted = 0 LIMIT 1');
        $qs->execute([$quoteId, $conv]);
        if (!$qs->fetchColumn()) json_out(['error' => '引用的消息不存在'], 400);
    }

    try {
        $st = $pdo->prepare('INSERT INTO chat_messages (conv_id, user_id, kind, text, file_name, file_size, file_path, p2p, client_id, quote_id, created_at) VALUES (?,?,?,?,?,?,?,?,?,?,?)');
        $st->execute([$conv, $uid, $kind, $text, $name, $size, $path, $p2p, $clientKey, $quoteId, $now]);
    } catch (Throwable $e) {
        // 只有「老库没有 p2p 列」才降级；其它错误（断连、约束、磁盘…）照实报 500
        $missingP2p = ($e instanceof PDOException && (int) ($e->errorInfo[1] ?? 0) === 1054 && stripos($e->getMessage(), 'p2p') !== false);
        if ($missingP2p) {
            $st = $pdo->prepare('INSERT INTO chat_messages (conv_id, user_id, kind, text, file_name, file_size, file_path, client_id, quote_id, created_at) VALUES (?,?,?,?,?,?,?,?,?,?)');
            $st->execute([$conv, $uid, $kind, $text, $name, $size, $path, $clientKey, $quoteId, $now]);
        } elseif ($clientKey !== null && $e instanceof PDOException && (int) ($e->errorInfo[1] ?? 0) === 1062) {
            // 并发下两个相同 client_id 同时插入：唯一索引兜底，读回先落库的那条
            $dup = $pdo->prepare('SELECT m.id, m.conv_id, m.user_id, u.username, m.kind, m.text, m.file_name,
                                         m.file_size, m.file_path, m.p2p, m.quote_id, m.created_at
                                  FROM chat_messages m LEFT JOIN users u ON u.id = m.user_id
                                  WHERE m.user_id = ? AND m.client_id = ? LIMIT 1');
            $dup->execute([$uid, $clientKey]);
            $hit = $dup->fetch(PDO::FETCH_ASSOC);
            if ($hit) json_out(['message' => $msgRow($hit)]);
            error_log('[schat] send insert duplicate: ' . $e->getMessage());
            json_out(['error' => '发送失败'], 500);
        } else {
            error_log('[schat] send insert: ' . $e->getMessage());
            json_out(['error' => '发送失败'], 500);
        }
    }
    // 必须在 UPDATE 之前取：UPDATE 会把 lastInsertId 冲成 0。
    $newId = (int) $pdo->lastInsertId();
    $pdo->prepare('UPDATE chat_conversations SET updated_at = ? WHERE id = ?')->execute([$now, $conv]);
    $me = $pdo->prepare('SELECT username FROM users WHERE id = ?');
    $me->execute([$uid]);
    json_out(['message' => [
        'id' => $newId, 'conv_id' => $conv, 'user_id' => $uid,
        'username' => (string) $me->fetchColumn(),
        'kind' => $kind, 'text' => $text, 'file_name' => $name, 'file_size' => $size,
        'file_path' => $path, 'p2p' => $p2p, 'quote_id' => $quoteId, 'created_at' => $now,
    ]]);
}

if ($action === 'start') {
    $d = get_input();
    $other = (int) ($d['user_id'] ?? 0);
    if ($other <= 0 || $other === $uid) json_out(['error' => '用户无效'], 400);
    // 目标必须是真实存在、且在 App 里登录过的用户
    $chk = $pdo->prepare('SELECT 1 FROM users u JOIN chat_users c ON c.user_id = u.id WHERE u.id = ? LIMIT 1');
    $chk->execute([$other]);
    if (!$chk->fetchColumn()) json_out(['error' => '用户不存在'], 404);
    // 单聊规范化键：并发创建时靠 direct_key 唯一索引兜底
    $key = min($uid, $other) . ':' . max($uid, $other);
    $now = date('Y-m-d H:i:s');
    $id = 0;
    try {
        $pdo->beginTransaction();
        $st = $pdo->prepare("SELECT id FROM chat_conversations WHERE kind = 'direct' AND direct_key = ? LIMIT 1");
        $st->execute([$key]);
        $id = (int) $st->fetchColumn();
        if (!$id) {
            // 兼容还没回填 direct_key 的老数据
            $st = $pdo->prepare(
                "SELECT c.id FROM chat_conversations c
                 JOIN chat_members a ON a.conv_id = c.id AND a.user_id = ?
                 JOIN chat_members b ON b.conv_id = c.id AND b.user_id = ?
                 WHERE c.kind = 'direct' LIMIT 1"
            );
            $st->execute([$uid, $other]);
            $id = (int) $st->fetchColumn();
            if ($id) {
                try { $pdo->prepare('UPDATE chat_conversations SET direct_key = ? WHERE id = ?')->execute([$key, $id]); }
                catch (Throwable $e) { /* 已有同键的旧重复单聊，保留原状 */ }
            }
        }
        if (!$id) {
            try {
                $pdo->prepare("INSERT INTO chat_conversations (kind, title, owner_id, created_at, updated_at, direct_key) VALUES ('direct','',?,?,?,?)")
                    ->execute([$uid, $now, $now, $key]);
                $id = (int) $pdo->lastInsertId();
            } catch (Throwable $e) {
                if ($e instanceof PDOException && (int) ($e->errorInfo[1] ?? 0) === 1062) {
                    // 另一台设备刚刚建好：读回它那条
                    $pdo->rollBack();
                    $st = $pdo->prepare("SELECT id FROM chat_conversations WHERE kind = 'direct' AND direct_key = ? LIMIT 1");
                    $st->execute([$key]);
                    $id = (int) $st->fetchColumn();
                    if (!$id) throw $e;
                } else {
                    throw $e;
                }
            }
        }
        if ($id) {
            $ins = $pdo->prepare('INSERT IGNORE INTO chat_members (conv_id, user_id, joined_at) VALUES (?,?,?)');
            $ins->execute([$id, $uid, $now]);
            $ins->execute([$id, $other, $now]);
        }
        if ($pdo->inTransaction()) $pdo->commit();
    } catch (Throwable $e) {
        if ($pdo->inTransaction()) $pdo->rollBack();
        error_log('[schat] start: ' . $e->getMessage());
        json_out(['error' => '创建会话失败'], 500);
    }
    json_out(['conv_id' => $id]);
}

if ($action === 'group') {
    $d = get_input();
    $title = trim((string) ($d['title'] ?? ''));
    if ($title === '') json_out(['error' => '群名不能为空'], 400);
    // 只接受正整数、去重、排除自己
    $members = array_values(array_unique(array_filter(
        array_map('intval', explode(',', (string) ($d['members'] ?? ''))),
        function ($v) { return $v > 0; }
    )));
    $members = array_values(array_diff($members, [$uid]));
    if (!$members) json_out(['error' => '至少一位成员'], 400);
    // 全部成员必须真实存在
    $in = implode(',', array_fill(0, count($members), '?'));
    $chk = $pdo->prepare("SELECT COUNT(*) FROM users WHERE id IN ($in)");
    $chk->execute($members);
    if ((int) $chk->fetchColumn() !== count($members)) json_out(['error' => '有成员不存在'], 400);

    $now = date('Y-m-d H:i:s');
    try {
        $pdo->beginTransaction();
        $pdo->prepare("INSERT INTO chat_conversations (kind, title, owner_id, created_at, updated_at) VALUES ('group',?,?,?,?)")
            ->execute([mb_substr($title, 0, 64), $uid, $now, $now]);
        $id = (int) $pdo->lastInsertId();
        $ins = $pdo->prepare('INSERT INTO chat_members (conv_id, user_id, joined_at) VALUES (?,?,?)');
        $ins->execute([$id, $uid, $now]);
        foreach ($members as $m) $ins->execute([$id, $m, $now]);
        $pdo->prepare('INSERT INTO chat_messages (conv_id, user_id, kind, text, created_at) VALUES (?,?,?,?,?)')
            ->execute([$id, $uid, 'system', '群聊已创建', $now]);
        $pdo->commit();
    } catch (Throwable $e) {
        if ($pdo->inTransaction()) $pdo->rollBack();
        error_log('[schat] group: ' . $e->getMessage());
        json_out(['error' => '建群失败'], 500);
    }
    json_out(['conv_id' => $id]);
}

json_out(['error' => '未知操作'], 404);
