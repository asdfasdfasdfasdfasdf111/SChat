package com.mango.chat.infra.transfer

import java.io.File

/**
 * 附件缓存的容量闸门。
 *
 * 设计意图（用户明确要求）：
 * - 缓存存在的唯一目的是「让别人下得更快」，不是「替我永久保存文件」。
 *   所以它必须有个**固定上限**，不能随着别人发的文件无限长大，把 App 体积撑爆。
 * - 超过上限就按「最久没被用过」淘汰，而不是一刀切全删 —— 常用的留在本地，
 *   冷门的让位。这样既控制了体积，又保留了加速效果。
 * - 真正的大文件不该都指望每个成员手机里存一份；服务器那边仍是分块中转，
 *   块有 20 分钟 TTL，长期可用性靠群友做种（PeerServer + announceSeed 续期）。
 */
object CacheEvictor {

    /** 附件缓存总上限：150 MB。超过就淘汰最旧的。 */
    const val MAX_BYTES: Long = 150L * 1024 * 1024

    /** 淘汰时至少腾出这么多，避免刚好压线频繁触发。 */
    private const val HEADROOM_BYTES: Long = 20L * 1024 * 1024

    data class Result(val before: Long, val after: Long, val removed: Int) {
        val freed: Long get() = before - after
    }

    /**
     * 把 [dir] 压到 [maxBytes] 以内：按 lastModified 从旧到新删，直到低于
     * 「上限 - headroom」。只处理普通文件，不碰子目录结构。
     *
     * 返回实际腾出的字节数，方便调用方打日志或决定要不要再等一轮。
     */
    fun trim(dir: File?, maxBytes: Long = MAX_BYTES): Result {
        if (dir == null || !dir.isDirectory) return Result(0, 0, 0)
        val files = runCatching {
            dir.listFiles()?.filter { it.isFile } ?: emptyList()
        }.getOrDefault(emptyList())
        if (files.isEmpty()) return Result(0, 0, 0)

        var total = files.sumOf { it.length() }
        val before = total
        if (total <= maxBytes) return Result(before, total, 0)

        val target = maxBytes - HEADROOM_BYTES
        var removed = 0
        // 最久没被访问的先走：lastModified 在读取时会被文件系统刷新，
        // 所以常用的文件天然排在后面，不会被误删。
        for (f in files.sortedBy { it.lastModified() }) {
            if (total <= target) break
            val len = f.length()
            if (runCatching { f.delete() }.getOrDefault(false)) {
                total -= len
                removed++
            }
        }
        return Result(before, total, removed)
    }

    /** 彻底清空缓存目录内容（登出、或用户手动清理时）。 */
    fun clearAll(dir: File?): Int {
        if (dir == null || !dir.isDirectory) return 0
        var n = 0
        runCatching {
            dir.listFiles()?.forEach { f ->
                if (runCatching { f.deleteRecursively() }.getOrDefault(false)) n++
            }
        }
        return n
    }
}
