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
import androidx.compose.runtime.rememberCoroutineScope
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
import com.mango.chat.ui.InputDialog
import com.mango.chat.ui.OnlineDot
import com.mango.chat.ui.SectionLabel
import kotlinx.coroutines.launch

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

    val scope = rememberCoroutineScope()
    // 备注名只有设置者自己看得见；uid = 0 的人只存在于本机，没有地方存备注。
    val remark = if (contact.uid > 0) store.remarkOf(contact.uid) else ""
    var remarkOpen by remember { mutableStateOf(false) }
    var reportOpen by remember { mutableStateOf(false) }
    /** 举报的结果提示；retry=true 表示没提交成功，可以原地再来一次。 */
    var notice by remember { mutableStateOf<Notice?>(null) }
    var deleteOpen by remember { mutableStateOf(false) }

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
                    if (remark.isNotBlank()) {
                        Text(
                            "备注 · $remark",
                            color = Color.White.copy(alpha = 0.9f),
                            fontFamily = MetroRegular,
                            fontSize = 16.sp,
                            maxLines = 1
                        )
                    }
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

            // 备注与举报：跟上面那排同样的磁贴，只是不染主题色——它们不是这个人的主要动作。
            Row(
                Modifier
                    .fillMaxWidth()
                    .padding(start = 16.dp, end = 16.dp, bottom = 16.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                ActionTile(
                    if (remark.isBlank()) "设置备注" else "改备注",
                    colors.fg.copy(alpha = 0.14f),
                    Modifier.weight(1f)
                ) {
                    if (contact.uid > 0) {
                        remarkOpen = true
                    } else {
                        notice = Notice("无法设置备注", "这个联系人只存在于本机，没有可保存备注的账号。")
                    }
                }
                ActionTile("举报", colors.fg.copy(alpha = 0.14f), Modifier.weight(1f)) {
                    if (contact.uid > 0) {
                        reportOpen = true
                    } else {
                        notice = Notice("无法举报", "这个联系人只存在于本机，没有可举报的账号。")
                    }
                }
                // 只有已经设过备注才给「清除」——否则设了就没法删掉。
                // 不能靠输入框清空：ui/Forms.kt 的 InputDialog 在空输入时禁用确认键。
                if (remark.isNotBlank() && contact.uid > 0) {
                    ActionTile("清除备注", colors.fg.copy(alpha = 0.14f), Modifier.weight(1f)) {
                        scope.launch { store.setRemark(contact.uid, "") }
                    }
                }
            }

            // 删除好友：双向解除。以前没有这个入口，好友一旦加上就永远删不掉。
            if (contact.uid > 0) {
                Row(
                    Modifier
                        .fillMaxWidth()
                        .padding(start = 16.dp, end = 16.dp, bottom = 16.dp)
                ) {
                    ActionTile("删除好友", Color(0xFFB23A3A), Modifier.weight(1f)) {
                        deleteOpen = true
                    }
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

    if (deleteOpen) {
        MetroMessageBox(
            title = "删除好友？",
            message = "将从双方的好友列表里移除，之后需要重新发送好友申请。",
            confirm = "删除",
            dismiss = "取消",
            onConfirm = {
                deleteOpen = false
                scope.launch {
                    val ok = store.removeFriend(contact.uid)
                    notice = if (ok) {
                        Notice("已删除好友", "${contact.name} 已从你的好友列表移除。")
                    } else {
                        Notice("删除失败", "网络不可用或对方不是你的好友。")
                    }
                }
            },
            onDismiss = { deleteOpen = false },
            visible = true,
        )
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

    InputDialog(
        visible = remarkOpen,
        title = "备注名",
        initial = remark,
        placeholder = "只有你自己看得见，最多 32 字",
        confirm = "保存",
        onConfirm = { text ->
            remarkOpen = false
            // 服务端认下之后本地才改；失败会自己弹顶部横幅，这里不用再提示一遍。
            scope.launch { store.setRemark(contact.uid, text) }
        },
        onDismiss = { remarkOpen = false }
    )

    InputDialog(
        visible = reportOpen,
        title = "举报 ${contact.name}",
        placeholder = "说明理由，例如：冒充他人、骚扰、广告",
        confirm = "提交",
        onConfirm = { reason ->
            reportOpen = false
            scope.launch {
                val error = store.submitReport("user", contact.uid.toString(), reason)
                notice = if (error.isBlank()) {
                    Notice("举报已提交", "我们会尽快核实这条举报。")
                } else {
                    Notice("举报未提交", error, retry = true)
                }
            }
        },
        onDismiss = { reportOpen = false }
    )

    val tip = notice
    MetroMessageBox(
        visible = tip != null,
        title = tip?.title.orEmpty(),
        message = tip?.text.orEmpty(),
        confirm = if (tip?.retry == true) "重试" else "好",
        onConfirm = {
            val retry = tip?.retry == true
            notice = null
            if (retry) reportOpen = true
        },
        onDismiss = { notice = null },
        dismiss = "关闭"
    )
}

/** 一次性的结果提示；retry 表示这次没成功，左边那个键放回输入框再来一次。 */
private data class Notice(val title: String, val text: String, val retry: Boolean = false)
