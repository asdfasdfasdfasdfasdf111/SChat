package com.mango.chat.feature.chat

import com.mango.chat.store.ChatStore

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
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
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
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
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.AppBar
import com.metrocompose.AppBarButton
import com.metrocompose.ListRow
import com.metrocompose.MetroBottomInset
import com.metrocompose.MetroLight
import com.metrocompose.MetroListBox
import com.metrocompose.MetroMessageBox
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import com.metrocompose.MetroToggle
import com.metrocompose.SettingRow
import java.io.File
import com.mango.chat.infra.transfer.ChunkTransfer
import com.mango.chat.core.Contact
import com.mango.chat.core.Message
import com.mango.chat.core.MsgKind
import com.mango.chat.ui.BackArrow
import com.mango.chat.ui.Hairline
import com.mango.chat.ui.Hint
import com.mango.chat.ui.InputDialog
import com.mango.chat.ui.SectionLabel

/** 群文件区块最多列这么多条，超出的只给一句提示。 */
private const val GROUP_FILES_LIMIT = 20

/**
 * Group info, the WP8 way: a colour-block header with no page chrome, the content on flat black,
 * and every page action in the bottom app bar — edit the announcement, add a member, leave or
 * dissolve. Back is the system back, as on the phone.
 */
@Composable
fun GroupInfoScreen(
    store: ChatStore,
    chatId: String,
    onBack: () -> Unit,
    onLeft: () -> Unit,
    onOpenProfile: (String) -> Unit,
    onOpenChat: (String) -> Unit,
) {
    val chat = store.chat(chatId) ?: return
    val colors = MetroTheme.colors
    val manage = store.canManage(chat)
    val owner = store.isOwner(chat)

    var rename by remember { mutableStateOf(false) }
    var editAnnouncement by remember { mutableStateOf(false) }
    var addMembers by remember { mutableStateOf(false) }
    var transfer by remember { mutableStateOf(false) }
    var leaveConfirm by remember { mutableStateOf(false) }
    var dissolveConfirm by remember { mutableStateOf(false) }
    var clearConfirm by remember { mutableStateOf(false) }
    var memberActions by remember { mutableStateOf<Contact?>(null) }

    Box(Modifier.fillMaxSize().background(colors.bg)) {
        Column(
            Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
        ) {
            Box(Modifier.fillMaxWidth().height(300.dp).background(chat.color)) {
                Box(
                    Modifier
                        .align(Alignment.TopStart)
                        .statusBarsPadding()
                        .padding(top = 16.dp, start = 4.dp)
                ) {
                    BackArrow(onBack, tint = Color.White)
                }
                Text(
                    chat.initials,
                    color = Color.White.copy(alpha = 0.16f),
                    fontFamily = MetroLight,
                    fontSize = 170.sp,
                    modifier = Modifier.align(Alignment.Center)
                )
                Column(
                    Modifier
                        .align(Alignment.BottomStart)
                        .padding(start = 24.dp, end = 24.dp, bottom = 24.dp)
                ) {
                    Text(
                        "群聊",
                        color = Color.White.copy(alpha = 0.72f),
                        fontFamily = MetroSemilight,
                        fontSize = 12.sp,
                        letterSpacing = 2.sp
                    )
                    Text(
                        chat.title,
                        color = Color.White,
                        fontFamily = MetroLight,
                        fontSize = 44.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                    Text(
                        "${chat.memberIds.size + 1} 人 · ${chat.created}",
                        color = Color.White.copy(alpha = 0.82f),
                        fontFamily = MetroRegular,
                        fontSize = 14.sp
                    )
                }
            }

            Column(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 18.dp)) {
                Text(
                    "群公告",
                    color = colors.accent,
                    fontFamily = MetroSemilight,
                    fontSize = 11.sp,
                    letterSpacing = 2.sp
                )
                Spacer(Modifier.height(6.dp))
                Text(
                    chat.announcement.ifBlank { "no announcement yet." },
                    color = if (chat.announcement.isBlank()) colors.dim else colors.fg,
                    fontFamily = MetroRegular,
                    fontSize = 16.sp,
                    lineHeight = 22.sp
                )
            }
            Hairline()

            GroupToggleRow("消息免打扰", chat.muted) { store.toggleMute(chatId) }
            GroupToggleRow("全员禁言", chat.muteAll) { store.toggleMuteAll(chatId) }
            GroupToggleRow("置顶会话", chat.pinned) { store.togglePin(chatId) }

            Text(
                "成员 · ${chat.memberIds.size + 1}",
                color = colors.subtle,
                fontFamily = MetroSemilight,
                fontSize = 23.sp,
                modifier = Modifier.padding(start = 24.dp, top = 22.dp, bottom = 8.dp)
            )

            MemberRow(
                name = "我",
                initials = "ME",
                color = colors.accent,
                role = when {
                    owner -> "群主"
                    "me" in chat.adminIds -> "管理员"
                    else -> "成员"
                },
                onClick = null
            )
            chat.memberIds.forEach { id ->
                val contact = store.contact(id)
                MemberRow(
                    name = contact.name,
                    initials = contact.initials,
                    color = contact.color,
                    role = when {
                        chat.ownerId == id -> "群主"
                        id in chat.adminIds -> "管理员"
                        else -> "成员"
                    },
                    onClick = { memberActions = contact }
                )
            }

            Spacer(Modifier.height(14.dp))
            Hairline()

            // 群文件：文件类消息就是「群文件」的唯一来源，最新的在前。
            val groupFiles = store.thread(chatId)
                .asReversed()
                .filter { it.kind == MsgKind.File && !it.recalled }
            SectionLabel("群文件 · ${groupFiles.size}")
            if (groupFiles.isEmpty()) {
                Hint(
                    "群里还没有文件。在聊天里发一个，它就会出现在这里。",
                    Modifier.padding(horizontal = 24.dp, vertical = 2.dp)
                )
            } else {
                groupFiles.take(GROUP_FILES_LIMIT).forEach { message ->
                    GroupFileRow(
                        message = message,
                        who = store.senderName(chat, message.senderId),
                    ) { store.fetchMedia(chatId, message.id) }
                }
                if (groupFiles.size > GROUP_FILES_LIMIT) {
                    Hint(
                        "只显示最近 $GROUP_FILES_LIMIT 个 · 共 ${groupFiles.size} 个",
                        Modifier.padding(start = 24.dp, end = 24.dp, top = 8.dp, bottom = 2.dp)
                    )
                }
            }

            Spacer(Modifier.height(18.dp))
            Hairline()
            Spacer(Modifier.height(6.dp))
            ListRow("群名称", chat.title) { if (manage) rename = true }
            if (owner) {
                ListRow("转让群主", "把群主交给其他人") { transfer = true }
            }
            ListRow("清空聊天记录", "从这台设备上删除全部消息") { clearConfirm = true }
            MetroBottomInset(extra = 96.dp)
        }

        // The app bar is where a WP8 page keeps its actions.
        Column(
            Modifier
                .align(Alignment.BottomCenter)
                .fillMaxWidth()
                .background(colors.bg)
        ) {
            Hairline()
            AppBar {
                if (manage) {
                    AppBarButton("✎", "编辑", onClick = { editAnnouncement = true })
                    AppBarButton("+", "添加", onClick = { addMembers = true })
                }
                AppBarButton(
                    if (owner) "✕" else "←",
                    if (owner) "解散" else "退群",
                    onClick = { if (owner) dissolveConfirm = true else leaveConfirm = true }
                )
            }
        }
    }

    // ---- dialogs ----------------------------------------------------------------------------

    InputDialog(
        visible = rename,
        title = "群名称",
        initial = chat.title,
        confirm = "改名",
        onConfirm = {
            rename = false
            store.renameChat(chatId, it)
        },
        onDismiss = { rename = false }
    )

    InputDialog(
        visible = editAnnouncement,
        title = "群公告",
        initial = chat.announcement,
        confirm = "发布",
        placeholder = "对所有人说点什么",
        onConfirm = {
            editAnnouncement = false
            store.setAnnouncement(chatId, it)
        },
        onDismiss = { editAnnouncement = false }
    )

    val candidates = store.contacts.filter { it.id !in chat.memberIds }
    MetroListBox(
        visible = addMembers,
        title = "添加成员",
        items = candidates.map { it.name },
        onSelect = { index ->
            addMembers = false
            candidates.getOrNull(index)?.let { store.addMembers(chatId, listOf(it.id)) }
        },
        onDismiss = { addMembers = false }
    )

    MetroListBox(
        visible = transfer,
        title = "把群主转让给",
        items = chat.memberIds.map { store.contact(it).name },
        onSelect = { index ->
            transfer = false
            chat.memberIds.getOrNull(index)?.let { store.transferOwner(chatId, it) }
        },
        onDismiss = { transfer = false }
    )

    val target = memberActions
    if (target != null) {
        val actions = buildList {
            add("查看资料")
            // 只有群主能设/取消管理员；管理员自己能管的是普通成员。
            if (owner) {
                add(if (target.id in chat.adminIds) "取消管理员" else "设为管理员")
            }
            if (manage) {
                add("移出群聊")
            }
        }
        MetroListBox(
            visible = true,
            title = target.name,
            items = actions,
            onSelect = { index ->
                memberActions = null
                when (actions[index]) {
                    "查看资料" -> onOpenProfile(target.id)
                    "设为管理员" -> store.setAdmin(chatId, target.id, true)
                    "取消管理员" -> store.setAdmin(chatId, target.id, false)
                    "移出群聊" -> store.removeMember(chatId, target.id)
                }
            },
            onDismiss = { memberActions = null }
        )
    }

    MetroMessageBox(
        visible = leaveConfirm,
        title = "退出这个群？",
        message = "你将不再收到“${chat.title}”的消息。",
        confirm = "退群",
        onConfirm = {
            leaveConfirm = false
            // 退群等服务端点头才从列表里消失；群主会被 409 拒掉（提示先转让或解散）。
            store.leaveGroup(chatId)
            onLeft()
        },
        onDismiss = { leaveConfirm = false },
        dismiss = "取消"
    )

    MetroMessageBox(
        visible = dissolveConfirm,
        title = "解散这个群？",
        message = "“${chat.title}”会被真正删除：所有成员都会被移出，聊天记录无法恢复。",
        confirm = "解散",
        onConfirm = {
            dissolveConfirm = false
            // 解散必须走 dissolve：leaveGroup 只是自己退群，群还在。
            // 服务端点头了才离开这一页，失败就待在原地看提示。
            store.dissolveGroup(chatId) { ok -> if (ok) onLeft() }
        },
        onDismiss = { dissolveConfirm = false },
        dismiss = "取消"
    )

    MetroMessageBox(
        visible = clearConfirm,
        title = "清空聊天记录？",
        message = "“${chat.title}”里的全部消息将从这台设备上删除。",
        confirm = "清空",
        onConfirm = {
            clearConfirm = false
            store.clearHistory(chatId)
        },
        onDismiss = { clearConfirm = false },
        dismiss = "取消"
    )
}

