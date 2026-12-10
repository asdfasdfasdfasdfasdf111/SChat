package com.mango.chat.infra.net

import android.content.Context
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import javax.crypto.Cipher
import javax.crypto.spec.IvParameterSpec
import javax.crypto.spec.SecretKeySpec

data class HUser(
    val id: Int,
    val username: String,
    val email: String,
    val role: String,
    val founder: Boolean,
    val avatar: String,
    val bio: String,
)

/**
 * The H+ forum's own API: PHP + MySQL behind auth.php.
 *
 * The free host puts a slowAES JavaScript challenge in front of every PHP request. A browser runs
 * it and keeps a six-hour `__test` cookie; this client does the same decryption in Kotlin
 * (AES-128-CBC of the challenge's ciphertext with its key and IV), sets the cookie, and retries.
 */
object HPlus {
    const val PROD = "https://h-plus.gt.tc"
    const val DEV = "http://10.0.2.2:8080"

    // 迁移完成：默认就走新站。老站只余论坛与一个更新中继。
    // 远程配置仍可覆盖（config/client.json 的 base 字段），便于回滚而不必发版。
    @Volatile
    var base: String = NEW_STATION

    /** 新站（腾讯云）。base 切过去之前先把它留在这里，便于 A/B 与回滚。 */
    const val NEW_STATION = "https://schat.app.workbuddy.host"

    /**
     * 平台分享口令门的口令。为空则完全按老站逻辑走，不受影响。
     * 由远程配置下发（改配置文件即可换码，不必发版），绝不写死进包。
     */
    // 平台强制：不带 sharecode 的请求在边缘层就 403。
    // 原来刻意留空、只从远程配置下发；迁移后改成内置默认值，避免配置拉不到时整机不可用。
    // 它本来就出现在每个 URL 里，不构成额外暴露；远程配置仍可覆盖或清空。
    @Volatile var shareCode: String = "XCKN4N4XCB"

    /** 会话 token：新站数据面用它认人（老站仍走 cookie，两者并存不冲突）。 */
    @Volatile var sessionToken: String = ""

    private val cookies = linkedMapOf<String, String>()

    private const val PREF = "schat_session"
    private const val KEY_COOKIE = "cookies"
    private const val KEY_BASE = "base"

    /**
     * 把登录态落到本地。免费主机前面那道 slowAES 挑战要两次往返，冷启动重来一次就是好几秒，
     * 加上登录本身和首屏几个请求，用户体验就是「打开要等半分钟」。cookie 有效期六小时，
     * 存下来冷启动先试着直接用它，失败再回登录页。
     */
    fun persistSession(context: Context) {
        val raw = synchronized(cookies) { cookies.entries.joinToString("\n") { "${it.key}=${it.value}" } }
        context.getSharedPreferences(PREF, Context.MODE_PRIVATE).edit()
            .putString(KEY_COOKIE, raw)
            .putString(KEY_BASE, base)
            .apply()
    }

    fun restoreSession(context: Context): Boolean {
        val sp = context.getSharedPreferences(PREF, Context.MODE_PRIVATE)
        val raw = sp.getString(KEY_COOKIE, "").orEmpty()
        if (raw.isBlank()) return false
        // 这里原来默认落回 PROD（老站），会把「迁移到新站」的默认值在启动时覆盖掉。
        // 迁移后默认必须是新站，只有本地显式存过别的值才用存的值。
        // 老用户从旧版升级上来时，本地 KEY_BASE 里存的还是老站地址（h-plus.gt.tc）。
        // 光改默认值不够——存过的值会被原样读回来，于是升级后继续连老站，迁移等于没做。
        // 这里把「存的是老站」当成没存过，强制切到新站并清掉老站 cookie（两站的会话不通用）。
        val stored = sp.getString(KEY_BASE, "") ?: ""
        val wasOld = stored.isNotBlank() &&
            stored.trimEnd('/') == PROD.trimEnd('/')
        base = if (stored.isBlank() || wasOld) NEW_STATION else stored
        if (wasOld) {
            // 老站留下的 cookie 新站不认（__wb_rsc / PHPSESSID 都是站点私有的）。
            // 带着它打新站只会拿到 401，不如直接丢掉，让用户在新站登一次。
            sp.edit().remove(KEY_COOKIE).remove(KEY_BASE).putString(KEY_BASE, NEW_STATION).apply()
            synchronized(cookies) { cookies.clear() }
            return false
        }
        synchronized(cookies) {
            cookies.clear()
            raw.lineSequence().forEach { line ->
                val i = line.indexOf('=')
                if (i > 0) cookies[line.substring(0, i)] = line.substring(i + 1)
            }
        }
        return synchronized(cookies) { cookies.isNotEmpty() }
    }

