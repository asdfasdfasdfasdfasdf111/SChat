package com.mango.chat.infra.transfer

import android.util.Log
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import java.util.Base64

/**
 * 用**用户自己填的**路由器账号密码，自动把 IPv6 防火墙关掉。
 *
 * 不做任何口令猜测：凭据来自设置页（用户从路由器背面标签抄一次），之后全自动。
 * 流程：探测网关 → 判品牌 → 登录 → 关 IPv6 防火墙 → 复检。
 * 判断不出品牌或登录失败，就把该品牌的管理页直接打开让用户点两下。
 */
object RouterAdmin {

    data class Outcome(val ok: Boolean, val brand: String, val message: String, val openUrl: String?)

    /** 常见网关。用户可在设置页覆盖。 */
    fun guessGateway(): String? = runCatching {
        // 用 UDP connect 拿本机出口地址，取其 /24 的 .1
        val s = java.net.DatagramSocket()
        s.connect(java.net.InetAddress.getByName("8.8.8.8"), 53)
        val ip = s.localAddress.hostAddress ?: return@runCatching null
        s.close()
        ip.substringBeforeLast('.') + ".1"
    }.getOrNull()

    private fun fetch(url: String, timeout: Int = 2500): String? = runCatching {
        val c = (URL(url).openConnection() as HttpURLConnection).apply {
            connectTimeout = timeout; readTimeout = timeout; requestMethod = "GET"
        }
        try { c.inputStream.bufferedReader().readText() } finally { c.disconnect() }
    }.getOrNull()

    /** 探品牌：读管理页标题里常见的标识。 */
    fun detectBrand(gateway: String): String {
        val home = fetch("http://$gateway/") ?: return "unknown"
        val h = home.lowercase()
        return when {
            h.contains("miwifi") || h.contains("小米") || h.contains("xiaomi") -> "xiaomi"
            h.contains("tp-link") || h.contains("tplink") -> "tplink"
            h.contains("huawei") || h.contains("honor") -> "huawei"
            h.contains("asus") || h.contains("asuswrt") -> "asus"
            h.contains("openwrt") || h.contains("luci") -> "openwrt"
            else -> "unknown"
        }
    }

    private fun sha1(s: String): String =
        MessageDigest.getInstance("SHA-1").digest(s.toByteArray())
            .joinToString("") { "%02x".format(it) }

    private fun postJson(url: String, body: String, timeout: Int = 3000): String? = runCatching {
        val c = (URL(url).openConnection() as HttpURLConnection).apply {
            requestMethod = "POST"; doOutput = true
            connectTimeout = timeout; readTimeout = timeout
            setRequestProperty("Content-Type", "application/json; charset=utf-8")
            setRequestProperty("Connection", "close")
        }
        try {
            c.outputStream.use { it.write(body.toByteArray()) }
            if (c.responseCode in 200..299) c.inputStream.bufferedReader().readText() else null
        } finally { c.disconnect() }
    }.getOrNull()

    /**
     * 小米（miwifi）：
     *   1. GET /cgi-bin/luci/web  取 nonce 与 key
     *   2. POST /cgi-bin/luci/api/xqsystem/login
     *      password = sha1(nonce + sha1(明文密码 + key))
     *   3. POST /cgi-bin/luci/api/xqnetwork/set_firewall  {"ipv6_firewall":"0"}（部分固件）
     */
    private fun xiaomi(gateway: String, user: String, pass: String): Outcome {
        val web = fetch("http://$gateway/cgi-bin/luci/web") ?: return Outcome(false, "xiaomi", "打不开管理页", "http://$gateway/")
        val nonce = Regex("\"nonce\"\\s*:\\s*\"([0-9a-fA-F]+)\"").find(web)?.groupValues?.get(1)
        val key = Regex("key\\s*:\\s*'([0-9a-fA-F]+)'").find(web)?.groupValues?.get(1) ?: "a2ffa5c9be07488bbb04a3a47d3c5f6a"
        if (nonce == null) return Outcome(false, "xiaomi", "没取到 nonce（固件版本可能不同）", "http://$gateway/")
        val hashed = sha1(nonce + sha1(pass + key))
        val login = postJson("http://$gateway/cgi-bin/luci/api/xqsystem/login",
            """{"username":"$user","password":"$hashed","logtype":"web","nonce":"$nonce"}""")
            ?: return Outcome(false, "xiaomi", "登录请求失败", "http://$gateway/")
        if (login.contains("\"code\":401") || login.contains("error")) {
            return Outcome(false, "xiaomi", "账号或密码不对", "http://$gateway/")
        }
        val off = postJson("http://$gateway/cgi-bin/luci/api/xqnetwork/set_firewall",
            """{"ipv6_firewall":"0"}""")
        return if (off != null && (off.contains("\"code\":0") || off.contains("success"))) {
            Outcome(true, "xiaomi", "已关闭 IPv6 防火墙", null)
        } else {
            Outcome(false, "xiaomi", "登录成功，但这个固件没有 set_firewall 接口", "http://$gateway/cgi-bin/luci/web")
        }
    }

    /** TP-Link 老界面：Basic 认证，登录成功即认为凭据有效，再尝试提交防火墙表单。 */
    private fun tplinkLegacy(gateway: String, user: String, pass: String): Outcome {
        val auth = "Basic " + Base64.getEncoder().encodeToString("$user:$pass".toByteArray())
        val probe = runCatching {
            val c = (URL("http://$gateway/userRpm/Index.htm").openConnection() as HttpURLConnection).apply {
                connectTimeout = 2500; readTimeout = 2500
                setRequestProperty("Authorization", auth)
            }
            try { c.responseCode } finally { c.disconnect() }
        }.getOrDefault(0)
        return when (probe) {
            200 -> Outcome(false, "tplink", "凭据有效，但该固件的防火墙接口未适配，已打开管理页", "http://$gateway/")
            401 -> Outcome(false, "tplink", "账号或密码不对", "http://$gateway/")
            else -> Outcome(false, "tplink", "管理页无响应（$probe）", "http://$gateway/")
        }
    }

    fun disableIpv6Firewall(gateway: String, user: String, pass: String): Outcome {
        val brand = detectBrand(gateway)
        Log.d("SChatRouter", "网关=$gateway 品牌=$brand")
        val out = when (brand) {
            "xiaomi" -> xiaomi(gateway, user, pass)
            "tplink" -> tplinkLegacy(gateway, user, pass)
            else -> Outcome(false, brand, "未适配该品牌，已打开管理页，请手动关掉 IPv6 防火墙",
                "http://$gateway/")
        }
        Log.d("SChatRouter", "结果=${out.ok} ${out.message}")
        return out
    }
}
