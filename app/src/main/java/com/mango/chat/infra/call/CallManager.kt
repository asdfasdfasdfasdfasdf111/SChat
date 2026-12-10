package com.mango.chat.infra.call

import android.content.Context
import android.util.Log
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.prefs.LocalPrefs
import com.mango.chat.infra.net.HPlus
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import org.webrtc.AudioSource
import org.webrtc.AudioTrack
import org.webrtc.Camera2Enumerator
import org.webrtc.DataChannel
import org.webrtc.DefaultVideoDecoderFactory
import org.webrtc.DefaultVideoEncoderFactory
import org.webrtc.EglBase
import org.webrtc.IceCandidate
import org.webrtc.MediaConstraints
import org.webrtc.MediaStream
import org.webrtc.MediaStreamTrack
import org.webrtc.PeerConnection
import org.webrtc.PeerConnectionFactory
import org.webrtc.RtpReceiver
import org.webrtc.SdpObserver
import org.webrtc.SessionDescription
import org.webrtc.SurfaceTextureHelper
import org.webrtc.SurfaceViewRenderer
import org.webrtc.VideoCapturer
import org.webrtc.VideoSource
import org.webrtc.VideoTrack

/**
 * 视频通话 —— 点对点 WebRTC，信令走我们自己的服务器。
 *
 * 分工：
 *   信令（offer/answer/ice/invite/accept/decline/hangup）→ `/api?action=callpush|callpull|callend`
 *   音视频 → WebRTC 直连，**服务器一个字节都看不到**
 *
 * 为什么要轮询而不是长连接：那台网关是普通 HTTP，没有 WebSocket 基础设施；
 * 通话信令量极小（一次通话十来条），1 秒轮一次完全够用，且不引入新依赖。
 *
 * 状态机：
 *   Idle ──start()──→ Outgoing ──对方 accept──→ Connecting ──ICE 通──→ Active
 *   Idle ──收到 invite──→ Incoming ──accept()──→ Connecting ──→ Active
 *   任意态 ──hangup()/对方 hangup──→ Idle（通道立即释放）
 */
object CallManager {

    private const val TAG = "SChatCall"
    private const val POLL_MS = 1000L

    sealed class State {
        object Idle : State()
        data class Outgoing(val convId: Long, val video: Boolean) : State()
        data class Incoming(val convId: Long, val from: Long, val video: Boolean) : State()
        data class Connecting(val convId: Long, val video: Boolean) : State()
        data class Active(val convId: Long, val video: Boolean) : State()
    }

    var state: State by mutableStateOf(State.Idle)
        private set

    /** 远端画面渲染器，由 CallScreen 挂上/摘掉。 */
    var localRenderer: SurfaceViewRenderer? = null
    var remoteRenderer: SurfaceViewRenderer? = null

    var muted by mutableStateOf(false)
        private set
    var cameraFront by mutableStateOf(true)
        private set

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var pollJob: Job? = null
    private var lastSignalId = 0L

    private var factory: PeerConnectionFactory? = null
    private var pc: PeerConnection? = null
    private var videoCapturer: VideoCapturer? = null
    private var videoSource: VideoSource? = null
    private var audioSource: AudioSource? = null
    private var localVideoTrack: VideoTrack? = null
    private var localAudioTrack: AudioTrack? = null
    private var eglBase: EglBase? = null
    private var surfaceHelper: SurfaceTextureHelper? = null

    private var convId: Long = 0
    private var isVideo = true
    private var isCaller = false

    /** 供 UI 判断是否需要渲染（App 退到后台时可跳过）。 */
    val hasSession: Boolean get() = state !is State.Idle

    // ─────────────────────────────────────────────── 对外动作

    /** 发起通话。 */
    fun start(context: Context, convId: Long, video: Boolean) {
        if (hasSession) return
        this.convId = convId
        this.isVideo = video
        this.isCaller = true
        this.myId = LocalPrefs(context).int("uid", 0).toLong()
        state = State.Outgoing(convId, video)
        initWebRtc(context)
        startPolling()
        scope.launch {
            signal("invite", 0, JSONObject().put("video", video))
            // 对方 30 秒不接就自动放弃，别让界面一直挂着
            delay(30_000)
            if (state is State.Outgoing) {
                Log.d(TAG, "对方 30 秒未接听，自动取消")
                hangup()
            }
        }
    }