    fun clearSession(context: Context) {
        context.getSharedPreferences(PREF, Context.MODE_PRIVATE).edit().remove(KEY_COOKIE).apply()
        synchronized(cookies) { cookies.clear() }
    }

    suspend fun login(login: String, password: String): Pair<HUser?, String?> =
        postUser(
            "/backend/auth.php?action=login",
            JSONObject().put("login", login).put("password", password)
        )

    suspend fun register(
        username: String,
        email: String,
        password: String,
        code: String,
    ): Pair<HUser?, String?> =
        postUser(
            "/backend/auth.php?action=register",
            JSONObject()
                .put("username", username)
                .put("email", email)
                .put("password", password)
                .put("code", code)
        )

    suspend fun sendCode(email: String): Pair<String?, String?> {
        val body = call("POST", "/backend/auth.php?action=sendCode", JSONObject().put("email", email).toString())
        val json = runCatching { JSONObject(body) }.getOrNull() ?: return null to "连接不上服务器"
        if (json.has("error")) return null to json.optString("error")
        return json.optString("dev_code").takeIf { it.isNotBlank() } to null
    }

    /** 找回密码第一步：给邮箱发 6 位验证码。返回 (dev_code, 错误)；dev_code 只在服务端 log 模式下有值。 */
    suspend fun forgotPassword(email: String): Pair<String?, String?> {
        val body = call("POST", "/backend/auth.php?action=forgot", JSONObject().put("email", email).toString())
        val json = runCatching { JSONObject(body) }.getOrNull() ?: return null to "连接不上服务器"
        if (json.has("error")) return null to json.optString("error")
        return json.optString("dev_code").takeIf { it.isNotBlank() } to null
    }

    /** 找回密码第二步：用验证码把密码改成新的。返回 (成功, 错误)。 */
    suspend fun resetPassword(email: String, code: String, password: String): Pair<Boolean, String?> {
        val body = call(
            "POST", "/backend/auth.php?action=reset",
            JSONObject().put("email", email).put("code", code).put("password", password).toString()
        )
        val json = runCatching { JSONObject(body) }.getOrNull() ?: return false to "连接不上服务器"
        if (json.has("error")) return false to json.optString("error")
        return true to null
    }

    suspend fun me(): HUser? {
        val body = call("GET", "/backend/auth.php?action=me", null)
        val json = runCatching { JSONObject(body) }.getOrNull() ?: return null
        val user = json.optJSONObject("user") ?: return null
        return parse(user)
    }

