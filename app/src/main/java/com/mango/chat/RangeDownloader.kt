package com.mango.chat

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException
import java.io.RandomAccessFile
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.atomic.AtomicLong

/**
 * Same idea as the forum's chunked JS downloader, on Android: probe the file, split it into
 * byte ranges, fetch the ranges in parallel and write them into one file, then fall back to a
 * single connection if the server does not answer 206.
 *
 * Chunk count follows the size (<8 MB: 1, <16 MB: 4, <32 MB: 6, else 8), and every range is
 * written at its own offset through one locked handle, so the result is the original bytes.
 */
object RangeDownloader {
    private const val PARALLEL = 4
    private const val BUFFER = 64 * 1024
    private const val MB = 1024L * 1024L

    private data class Probe(val length: Long, val ranges: Boolean, val etag: String?)

    suspend fun download(
        url: String,
        target: File,
        onProgress: (Float) -> Unit = {},
    ): Result<File> = withContext(Dispatchers.IO) {
        val temp = File(target.parentFile, target.name + ".part")
        val probe = runCatching { probe(url) }.getOrNull()

        if (probe != null && probe.ranges && probe.length > 0) {
            val chunks = plan(probe.length)
            if (chunks.size > 1) {
                try {
                    temp.delete()
                    RandomAccessFile(temp, "rw").use { raf ->
                        raf.setLength(probe.length)
                        val lock = Any()
                        val done = AtomicLong(0)
                        val gate = Semaphore(PARALLEL)
                        coroutineScope {
                            chunks.map { (from, to) ->
                                async {
                                    gate.withPermit {
                                        fetchRange(url, from, to, probe.etag, lock, raf) { n ->
                                            onProgress(done.addAndGet(n).toFloat() / probe.length)
                                        }
                                    }
                                }
                            }.awaitAll()
                        }
                    }
                    if (!temp.renameTo(target)) {
                        temp.copyTo(target, overwrite = true)
                        temp.delete()
                    }
                    return@withContext Result.success(target)
                } catch (e: Exception) {
                    temp.delete()
                }
            }
        }

        try {
            single(url, temp, onProgress)
            if (!temp.renameTo(target)) {
                temp.copyTo(target, overwrite = true)
                temp.delete()
            }
            Result.success(target)
        } catch (e: Exception) {
            temp.delete()
            Result.failure(e)
        }
    }

    private fun plan(size: Long): List<Pair<Long, Long>> {
        val parts = when {
            size < 8 * MB -> 1
            size < 16 * MB -> 4
            size < 32 * MB -> 6
            else -> 8
        }
        if (parts == 1) return listOf(0L to size - 1)
        val step = size / parts
        return (0 until parts).map { i ->
            val from = i * step
            val to = if (i == parts - 1) size - 1 else from + step - 1
            from to to
        }
    }

    private fun probe(url: String): Probe? {
        val conn = (URL(url).openConnection() as HttpURLConnection).apply {
            requestMethod = "HEAD"
            connectTimeout = 15000
            readTimeout = 15000
        }
        return try {
            if (conn.responseCode !in 200..299) return null
            val length = conn.getHeaderField("Content-Length")?.toLongOrNull() ?: return null
            val ranges = conn.getHeaderField("Accept-Ranges")?.contains("bytes", true) == true
            Probe(length, ranges, conn.getHeaderField("ETag"))
        } finally {
            conn.disconnect()
        }
    }

    private fun fetchRange(
        url: String,
        from: Long,
        to: Long,
        etag: String?,
        lock: Any,
        raf: RandomAccessFile,
        onBytes: (Long) -> Unit,
    ) {
        val conn = (URL(url).openConnection() as HttpURLConnection).apply {
            requestMethod = "GET"
            connectTimeout = 15000
            readTimeout = 30000
            setRequestProperty("Range", "bytes=$from-$to")
            if (etag != null) setRequestProperty("If-Range", etag)
        }
        try {
            if (conn.responseCode != 206) {
                throw IOException("range not supported: ${conn.responseCode}")
            }
            conn.inputStream.use { input ->
                val buf = ByteArray(BUFFER)
                var pos = from
                while (pos <= to) {
                    val want = minOf(BUFFER.toLong(), to - pos + 1).toInt()
                    val n = input.read(buf, 0, want)
                    if (n < 0) break
                    synchronized(lock) {
                        raf.seek(pos)
                        raf.write(buf, 0, n)
                    }
                    pos += n
                    onBytes(n.toLong())
                }
            }
        } finally {
            conn.disconnect()
        }
    }

    private fun single(url: String, temp: File, onProgress: (Float) -> Unit) {
        val conn = (URL(url).openConnection() as HttpURLConnection).apply {
            requestMethod = "GET"
            connectTimeout = 15000
            readTimeout = 30000
        }
        try {
            val total = conn.contentLengthLong
            conn.inputStream.use { input ->
                temp.outputStream().use { out ->
                    val buf = ByteArray(BUFFER)
                    var read = 0L
                    while (true) {
                        val n = input.read(buf)
                        if (n < 0) break
                        out.write(buf, 0, n)
                        read += n
                        if (total > 0) onProgress(read.toFloat() / total)
                    }
                }
            }
        } finally {
            conn.disconnect()
        }
    }
}
