package com.mango.chat.infra.media

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import java.io.File

/**
 * 上传前把图片压一遍。
 *
 * 为什么必须压：手机拍的一张照片动辄 3–5MB，聊天里几十张就把服务器那点存储吃光了。
 * 而我们只是「聊天里看一眼」——不需要原图。
 *
 * 两档：
 *   - 聊天图片：最长边 1600px、JPEG 质量 85（肉眼几乎看不出，体积通常降到 1/5 以下）
 *   - 头像/动态配图：最长边 1080px、质量 82
 *
 * 用 inSampleSize 先做整数倍降采样（省内存，避免 OOM），再按需精确缩放，
 * 最后 JPEG 编码。不做这一步的话，大图解码本身就可能把内存打爆。
 */
object ImageShrink {

    data class Result(val file: File, val originalBytes: Long, val bytes: Long) {
        val savedPercent: Int
            get() = if (originalBytes <= 0) 0
            else (((originalBytes - bytes) * 100) / originalBytes).toInt().coerceIn(0, 100)
    }

    fun forChat(src: File, cacheDir: File): Result? = shrink(src, cacheDir, 1600, 85, "chat")

    fun forPost(src: File, cacheDir: File): Result? = shrink(src, cacheDir, 1080, 82, "post")

    private fun shrink(src: File, cacheDir: File, maxSide: Int, quality: Int, tag: String): Result? {
        if (!src.exists() || src.length() <= 0) return null
        val original = src.length()

        // 已经很小就别折腾了（< 200KB 且尺寸未知时直接放行）
        if (original < 200 * 1024) return Result(src, original, original)

        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(src.absolutePath, bounds)
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null

        var sample = 1
        while (bounds.outWidth / (sample * 2) >= maxSide && bounds.outHeight / (sample * 2) >= maxSide) {
            sample *= 2
        }

        val opts = BitmapFactory.Options().apply { inSampleSize = sample }
        val decoded = runCatching { BitmapFactory.decodeFile(src.absolutePath, opts) }.getOrNull() ?: return null

        val longest = maxOf(decoded.width, decoded.height)
        val scaled = if (longest <= maxSide) {
            decoded
        } else {
            val ratio = maxSide.toFloat() / longest
            val w = (decoded.width * ratio).toInt().coerceAtLeast(1)
            val h = (decoded.height * ratio).toInt().coerceAtLeast(1)
            Bitmap.createScaledBitmap(decoded, w, h, true).also {
                if (it !== decoded) decoded.recycle()
            }
        }

        cacheDir.mkdirs()
        val out = File(cacheDir, "${tag}_${System.currentTimeMillis()}.jpg")
        val wrote = runCatching {
            out.outputStream().use { scaled.compress(Bitmap.CompressFormat.JPEG, quality, it) }
        }.getOrDefault(false)
        scaled.recycle()
        if (!wrote || !out.exists() || out.length() <= 0) return null

        // 压完反而更大就别用（小图偶尔会这样）
        if (out.length() >= original) {
            out.delete()
            return Result(src, original, original)
        }
        android.util.Log.d("SChatImage",
            "压缩 ${src.name}: ${original / 1024}KB → ${out.length() / 1024}KB " +
            "(${((original - out.length()) * 100 / original)}% off, ${scaled.width}x${scaled.height})")
        return Result(out, original, out.length())
    }
}
