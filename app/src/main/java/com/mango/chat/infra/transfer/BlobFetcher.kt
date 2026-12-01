package com.mango.chat.infra.transfer

import kotlinx.coroutines.runBlocking

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import java.io.File
import java.io.RandomAccessFile
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.atomic.AtomicLong
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.net.HPlus

/**
 * 多源分块下载。
 *
 * 一套文件有多个「供源」：
 *   1. 头 5 天里服务器自己也有一份（host）
 *   2. 已经下载过这个文件、还留在缓存里的其它用户（peer）
 *
 * 把文件切成块，每块派给一个源，并发拉，落到同一个文件的对应偏移。
 * 5 天后服务器删了那份，host 消失，就纯靠 peer 供——源少了会慢，但只要还有一个人留着就能下。
 *
 * 边界（必须说清楚）：
 *   - peer 能不能连上，取决于两台机器在不在同一个网络。公网 peer 需要 NAT 打洞，这里没做。
 *   - 没做块级校验（服务端没存每块的哈希），只在结束时核对总长度。
 */
object BlobFetcher {

    private const val CHUNK_FG = 256 * 1024       // 前台：块小、并发高，抢满带宽
    private const val CHUNK_BG = 512 * 1024       // 后台：块大、并发少，省电省唤醒
    private const val PAR_FG = 6
    private const val PAR_BG = 2

    /** 由 Activity 的生命周期维护。前台全速，后台降档——但**不停**，因为别人可能正靠你这份。 */
    @Volatile
    var foreground: Boolean = true

    private fun chunkSize() = if (foreground) CHUNK_FG else CHUNK_BG
    private fun parallel() = if (foreground) PAR_FG else PAR_BG

    /** url 直取一段（服务器源，要带挑战 cookie） */
    private suspend fun hostRange(path: String, start: Long, end: Long): ByteArray? =
        withContext(Dispatchers.IO) {
            runCatching {
                val conn = (URL(HPlus.base + "/" + path.trimStart('/')).openConnection() as HttpURLConnection).apply {
                    connectTimeout = 8000
                    readTimeout = 30000
                    setRequestProperty("Range", "bytes=$start-$end")
                    setRequestProperty("User-Agent", "SChat/1.0 (Android)")
                    setRequestProperty("X-Client", "schat")
                    setRequestProperty("Connection", "close")
                    HPlus.cookieHeader()?.let { setRequestProperty("Cookie", it) }
                }
                try {
                    if (conn.responseCode !in 200..299) null
                    else conn.inputStream.use { it.readBytes() }
                } finally {
                    conn.disconnect()
                }
            }.getOrNull()
        }

    /** 问 tracker 探一下文件多大（服务器不在时问第一个 peer）。 */
    private suspend fun probeSize(plan: ChatApi.SeedPlan): Long {
        if (plan.size > 0) return plan.size
        return if (plan.hosted && plan.path.isNotBlank()) {
            runCatching {
                val conn = (URL(HPlus.base + "/" + plan.path.trimStart('/')).openConnection() as HttpURLConnection).apply {
                    connectTimeout = 8000
                    readTimeout = 15000
                    setRequestProperty("Range", "bytes=0-0")
                    setRequestProperty("User-Agent", "SChat/1.0 (Android)")
                    HPlus.cookieHeader()?.let { setRequestProperty("Cookie", it) }
                }
                val cr = conn.getHeaderField("Content-Range")
                conn.disconnect()
                cr?.substringAfterLast('/')?.toLongOrNull() ?: 0L
            }.getOrDefault(0L)
        } else 0L
    }

