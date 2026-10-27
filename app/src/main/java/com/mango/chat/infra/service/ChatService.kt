package com.mango.chat.infra.service

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import com.mango.chat.MainActivity
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.transfer.BlobFetcher
import com.mango.chat.infra.transfer.PeerServer
import com.mango.chat.R

/**
 * 前台服务：替 App 在后台盯着消息。
 *
 * App 一进程一灭，界面里的轮询（LaunchedEffect）就停了；要「锁屏也能收到新消息并弹窗」，
 * 就必须有个活着的东西替它轮询——这就是这个常驻服务。它做两件事：
 *   1. 挂一条低优先级常驻通知（Android 要求前台服务必须可见，也顺便让用户知道它在收）
 *   2. 每 3 秒 sync 一次，别人的新消息发一条高优先级通知（锁屏可见、会 heads-up 弹出）
 *
 * App 在前台时不发通知：那种情况由界面里的顶部横幅负责，弹两次很吵。
 */
class ChatService : Service() {

    companion object {
        const val EXTRA_CHAT_ID = "chatId"

        private const val CHANNEL_ALIVE = "schat_alive"
        private const val CHANNEL_MSG = "schat_msg"
        private const val ALIVE_ID = 1001
        private const val MSG_BASE = 2000

        /** App 是否在前台。前台时通知交给界面里的横幅，避免重复提醒。 */
        @Volatile
        var appVisible = false

        @Volatile
        var running = false
            private set

        fun start(context: Context) {
            val intent = Intent(context, ChatService::class.java)
            runCatching { ContextCompat.startForegroundService(context, intent) }
        }

        fun stop(context: Context) {
            runCatching { context.stopService(Intent(context, ChatService::class.java)) }
        }
    }

    private var scope: CoroutineScope? = null

    override fun onCreate() {
        super.onCreate()
        running = true
        ensureChannels(this)
        startForeground(ALIVE_ID, aliveNotification(this))
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (scope == null) {
            val s = CoroutineScope(SupervisorJob() + Dispatchers.IO)
            scope = s
            s.launch { poll() }
        }
        return START_STICKY
    }

