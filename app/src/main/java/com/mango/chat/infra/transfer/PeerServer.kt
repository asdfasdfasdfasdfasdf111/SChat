package com.mango.chat.infra.transfer

import java.io.File
import java.io.RandomAccessFile
import java.net.HttpURLConnection
import java.net.Inet4Address
import java.net.ServerSocket
import java.net.URL
import java.util.concurrent.ConcurrentHashMap
import kotlin.concurrent.thread

/**
 * 局域网做种端。
 *
 * 和之前那版最大的不同：不再是「只服务正在发送的那一个文件」，而是**一张表**——
 * 凡是这台机器下载过、还留在缓存里的文件，都能按 hash 提供给同网的人。
 * 这就是「5 天后服务器删了，靠用户互传」里的那个「用户」。
 *
 * 支持 Range：多源下载要给每个块指派不同的源，必须能只取一段。
 */
object PeerServer {

    /** hash（前 16 位即可）→ 本地文件 */
    private val shared = ConcurrentHashMap<String, File>()

    @Volatile private var socket: ServerSocket? = null

    @Volatile var port: Int = 0
        private set

    /** 把一个已落地的文件登记成可提供的种子。 */
    fun share(hash: String, file: File) {
        if (hash.length < 16 || !file.exists()) return
        shared[hash.take(16)] = file
    }

    fun unshare(hash: String) {
        shared.remove(hash.take(16))
    }

    fun sharedCount(): Int = shared.size

    /** 当前在供源的所有 hash（16 位）。种子登记有 10 分钟有效期，需要定期重新通告。 */
    fun sharedHashes(): List<String> = shared.keys.toList()

    /**
     * 起监听（只起一次）。返回本机可被访问的地址列表，逗号分隔：
     *   192.168.1.5:43210,[2408:8207:...:1e2f]:43210
     *
     * 为什么绑 "::"：Android 上裸 ServerSocket(0) 绑的是 0.0.0.0（仅 IPv4），
     * 绑到 "::" 才是双栈，IPv6 直连才可能连进来。绑不上再退回 IPv4。
     */
    fun ensureUp(): String? {
        socket?.let { return candidates(it.localPort) }
        val srv = runCatching {
            ServerSocket(0, 50, java.net.InetAddress.getByName("::"))
        }.getOrElse {
            runCatching { ServerSocket(0) }.getOrNull() ?: return null
        }
        socket = srv
        port = srv.localPort
        thread(isDaemon = true, name = "seed-accept") {
            while (socket != null) {
                val client = runCatching { srv.accept() }.getOrNull() ?: break
                thread(isDaemon = true, name = "seed-serve") { handle(client) }
            }
        }
        val list = candidates(port)
        if (list == null) { stop(); return null }
        // 起完监听立刻尝试让路由开一个入站口子（不阻塞主流程）
        thread(isDaemon = true, name = "nat-open") {
            val r = runCatching { NatTraversal.tryOpen(port) }.getOrNull()
            if (r != null) {
                android.util.Log.d("SChatNat",
                    "v4=${r.ipv4Mapped} v6服务=${r.v6Service} pinhole=${r.v6PinholeOk} — ${r.note}")
            }
        }
        return list
    }

    /** 本机可被访问的候选地址，IPv4 在前、全局 IPv6 在后；都没有则 null。 */
    fun candidates(p: Int): String? {
        val out = mutableListOf<String>()
        localIp()?.let { out.add("$it:$p") }
        publicIpv6()?.let { out.add("[$it]:$p") }
        return if (out.isEmpty()) null else out.joinToString(",")
    }

    fun stop() {
        runCatching { socket?.close() }
        socket = null
        shared.clear()
        port = 0
    }

    // ---------------- 反向推送（打洞的另一半） ----------------
    //
    // 打洞需要两个方向都发起：下载方拉、做种方推。
    // 做种方这一侧是出站（不受入站防火墙限制），下载方只要有一侧端口开着就能收到。
    // 推过来的字节落到 cacheDir/push/<hash>.push，BlobFetcher 直接取用。
    private var pushDir: File? = null

    fun configure(cacheDir: File) {
        val d = File(cacheDir, "push")
        if (!d.exists()) d.mkdirs()
        pushDir = d
    }

    private fun pushFile(hash: String): File? {
        val d = pushDir ?: return null
        if (hash.length < 16) return null
        return File(d, hash.take(16) + ".push")
    }

