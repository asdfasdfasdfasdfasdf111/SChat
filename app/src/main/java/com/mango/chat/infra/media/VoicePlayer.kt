package com.mango.chat.infra.media

import android.media.MediaMetadataRetriever
import android.media.MediaPlayer
import android.os.Handler
import android.os.Looper
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/**
 * 语音播放器：全进程只有一条在播。
 *
 * 为什么是单例：语音气泡是一个列表，用户点第二段时第一段必须停——两个 MediaPlayer 叠着响
 * 不是「多任务」，是 bug。所以创建的入口只有一个，[playingPath] 就是「谁在播」的唯一真相，
 * 界面所有气泡都读它来决定画 ▶ 还是 ❚❚。
 *
 * 生命周期：MediaPlayer 是 native 资源，不放会泄漏（并且占着音频焦点）。
 * [stop] 一定 release 并停掉 100ms 的进度回调；界面在切会话 / 退出时调 [stop]。
 */
object VoicePlayer {

    private const val TICK_MS = 100L

    /** 正在播放的本地文件路径；null 表示当前没有在播。界面直接读它来切换图标。 */
    var playingPath by mutableStateOf<String?>(null)
        private set

    /** 当前这条的真实总长（毫秒，来自容器本身）。0 表示播放器还没读出来。 */
    var currentDurationMs by mutableStateOf(0)
        private set

    private var player: MediaPlayer? = null
    private var handler: Handler? = null
    private var ticker: Runnable? = null
    private var tickCallback: ((Int) -> Unit)? = null
    private var doneCallback: (() -> Unit)? = null

    fun isPlaying(path: String): Boolean =
        path.isNotBlank() && playingPath == path && player != null

    /**
     * 播放一个本地文件，播完自动释放并回调 [onDone]。
     * 已经有一条在播就先停掉它——不会出现两条同时响。
     * 打不开（文件损坏 / 不是音频）时立刻 [onDone]，界面把进度归零即可。
     */
    fun play(path: String, onTick: (Int) -> Unit = {}, onDone: () -> Unit = {}) {
        stop()
        if (path.isBlank()) {
            onDone()
            return
        }
        val mp = MediaPlayer()
        val ok = runCatching {
            mp.setDataSource(path)
            mp.setOnCompletionListener {
                // 播到结尾：先释放，再通知界面（界面可能在 onDone 里重建状态）
                val done = doneCallback
                release()
                done?.invoke()
            }
            mp.setOnErrorListener { _, _, _ ->
                val done = doneCallback
                release()
                done?.invoke()
                true
            }
            mp.prepare()
            mp.start()
        }.isSuccess
        if (!ok) {
            runCatching { mp.release() }
            release()
            onDone()
            return
        }
        player = mp
        tickCallback = onTick
        doneCallback = onDone
        // 容器里的真实总长：气泡显示「已播/总长」用它，不再依赖服务端那个可能不准的秒数
        currentDurationMs = runCatching { mp.duration }.getOrDefault(0).coerceAtLeast(0)
        playingPath = path
        // 立刻推一次 0，界面不用等第一个 100ms
        runCatching { onTick(0) }
        startTicker(mp)
    }

    /** 点同一条就停、点另一条就切——界面只需要这一个入口。 */
    fun toggle(path: String, onTick: (Int) -> Unit = {}, onDone: () -> Unit = {}) {
        if (isPlaying(path)) stop() else play(path, onTick, onDone)
    }

    /** 停掉当前播放并释放 native 资源。幂等，随时可以调。 */
    fun stop() {
        release()
    }

    /**
     * 真实时长（毫秒）。给「时长没存到服务端」的老消息兜底，也用于录音结束后算秒数。
     * 读不出来返回 0（界面就退回显示 --:--，绝不假装有个数字）。
     */
    fun probeDurationMs(path: String): Int {
        if (path.isBlank()) return 0
        val r = MediaMetadataRetriever()
        return try {
            r.setDataSource(path)
            r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toIntOrNull() ?: 0
        } catch (t: Throwable) {
            0
        } finally {
            runCatching { r.release() }
        }
    }

    // ---- internals -----------------------------------------------------------------------

    private fun startTicker(mp: MediaPlayer) {
        val h = handler ?: Handler(Looper.getMainLooper()).also { handler = it }
        val r = object : Runnable {
            override fun run() {
                // player 已被换掉 / 释放 → 这个 tick 属于上一条，安静退出
                if (player !== mp) return
                val pos = runCatching { mp.currentPosition }.getOrDefault(0)
                runCatching { tickCallback?.invoke(pos) }
                h.postDelayed(this, TICK_MS)
            }
        }
        ticker = r
        h.post(r)
    }

    private fun release() {
        ticker?.let { t -> handler?.removeCallbacks(t) }
        ticker = null
        tickCallback = null
        doneCallback = null
        val mp = player
        player = null
        playingPath = null
        currentDurationMs = 0
        if (mp != null) {
            runCatching { if (mp.isPlaying) mp.stop() }
            runCatching { mp.reset() }
            runCatching { mp.release() }
        }
    }
}