    /** 接听来电。 */
    fun accept(context: Context) {
        val s = state as? State.Incoming ?: return
        convId = s.convId
        isVideo = s.video
        isCaller = false
        myId = LocalPrefs(context).int("uid", 0).toLong()
        state = State.Connecting(s.convId, s.video)
        initWebRtc(context)
        scope.launch {
            signal("accept", s.from, JSONObject().put("video", s.video))
            // 接听方不主动发 offer，等 caller 的 offer 来了再 answer
        }
    }

    /** 拒接 / 挂断 / 取消。 */
    fun hangup() {
        val c = convId
        if (c > 0) {
            scope.launch {
                runCatching { signal("hangup", 0, JSONObject()) }
                runCatching { ChatApiCall.end(c) }
            }
        }
        teardown()
    }

    fun toggleMute() {
        muted = !muted
        localAudioTrack?.setEnabled(!muted)
    }

    /** 前后摄像头切换。 */
    fun switchCamera() {
        val cap = videoCapturer as? org.webrtc.CameraVideoCapturer ?: return
        cap.switchCamera(null)
        cameraFront = !cameraFront
    }

    // ─────────────────────────────────────────────── 信令

    private suspend fun signal(kind: String, to: Long, payload: JSONObject): Boolean =
        ChatApiCall.push(convId, to, kind, payload)

    /**
     * 进聊天页时开一个轻量监听：只在这个会话里等 invite。
     * 不用全局轮询——那要为每个会话各发一次请求，太费；而且用户不在这个会话里时
     * 也谈不上「接电话」。退出聊天页就停。
     */
    fun watchIncoming(context: Context, convId: Long): Job? {
        if (hasSession) return null
        this.convId = convId
        this.myId = LocalPrefs(context).int("uid", 0).toLong()
        startPolling()
        return pollJob
    }

    /** 退出聊天页时调用：没有通话就停掉监听。 */
    fun stopWatching() {
        if (!hasSession) {
            pollJob?.cancel(); pollJob = null
            lastSignalId = 0
        }
    }

    private fun startPolling() {
        pollJob?.cancel()
        pollJob = scope.launch {
            while (isActive) {
                if (!hasSession) break
                val items = runCatching { ChatApiCall.pull(convId, lastSignalId) }.getOrNull()
                if (items != null) {
                    for (it in items) {
                        val id = it.optLong("id", 0)
                        if (id > lastSignalId) lastSignalId = id
                        val from = it.optLong("from", 0)
                        val kind = it.optString("kind")
                        val payload = it.optJSONObject("payload") ?: JSONObject()
                        if (from == meId()) continue          // 自己发的不处理
                        handleSignal(kind, from, payload)
                    }
                }
                delay(POLL_MS)
            }
        }
    }

    /** 当前登录用户 id。start() 时从 LocalPrefs 读一次，避免常驻 Context。 */
    private var myId: Long = 0

    private fun meId(): Long = myId

    private fun handleSignal(kind: String, from: Long, payload: JSONObject) {
        when (kind) {
            "invite" -> {
                if (state is State.Idle) {
                    state = State.Incoming(convId, from, payload.optBoolean("video", true))
                }
            }
            "accept" -> {
                if (state is State.Outgoing) {
                    state = State.Connecting(convId, isVideo)
                    // 主叫收到接听才建 offer —— 先把媒体发出去，避免接听方等太久
                    createOffer()
                }
            }
            "decline", "hangup" -> {
                if (hasSession) teardown()
            }
            "offer" -> {
                if (!isCaller) {
                    setRemoteSdp(SessionDescription.Type.OFFER, payload.optString("sdp"))
                }
            }
            "answer" -> {
                if (isCaller) {
                    setRemoteSdp(SessionDescription.Type.ANSWER, payload.optString("sdp"))
                }
            }
            "ice" -> {
                val cand = IceCandidate(
                    payload.optString("mid"),
                    payload.optInt("mline", 0),
                    payload.optString("candidate"),
                )
                pc?.addIceCandidate(cand)
            }
        }
    }

    // ─────────────────────────────────────────────── WebRTC