    /** Multipart upload to auth.php?action=avatar; the server crops to 512×512 itself. */
    suspend fun uploadAvatar(jpeg: ByteArray): Pair<String?, String?> = withContext(Dispatchers.IO) {
        var attempt = 0
        while (attempt < 3) {
            attempt++
            val boundary = "----SChat" + System.nanoTime()
            val conn = (URL(base + "/backend/auth.php?action=avatar").openConnection() as HttpURLConnection).apply {
                requestMethod = "POST"
                connectTimeout = 20000
                readTimeout = 60000
                doOutput = true
                setRequestProperty("Content-Type", "multipart/form-data; boundary=$boundary")
                setRequestProperty("User-Agent", "SChat/1.0 (Android)")
                val cookie = synchronized(cookies) { cookies.entries.joinToString("; ") { "${it.key}=${it.value}" } }
                if (cookie.isNotEmpty()) setRequestProperty("Cookie", cookie)
            }
            val text = try {
                conn.outputStream.use { out ->
                    out.write(("--$boundary\r\nContent-Disposition: form-data; name=\"file\"; filename=\"avatar.jpg\"\r\nContent-Type: image/jpeg\r\n\r\n").toByteArray())
                    out.write(jpeg)
                    out.write("\r\n--$boundary--\r\n".toByteArray())
                }
                val code = conn.responseCode
                val stream = if (code in 200..299) conn.inputStream else conn.errorStream
                stream?.bufferedReader()?.use { it.readText() }.orEmpty()
            } catch (e: Exception) {
                ""
            } finally {
                conn.headerFields?.forEach { (name, values) ->
                    if (name != null && name.equals("Set-Cookie", ignoreCase = true)) values.forEach { storeCookie(it) }
                }
                conn.disconnect()
            }
            if (text.contains("slowAES.decrypt")) {
                if (solveChallenge(text)) continue
            }
            val json = runCatching { JSONObject(text) }.getOrNull() ?: return@withContext null to "连接不上服务器"
            if (json.has("error")) return@withContext null to json.optString("error")
            return@withContext (json.optString("avatar").ifBlank { json.optString("path") }) to null
        }
        null to "连接不上服务器"
    }

    /** Raw bytes for avatars and attachments, through the same challenge/cookie path. */
    suspend fun fetchBytes(path: String): ByteArray? = withContext(Dispatchers.IO) {
        var attempt = 0
        while (attempt < 3) {
            attempt++
            val conn = (URL(avatarUrl(path)).openConnection() as HttpURLConnection).apply {
                requestMethod = "GET"
                connectTimeout = 15000
                readTimeout = 30000
                // 必须和 call() 用同一个 UA：慢速挑战的 cookie 是按 UA 绑定的，
                // 换了 UA 就会一直被当成"没通过挑战"，静态文件（头像/附件）永远 403。
                setRequestProperty("User-Agent", "SChat/1.0 (Android)")
                val cookie = synchronized(cookies) { cookies.entries.joinToString("; ") { "${it.key}=${it.value}" } }
                if (cookie.isNotEmpty()) setRequestProperty("Cookie", cookie)
            }
            val bytes = try {
                if (conn.responseCode in 200..299) conn.inputStream.use { it.readBytes() } else null
            } catch (e: Exception) {
                null
            } finally {
                conn.headerFields?.forEach { (name, values) ->
                    if (name != null && name.equals("Set-Cookie", ignoreCase = true)) values.forEach { storeCookie(it) }
                }
                conn.disconnect()
            }
            if (bytes != null) {
                val text = String(bytes, Charsets.ISO_8859_1)
                if (text.contains("slowAES.decrypt")) {
                    if (solveChallenge(text)) continue
                    return@withContext null
                }
                return@withContext bytes
            }
        }
        null
    }

    /** The cookie header for a manual (multipart) request; null when nothing is signed in yet. */
    internal fun cookieHeader(): String? = synchronized(cookies) {
        cookies.entries.joinToString("; ") { "${it.key}=${it.value}" }.ifBlank { null }
    }

    /** One Set-Cookie header line, applied to the same jar [call] uses. */
    internal fun rememberCookie(header: String) = storeCookie(header)

    fun avatarUrl(path: String): String = when {
        path.isBlank() -> ""
        path.startsWith("http") -> path
        else -> base + "/" + path.trimStart('/')
    }

    suspend fun logout() {
        call("POST", "/backend/auth.php?action=logout", "{}")
        synchronized(cookies) { cookies.clear() }
    }

    private suspend fun postUser(path: String, payload: JSONObject): Pair<HUser?, String?> {
        val body = call("POST", path, payload.toString())
        val json = runCatching { JSONObject(body) }.getOrNull() ?: return null to "连接不上服务器"
        if (json.has("error")) return null to json.optString("error")
        val user = json.optJSONObject("user") ?: return null to "服务器返回异常"
        return parse(user) to null
    }