    override fun onDestroy() {
        running = false
        scope?.cancel()
        scope = null
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    /** 静默把历史读到底，之后只对「比它新」的消息提醒。 */
    /**
     * 后台做种常驻：只要 App 活着（哪怕在后台），这台手机就继续对外提供它手上的文件。
     * 这是「只要有一个人在线，文件就还在」的基础——发送者关屏了，别人还能从他这儿拿。
     */
    private fun keepSeeding() {
        val addr = PeerServer.ensureUp() ?: return
        val n = PeerServer.sharedCount()
        if (n > 0) android.util.Log.d("SChatSwarm", "做种中：$n 个文件 @ $addr")
    }

    /** 后台静默预取：串行、低并发，不跟用户抢带宽，也不吵醒 CPU 太久。 */
    private val prefetchQueue = java.util.concurrent.ConcurrentLinkedQueue<ChatApi.Msg>()

    private fun queuePrefetch(m: ChatApi.Msg) {
        if (m.filePath.isBlank()) return
        if (prefetchQueue.any { it.id == m.id }) return
        prefetchQueue.add(m)
        if (prefetchQueue.size > 200) prefetchQueue.poll()
    }

    private suspend fun drainPrefetch(dir: java.io.File) {
        var done = 0
        while (done < 3) {                       // 每轮最多 3 个，别让后台一次跑太久
            val m = prefetchQueue.poll() ?: break
            val hash = BlobFetcher.hashOfPath(m.filePath)
            if (hash.length < 16) continue
            val safe = m.fileName.ifBlank { "m_${m.id}" }.replace(Regex("[^A-Za-z0-9._-]"), "_")
            val dest = java.io.File(dir, "${m.id}_$safe")
            if (dest.exists()) continue
            val ok = BlobFetcher.fetch(hash, dest)
            if (ok) {
                done++
                android.util.Log.d("SChatSwarm", "后台预取完成 ${m.id} → ${dest.name}")
            }
        }
    }

    private suspend fun poll() {
        var last = 0L
        var me = 0
        ChatApi.sync(0)?.forEach { last = maxOf(last, it.id) }
        android.util.Log.d("ChatService", "开始轮询，历史游标 last=$last")
        var tick = 0
        while (true) {
            // 每 30 秒确认一次自己还在做种（端口可能被系统回收），后台也不停
            if (tick++ % 10 == 0) keepSeeding()
            delay(if (appVisible) 3_000 else 6_000)   // 后台把轮询也放慢一半，省电
            // myUid 要能重试：服务刚起来时网络/登录态可能还没就绪，
            // 取不到就一直是 0，那样会把所有消息当成「别人的」或者全跳过。
            if (me <= 0) me = ChatApi.me()?.first ?: 0
            if (!appVisible) drainPrefetch(java.io.File(getFilesDir(), "media"))
            val msgs = ChatApi.sync(last) ?: continue
            if (msgs.isNotEmpty()) {
                android.util.Log.d("ChatService", "拉回 ${msgs.size} 条，me=$me appVisible=$appVisible")
            }
            // 还不知道「我是谁」就先只推进游标，不发通知——否则自己发的也会弹。
            if (me <= 0) {
                msgs.forEach { last = maxOf(last, it.id) }
                continue
            }
            for (m in msgs) {
                last = maxOf(last, m.id)
                if (m.userId == me) continue
                if (m.kind == "system") continue
                // 群里的媒体：后台悄悄拉下来。拉完自己就变成这份文件的新种子，
                // 发送者关机了别人还能从我这拿。
                if (m.kind == "photo" || m.kind == "file" || m.kind == "voice") {
                    queuePrefetch(m)
                }
                // 自己在用的时候不弹系统通知，界面里的横幅就够了
                if (appVisible) continue
                android.util.Log.d("ChatService", "发通知 id=${m.id} from=${m.username}")
                post(m)
            }
        }
    }

    private fun post(m: ChatApi.Msg) {
        val manager = getSystemService(NotificationManager::class.java) ?: return
        if (!manager.areNotificationsEnabled()) return

        val open = Intent(this, MainActivity::class.java).apply {
            putExtra(EXTRA_CHAT_ID, "c${m.convId}")
            flags = Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP
        }
        val pending = PendingIntent.getActivity(
            this,
            m.id.toInt(),
            open,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

        val text = when (m.kind) {
            "photo" -> "📷 图片"
            "file" -> "📎 ${m.fileName.ifBlank { "文件" }}"
            "voice" -> "🎤 语音"
            else -> m.text.ifBlank { "新消息" }
        }
        val notification = NotificationCompat.Builder(this, CHANNEL_MSG)
            .setSmallIcon(R.drawable.ic_launcher_foreground)
            .setContentTitle(m.username.ifBlank { "新消息" })
            .setContentText(text)
            .setStyle(NotificationCompat.BigTextStyle().bigText(text))
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setCategory(NotificationCompat.CATEGORY_MESSAGE)
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)  // 锁屏上显示内容
            .setAutoCancel(true)
            .setWhen(System.currentTimeMillis())
            .setContentIntent(pending)
            .build()
        runCatching { manager.notify(MSG_BASE + (m.convId % 500), notification) }
    }
}

/** 两个渠道：一条常驻的低优先级，一条用来弹新消息的高优先级。 */
fun ensureChannels(context: Context) {
    if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return
    val manager = context.getSystemService(NotificationManager::class.java) ?: return

    val alive = NotificationChannel(
        "schat_alive",
        "后台接收消息",
        NotificationManager.IMPORTANCE_LOW,
    ).apply {
        description = "保持连接，能及时收到新消息"
        setShowBadge(false)
    }

    val messages = NotificationChannel(
        "schat_msg",
        "新消息",
        NotificationManager.IMPORTANCE_HIGH,
    ).apply {
        description = "有人给你发消息时提醒"
        enableVibration(true)
        setShowBadge(true)
        lockscreenVisibility = android.app.Notification.VISIBILITY_PUBLIC
    }

    manager.createNotificationChannel(alive)
    manager.createNotificationChannel(messages)
}

private fun aliveNotification(context: Context): android.app.Notification {
    val open = Intent(context, MainActivity::class.java)
    val pending = PendingIntent.getActivity(
        context,
        0,
        open,
        PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
    )
    return NotificationCompat.Builder(context, "schat_alive")
        .setSmallIcon(R.drawable.ic_launcher_foreground)
        .setContentTitle("SChat")
        .setContentText("正在接收消息")
        .setPriority(NotificationCompat.PRIORITY_LOW)
        .setOngoing(true)
        .setShowWhen(false)
        .setContentIntent(pending)
        .build()
}
