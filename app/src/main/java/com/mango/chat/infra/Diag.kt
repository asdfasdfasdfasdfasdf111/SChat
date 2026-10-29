package com.mango.chat.infra

import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * 轻量诊断日志：只留最近若干条在内存里，用户点「上传诊断日志」时整段推给服务端。
 *
 * 为什么要它：像「登录成功但会话列表是 0」这种问题，从界面上看不出是哪一环断的
 * （登录态？chats 报错？解析丢字段？），而 Android 的 logcat 用户拿不到。
 * 所以关键节点自己记一行，出问题时用户点一下就能把现场发上来。
 *
 * 注意：**不要记录消息正文、密码、cookie**，只记状态和计数。
 */
object Diag {

    private const val MAX_LINES = 600
    private val lines = ArrayDeque<String>()
    private val fmt = SimpleDateFormat("MM-dd HH:mm:ss.SSS", Locale.US)

    @Volatile
    var lastError: String? = null
        private set

    fun log(tag: String, message: String) {
        val line = fmt.format(Date()) + " [" + tag + "] " + message
        synchronized(lines) {
            if (lines.size >= MAX_LINES) lines.removeFirst()
            lines.addLast(line)
        }
    }

    fun error(tag: String, message: String) {
        lastError = message
        log(tag, "ERROR " + message)
    }

    /** 整段导出，带设备与版本头，方便对照。 */
    fun dump(): String {
        val body = synchronized(lines) { lines.joinToString("\n") }
        val head = buildString {
            appendLine("== SChat diag ==")
            appendLine("android=" + android.os.Build.VERSION.SDK_INT)
            appendLine("model=" + android.os.Build.MODEL)
            appendLine("brand=" + android.os.Build.BRAND)
            appendLine("lastError=" + (lastError ?: "-"))
            appendLine("---")
        }
        return head + body
    }

    fun clear() {
        synchronized(lines) { lines.clear() }
        lastError = null
    }
}