    private fun parse(u: JSONObject) = HUser(
        id = u.optInt("id", 0),
        username = u.optString("username"),
        email = u.optString("email"),
        role = u.optString("role", "member"),
        founder = u.optInt("is_founder", 0) == 1,
        avatar = u.optString("avatar"),
        bio = u.optString("bio"),
    )

    /** 服务器说过「请先登录」：说明 cookie 已经失效，界面得把账号数据清干净退回登录页。 */
    @Volatile
    private var unauthorized = false

    fun consumeUnauthorized(): Boolean {
        if (!unauthorized) return false
        unauthorized = false
        return true
    }

    /**
     * [timeoutMs] > 0 时用这个超时、并且只试一次。
     * 端点探测（详见 ChatApi.endpoint）用它：探测只是确认「哪个文件在跑」，
     * 走候选里的死路径时不该按正常请求的 15s×3 硬等 —— 那会让冷启动卡住 45 秒。
     */
    /**
     * 远程开关：从 GitHub 上的一个静态 JSON 读 sharecode / 新站地址。
     * 好处是换口令、切域名都不用重新打包（APK 是公开分发的，写死等于把口令公开且无法回收）。
     * 读不到就保持默认，不影响任何现有功能。
     */
    suspend fun loadRemoteConfig() = withContext(Dispatchers.IO) {
        runCatching {
            val url = "https://raw.githubusercontent.com/asdfasdfasdfasdfasdf111/SChat/main/config/client.json"
            val c = (URL(url).openConnection() as HttpURLConnection).apply {
                connectTimeout = 5000; readTimeout = 6000
                setRequestProperty("User-Agent", "SChat/1.0")
            }
            val body = try {
                if (c.responseCode !in 200..299) null else c.inputStream.bufferedReader().readText()
            } finally { c.disconnect() } ?: return@runCatching
            val o = JSONObject(body)
            o.optString("shareCode").takeIf { it.isNotBlank() }?.let { shareCode = it }
            // 站点切换也走远程：写 "base":"https://schat.app.workbuddy.host" 即可全量迁移，
            // 改回老站同理，不必发版 —— 这就是这套远程配置存在的意义。
            o.optString("base").takeIf { it.isNotBlank() }?.let { b ->
                if (b.startsWith("https://") && b != base) {
                    base = b.trimEnd('/')
                    // 换站后旧的 __wb_rsc / PHPSESSID 都不认了，清掉避免带着脏 cookie 打新站
                    synchronized(cookies) { cookies.clear() }
                }
            }
        }
    }

