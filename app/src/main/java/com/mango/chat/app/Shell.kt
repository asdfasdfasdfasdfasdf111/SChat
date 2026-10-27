package com.mango.chat.app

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
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import com.mango.chat.core.Incoming
import com.mango.chat.infra.service.Updater
import com.mango.chat.store.ChatStore
import com.metrocompose.MetroButton
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme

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
