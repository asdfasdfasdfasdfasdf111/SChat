package com.mango.chat.feature.call

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import com.mango.chat.infra.call.CallManager
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import org.webrtc.EglBase
import org.webrtc.RendererCommon
import org.webrtc.SurfaceViewRenderer

/**
 * 通话界面 —— 全屏黑底 + 远端画面 + 本地小窗 + 底部按钮。
 *
 * 渲染器由 WebRTC 的 SurfaceViewRenderer 提供，用 AndroidView 挂进 Compose。
 * init 必须在 attach 之前、release 必须在 detach 之后成对出现，
 * 否则会偶发黑屏或 native crash —— 所以统一放在 DisposableEffect 里。
 */
@Composable
fun CallScreen(onClose: () -> Unit) {
    val state = CallManager.state
    if (state is CallManager.State.Idle) {
        LaunchedEffect(Unit) { onClose() }
        return
    }

    val context = LocalContext.current
    val eglBase = remember { EglBase.create() }
    val localView = remember { SurfaceViewRenderer(context.applicationContext) }
    val remoteView = remember { SurfaceViewRenderer(context.applicationContext) }

    DisposableEffect(Unit) {
        listOf(localView, remoteView).forEach {
            it.init(eglBase.eglBaseContext, null)
            it.setScalingType(RendererCommon.ScalingType.SCALE_ASPECT_FILL)
            it.setEnableHardwareScaler(true)
        }
        CallManager.localRenderer = localView
        CallManager.remoteRenderer = remoteView
        onDispose {
            CallManager.localRenderer = null
            CallManager.remoteRenderer = null
            runCatching { localView.release() }
            runCatching { remoteView.release() }
            runCatching { eglBase.release() }
        }
    }

    val video = when (state) {
        is CallManager.State.Outgoing -> state.video
        is CallManager.State.Incoming -> state.video
        is CallManager.State.Connecting -> state.video
        is CallManager.State.Active -> state.video
        else -> true
    }
    val incoming = state is CallManager.State.Incoming

    Box(Modifier.fillMaxSize().background(Color.Black)) {
        if (video) {
            AndroidView({ remoteView }, Modifier.fillMaxSize())
        } else {
            Column(
                Modifier.fillMaxSize(),
                verticalArrangement = Arrangement.Center,
                horizontalAlignment = Alignment.CenterHorizontally
            ) { Text("语音通话", color = Color.White, fontFamily = MetroLight, fontSize = 34.sp) }
        }

        // 本地小窗（右上）；来电时不显示，避免未接通就开摄像头
        if (video && !incoming) {
            AndroidView(
                { localView },
                Modifier
                    .align(Alignment.TopEnd)
                    .padding(top = 48.dp, end = 16.dp)
                    .size(104.dp, 148.dp)
                    .clip(RoundedCornerShape(12.dp))
            )
        }

        Column(
            Modifier.align(Alignment.TopCenter).padding(top = 56.dp),
            horizontalAlignment = Alignment.CenterHorizontally
        ) {
            Text(
                when (state) {
                    is CallManager.State.Outgoing -> "正在呼叫…"
                    is CallManager.State.Incoming -> "邀请你通话"
                    is CallManager.State.Connecting -> "连接中…"
                    is CallManager.State.Active -> if (video) "通话中" else "语音通话中"
                    else -> ""
                },
                color = Color.White, fontFamily = MetroLight, fontSize = 26.sp
            )
        }

        Row(
            Modifier.align(Alignment.BottomCenter).padding(bottom = 72.dp),
            horizontalArrangement = Arrangement.spacedBy(28.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            if (incoming) {
                CallButton("拒接", Color(0xFFC42B1C)) { CallManager.hangup() }
                CallButton("接听", Color(0xFF1BA1E2)) { CallManager.accept(context) }
            } else {
                CallButton(if (CallManager.muted) "已静音" else "静音", Color(0xFF2B2B2B)) {
                    CallManager.toggleMute()
                }
                CallButton("挂断", Color(0xFFC42B1C)) { CallManager.hangup() }
                if (video) CallButton("翻转", Color(0xFF2B2B2B)) { CallManager.switchCamera() }
            }
        }
    }
}

@Composable
private fun CallButton(text: String, bg: Color, onClick: () -> Unit) {
    Box(
        Modifier.size(88.dp).clip(CircleShape).background(bg).clickable(onClick = onClick),
        contentAlignment = Alignment.Center
    ) { Text(text, color = Color.White, fontFamily = MetroRegular, fontSize = 15.sp) }
}
