package com.mango.chat.infra.service

import android.content.Context
import android.content.Intent
import androidx.core.content.FileProvider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.File
import java.io.RandomAccessFile
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.atomic.AtomicLong
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.net.HPlus

/**
 * 自动更新。
 *
 * 下载沿用 SL 那套结构（`SLCore/Update/AppUpdateService.swift` 的 `download`）：
 *   1. 先发 `Range: bytes=0-0` 探一下，**只有回 206 才敢分块**；回 200 说明服务器忽略 Range，回退单流。
 *   2. 按大小收敛路数（不是越多越快，见下面的实测说明）。
 *   3. 每路写进同一个文件的对应偏移，按字节里程碑汇报进度。
 *
 * 为什么不是「越多越快」——SL 那边在同一家免费主机上实测过（18.36MB 的包，同一进程内交替跑）：
 *   1 路 553 KB/s · 6 路 759 KB/s；另一组里 1 路 1440 KB/s 而 **6 路只有 550 KB/s**。
 * 这台主机在「放开 / 限速」两种状态间跳，限速时多连接只是把同一份带宽切碎、还多付建连和挑战解算。
 * 所以取「永不最差」的折中，并且把档位按 SChat 的包大小（7~8MB）往下挪了一档。
 */
object Updater {

    data class Release(
        val code: Int,
        val name: String,
        val url: String,
        val size: Long,
        val notes: String,
    )

    /** 每块落盘/汇报的粒度。64KB 对 7.5MB 是 0.85% 一格，慢速链路上也是连续爬动而不是一蹦一格。 */
    private const val REPORT_BYTES = 64 * 1024

    fun installedVersionCode(context: Context): Int = runCatching {
        val info = context.packageManager.getPackageInfo(context.packageName, 0)
        // longVersionCode 是 API 28 才有的。低版本上它抛 NoSuchMethodError，被 runCatching
        // 吞掉后返回 0 —— 于是「服务端版本 > 0」永远成立，装到最新版还会一直提示更新。
        if (android.os.Build.VERSION.SDK_INT >= 28) {
            info.longVersionCode.toInt()
        } else {
            @Suppress("DEPRECATION")
            info.versionCode
        }
    }.getOrDefault(0)

    // ---- 更新源：三处兜底 --------------------------------------------------
    // ① 老站 touch.php（已在线，最稳）  ② 新站 /api（腾讯云，函数读 GitHub）
    // ③ GitHub Release 直连（国外网络可用）
    // 每个源返回同一份数据，谁先通就用谁；下载 URL 一律由服务端给，客户端不硬编码。
    private const val NEW_BASE = "https://schat.app.workbuddy.host"
    private const val GH_LATEST =
        "https://api.github.com/repos/asdfasdfasdfasdfasdf111/SChat/releases/latest"

    private suspend fun fromUrl(url: String, headers: Map<String, String> = emptyMap()): Release? =
        withContext(Dispatchers.IO) {
            runCatching {
                val c = (java.net.URL(url).openConnection() as java.net.HttpURLConnection).apply {
                    connectTimeout = 6000; readTimeout = 8000
                    headers.forEach { (k, v) -> setRequestProperty(k, v) }
                }
                val body = try {
                    if (c.responseCode !in 200..299) null else c.inputStream.bufferedReader().readText()
                } finally { c.disconnect() }
                if (body.isNullOrBlank()) return@runCatching null
                val o = JSONObject(body)
                val code = o.optInt("versionCode", 0)
                val u = o.optString("url")
                if (code <= 0 || u.isBlank()) return@runCatching null
                val abs = if (u.startsWith("http")) u else NEW_BASE.trimEnd('/') + "/" + u.trimStart('/')
                Release(code, o.optString("versionName"), abs, o.optLong("size"), o.optString("notes"))
            }.getOrNull()
        }