    internal suspend fun call(method: String, path: String, body: String?, timeoutMs: Int = 0): String =
        withContext(Dispatchers.IO) {
            val maxAttempts = if (timeoutMs > 0) 1 else 3
            var attempt = 0
            // 免费主机的 slowAES 挑战要求「解完 cookie 之后回带 i=1」，挑战页里的
            // location.href 就是这么写的；不带它重试会被 openresty 判 400。
            var retryPath = path
            while (attempt < maxAttempts) {
                attempt++
                // 分享口令必须在**构造 URL 之前**拼进去。
                // 原来这段逻辑写在下面的 apply{} 里改 retryPath，那是连接对象已经建好之后，
                // 只对「下一次重试」生效 —— 首次请求不带 sharecode，新站直接回 403 的 HTML，
                // 客户端解析不成 JSON 就报「连接不上服务器」。老站不需要 sharecode，所以以前没暴露。
                // 新站边缘层对每个请求都强制 sharecode（没有就 403「链接不完整」），
                // 不存在「拿到 __wb_rsc 之后可以不带」的情况 —— 那是老站 slowAES 挑战页的规则。
                // 原来这里带着 !cookies.containsKey("__wb_rsc")，登录成功拿到 cookie 后
                // 反而不注入了，下一个请求就 403。
                if (shareCode.isNotEmpty() && base.startsWith(NEW_STATION) &&
                    !retryPath.contains("sharecode=")
                ) {
                    retryPath = retryPath + (if (retryPath.contains("?")) "&" else "?") +
                        "sharecode=" + shareCode
                }
                val conn = (URL(base + retryPath).openConnection() as HttpURLConnection).apply {
                    requestMethod = method
                    connectTimeout = if (timeoutMs > 0) timeoutMs else 15000
                    readTimeout = if (timeoutMs > 0) timeoutMs else 20000
                    setRequestProperty("Accept", "application/json")
                    setRequestProperty("User-Agent", "SChat/1.0 (Android)")
                    // 告诉服务端「这个请求来自聊天客户端，不是论坛网页」——验证码邮件要分开写
                    setRequestProperty("X-Client", "schat")
                    // 新站数据面靠这个头认人；老站忽略它，无害
                    if (sessionToken.isNotEmpty()) setRequestProperty("X-SChat-Token", sessionToken)
                    // 挑战页那一次请求的 body 服务器不会读；若复用这条 keep-alive 连接，
                    // 第二个请求会被 openresty 判 400（残留请求体）。每次都用新连接。
                    setRequestProperty("Connection", "close")
                    val cookie = synchronized(cookies) {
                        cookies.entries.joinToString("; ") { "${it.key}=${it.value}" }
                    }
                    if (cookie.isNotEmpty()) setRequestProperty("Cookie", cookie)
                    if (body != null) {
                        doOutput = true
                        setRequestProperty("Content-Type", "application/json")
                        // 必须定长：默认会走 chunked，openresty 那道门会直接判 400。
                        setFixedLengthStreamingMode(body.toByteArray().size)
                    }
                }

                val text = try {
                    if (body != null) conn.outputStream.use { it.write(body.toByteArray()) }
                    val code = conn.responseCode
                    val stream = if (code in 200..299) conn.inputStream else conn.errorStream
                    stream?.bufferedReader()?.use { it.readText() }.orEmpty()
                } catch (e: Exception) {
                    ""
                } finally {
                    conn.headerFields?.forEach { (name, values) ->
                        if (name != null && name.equals("Set-Cookie", ignoreCase = true)) {
                            values.forEach { storeCookie(it) }
                        }
                    }
                    conn.disconnect()
                }

                if (text.contains("请先登录") || text.contains("未登录")) unauthorized = true
                if (text.contains("slowAES.decrypt")) {
                    if (solveChallenge(text)) {
                        retryPath = if (retryPath.contains("i=1")) retryPath
                        else retryPath + (if (retryPath.contains('?')) "&" else "?") + "i=1"
                        continue
                    }
                }
                return@withContext text
            }
            ""
        }

    private fun storeCookie(header: String) {
        val pair = header.substringBefore(';').trim()
        val eq = pair.indexOf('=')
        if (eq <= 0) return
        val name = pair.substring(0, eq)
        val value = pair.substring(eq + 1)
        synchronized(cookies) { cookies[name] = value }
    }

    /** slowAES.decrypt(c, 2, a, b) → AES-128-CBC, then the cookie is the hex of the plaintext. */
    private fun solveChallenge(html: String): Boolean = runCatching {
        fun grab(re: String): String? = Regex(re).find(html)?.groupValues?.get(1)
        val a = grab("var a=toNumbers\\(\"([0-9a-f]+)\"\\)") ?: return false
        val b = grab("b=toNumbers\\(\"([0-9a-f]+)\"\\)") ?: return false
        val c = grab("c=toNumbers\\(\"([0-9a-f]+)\"\\)") ?: return false

        val cipher = Cipher.getInstance("AES/CBC/NoPadding")
        cipher.init(
            Cipher.DECRYPT_MODE,
            SecretKeySpec(hex(a), "AES"),
            IvParameterSpec(hex(b))
        )
        val plain = cipher.doFinal(hex(c))
        val value = plain.joinToString("") { "%02x".format(it) }
        synchronized(cookies) { cookies["__test"] = value }
        true
    }.getOrDefault(false)

    private fun hex(s: String): ByteArray =
        ByteArray(s.length / 2) { i ->
            ((Character.digit(s[i * 2], 16) shl 4) + Character.digit(s[i * 2 + 1], 16)).toByte()
        }
}
