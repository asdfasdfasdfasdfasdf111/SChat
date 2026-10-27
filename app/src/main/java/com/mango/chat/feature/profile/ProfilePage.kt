package com.mango.chat.feature.profile

import com.mango.chat.store.ChatStore

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.ListRow
import com.metrocompose.MetroBottomInset
import com.metrocompose.MetroButton
import com.metrocompose.MetroLight
import com.metrocompose.MetroMessageBox
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import com.metrocompose.metroDismissDown
import com.metrocompose.rememberMetroDismiss
import com.mango.chat.core.ChatKind
import com.mango.chat.ui.ActionTile
import com.mango.chat.ui.BackArrow
import com.mango.chat.ui.Hint
import com.mango.chat.ui.OnlineDot
import com.mango.chat.ui.SectionLabel

/**
 * The contact card: a full-bleed colour block, the actions that belong to a person, and the details.
 * It is a rising page, and a finger can push it back down to put it away.
 */
@Composable
fun ProfilePage(
    store: ChatStore,
    contactId: String,
    onClose: () -> Unit,
    onMessage: () -> Unit,
) {
    val colors = MetroTheme.colors
    val contact = store.contact(contactId)
    val chat = store.chats.firstOrNull {
        it.kind == ChatKind.Direct && it.memberIds.firstOrNull() == contactId
    }
    val muted = chat?.muted == true
    val dismiss = rememberMetroDismiss(onDismiss = onClose)
    var confirmClear by remember { mutableStateOf(false) }

    Box(
        Modifier
            .fillMaxSize()
            .background(colors.bg)
            .metroDismissDown(dismiss)
            .graphicsLayer { translationY = dismiss.offset }
    ) {
        Column(
            Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
        ) {
            // The colour block runs under the status bar on purpose: a page that stops short of
            // the top leaves a band of the previous screen showing above it.
            Box(Modifier.fillMaxWidth().height(300.dp).background(contact.color)) {
                Box(
                    Modifier
                        .align(Alignment.TopStart)
                        .statusBarsPadding()
                        .padding(top = 16.dp, start = 4.dp)
                ) {
                    BackArrow(onClose, tint = Color.White)
                }
                Text(
                    contact.initials,
                    color = Color.White.copy(alpha = 0.18f),
                    fontFamily = MetroLight,
                    fontSize = 156.sp,
                    modifier = Modifier.align(Alignment.Center)
                )
                Column(
                    Modifier
                        .align(Alignment.BottomStart)
                        .padding(start = 24.dp, end = 24.dp, bottom = 22.dp)
                ) {
                    Text(
                        "联系人",
                        color = Color.White.copy(alpha = 0.72f),
                        fontFamily = MetroSemilight,
                        fontSize = 12.sp,
                        letterSpacing = 2.sp
                    )
                    Text(
                        contact.name,
                        color = Color.White,
                        fontFamily = MetroLight,
                        fontSize = 44.sp,
                        maxLines = 1
                    )
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        OnlineDot(contact.online, 7.dp, Color.White.copy(alpha = 0.85f))
                        Spacer(Modifier.size(7.dp))
                        Text(
                            contact.status,
                            color = Color.White.copy(alpha = 0.82f),
                            fontFamily = MetroRegular,
                            fontSize = 15.sp
                        )
                    }
                }
            }

            Row(
                Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 16.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                ActionTile("发消息", colors.accent, Modifier.weight(1f)) { onMessage() }
                ActionTile(if (muted) "取消静音" else "静音", contact.color, Modifier.weight(1f)) {
                    chat?.let { store.toggleMute(it.id) }
                }
                ActionTile("清空", colors.fg.copy(alpha = 0.14f), Modifier.weight(1f)) {
                    confirmClear = true
                }
            }

            SectionLabel("详细信息")
            ListRow("手机", contact.phone)
            ListRow("邮箱", contact.email)
            ListRow("状态", contact.status)

            Spacer(Modifier.height(18.dp))
            Hint(
                "向下拖动卡片可收起。",
                Modifier.padding(horizontal = 24.dp)
            )
            Spacer(Modifier.height(22.dp))
            MetroButton(
                "发消息",
                modifier = Modifier.padding(horizontal = 24.dp),
                filled = true,
                onClick = onMessage
            )
            MetroBottomInset(24.dp)
        }
    }

    MetroMessageBox(
        visible = confirmClear,
        title = "清空聊天记录？",
        message = "与 ${contact.name.substringBefore(' ')} 的消息将从这台设备上删除。",
        confirm = "清空",
        onConfirm = {
            confirmClear = false
            chat?.let { store.clearHistory(it.id) }
            onClose()
        },
        onDismiss = { confirmClear = false },
        dismiss = "取消"
    )
}