    private fun initWebRtc(context: Context) {
        if (factory != null) return
        PeerConnectionFactory.initialize(
            PeerConnectionFactory.InitializationOptions.builder(context.applicationContext)
                .createInitializationOptions()
        )
        eglBase = EglBase.create()
        val encoder = DefaultVideoEncoderFactory(eglBase!!.eglBaseContext, true, true)
        val decoder = DefaultVideoDecoderFactory(eglBase!!.eglBaseContext)
        factory = PeerConnectionFactory.builder()
            .setVideoEncoderFactory(encoder)
            .setVideoDecoderFactory(decoder)
            .createPeerConnectionFactory()

        val cfg = PeerConnection.RTCConfiguration(
            listOf(PeerConnection.IceServer.builder("stun:stun.l.google.com:19302").createIceServer())
        ).apply {
            sdpSemantics = PeerConnection.SdpSemantics.UNIFIED_PLAN
            continualGatheringPolicy = PeerConnection.ContinualGatheringPolicy.GATHER_CONTINUALLY
        }

        pc = factory!!.createPeerConnection(cfg, object : PeerConnection.Observer {
            override fun onIceCandidate(c: IceCandidate) {
                scope.launch {
                    signal("ice", 0, JSONObject()
                        .put("mid", c.sdpMid)
                        .put("mline", c.sdpMLineIndex)
                        .put("candidate", c.sdp))
                }
            }
            override fun onConnectionChange(newState: PeerConnection.PeerConnectionState) {
                Log.d(TAG, "连接状态: $newState")
                if (newState == PeerConnection.PeerConnectionState.CONNECTED) {
                    state = State.Active(convId, isVideo)
                } else if (newState == PeerConnection.PeerConnectionState.FAILED ||
                    newState == PeerConnection.PeerConnectionState.CLOSED
                ) {
                    if (hasSession) teardown()
                }
            }
            override fun onIceCandidatesRemoved(c: Array<out IceCandidate>?) {}
            override fun onSignalingChange(s: PeerConnection.SignalingState?) {}
            override fun onIceConnectionChange(s: PeerConnection.IceConnectionState?) {}
            override fun onIceConnectionReceivingChange(b: Boolean) {}
            override fun onIceGatheringChange(s: PeerConnection.IceGatheringState?) {}
            override fun onAddStream(s: MediaStream?) {
                s?.videoTracks?.firstOrNull()?.addSink(remoteRenderer)
            }
            override fun onRemoveStream(s: MediaStream?) {}
            override fun onDataChannel(d: DataChannel?) {}
            override fun onRenegotiationNeeded() {}
            override fun onAddTrack(r: RtpReceiver?, streams: Array<out MediaStream>?) {
                (r?.track() as? VideoTrack)?.addSink(remoteRenderer)
            }
        })

        // 音频
        audioSource = factory!!.createAudioSource(MediaConstraints())
        localAudioTrack = factory!!.createAudioTrack("audio0", audioSource)
        pc?.addTrack(localAudioTrack, listOf("stream0"))

        // 视频
        if (isVideo) {
            videoCapturer = createCapturer(context)
            surfaceHelper = SurfaceTextureHelper.create("CaptureThread", eglBase!!.eglBaseContext)
            videoSource = factory!!.createVideoSource(videoCapturer!!.isScreencast)
            videoCapturer!!.initialize(surfaceHelper, context, videoSource!!.capturerObserver)
            localVideoTrack = factory!!.createVideoTrack("video0", videoSource)
            localVideoTrack!!.addSink(localRenderer)
            pc?.addTrack(localVideoTrack, listOf("stream0"))
            videoCapturer!!.startCapture(1280, 720, 30)
        }
    }

    private fun createCapturer(context: Context): VideoCapturer? {
        val e = Camera2Enumerator(context)
        val name = e.deviceNames.firstOrNull { e.isFrontFacing(it) }
            ?: e.deviceNames.firstOrNull()
            ?: return null
        return e.createCapturer(name, null)
    }