/** A settings row with a Chinese state label; the kit's row hardcodes On/Off. */
@Composable
private fun GroupToggleRow(title: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    val colors = MetroTheme.colors
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Column(Modifier.weight(1f)) {
            Text(title, color = colors.fg, fontFamily = MetroRegular, fontSize = 22.sp)
            Text(
                if (checked) "开" else "关",
                color = colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 14.sp
            )
        }
        MetroToggle(checked, onChange = onChange)
    }
}

@Composable
private fun MemberRow(
    name: String,
    initials: String,
    color: Color,
    role: String,
    onClick: (() -> Unit)?,
) {
    val colors = MetroTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier)
            .padding(horizontal = 24.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Box(Modifier.size(38.dp).background(color), contentAlignment = Alignment.Center) {
            Text(initials, color = Color.White, fontFamily = MetroLight, fontSize = 13.sp)
        }
        Spacer(Modifier.width(13.dp))
        Text(
            name,
            color = colors.fg,
            fontFamily = MetroRegular,
            fontSize = 19.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.weight(1f)
        )
        if (role != "成员") {
            Text(
                role,
                color = if (role == "群主") colors.accent else colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 11.sp,
                letterSpacing = 1.sp
            )
        }
    }
}

/**
 * One file row: the paperclip the chat bubble uses, then name over size · sender · date.
 * Tapping it reuses the store's own fetch path ([ChatStore.fetchMedia]) — it returns
 * immediately when the file is already on this device — so the block never pretends to open
 * something it cannot.
 */