    /**
     * 启动时重建做种表：进程被杀后内存表就空了，别人再要这份文件会永远取不到。
     * 按文件内容算 sha256 登记（发送端现在就是用内容哈希做 key），
     * 所以不需要再依赖消息表里的字段。
     */
    fun rebuildFromDir(dir: File, maxFiles: Int = 200, maxBytes: Long = 300L * 1024 * 1024): Int {
        if (!dir.exists() || !dir.isDirectory) return 0
        var n = 0
        var bytes = 0L
        val list = dir.listFiles()?.sortedByDescending { it.lastModified() } ?: return 0
        for (f in list) {
            if (n >= maxFiles || bytes > maxBytes) break
            if (!f.isFile || f.length() <= 0) continue
            val h = sha256Of(f) ?: continue
            shared[h.take(16)] = f
            n++
            bytes += f.length()
        }
        return n
    }

    private fun sha256Of(file: File): String? = runCatching {
        val md = java.security.MessageDigest.getInstance("SHA-256")
        file.inputStream().use { ins ->
            val buf = ByteArray(1 shl 16)
            while (true) {
                val r = ins.read(buf)
                if (r <= 0) break
                md.update(buf, 0, r)
            }
        }
        md.digest().joinToString("") { b -> "%02x".format(b) }
    }.getOrNull()

    /** 有人推过来了吗？有就交出文件（调用方负责搬走）。 */
    fun takePushed(hash: String): File? {
        val f = pushFile(hash) ?: return null
        if (!f.exists() || f.length() <= 0) return null
        val age = System.currentTimeMillis() - f.lastModified()
        if (age > 10 * 60_000L) { runCatching { f.delete() }; return null }
        return f
    }