    private fun createOffer() {
        val constraints = MediaConstraints().apply {
            mandatory.add(MediaConstraints.KeyValuePair("OfferToReceiveAudio", "true"))
            mandatory.add(MediaConstraints.KeyValuePair("OfferToReceiveVideo", if (isVideo) "true" else "false"))
        }
        pc?.createOffer(object : SdpObserver {
            override fun onCreateSuccess(sdp: SessionDescription) {
                pc?.setLocalDescription(SimpleSdp(), sdp)
                scope.launch { signal("offer", 0, JSONObject().put("sdp", sdp.description)) }
            }
            override fun onCreateFailure(e: String?) { Log.w(TAG, "createOffer 失败: $e") }
            override fun onSetSuccess() {}
            override fun onSetFailure(e: String?) {}
        }, constraints)
    }

    private fun setRemoteSdp(type: SessionDescription.Type, sdp: String) {
        if (sdp.isBlank()) return
        val desc = SessionDescription(type, sdp)
        pc?.setRemoteDescription(object : SdpObserver {
            override fun onSetSuccess() {
                if (type == SessionDescription.Type.OFFER) {
                    // 接听方：设完远端 offer 就答
                    pc?.createAnswer(object : SdpObserver {
                        override fun onCreateSuccess(a: SessionDescription) {
                            pc?.setLocalDescription(SimpleSdp(), a)
                            scope.launch { signal("answer", 0, JSONObject().put("sdp", a.description)) }
                        }
                        override fun onCreateFailure(e: String?) { Log.w(TAG, "createAnswer 失败: $e") }
                        override fun onSetSuccess() {}
                        override fun onSetFailure(e: String?) {}
                    }, MediaConstraints())
                }
            }
            override fun onSetFailure(e: String?) { Log.w(TAG, "setRemote 失败: $e") }
            override fun onCreateSuccess(p0: SessionDescription?) {}
            override fun onCreateFailure(p0: String?) {}
        }, desc)
    }

    private class SimpleSdp : SdpObserver {
        override fun onCreateSuccess(p0: SessionDescription?) {}
        override fun onSetSuccess() {}
        override fun onCreateFailure(p0: String?) {}
        override fun onSetFailure(p0: String?) {}
    }

    private fun teardown() {
        pollJob?.cancel(); pollJob = null
        runCatching { videoCapturer?.stopCapture() }
        runCatching { videoCapturer?.dispose() }
        runCatching { videoSource?.dispose() }
        runCatching { audioSource?.dispose() }
        runCatching { localVideoTrack?.dispose() }
        runCatching { localAudioTrack?.dispose() }
        runCatching { pc?.close() }
        runCatching { surfaceHelper?.dispose() }
        runCatching { eglBase?.release() }
        pc = null; videoCapturer = null; videoSource = null; audioSource = null
        localVideoTrack = null; localAudioTrack = null; surfaceHelper = null; eglBase = null
        factory?.dispose(); factory = null
        localRenderer = null; remoteRenderer = null
        lastSignalId = 0
        convId = 0
        muted = false
        state = State.Idle
    }
}

/** 信令的薄封装，单独放一层便于测试与替换。 */
internal object ChatApiCall {
    suspend fun push(convId: Long, to: Long, kind: String, payload: JSONObject): Boolean =
        withContext(Dispatchers.IO) {
            runCatching {
                val body = JSONObject()
                    .put("conv_id", convId).put("to_id", to)
                    .put("kind", kind).put("payload", payload)
                val r = HPlus.call("POST", ChatApi.action("callpush"), body.toString())
                val j = JSONObject(r)
                !j.has("error")
            }.getOrDefault(false)
        }

    suspend fun pull(convId: Long, afterId: Long): List<JSONObject>? =
        withContext(Dispatchers.IO) {
            runCatching {
                val r = HPlus.call("GET", ChatApi.action("callpull") + "&conv_id=$convId&after_id=$afterId", null)
                val root = JSONObject(r)
                if (root.has("error")) return@runCatching null
                val arr: JSONArray = root.optJSONArray("items") ?: JSONArray()
                (0 until arr.length()).map { arr.getJSONObject(it) }
            }.getOrNull()
        }

    suspend fun end(convId: Long): Boolean = withContext(Dispatchers.IO) {
        runCatching {
            val r = HPlus.call("POST", ChatApi.action("callend"), JSONObject().put("conv_id", convId).toString())
            !JSONObject(r).has("error")
        }.getOrDefault(false)
    }
}
