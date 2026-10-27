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

    /** 起监听（只起一次）。返回本机内网地址的 host:port，或 null。 */
    fun ensureUp(): String? {
        socket?.let { srv ->
            val ip = localIp() ?: return null
            return "$ip:${srv.localPort}"
        }
        val srv = runCatching { ServerSocket(0) }.getOrNull() ?: return null
        socket = srv
        port = srv.localPort
        thread(isDaemon = true, name = "seed-accept") {
            while (socket != null) {
                val client = runCatching { srv.accept() }.getOrNull() ?: break
                thread(isDaemon = true, name = "seed-serve") { handle(client) }
            }
        }
        val ip = localIp() ?: run { stop(); return null }
        return "$ip:$port"
    }

    fun stop() {
        runCatching { socket?.close() }
        socket = null
        shared.clear()
        port = 0
    }

    private fun handle(client: java.net.Socket) {
        runCatching {
            client.soTimeout = 15_000
            val reader = client.getInputStream().bufferedReader()
            val requestLine = reader.readLine() ?: return@runCatching
            var rangeHeader: String? = null
            while (true) {
                val line = reader.readLine() ?: break
                if (line.isEmpty()) break
                if (line.startsWith("Range:", ignoreCase = true)) {
                    rangeHeader = line.substringAfter(':').trim()
                }
            }

            val path = requestLine.split(" ").getOrNull(1) ?: ""
            val out = client.getOutputStream()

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

    /** 从某台机器取一段字节（用于多源拼块）。 */
    suspend fun fetchRange(addr: String, key: String, start: Long, end: Long): ByteArray? =
        kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) {
            if (addr.isBlank() || key.isBlank()) return@withContext null
            runCatching {
                val conn = (URL("http://$addr/h/$key").openConnection() as HttpURLConnection).apply {
                    connectTimeout = 1500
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
        }
}