    /** GitHub Release：versionCode 从发布说明里的 versionCode=NN 读（CI 写入）。 */
    private suspend fun fromGitHub(): Release? = withContext(Dispatchers.IO) {
        runCatching {
            val c = (java.net.URL(GH_LATEST).openConnection() as java.net.HttpURLConnection).apply {
                connectTimeout = 6000; readTimeout = 8000
                setRequestProperty("Accept", "application/vnd.github+json")
                setRequestProperty("User-Agent", "SChat-Updater")
            }
            val body = try {
                if (c.responseCode !in 200..299) null else c.inputStream.bufferedReader().readText()
            } finally { c.disconnect() } ?: return@runCatching null
            val root = JSONObject(body)
            val notes = root.optString("body")
            val code = Regex("versionCode\\s*=\\s*(\\d+)").find(notes)?.groupValues?.get(1)?.toIntOrNull()
                ?: return@runCatching null
            val assets = root.optJSONArray("assets") ?: return@runCatching null
            for (i in 0 until assets.length()) {
                val a = assets.optJSONObject(i) ?: continue
                if (a.optString("name") == "SChat.apk") {
                    return@runCatching Release(
                        code = code,
                        name = root.optString("tag_name").removePrefix("v"),
                        url = a.optString("browser_download_url"),
                        size = a.optLong("size"),
                        notes = notes.lineSequence().firstOrNull { it.isNotBlank() } ?: "",
                    )
                }
            }
            null
        }.getOrNull()
    }

    /** 服务端没配 version 接口时返回 null —— 不是错误，就是没有更新。 */
    suspend fun check(): Release? {
        // 优先用 boot 顺路带回来的版本信息：这台主机每个请求要 1 秒多，
        // 启动时为了查个版本号再单独打一次请求是纯浪费。10 分钟内都算新鲜。
        ChatApi.lastRelease?.let { r ->
            if (System.currentTimeMillis() - r.at < 10 * 60 * 1000L) {
                return Release(r.code, r.name, r.url, r.size, r.notes)
            }
        }
        // ① 老站（现网，已验证可用，且请求体最小）
        run {
            val body = HPlus.call("GET", ChatApi.action("version"), null)
            val o = runCatching { JSONObject(body) }.getOrNull()
            val code = o?.optInt("versionCode", 0) ?: 0
            val url = o?.optString("url") ?: ""
            if (code > 0 && url.isNotBlank()) {
                return Release(code, o!!.optString("versionName"), url,
                    o.optLong("size"), o.optString("notes"))
            }
        }
        // ② 新站（腾讯云）  ③ GitHub 直连
        fromUrl("$NEW_BASE/api?action=version")?.let { return it }
        fromGitHub()?.let { return it }
        return null
    }

    suspend fun download(
        context: Context,
        release: Release,
        onProgress: (Int) -> Unit,
    ): File? = withContext(Dispatchers.IO) {
        val target = File(context.cacheDir, "SChat-${release.code}.apk")
        if (target.exists() && (release.size <= 0 || target.length() == release.size)) {
            onProgress(100)
            return@withContext target
        }

        ChatApi.endpoint()   // 先 ping 一次，把 __test cookie 弄热；静态文件也要过这道门
        // url 可能是绝对地址（GitHub / 新站），也可能还是相对路径（老站）
        val source = if (release.url.startsWith("http")) release.url
                     else HPlus.base + "/" + release.url.trimStart('/')

        val probe = probe(source)
        android.util.Log.d("SChatUpdate", "range probe: 206=${probe.second} total=${probe.first} expect=${release.size}")
        val total = if (probe.first > 0) probe.first else release.size
        val rangeOk = probe.second && total > 0

        // 调参用：cacheDir/lanes 里写个数字就能强制路数（adb run-as ... echo 1 > cache/lanes）。
        // 出问题时靠它现场对比「1 路 vs 2 路」，不用重新打包。
        val forced = runCatching {
            File(context.cacheDir, "lanes").takeIf { it.exists() }?.readText()?.trim()?.toIntOrNull()
        }.getOrNull()
        val lanes = forced ?: if (!rangeOk) 1 else lanesFor(total)
        android.util.Log.d("SChatUpdate", "下载开始：total=$total lanes=$lanes")

        val temp = File(context.cacheDir, "SChat-${release.code}.part")
        temp.delete()
        if (temp.exists()) temp.delete()

        val started = System.currentTimeMillis()
        val ok = if (lanes <= 1) {
            single(source, temp, total, onProgress)
        } else {
            parallel(source, temp, total, lanes, onProgress)
        }
        val cost = System.currentTimeMillis() - started
        val got = if (temp.exists()) temp.length() else 0L
        val rate = if (cost > 0) got * 1000 / cost / 1024 else 0
        android.util.Log.d("SChatUpdate", "下载结束 ok=$ok bytes=$got 用时=${cost}ms ≈${rate}KB/s lanes=$lanes")

        if (!ok || got <= 0L) {
            temp.delete()
            return@withContext null
        }
        if (!temp.renameTo(target)) {
            temp.delete()
            return@withContext null
        }
        onProgress(100)
        target
    }

