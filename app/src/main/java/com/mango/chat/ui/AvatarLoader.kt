package com.mango.chat.ui

import android.content.Context
import android.graphics.BitmapFactory
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import com.mango.chat.infra.net.HPlus
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File
import java.util.concurrent.ConcurrentHashMap

/**
 * 头像加载器：内存 LRU + 磁盘缓存 + 按显示尺寸降采样。
 *
 * 之前 `AvatarImage` 里有三个问题，都会在低端机上放大成卡顿：
 *
 *  1. **解码在主线程**。`LaunchedEffect` 跑在主调度器上，`BitmapFactory.decodeByteArray`
 *     直接在那儿把整张图解出来 —— 一张 512×512 的图是 1 MB，列表里八行就是八次主线程解码。
 *     `dumpsys gfxinfo` 上就是掉帧。
 *  2. **按原图解**。头像显示出来只有 44dp（xxhdpi 约 132px），却按 512px 解，
 *     内存是需要的 16 倍。
 *  3. **缓存无上限且按 URL 记**。每次换头像 URL 都会变，旧的永不淘汰，进程越用越大。
 *
 * 现在：解码在 IO 线程、按目标像素降采样、内存用 LruCache 限量、磁盘按 URL 哈希存一份，
 * 同一个 URL 并发请求会合流成一次下载（列表行和标题栏都会要同一个头像）。
 */
object AvatarLoader {

    /** 8 MB 上限；按 bitmap 实际字节数计，不是按条数。 */
    private val mem = object : android.util.LruCache<String, ImageBitmap>(8 * 1024 * 1024) {
        override fun sizeOf(key: String, value: ImageBitmap): Int = value.width * value.height * 4
    }

    private val inflight = ConcurrentHashMap<String, kotlinx.coroutines.Deferred<ImageBitmap?>>()
    private val fileLock = Mutex()

    /**
     * 自己的作用域：下载不该跟着某一个列表行的生命周期走
     * （滚走了就取消，下次滑回来又得重下，白白多打一次请求）。
     */
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    /** 磁盘缓存目录：filesDir/avatars。走 cacheDir 会被系统清掉，头像要长期留着。 */
    private fun dir(context: Context): File =
        File(context.filesDir, "avatars").apply { if (!exists()) mkdirs() }

    private fun keyOf(url: String): String =
        url.hashCode().toUInt().toString(16) + "-" + url.takeLast(24).hashCode().toUInt().toString(16)

    /**
     * 取头像。内存 → 磁盘 → 网络，逐级回退。
     *
     * [px] 是显示尺寸（像素），用来算 `inSampleSize`。给 0 表示不降采样（调用方自己清楚）。
     */
    suspend fun load(context: Context, url: String, px: Int): ImageBitmap? {
        if (url.isBlank()) return null

        mem.get(url)?.let { return it }

        // 同一个 URL 正在下就别再下第二次：列表行 + 会話标题栏经常会同时要同一张
        val existing = inflight[url]
        if (existing != null) return runCatching { existing.await() }.getOrNull()

        val job = scope.async {
            try {
                val cached = readDisk(context, url)
                val bytes = cached ?: HPlus.fetchBytes(url)?.also { writeDisk(context, url, it) }
                if (bytes == null) return@async null
                val bitmap = decode(bytes, px) ?: return@async null
                val image = bitmap.asImageBitmap()
                mem.put(url, image)
                image
            } catch (t: Throwable) {
                null
            } finally {
                inflight.remove(url)
            }
        }
        inflight[url] = job
        return runCatching { job.await() }.getOrNull()
    }

    private suspend fun readDisk(context: Context, url: String): ByteArray? = withContext(Dispatchers.IO) {
        runCatching {
            val f = File(dir(context), keyOf(url))
            if (f.exists() && f.length() > 0) f.readBytes() else null
        }.getOrNull()
    }

    private suspend fun writeDisk(context: Context, url: String, bytes: ByteArray) = withContext(Dispatchers.IO) {
        runCatching {
            fileLock.withLock {
                val f = File(dir(context), keyOf(url))
                if (!f.exists()) {
                    // 先写临时文件再改名，避免半截文件被下次读到
                    val tmp = File(f.absolutePath + ".tmp")
                    tmp.writeBytes(bytes)
                    tmp.renameTo(f)
                    trim(context)
                }
            }
        }
    }

    /** 磁盘也别无限涨：超过 200 个就按最久未修改删掉一批。头像本身很小。 */
    private fun trim(context: Context) {
        runCatching {
            val files = dir(context).listFiles()?.filter { it.isFile } ?: return
            if (files.size <= 200) return
            files.sortedBy { it.lastModified() }.take(files.size - 200).forEach { it.delete() }
        }
    }

    /**
     * 按目标像素做整数倍降采样后解码。
     *
     * 聊天里给的是 210dp 宽的图（约 630px），以前按原图 1600px 整张解 ——
     * 一张就占 7.7 MB，一个会话几张图就能把低端机顶到 OOM 边缘。
     * 这里降到显示尺寸的 1~2 倍，内存相差一个数量级。
     */
    fun decodeTo(bytes: ByteArray, px: Int): android.graphics.Bitmap? = decode(bytes, px)

    /** 按目标像素做整数倍降采样。EXIF 旋转不处理——头像都是服务端裁好的方图。 */
    private fun decode(bytes: ByteArray, px: Int): android.graphics.Bitmap? {
        if (px <= 0) return BitmapFactory.decodeByteArray(bytes, 0, bytes.size)
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null

        var sample = 1
        while (bounds.outWidth / (sample * 2) >= px && bounds.outHeight / (sample * 2) >= px) {
            sample *= 2
        }
        val opts = BitmapFactory.Options().apply {
            inSampleSize = sample
            // 头像不需要 32 位色深，565 省一半内存且肉眼无差
            inPreferredConfig = android.graphics.Bitmap.Config.RGB_565
        }
        return runCatching { BitmapFactory.decodeByteArray(bytes, 0, bytes.size, opts) }.getOrNull()
    }

    /** 供诊断用：当前内存缓存占用（KB）。 */
    fun cacheKb(): Int = mem.size() / 1024
}