    /**
     * 下载一份文件到 dest。成功返回 true。
     * 落地后会自动向 tracker 登记做种，并让本机开始对外提供它。
     */
    suspend fun fetch(hash: String, dest: File, onProgress: (Int) -> Unit = {}): Boolean {
        // 先在本机局域网里喊一声（同一路由器 2.4G/5G 属于同一子网，跨频段也通），
        // 有人有就直接从他那儿取；这一步不经过服务器。
        // 0) 已经被人推过来了？直接收下，连信令都不用问
        PeerServer.takePushed(hash)?.let { pushed ->
            dest.parentFile?.mkdirs()
            if (runCatching { pushed.copyTo(dest, overwrite = true); pushed.delete() }.isSuccess) {
                onProgress(100)
                android.util.Log.d("SChatSwarm", "收到对方推送：hash=$hash ${dest.length()}B")
                return true
            }
        }

        val plan = ChatApi.seeds(hash) ?: return false
        val size = probeSize(plan)
        if (size <= 0) {
            android.util.Log.d("SChatSwarm", "拿不到大小，放弃：hash=$hash")
            return false
        }

        // 只有「服务器说有人在供源」时才值得做局域网探测与推送登记；
        // 平时对方根本不在线，这两个动作纯属白等（各 400ms / 1500ms）。
        val hasPeers = plan.peers.isNotEmpty()
        val lanPeers = if (hasPeers && PeerServer.localIp() != null) {
            PeerServer.lanPeers(hash.take(16))
        } else emptyList()
        if (hasPeers) {
            PeerServer.candidates(PeerServer.port)?.let { mine -> ChatApi.wantPush(hash, mine) }
        }

        // 供源清单：服务器（如果还在）+ 所有做种的人
        val hostSource = if (plan.hosted && plan.path.isNotBlank()) plan.path else null
        val peers = (lanPeers + plan.peers).distinct()   // 局域网源优先
        if (hostSource == null && peers.isEmpty()) {
            android.util.Log.d("SChatSwarm", "没有任何源：hash=$hash")
            return false
        }

        dest.parentFile?.mkdirs()
        dest.delete()
        RandomAccessFile(dest, "rw").use { it.setLength(size) }

        // 登记完 want 之后给做种方一点时间主动推过来（推送是出站，穿透希望更大）。
        // 抢在服务器分块下载之前拿到的整份文件，完全不占服务器带宽。
        runBlocking {
            var waited = 0
            while (hasPeers && waited < 700) {
                PeerServer.takePushed(hash)?.let { pushed ->
                    dest.parentFile?.mkdirs()
                    if (runCatching { pushed.copyTo(dest, overwrite = true); pushed.delete() }.isSuccess) {
                        onProgress(100)
                        android.util.Log.d("SChatSwarm", "等到推送：hash=$hash ${dest.length()}B")
                        return@runBlocking
                    }
                }
                kotlinx.coroutines.delay(150)
                waited += 150
            }
        }
        if (dest.exists() && dest.length() == size) return true

        val total = size
        val chunk = chunkSize()
        val count = ((total + chunk - 1) / chunk).toInt().coerceAtLeast(1)
        val done = AtomicLong(0)
        val sem = Semaphore(parallel())
        android.util.Log.d("SChatSwarm",
            "开始 hash=$hash size=$total 块=$count 并发=${parallel()} " +
            "模式=${if (foreground) "前台全速" else "后台省电"} " +
            "服务器=${if (hostSource != null) "有" else "已过期"} peers=${peers.size}")

        val ok = coroutineScope {
            (0 until count).map { i ->
                async(Dispatchers.IO) {
                    sem.withPermit {
                        val start = i.toLong() * chunk
                        val end = minOf(start + chunk - 1, total - 1)
                        // 轮转分配：第 i 块交给第 (i % 源数) 个源，让每个源都有活干
                        val sources = buildList {
                            if (hostSource != null) add("host")
                            peers.forEach { add(it) }
                        }
                        var bytes: ByteArray? = null
                        var attempt = 0
                        while (bytes == null && attempt < sources.size) {
                            val pick = sources[(i + attempt) % sources.size]
                            bytes = if (pick == "host") {
                                hostRange(hostSource!!, start, end)
                            } else {
                                PeerServer.fetchRange(pick, hash.take(16), start, end)
                            }
                            attempt++
                        }
                        val got = bytes
                        if (got == null) {
                            false
                        } else {
                            RandomAccessFile(dest, "rw").use { raf ->
                                raf.seek(start)
                                raf.write(got)
                            }
                            val d = done.addAndGet(got.size.toLong())
                            onProgress(((d * 100) / total).toInt().coerceIn(0, 99))
                            true
                        }
                    }
                }
            }.awaitAll().all { it }
        }

        if (!ok || dest.length() != size) {
            android.util.Log.d("SChatSwarm", "失败 hash=$hash 得到 ${dest.length()}/$size")
            dest.delete()
            return false
        }
        onProgress(100)
        android.util.Log.d("SChatSwarm", "完成 hash=$hash size=$size")

        // 落地即做种：本机开始对外提供，同时告诉 tracker
        PeerServer.share(hash, dest)
        val addr = PeerServer.ensureUp()
        if (addr != null) ChatApi.announceSeed(hash, addr)
        return true
    }

    /** 文件名 b<16位hash>.<ext> → 取 hash 前缀 */
    fun hashOfPath(path: String): String {
        val name = path.substringAfterLast('/')
        return if (name.length > 1 && name[0] == 'b') {
            name.substring(1).substringBefore('.').lowercase()
        } else ""
    }
}