    /**
     * 先要一个字节，用它确认两件事：服务器认不认 Range（206），以及资源到底多长。
     * 这是「能不能分块」的唯一判据——不探测就并发，服务器一旦忽略 Range 就会拿到 N 份完整文件。
     */
    private fun probe(source: String): Pair<Long, Boolean> {
        val conn = runCatching { (URL(source).openConnection() as HttpURLConnection) }.getOrNull()
            ?: return 0L to false
        return try {
            conn.connectTimeout = 20000
            conn.readTimeout = 30000
            conn.setRequestProperty("Range", "bytes=0-0")
            conn.setRequestProperty("User-Agent", "SChat/1.0 (Android)")
            conn.setRequestProperty("Connection", "close")
            HPlus.cookieHeader()?.let { conn.setRequestProperty("Cookie", it) }
            val code = conn.responseCode
            val total = totalFromContentRange(conn.getHeaderField("Content-Range"))
                ?: conn.contentLengthLong.takeIf { code == 200 && it > 0 } ?: 0L
            total to (code == 206)
        } catch (e: Exception) {
            0L to false
        } finally {
            conn.disconnect()
        }
    }

    /** 形如 "bytes 0-0/7503205" → 7503205；总长未知（斜杠后是星号）→ null。 */
    internal fun totalFromContentRange(header: String?): Long? {
        val h = header ?: return null
        val slash = h.lastIndexOf('/')
        if (slash < 0 || slash == h.length - 1) return null
        val tail = h.substring(slash + 1).trim()
        if (tail == "*") return null
        val v = tail.toLongOrNull() ?: return null
        return if (v > 0) v else null
    }

    /**
     * 路数收敛表 —— 直接沿用 SL 那张（`AppUpdateService.swift` 的 chunkCount），
     * 因为 SChat 跑在同一家免费主机上，行为一样：**放开时限速两态之间跳**。
     *
     * 本地实测（h-plus.gt.tc，7.5MB 的包）：
     *   2 路 24652ms ≈ 297 KB/s；同一时段单流约 340 KB/s（22s）——分块在这台机器上不加分。
     * SL 那边也量到过「6 路 550 KB/s 而单路 1440 KB/s」。所以这张表是保守值：
     * **永不最差**，包小就别并发。
     */
    internal fun lanesFor(total: Long): Int = when {
        total < 8L shl 20 -> 1
        total < 16L shl 20 -> 2
        total < 32L shl 20 -> 3
        else -> 4
    }

