package com.mango.chat.app

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.platform.LocalLifecycleOwner
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import com.mango.chat.core.Incoming
import com.mango.chat.infra.prefs.LocalPrefs
import com.mango.chat.infra.service.ChatService
import com.mango.chat.infra.service.Updater
import com.mango.chat.infra.store.MessageStore
import com.mango.chat.infra.transfer.BlobFetcher
import com.mango.chat.store.ChatStore
import com.metrocompose.MetroButton
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import java.io.File

/** The strip that drops over the top when a message arrives while you are elsewhere. */
@Composable
internal fun IncomingBanner(
    store: ChatStore,
    incoming: Incoming,
    onOpen: () -> Unit,
) {
    val colors = MetroTheme.colors
    Row(
        Modifier.fillMaxWidth().clickable(onClick = onOpen),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Box(
            Modifier
                .size(34.dp)
                .background(store.chat(incoming.chatId)?.color ?: colors.accent),
            contentAlignment = Alignment.Center
        ) {
            Text(
                store.chat(incoming.chatId)?.initials ?: "MC",
                color = androidx.compose.ui.graphics.Color.White,
                fontFamily = MetroSemilight,
                fontSize = 13.sp
            )
        }
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(
                "新消息 · ${incoming.title}",
                color = colors.fg,
                fontFamily = MetroSemilight,
                fontSize = 14.sp,
                maxLines = 1
            )
            Text(
                incoming.text,
                color = colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 14.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
        }
        Spacer(Modifier.width(10.dp))
        Text("›", color = colors.subtle, fontFamily = MetroRegular, fontSize = 22.sp)
    }
}

/**
 * 居中的更新提示：直角面板、顶部一条主色、MetroLight 大标题、直角按钮。
 * 不用库里的 MetroMessageBox —— 那个是 WP 的全屏面板，内容贴在左上；
 * 这里要的是屏幕正中间那一块。
 */
@Composable
internal fun UpdateDialog(
    pending: Updater.Release,
    currentCode: Int,
    busy: Boolean,
    progress: Int,
    onUpdate: () -> Unit,
    onLater: () -> Unit,
) {
    val colors = MetroTheme.colors
    Dialog(onDismissRequest = { if (!busy) onLater() }) {
        Column(
            Modifier
                .fillMaxWidth()
                .background(colors.bg)
                .border(1.dp, colors.fg.copy(alpha = 0.22f))
        ) {
            Box(Modifier.fillMaxWidth().height(4.dp).background(colors.accent))
            Column(Modifier.padding(22.dp)) {
                Text(
                    "新版本 ${pending.name}",
                    color = colors.fg,
                    fontFamily = MetroLight,
                    fontSize = 30.sp,
                    lineHeight = 34.sp,
                )
                Spacer(Modifier.height(6.dp))
                Text(
                    buildString {
                        append("当前 " + currentCode + "   \u2192   " + pending.code)
                        if (pending.size > 0) append("   \u00b7   ${pending.size / 1024 / 1024} MB")
                    },
                    color = colors.subtle,
                    fontFamily = MetroRegular,
                    fontSize = 13.sp,
                )
                if (pending.notes.isNotBlank()) {
                    Spacer(Modifier.height(16.dp))
                    Text(
                        pending.notes,
                        color = colors.fg,
                        fontFamily = MetroRegular,
                        fontSize = 15.sp,
                        lineHeight = 22.sp,
                    )
                }
                if (busy) {
                    Spacer(Modifier.height(16.dp))
                    Text(
                        "下载中 $progress%",
                        color = colors.accent,
                        fontFamily = MetroRegular,
                        fontSize = 14.sp,
                    )
                    Spacer(Modifier.height(6.dp))
                    Box(
                        Modifier
                            .fillMaxWidth()
                            .height(3.dp)
                            .background(colors.fg.copy(alpha = 0.14f))
                    ) {
                        Box(
                            Modifier
                                .fillMaxWidth((progress.coerceIn(0, 100)) / 100f)
                                .height(3.dp)
                                .background(colors.accent)
                        )
                    }
                }
                Spacer(Modifier.height(20.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    MetroButton(if (busy) "下载中" else "更新", filled = true, onClick = onUpdate)
                    MetroButton("以后", filled = false, onClick = onLater)
                }
            }
        }
    }
}

/**
 * 网络状态：断了要立刻说出来，不能让用户以为软件卡死。
 * 返回当前是否在线。
 */
@Composable
internal fun rememberOnline(context: Context): Boolean {
    var isOnline by remember { mutableStateOf(true) }
    DisposableEffect(Unit) {
        val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        val cb = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) { isOnline = true }
            override fun onLost(network: Network) { isOnline = false }
            override fun onUnavailable() { isOnline = false }
        }
        runCatching { cm.registerDefaultNetworkCallback(cb) }
        onDispose { runCatching { cm.unregisterNetworkCallback(cb) } }
    }
    return isOnline
}

/** 前台/后台切换：前台时通知交给界面里的横幅，不再弹系统通知。 */
@Composable
internal fun AppVisibilityEffect() {
    val lifecycleOwner = LocalLifecycleOwner.current
    DisposableEffect(lifecycleOwner) {
        val observer = LifecycleEventObserver { _, event ->
            when (event) {
                Lifecycle.Event.ON_START -> {
                    ChatService.appVisible = true
                    BlobFetcher.foreground = true   // 前台放开跑满带宽
                }
                Lifecycle.Event.ON_STOP -> {
                    ChatService.appVisible = false
                    BlobFetcher.foreground = false  // 后台降档，但做种不停
                }
                else -> Unit
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
    }
}

/**
 * 登出收尾（S0 修复）：换账号不能看到上一个人的东西。
 * `signOutLocally` 已经清了 HPlus 会话、chats_cache、uid 与内存 store，这里补上另外五类本机残留。
 * 每类各自 runCatching —— 单个失败不阻断登出；只清键与目录内容，不删 SharedPreferences 文件本身。
 */
internal fun clearAccountFootprint(context: Context, local: LocalPrefs) {
    // 1. 媒体目录：聊天图片、文件、语音
    runCatching {
        File(context.filesDir, "media").listFiles()?.forEach { it.deleteRecursively() }
    }
    // 2. 缓存目录：压缩图、录音临时文件、下载的 APK
    runCatching {
        context.cacheDir?.listFiles()?.forEach { it.deleteRecursively() }
    }
    // 3. 本机档案：account / name / bio / avatar
    runCatching {
        local.putString("account", "")
        local.putString("name", "")
        local.putString("bio", "")
        local.putString("avatar", "")
    }
    // 4. 草稿：键就是会话 id，会跨账号串台
    runCatching {
        context.getSharedPreferences("schat_drafts", Context.MODE_PRIVATE).edit().clear().apply()
    }
    // 5. 消息本地库：所有会话的历史都在这里，换账号最不该留下东西的地方
    //    （只删行不删文件：库是打开着的，unlink 之后同一个进程再写会掉进一个看不见的 inode）
    runCatching { MessageStore.forContext(context).clearNow() }
}
