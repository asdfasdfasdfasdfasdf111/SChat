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
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import com.mango.chat.MainActivity
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.prefs.LocalPrefs
import com.mango.chat.infra.transfer.BlobFetcher
import com.mango.chat.infra.transfer.CacheEvictor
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

        /** 「消息提示音」关掉时用的渠道：同样会 heads-up，但不响。见 ensureChannels。 */
        private const val CHANNEL_MSG_SILENT = "schat_msg_silent"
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

    private var idleRounds = 0
    private var failRounds = 0

    /** 静默把历史读到底，之后只对「比它新」的消息提醒。 */
    /**
     * 后台做种常驻：只要 App 活着（哪怕在后台），这台手机就继续对外提供它手上的文件。
     * 这是「只要有一个人在线，文件就还在」的基础——发送者关屏了，别人还能从他这儿拿。
     */
    private suspend fun keepSeeding() {
        PeerServer.configure(cacheDir)
        val addr = PeerServer.ensureUp() ?: return
        // 进程被杀过就重建一次做种表，否则别人再也取不到我已经收下的文件
        if (PeerServer.sharedHashes().isEmpty()) {
            val media = java.io.File(filesDir, "media")
            val rebuilt = PeerServer.rebuildFromDir(if (media.exists()) media else filesDir)
            if (rebuilt > 0) android.util.Log.d("SChatSwarm", "做种表重建 $rebuilt 个文件")
        }
        val hashes = PeerServer.sharedHashes()
        if (hashes.isEmpty()) return
        // 种子登记 10 分钟就过期，以前这里只是 ensureUp + 打一行日志，从不重新通告。
        // 结果：发出去的文件/语音十几分钟后，对后来的人就等于不存在了 ——「群友分享」是假的。
        var ok = 0
        for (h in hashes) {
            if (ChatApi.announceSeed(h, addr)) ok++
        }
        android.util.Log.d("SChatSwarm", "续期 $ok/${hashes.size} 个种子 @ $addr")

        // 打洞的另一半：有人登记了「我要这份，来连我」就主动推过去。
        // 推送是出站，不受本机入站防火墙限制，成功的概率比等对方来拉更高。
        runCatching {
            val wants = ChatApi.pendingWants(hashes)
            for ((hash, target) in wants) {
                val sent = PeerServer.pushTo(target, hash)
                if (sent) android.util.Log.d("SChatSwarm", "推到 $target 成功：$hash")
            }
        }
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
        // uid 也从 prefs 拿：界面登录后总会写一份，不用再问一次 me()
        var me = local.int("uid", 0)
        // 游标优先用界面落盘的那个。服务和界面是两条协程，这里等最多 5 秒让界面先落盘，
        // 真等不到再从 0 摸历史 —— 以前一律 sync(0)，等于每次服务启动都重拉一遍。
        last = local.string("sync_cursor", "0").toLongOrNull() ?: 0L
        var waited = 0
        while (last <= 0L && waited < 5_000) {
            delay(500)
            waited += 500
            last = local.string("sync_cursor", "0").toLongOrNull() ?: 0L
            if (me <= 0) me = local.int("uid", 0)
        }
        if (last <= 0L) {
            ChatApi.sync(0)?.forEach { last = maxOf(last, it.id) }
            android.util.Log.d("ChatService", "服务先起：从 0 摸一次历史，last=$last")
        } else {
            android.util.Log.d("ChatService", "接着界面的游标 last=$last me=$me")
        }
        var tick = 0
        var interval = 3_000L
        var skipped = 0
        while (true) {
            // 每 30 秒确认一次自己还在做种（端口可能被系统回收），后台也不停
            if (tick++ % 10 == 0) keepSeeding()
            // 附件缓存有固定上限：超了就按最久未访问淘汰，别让别人的大文件把 App 体积撑爆。
            // 缓存的作用只是「让别人下得更快」，不是替所有人长期存文件。
            if (tick == 1 || tick % 10 == 0) {
                val r = CacheEvictor.trim(java.io.File(filesDir, "media"))
                if (r.removed > 0) {
                    android.util.Log.d("SChatCache", "淘汰 ${r.removed} 个缓存，释放 ${r.freed / 1024 / 1024} MB，现 ${r.after / 1024 / 1024} MB")
                }
            }
            // myUid 要能重试：服务刚起来时网络/登录态可能还没就绪，
            // 取不到就一直是 0，那样会把所有消息当成「别人的」或者全跳过。
            if (me <= 0) {
                me = local.int("uid", 0)
                if (me <= 0) me = ChatApi.me()?.first ?: 0
            }
            // 前台时**界面自己**每 3–20 秒拉一次，服务不要再拉一遍。
            // 以前两个轮询器各发一次 sync，请求数直接翻倍 —— 这台服务器一次要 1 秒多，
            // 而且前台本来也不弹通知（见下面的 appVisible continue），这次拉纯属白费。
            if (appVisible) {
                skipped++
                if (skipped % 20 == 1) {
                    android.util.Log.d("ChatService", "前台不轮询（界面自己拉），已跳过 $skipped 次")
                }
                delay(interval)
                continue
            }

            drainPrefetch(java.io.File(getFilesDir(), "media"))
            // 后台按「心跳」而不是「轮询」：这台免费主机命中数按请求数计，
            // 10 秒一轮 = 8,640 次/天/设备，5 台在线就撞 5 万上限（账号被停用过两次）。
            val msgs = ChatApi.sync(last)
            if (msgs == null) {
                // 失败退避：15s → 30 → 60 … 上限 300s，别再对着挂掉的服务器猛打
                failRounds = (failRounds + 1).coerceAtMost(5)
                delay(minOf(15_000L * (1L shl (failRounds - 1)), 300_000L))
                continue
            }
            failRounds = 0
            // 有消息就快点跟进，没消息就退回 60 秒心跳，连续空闲再拉长到 210 秒
            idleRounds = if (msgs.isEmpty()) (idleRounds + 1).coerceAtMost(5) else 0
            val wait = if (msgs.isNotEmpty()) 15_000L else 60_000L + idleRounds * 30_000L
            interval = wait
            delay(wait)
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

    /** 本机偏好：previews / sounds 由设置页写入，见 App.kt 里的 LaunchedEffect。 */
    private val local by lazy { LocalPrefs(this) }

    // ---- 免打扰 -----------------------------------------------------------------------------
    // muted / muteAll 只活在界面进程的 StoreState 里，服务拿不到那份对象。App 每次会话列表一变
    // 就把 store.exportChats() 写进 LocalPrefs 的 chats_cache，这里读同一份 JSON（字段 conv /
    // muted / muteAll）。缓存字符串没变就不重复解析。
    private var muteSnapshotRaw: String? = null
    private var muteSnapshot: Map<Int, Boolean> = emptyMap()

    private fun convMuted(convId: Int): Boolean {
        if (convId <= 0) return false
        val raw = local.string("chats_cache", "")
        if (raw != muteSnapshotRaw) {
            val map = mutableMapOf<Int, Boolean>()
            runCatching {
                val arr = org.json.JSONArray(raw)
                for (i in 0 until arr.length()) {
                    val o = arr.optJSONObject(i) ?: continue
                    val conv = o.optInt("conv")
                    if (conv > 0) map[conv] = o.optBoolean("muted") || o.optBoolean("muteAll")
                }
            }
            muteSnapshotRaw = raw
            muteSnapshot = map
        }
        return muteSnapshot[convId] == true
    }

    /**
     * 通知权限还开着吗。
     * [NotificationManager.areNotificationsEnabled] 是 API 24 才有的方法，minSdk 是 21：
     * 低版本上直接调会在每条新消息上抛 NoSuchMethodError，把 poll() 协程整条打死，
     * 之后永远收不到任何通知。低版本退到 androidx 的实现（拿不到就当作开着）。
     */
    private fun notificationsEnabled(): Boolean {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
            val manager = getSystemService(Context.NOTIFICATION_SERVICE) as? NotificationManager
                ?: return false
            return manager.areNotificationsEnabled()
        }
        return runCatching { NotificationManagerCompat.from(this).areNotificationsEnabled() }
            .getOrDefault(true)
    }

    private fun post(m: ChatApi.Msg) {
        // 免打扰：静音的会话照常入库、界面照常更新，只是不弹这条通知。
        if (convMuted(m.convId)) return
        if (!notificationsEnabled()) return
        // getSystemService(Class) 是 API 23 才有的，这里用最老的字符串重载，API 21 也安全。
        val manager = getSystemService(Context.NOTIFICATION_SERVICE) as? NotificationManager ?: return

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

        // 「消息预览」关掉：不带发送人、不带正文，锁屏上也一律不露内容。
        val previews = local.bool("previews", true)
        val sounds = local.bool("sounds", true)

        val text = when (m.kind) {
            "photo" -> "📷 图片"
            "file" -> "📎 ${m.fileName.ifBlank { "文件" }}"
            "voice" -> "🎤 语音"
            else -> m.text.ifBlank { "新消息" }
        }
        val title = if (previews) m.username.ifBlank { "新消息" } else "新消息"
        val body = if (previews) text else "你收到一条新消息"

        val builder = NotificationCompat.Builder(
            this,
            if (sounds) CHANNEL_MSG else CHANNEL_MSG_SILENT,
        )
            .setSmallIcon(R.drawable.ic_launcher_foreground)
            .setContentTitle(title)
            .setContentText(body)
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setCategory(NotificationCompat.CATEGORY_MESSAGE)
            .setVisibility(
                if (previews) NotificationCompat.VISIBILITY_PUBLIC  // 锁屏上显示内容
                else NotificationCompat.VISIBILITY_SECRET          // 锁屏上连标题都不显示
            )
            .setAutoCancel(true)
            .setWhen(System.currentTimeMillis())
            .setContentIntent(pending)
        // 只有看得到预览时才展开全文；关掉预览时连 BigText 也不给。O 之前的静音靠 setSilent。
        if (previews) builder.setStyle(NotificationCompat.BigTextStyle().bigText(body))
        if (!sounds) builder.setSilent(true)

        val notification = builder.build()
        // 通知 id 直接用会话 id 铺开：原来 MSG_BASE + (convId % 500) 会让 1 和 501 互相顶掉。
        runCatching { manager.notify(MSG_BASE + m.convId, notification) }
    }
}

/** 三个渠道：一条常驻的低优先级，一条弹新消息的高优先级，一条同样弹出但不出声的。 */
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

    // Android 8 起响不响由渠道决定，逐个通知的 setSilent 会被渠道盖掉：
    // 「消息提示音」关掉时走这条不出声的渠道，但仍然 heads-up。
    val silent = NotificationChannel(
        "schat_msg_silent",
        "新消息（静音）",
        NotificationManager.IMPORTANCE_HIGH,
    ).apply {
        description = "关掉消息提示音后使用：照常弹出，但不响"
        setSound(null, null)
        enableVibration(false)
        setShowBadge(true)
        lockscreenVisibility = android.app.Notification.VISIBILITY_PUBLIC
    }

    manager.createNotificationChannel(alive)
    manager.createNotificationChannel(messages)
    manager.createNotificationChannel(silent)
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