    /** 把本机持有的某份文件推给 addr（做种方用）。返回是否成功。 */
    suspend fun pushTo(addr: String, hash: String): Boolean =
        kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) {
            val file = shared[hash.take(16)] ?: return@withContext false
            if (!file.exists()) return@withContext false
            val key = hash.take(16)
            for (cand in orderCandidates(addr)) {
                val ok = runCatching {
                    val conn = (java.net.URL("http://$cand/push/$key").openConnection()
                        as java.net.HttpURLConnection).apply {
                        requestMethod = "POST"
                        doOutput = true
                        connectTimeout = if (cand.startsWith("[")) 2500 else 1200
                        readTimeout = 15000
                        setFixedLengthStreamingMode(file.length().toInt())
                        setRequestProperty("Content-Type", "application/octet-stream")
                        setRequestProperty("Connection", "close")
                    }
                    try {
                        conn.outputStream.use { out -> file.inputStream().use { it.copyTo(out, 64 * 1024) } }
                        conn.responseCode in 200..299
                    } finally { conn.disconnect() }
                }.getOrDefault(false)
                if (ok) return@withContext true
            }
            false
        }

    // ---------------- 局域网发现（UDP 广播） ----------------
    //
    // 家里 2.4G 和 5G 两个频段用同一个密码，设备就在同一个子网里，
    // 只要路由器没开「AP 隔离」，两台机器能直接互连。
    // 所以在问服务器「谁有这份文件」之前，先在局域网里喊一嗓子：
    // 有人有就直接从他那儿取，这一步完全不经过服务器。
    private const val DISCOVERY_PORT = 47823
    private const val Q = "SC.Q|"
    private const val A = "SC.A|"

    @Volatile private var udp: java.net.DatagramSocket? = null

    private fun startDiscovery() {
        if (udp != null) return
        val sock = runCatching {
            java.net.DatagramSocket(null).apply {
                reuseAddress = true
                broadcast = true
                bind(java.net.InetSocketAddress(DISCOVERY_PORT))
            }
        }.getOrNull() ?: return
        udp = sock
        thread(isDaemon = true, name = "seed-discovery") {
            val buf = ByteArray(1024)
            while (udp != null) {
                val pkt = runCatching {
                    val p = java.net.DatagramPacket(buf, buf.size)
                    sock.receive(p)
                    p
                }.getOrNull() ?: continue
                val text = runCatching { String(pkt.data, 0, pkt.length) }.getOrDefault("")
                if (!text.startsWith(Q)) continue
                val want = text.removePrefix(Q).trim()          // 请求的 hash16；空表示「报个名」
                val mine = sharedHashes()
                val hit = if (want.isEmpty()) mine else mine.filter { it == want }
                if (hit.isEmpty()) continue
                val addr = candidates(port) ?: continue
                val reply = (A + hit.joinToString(",") + "|" + addr).toByteArray()
                runCatching { sock.send(java.net.DatagramPacket(reply, reply.size, pkt.address, pkt.port)) }
            }
        }
    }

    /**
     * 在局域网里广播找「谁有这份文件」。返回候选地址列表（可能为空）。
     * timeoutMs 给 400ms 是实测值：同一台路由器内往返不到 30ms，400ms 足够覆盖丢包。
     */
    suspend fun lanPeers(hash: String, timeoutMs: Int = 400): List<String> =
        kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) {
            if (hash.length < 16) return@withContext emptyList()
            if (localIp() == null) return@withContext emptyList()      // 不在局域网就别喊了
            startDiscovery()
            val sock = udp ?: return@withContext emptyList()
            val out = mutableListOf<String>()
            val probe = (Q + hash.take(16)).toByteArray()
            runCatching {
                sock.send(java.net.DatagramPacket(probe, probe.size,
                    java.net.InetAddress.getByName("255.255.255.255"), DISCOVERY_PORT))
            }
            val deadline = System.currentTimeMillis() + timeoutMs
            val buf = ByteArray(1024)
            while (System.currentTimeMillis() < deadline) {
                val p = java.net.DatagramPacket(buf, buf.size)
                val left = (deadline - System.currentTimeMillis()).toInt().coerceAtLeast(1)
                sock.soTimeout = left
                val got = runCatching { sock.receive(p); true }.getOrDefault(false)
                if (!got) break
                val text = runCatching { String(p.data, 0, p.length) }.getOrDefault("")
                if (!text.startsWith(A)) continue
                val body = text.removePrefix(A)
                val hashes = body.substringBefore('|')
                if (!hashes.split(',').contains(hash.take(16))) continue
                val addr = body.substringAfter('|', "")
                for (c in addr.split(',')) {
                    val one = c.trim()
                    if (one.isNotEmpty() && !out.contains(one)) out.add(one)
                }
            }
            out
        }

    private fun handle(client: java.net.Socket) {
        runCatching {
            client.soTimeout = 15_000
            val reader = client.getInputStream().bufferedReader()
            val requestLine = reader.readLine() ?: return@runCatching
            var rangeHeader: String? = null
            var contentLength = 0L
            while (true) {
                val line = reader.readLine() ?: break
                if (line.isEmpty()) break
                if (line.startsWith("Range:", ignoreCase = true)) {
                    rangeHeader = line.substringAfter(':').trim()
                } else if (line.startsWith("Content-Length:", ignoreCase = true)) {
                    contentLength = line.substringAfter(':').trim().toLongOrNull() ?: 0L
                }
            }

            val path = requestLine.split(" ").getOrNull(1) ?: ""
            val out = client.getOutputStream()

            // POST /push/<hash前16位>：对方推过来的整份文件
            if (requestLine.startsWith("POST") && path.startsWith("/push/")) {
                val key0 = path.removePrefix("/push/").trim('/')
                val target = pushFile(key0)
                if (target == null) {
                    client.getOutputStream().write(
                        "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray())
                    return@runCatching
                }
                val len = contentLength
                var left = len
                val buf = ByteArray(64 * 1024)
                java.io.FileOutputStream(target).use { fos ->
                    val ins = client.getInputStream()
                    while (left > 0) {
                        val want = minOf(buf.size.toLong(), left).toInt()
                        val n = ins.read(buf, 0, want)
                        if (n <= 0) break
                        fos.write(buf, 0, n)
                        left -= n
                    }
                }
                val out0 = client.getOutputStream()
                if (left == 0L) {
                    out0.write("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok".toByteArray())
                } else {
                    runCatching { target.delete() }
                    out0.write("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray())
                }
                out0.flush()
                return@runCatching
            }

            // 约定：GET /h/<hash前16位>
            val key = when {
                path.startsWith("/h/") -> path.removePrefix("/h/").trim('/')
                else -> ""
            }
            val file = shared[key]
            if (file == null || !file.exists()) {
                out.write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray())
                out.flush()
                return@runCatching
            }

            val total = file.length()
            var start = 0L
            var end = total - 1
            var partial = false
            if (rangeHeader != null && rangeHeader.startsWith("bytes=")) {
                val spec = rangeHeader.removePrefix("bytes=").split("-")
                spec.getOrNull(0)?.toLongOrNull()?.let { start = it }
                spec.getOrNull(1)?.toLongOrNull()?.let { end = it }
                if (end >= total) end = total - 1
                if (start in 0..end) partial = true
            }
            if (!partial) {
                start = 0
                end = total - 1
            }

            val length = end - start + 1
            val head = if (partial) {
                "HTTP/1.1 206 Partial Content\r\n" +
                    "Content-Type: application/octet-stream\r\n" +
                    "Content-Range: bytes $start-$end/$total\r\n" +
                    "Content-Length: $length\r\nConnection: close\r\n\r\n"
            } else {
                "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: application/octet-stream\r\n" +
                    "Content-Length: $total\r\nConnection: close\r\n\r\n"
            }
            out.write(head.toByteArray())

            RandomAccessFile(file, "r").use { raf ->
                raf.seek(start)
                val buf = ByteArray(64 * 1024)
                var left = length
                while (left > 0) {
                    val want = minOf(buf.size.toLong(), left).toInt()
                    val n = raf.read(buf, 0, want)
                    if (n <= 0) break
                    out.write(buf, 0, n)
                    left -= n
                }
            }
            out.flush()
        }
        runCatching { client.close() }
    }

    /**
     * 本机的**全局** IPv6（2000::/3）。链路本地 fe80:: 和运营商级 NAT 都不算，
     * ULA（fc00::/7）也不带出去——它们跨网不可达。
     */
    fun publicIpv6(): String? = runCatching {
        java.util.Collections.list(java.net.NetworkInterface.getNetworkInterfaces())
            .filter { runCatching { it.isUp && !it.isLoopback }.getOrDefault(false) }
            .flatMap { iface -> java.util.Collections.list(iface.inetAddresses) }
            .filterIsInstance<java.net.Inet6Address>()
            .mapNotNull { a ->
                val h = a.hostAddress ?: return@mapNotNull null
                if (a.isLoopbackAddress || a.isLinkLocalAddress || a.isSiteLocalAddress || a.isMulticastAddress) {
                    return@mapNotNull null
                }
                if (!h.contains(":")) return@mapNotNull null
                h.substringBefore('%')          // 去掉 %wlan0 这种 zone 后缀
            }
            .firstOrNull { ip ->
                val head = ip.substringBefore(':').lowercase()
                head.toIntOrNull(16)?.let { it in 0x2000..0x3fff } == true   // 2000::/3 全局单播
            }
    }.getOrNull()

    /** 本机局域网 IPv4，优先常见私网段。 */
    fun localIp(): String? = runCatching {
        val all = java.util.Collections.list(java.net.NetworkInterface.getNetworkInterfaces())
            .filter { runCatching { it.isUp && !it.isLoopback }.getOrDefault(false) }
            .flatMap { iface -> java.util.Collections.list(iface.inetAddresses) }
            .filterIsInstance<Inet4Address>()
            .mapNotNull { it.hostAddress }
            .filter { it.isNotBlank() }
        all.firstOrNull { it.startsWith("192.168.") }
            ?: all.firstOrNull { it.startsWith("10.") }
            ?: all.firstOrNull { ip ->
                val p = ip.split(".")
                p.size == 4 && p[0] == "172" && (p[1].toIntOrNull() ?: 0) in 16..31
            }
            ?: all.firstOrNull()
    }.getOrNull()

    private fun isLan(host: String): Boolean =
        host.startsWith("192.168.") || host.startsWith("10.") ||
            (host.startsWith("172.") && (host.split(".").getOrNull(1)?.toIntOrNull() ?: 0) in 16..31)

    /** 候选串 "a:1,b:2" → 局域网优先，其次 IPv6，最后其它。 */
    private fun orderCandidates(addr: String): List<String> {
        val parts = addr.split(',').map { it.trim() }.filter { it.isNotEmpty() }
        val lan = parts.filter { !it.startsWith("[") && isLan(it.substringBefore(':')) }
        val v6 = parts.filter { it.startsWith("[") }
        val rest = parts - lan.toSet() - v6.toSet()
        return lan + v6 + rest
    }

    /**
     * 从某个做种端取一段字节。addr 可能是逗号分隔的多个候选
     * （局域网 IPv4 + 全局 IPv6），按顺序试，谁先通就用谁。
     * 局域网给 1.2 秒、IPv6 给 2.5 秒——公网握手比局域网慢一个量级。
     */
    suspend fun fetchRange(addr: String, key: String, start: Long, end: Long): ByteArray? =
        kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) {
            if (addr.isBlank() || key.isBlank()) return@withContext null
            for (cand in orderCandidates(addr)) {
                val timeout = if (cand.startsWith("[")) 2500 else 1200
                val got = runCatching {
                    val conn = (URL("http://$cand/h/$key").openConnection() as HttpURLConnection).apply {
                        connectTimeout = timeout
                        readTimeout = 20000
                        setRequestProperty("Range", "bytes=$start-$end")
                        setRequestProperty("Connection", "close")
                    }
                    try {
                        if (conn.responseCode !in 200..299) null
                        else conn.inputStream.use { it.readBytes() }
                    } finally {
                        conn.disconnect()
                    }
                }.getOrNull()
                if (got != null) return@withContext got
            }
            null
        }
}