@Composable
private fun GroupFileRow(
    message: Message,
    who: String,
    onFetch: () -> Unit,
) {
    val colors = MetroTheme.colors
    val local = remember(message.id, message.path) {
        message.path.isNotBlank() && runCatching { File(message.path).exists() }.getOrDefault(false)
    }
    // 服务端转来的旧消息可能只有 chunk: 描述，文件名/大小从描述里兜回来。
    val ticket = remember(message.id, message.path) {
        if (message.path.startsWith("chunk:")) ChunkTransfer.parse(message.path) else null
    }
    val name = message.fileName.ifBlank { ticket?.name ?: "文件" }
    val size = if (message.fileSize > 0) message.fileSize else (ticket?.size ?: 0L)
    val whenText = if (message.day == "today") message.time else "${message.day} ${message.time}".trim()

    Row(
        Modifier
            .fillMaxWidth()
            .clickable(onClick = onFetch)
            .padding(horizontal = 24.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text("📎", fontSize = 20.sp)
        Spacer(Modifier.width(11.dp))
        Column(Modifier.weight(1f)) {
            Text(
                name,
                color = colors.fg,
                fontFamily = MetroRegular,
                fontSize = 19.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
            Text(
                buildString {
                    append(humanSize(size))
                    if (who.isNotBlank()) append(" · ").append(who)
                    if (whenText.isNotBlank()) append(" · ").append(whenText)
                    if (local) append(" · 已接收")
                },
                color = colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 13.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
        }
    }
}

/** Same wording as the chat bubble's size line, kept local because that one is file-private. */
private fun humanSize(bytes: Long): String = when {
    bytes <= 0 -> "未知大小"
    bytes < 1024 -> "$bytes B"
    bytes < 1024 * 1024 -> "%.1f KB".format(bytes / 1024f)
    bytes < 1024 * 1024 * 1024 -> "%.1f MB".format(bytes / 1024f / 1024f)
    else -> "%.1f GB".format(bytes / 1024f / 1024f / 1024f)
}