    private fun single(source: String, out: File, total: Long, onProgress: (Int) -> Unit): Boolean {
        val conn = runCatching { (URL(source).openConnection() as HttpURLConnection) }.getOrNull()
            ?: return false
        return try {
            conn.connectTimeout = 20000
            conn.readTimeout = 300000
            conn.setRequestProperty("User-Agent", "SChat/1.0 (Android)")
            conn.setRequestProperty("Connection", "close")
            HPlus.cookieHeader()?.let { conn.setRequestProperty("Cookie", it) }
            if (conn.responseCode !in 200..299) return false
            val declared = conn.contentLengthLong.takeIf { it > 0 } ?: total
            val done = AtomicLong(0)
            conn.inputStream.use { input ->
                out.outputStream().use { sink ->
                    val buf = ByteArray(REPORT_BYTES)
                    while (true) {
                        val n = input.read(buf)
                        if (n <= 0) break
                        sink.write(buf, 0, n)
                        val d = done.addAndGet(n.toLong())
                        if (declared > 0) onProgress(((d * 100) / declared).toInt().coerceIn(0, 99))
                    }
                }
            }
            if (out.length() <= 0) return false
            // 下到的如果是挑战页（HTML），当成安装包会装不上
            if (out.length() < 2048 && total > 8192) {
                android.util.Log.d("SChatUpdate", "单流拿到 ${out.length()} B，像是挑战页，放弃")
                return false
            }
            true
        } catch (e: Exception) {
            false
        } finally {
            conn.disconnect()
        }
    }

    /** 分块并发：每路一个 Range，各自 seek 到偏移写同一个文件，按累计字节汇报进度。 */
    private suspend fun parallel(
        source: String,
        out: File,
        total: Long,
        lanes: Int,
        onProgress: (Int) -> Unit,
    ): Boolean = coroutineScope {
        RandomAccessFile(out, "rw").use { raf -> raf.setLength(total) }
        val done = AtomicLong(0)
        val span = total / lanes
        val jobs = (0 until lanes).map { i ->
            val start = i * span
            val end = if (i == lanes - 1) total - 1 else start + span - 1
            async(Dispatchers.IO) {
                fetchRange(source, out, start, end) { n ->
                    val d = done.addAndGet(n)
                    onProgress(((d * 100) / total).toInt().coerceIn(0, 99))
                }
            }
        }
        jobs.awaitAll().all { it } && out.length() == total
    }

    private fun fetchRange(
        source: String,
        out: File,
        start: Long,
        end: Long,
        onBytes: (Long) -> Unit,
    ): Boolean {
        val conn = runCatching { (URL(source).openConnection() as HttpURLConnection) }.getOrNull()
            ?: return false
        return try {
            conn.connectTimeout = 20000
            conn.readTimeout = 120000
            conn.setRequestProperty("Range", "bytes=$start-$end")
            conn.setRequestProperty("User-Agent", "SChat/1.0 (Android)")
            conn.setRequestProperty("Connection", "close")
            HPlus.cookieHeader()?.let { conn.setRequestProperty("Cookie", it) }
            // 只要不是 206，就说明这一段没被当成 Range 处理，整批作废回退单流
            if (conn.responseCode != 206) return false
            RandomAccessFile(out, "rw").use { raf ->
                raf.seek(start)
                conn.inputStream.use { input ->
                    val buf = ByteArray(REPORT_BYTES)
                    while (true) {
                        val n = input.read(buf)
                        if (n <= 0) break
                        raf.write(buf, 0, n)
                        onBytes(n.toLong())
                    }
                }
            }
            true
        } catch (e: Exception) {
            false
        } finally {
            conn.disconnect()
        }
    }

    /** 交给系统安装器。Android 8+ 还需要用户给一次「安装未知应用」权限。 */
    fun install(context: Context, file: File) {
        val uri = FileProvider.getUriForFile(context, context.packageName + ".files", file)
        val intent = Intent(Intent.ACTION_VIEW)
            .setDataAndType(uri, "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        runCatching { context.startActivity(intent) }
    }

    fun canInstall(context: Context): Boolean = runCatching {
        // 「安装未知应用」这个开关 API 26 才有；更老的系统没有这个概念，直接放行
        if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.O) {
            context.packageManager.canRequestPackageInstalls()
        } else true
    }.getOrDefault(true)
}
