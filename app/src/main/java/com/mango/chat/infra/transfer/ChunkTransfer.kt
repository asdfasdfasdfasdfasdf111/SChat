package com.mango.chat.infra.transfer

import java.io.File
import java.io.RandomAccessFile
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import com.mango.chat.infra.net.ChatApi

/**
 * 文件走「分块中转」，服务器不长期保存。
 *
 * 为什么这么绕：服务器的**存储**很小，但**带宽**不限。
 * 所以不做「上传整个文件、留在服务器上」那种事——那一份文件就要占一格存储。
 * 改成：切成块，逐块推上去，接收方取完就清（或 20 分钟自动过期）。
 * 服务器上永远只有「正在飞的那几块」。
 *
 * 手机上传窄，所以发送方按块推、接收方按块拉，天然并行；
 * 群里多个人各自持有某几块时，同样的机制可以让他们分担上传。
 *
 * 消息里存的是一条描述：chunk:<blob>/<块数>/<总字节>/<文件名>
 */
object ChunkTransfer {

    private const val CHUNK = 256 * 1024
    private const val PARALLEL = 4

    private const val PREFIX = "chunk:"

    fun encode(blob: String, total: Int, size: Long, name: String): String =
        "$PREFIX$blob/$total/$size/" + name.replace("/", "_")

    /** 解析 chunk: 描述；不是分块消息返回 null。 */
    fun parse(path: String): Ticket? {
        if (!path.startsWith(PREFIX)) return null
        val rest = path.removePrefix(PREFIX)
        val parts = rest.split("/", limit = 4)
        if (parts.size < 4) return null
        val blob = parts[0]
        val total = parts[1].toIntOrNull() ?: return null
        val size = parts[2].toLongOrNull() ?: return null
        if (blob.length < 16 || total <= 0 || size <= 0) return null
        return Ticket(blob, total, size, parts[3])
    }

    data class Ticket(val blob: String, val total: Int, val size: Long, val name: String)

    /** 用 blob id 当作追踪键（它已经是 32 位随机十六进制，不会撞）。 */
    fun blobHash(ticket: Ticket): String = ticket.blob

    /**
     * 发送文件：**一个字节都不上传**。
     *
     * 本机登记成做种端，只把「hash + 名字 + 大小」这条标签发到服务器；
     * 服务器自此知道的只有一个哈希和一条消息，永远看不到文件内容。
     * 接收方靠 seeds 拿到本机地址后直连来取（局域网/IPv6/打洞）。
     */
    suspend fun send(file: File, onProgress: (Int) -> Unit = {}): String? = withContext(Dispatchers.IO) {
        if (!file.exists() || file.length() <= 0) return@withContext null
        val size = file.length()

        val hash = sha256Of(file) ?: return@withContext null
        PeerServer.share(hash, file)
        val addr = PeerServer.ensureUp() ?: return@withContext null
        if (!ChatApi.announceSeed(hash, addr)) return@withContext null
        onProgress(100)
        android.util.Log.d("SChatChunk",
            "标签已发布（0 字节上传）：${file.name} $size B hash=${hash.take(16)} @ $addr")
        encode(hash.take(32), 1, size, file.name)
    }

    /** 文件内容 SHA-256（十六进制小写）。 */
    private fun sha256Of(file: File): String? = runCatching {
        val md = java.security.MessageDigest.getInstance("SHA-256")
        file.inputStream().use { ins ->
            val buf = ByteArray(1 shl 16)
            while (true) {
                val n = ins.read(buf)
                if (n <= 0) break
                md.update(buf, 0, n)
            }
        }
        md.digest().joinToString("") { b -> "%02x".format(b) }
    }.getOrNull()

    /**
     * 对面接受了就删通道 —— 接收方拉完完整文件后调一次。
     *
     * 语义：这份文件现在两端各有一份了，tracker 上留着 seed/want 只会让别人
     * 继续来拉，没有意义。删掉后 tracker 上这个 hash 彻底消失。
     */
    suspend fun done(ticket: Ticket) {
        val h = blobHash(ticket)
        if (h.length < 16) return
        runCatching { ChatApi.seedDone(h) }
            .onSuccess { android.util.Log.d("SChatChunk", "通道已删（对面已接受）：${h.take(16)}") }
    }

    /** 从服务器把块拉下来拼成完整文件。 */
    suspend fun receive(ticket: Ticket, dest: File, onProgress: (Int) -> Unit = {}): Boolean =
        withContext(Dispatchers.IO) {
            // 先看看有没有别的手机已经完整持有这份——有的话直接整份拿，比逐块挤服务器快
            val hash = blobHash(ticket)
            val lanPeers = PeerServer.lanPeers(hash.take(16))
            val plan = ChatApi.seeds(hash)
            val allPeers = (lanPeers + (plan?.peers ?: emptyList())).distinct()
            if (allPeers.isNotEmpty()) {
                for (peer in allPeers) {
                    val bytes = PeerServer.fetchRange(peer, hash.take(16), 0, ticket.size - 1) ?: continue
                    if (bytes.size.toLong() == ticket.size) {
                        dest.parentFile?.mkdirs()
                        runCatching { dest.writeBytes(bytes) }.getOrNull()?.let {
                            onProgress(100)
                            android.util.Log.d("SChatChunk", "从另一台手机整份拿到 ${dest.name}（${bytes.size}B）")
                            return@withContext true
                        }
                    }
                }
            }

            dest.parentFile?.mkdirs()
            dest.delete()
            RandomAccessFile(dest, "rw").use { it.setLength(ticket.size) }
            val chunk = CHUNK.toLong()
            val sem = Semaphore(PARALLEL)
            var done = 0L
            val ok = coroutineScope {
                (0 until ticket.total).map { i ->
                    async(Dispatchers.IO) {
                        sem.withPermit {
                            val bytes = ChatApi.chunkGet(ticket.blob, i) ?: return@withPermit false
                            val start = i.toLong() * chunk
                            RandomAccessFile(dest, "rw").use { raf ->
                                raf.seek(start)
                                raf.write(bytes)
                            }
                            synchronized(this) {
                                done += bytes.size.toLong()
                                onProgress(((done * 100) / ticket.size).toInt().coerceIn(0, 99))
                            }
                            true
                        }
                    }
                }.awaitAll().all { it }
            }
            if (!ok || dest.length() != ticket.size) {
                dest.delete()
                android.util.Log.d("SChatChunk", "拼装失败，块没有全部到位")
                return@withContext false
            }
            onProgress(100)
            // 不立刻请服务器删：可能还有别人正在拉同一份，交给 20 分钟 TTL
            android.util.Log.d("SChatChunk", "拼装完成 ${dest.name} ${dest.length()}B")

            // 拼完就变成新的源：别人（尤其是后进群的人）可以从我这拿，
            // 不必再去挤服务器。这是「一个人传完，后面很多人一起传」的起点。
            // hash 在上面已经算过了，直接复用
            PeerServer.share(hash, dest)
            val addr = PeerServer.ensureUp()
            if (addr != null) {
                ChatApi.announceSeed(hash, addr)
                android.util.Log.d("SChatChunk", "开始为 ${dest.name} 做种 @ $addr")
            }
            true
        }
}
