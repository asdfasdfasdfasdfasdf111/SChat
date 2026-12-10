package com.mango.chat.feature.chat

import kotlinx.coroutines.awaitCancellation
import com.mango.chat.infra.call.CallManager
import com.mango.chat.store.ChatStore
import com.mango.chat.UiSpec
import com.mango.chat.ui.AvatarLoader

import java.io.File
import androidx.core.content.FileProvider
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.foundation.Image
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.compose.rememberLauncherForActivityResult
import android.provider.OpenableColumns
import android.net.Uri
import android.graphics.BitmapFactory
import android.content.Intent
import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.media.MediaRecorder
import android.content.pm.PackageManager
import android.content.Context
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.interaction.DragInteraction
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Text
import com.mango.chat.core.Chat
import com.mango.chat.core.Delivery
import com.mango.chat.core.Message
import com.mango.chat.core.MsgKind
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroContextMenu
import com.metrocompose.MetroButton
import com.metrocompose.MetroLight
import com.metrocompose.MetroListBox
import com.metrocompose.MetroProgressDots
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroSwap
import com.metrocompose.MetroTheme
import com.metrocompose.metroContinuum
import com.metrocompose.metroTilt
import kotlinx.coroutines.launch
import com.mango.chat.infra.media.VoicePlayer
import com.mango.chat.infra.net.HPlus
import com.mango.chat.ui.BackArrow
import com.mango.chat.ui.ChatAvatar
import com.mango.chat.ui.DaySeparator
import com.mango.chat.ui.Hairline
import com.mango.chat.ui.OnlineDot
import com.mango.chat.ui.Overline
import com.mango.chat.ui.SendArrow
import com.mango.chat.ui.metroPress
import com.mango.chat.ui.onAccent
import com.mango.chat.ui.popIn
import com.mango.chat.ui.AvatarImage

private sealed interface ChatRow {
    data class Day(val label: String) : ChatRow
    data class Msg(val message: Message) : ChatRow
}

/**
 * A conversation — one person or a group. The title is the same shared element as the row that
 * opened it; the status turns over with [MetroSwap] when someone starts typing; a group shows who
 * said what, its announcement sits under the header, and the composer attaches photos and voice.
 */
@Composable
fun ChatScreen(
    store: ChatStore,
    chatId: String,
    showTyping: Boolean,
    continuum: Boolean,
    onBack: () -> Unit,
    onOpenInfo: (String) -> Unit,
    onOpenProfile: (String) -> Unit,
) {
    val colors = MetroTheme.colors
    val chat = store.chat(chatId) ?: return
    val messages = store.thread(chatId)
    val typingSender = store.typing[chatId]
    val typing = typingSender != null && showTyping

    val listState = rememberLazyListState()
    val scope = rememberCoroutineScope()
    // 草稿：切到别的会话再回来，没发出去的字还在
    val draftCtx = LocalContext.current
    // 在这个会话里等来电：进来开始监听，离开就停（没有通话时）
    LaunchedEffect(chatId) {
        val convId = chatId.removePrefix("c").toLongOrNull() ?: 0L
        if (convId > 0) CallManager.watchIncoming(draftCtx, convId)
        try { awaitCancellation() } finally { CallManager.stopWatching() }
    }
    val draftStore = remember { draftCtx.getSharedPreferences("schat_drafts", android.content.Context.MODE_PRIVATE) }
    var draft by rememberSaveable(chatId) { mutableStateOf(draftStore.getString(chatId, "") ?: "") }
    var replyTo by remember(chatId) { mutableStateOf<Message?>(null) }
    var mentionPick by remember(chatId) { mutableStateOf(false) }
    LaunchedEffect(chatId, draft) {
        draftStore.edit().putString(chatId, draft).apply()
    }
    var scrolledOnce by remember(chatId) { mutableStateOf(false) }
    val baseline = remember(chatId) { messages.maxOfOrNull { it.id } ?: 0L }

    DisposableEffect(chatId) {
        store.openChat(chatId)
        onDispose {
            // 切会话 / 退到别的界面 / Activity 销毁：语音必须停并释放，
            // 否则一条 MediaPlayer 在后台空转，还攥着音频焦点不放。
            VoicePlayer.stop()
            store.closeChat(chatId)
        }
    }

    // 行列表只跟「内容」走，不能跟 messages.size 走：发送成功 settle 换服务端 id、标记 failed、
    // 上传进度更新、撤回替换 —— 全是**换元素、size 不变**。以前用 size 当 key，rows 永远抱着旧的
    // Message 对象，失败气泡 / 上传进度 / 「你撤回了一条消息」永远不重绘，重试入口点不到。
    // derivedStateOf 读的是 SnapshotStateList 的快照状态：元素一换就失效、下次读取时重算；没变化
    // 就复用上次结果 —— 元素替换必刷新，也不会每次重组都重建整个列表。
    val rowsState = remember(chatId, messages) {
        derivedStateOf {
            buildList {
                var day = ""
                messages.forEach { message ->
                    if (message.day != day) {
                        day = message.day
                        add(ChatRow.Day(day))
                    }
                    add(ChatRow.Msg(message))
                }
            }
        }
    }
    val rows = rowsState.value
    // 同因：最后一条自己发的消息 settle 后换了 id，也要跟着走，否则「已读」对勾挂在旧 id 上。
    val lastOutgoing = remember(chatId, messages) {
        derivedStateOf { messages.lastOrNull { it.fromMe }?.id }
    }.value

    // ---- 自动滚到底：只在「该到底」的时候到底 ------------------------------------------------
    // 老毛病：每次新消息都无条件 scrollToItem(last)，往上翻历史时会被硬拽回底部。
    // 现在只有三种情况滚到底：第一次进会话、用户本来就在底部附近、自己刚发了消息。
    var stickToBottom by remember(chatId) { mutableStateOf(true) }
    LaunchedEffect(listState) {
        launch {
            // 手指一往下拖（要翻历史）就立刻退出跟随；程序自己滚不会触发 DragInteraction
            listState.interactionSource.interactions.collect { interaction ->
                if (interaction is DragInteraction.Start) stickToBottom = false
            }
        }
        // 滚回底部（下面没内容了）重新跟随
        snapshotFlow { listState.canScrollForward }.collect { canForward ->
            if (!canForward) stickToBottom = true
        }
    }

    LaunchedEffect(rows.size, typing, lastOutgoing) {
        if (rows.isEmpty()) return@LaunchedEffect
        val target = rows.lastIndex + if (typing) 1 else 0
        if (!scrolledOnce) {
            listState.scrollToItem(target)
            scrolledOnce = true
            return@LaunchedEffect
        }
        val mine = messages.lastOrNull()?.fromMe == true
        if (stickToBottom || mine) listState.animateScrollToItem(target)
    }

    // ---- 上翻分页：滚到最顶就再要一页 ------------------------------------------------------
    var loadingOlder by remember(chatId) { mutableStateOf(false) }
    var noMoreHistory by remember(chatId) { mutableStateOf(false) }
    var olderSession by remember(chatId) { mutableStateOf(false) }
    val atTop by remember(chatId, listState) {
        derivedStateOf {
            listState.firstVisibleItemIndex == 0 && listState.firstVisibleItemScrollOffset == 0
        }
    }
    // 键里带 messages.size：一页插进来之后重新判断，短会话也能接着往上补；
    // olderSession 保证「同一次停在顶部」只翻一页，不会一口气把整段历史全拉下来。
    LaunchedEffect(chatId, atTop, messages.size) {
        if (!atTop) {
            olderSession = false
            return@LaunchedEffect
        }
        if (olderSession || loadingOlder || noMoreHistory) return@LaunchedEffect
        if (messages.isEmpty()) return@LaunchedEffect
        olderSession = true
        loadingOlder = true
        try {
            store.loadOlder(chatId) { more -> noMoreHistory = !more }
        } finally {
            loadingOlder = false
        }
    }

    // 语音：点菜单就开录，弹一个小面板，停止后上传发送
    var recording by remember { mutableStateOf(false) }
    val audioPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) recording = true
    }

    fun sendNow() {
        val quoted = replyTo
        replyTo = null
        if (draft.isNotBlank()) {
            // 自己发消息 = 明确要看到最新一条，重新跟随底部
            stickToBottom = true
            store.sendText(chatId, draft, quoted)
            draft = ""
        }
    }

    // 会话背景：可以是纯色（#RRGGBB），也可以是图片路径；空就用主题色
    val bgColor = remember(chat.bg) {
        if (chat.bg.startsWith("#")) {
            runCatching { Color(android.graphics.Color.parseColor(chat.bg)) }.getOrDefault(colors.bg)
        } else colors.bg
    }
    var bgPicker by remember(chatId) { mutableStateOf(false) }

    Box(Modifier.fillMaxSize().background(bgColor)) {
        if (chat.bg.isNotBlank() && !chat.bg.startsWith("#")) {
            AvatarImage(chat.bg, "", Color.Transparent, 1.dp, Modifier.fillMaxSize(), 1.sp)
        }
    }

    Column(
        Modifier
            .fillMaxSize()
            .background(Color.Transparent)
            .imePadding()
    ) {
        if (bgPicker) {
            MetroListBox(
                visible = true,
                title = "聊天背景",
                items = listOf("默认", "深灰", "深蓝", "墨绿", "暗紫", "夜空蓝"),
                onSelect = { index ->
                    bgPicker = false
                    // 预设色表由 ui/screens.json 统一维护，WP 版读的是同一份
                    store.setChatBg(chatId, UiSpec.backgrounds.getOrElse(index) { "" })
                },
                onDismiss = { bgPicker = false }
            )
        }

        ChatHeader(
            store = store,
            chat = chat,
            onLongPress = { bgPicker = true },
            onBack = onBack,
            typing = typing,
            typingSender = typingSender,
            continuum = continuum,
            onOpenInfo = onOpenInfo,
            onOpenProfile = onOpenProfile,
            onCall = { video ->
                val convId = chat.id.removePrefix("c").toLongOrNull() ?: 0L
                if (convId > 0) CallManager.start(draftCtx, convId, video)
            },
        )

        if (chat.isGroup && chat.announcement.isNotBlank()) {
            AnnouncementStrip(chat, onOpenInfo)
        }

        Box(Modifier.weight(1f)) {
            if (rows.isEmpty() && !typing) {
                EmptyConversation(
                    chat = chat,
                    error = store.loadError,
                    onRetry = { scope.launch { store.reload() } },
                )
            }
            LazyColumn(
                state = listState,
                modifier = Modifier.fillMaxSize(),
                contentPadding = PaddingValues(top = 4.dp, bottom = 10.dp)
            ) {
                // 顶部状态条：正在翻 / 翻完了。一个 item 换文本，避免两个 key 来回增删。
                if (loadingOlder || noMoreHistory) {
                    item(key = "older-status") {
                        OlderStatus(if (loadingOlder) "正在加载更早的消息…" else "没有更早的消息了")
                    }
                }
                itemsIndexed(
                    items = rows,
                    key = { _, row ->
                        when (row) {
                            is ChatRow.Day -> "day-${row.label}"
                            is ChatRow.Msg -> "m-${row.message.id}"
                        }
                    }
                ) { index, row ->
                    when (row) {
                        is ChatRow.Day -> DaySeparator(row.label)
                        is ChatRow.Msg -> {
                            val message = row.message
                            if (message.kind == MsgKind.System) {
                                SystemLine(message.text)
                            } else {
                                val previous = (rows.getOrNull(index - 1) as? ChatRow.Msg)?.message
                                val grouped = previous != null &&
                                    previous.kind != MsgKind.System &&
                                    previous.senderId == message.senderId
                                MessageItem(
                                    onReply = { replyTo = it },
                                    store = store,
                                    chat = chat,
                                    message = message,
                                    grouped = grouped,
                                    receipt = message.id == lastOutgoing,
                                    fresh = message.id > baseline,
                                    onOpenProfile = onOpenProfile,
                                )
                            }
                        }
                    }
                }
                if (typing) {
                    item(key = "typing") { TypingBubble(store, chat, typingSender) }
                }
            }
        }

        val context = LocalContext.current
        // 选完图先问一句：压缩发（省流量、默认）还是原图（保真）
        var pendingPhoto by remember { mutableStateOf<String?>(null) }
        val photoPicker = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri ->
            if (uri != null) {
                pendingPhoto = copyIntoApp(context, uri, "photo.jpg")
            }
        }
        val filePicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
            if (uri != null) {
                val name = queryDisplayName(context, uri) ?: "文件"
                val size = querySize(context, uri)
                val path = copyIntoApp(context, uri, name)
                if (path != null) store.shareMedia(chatId, path, name, size, photo = false)
            }
        }
        // 语音：录下来就已经是压好的 32kbps m4a，停止后才发（见 VoiceRecorder）。
        val attachments = listOf("图片", "文件", "语音")

        // 所有媒体（图片 / 文件 / 语音）都在后台自己拉，用户不该看到「点按下载」。
        // 一条一条来，避免一次性几十个连接把免费主机打爆。
        LaunchedEffect(chatId, store.thread(chatId).size) {
            store.thread(chatId)
                .filter { it.path.isNotBlank() && !it.path.startsWith("/") }
                .forEach { m ->
                    store.fetchMedia(chatId, m.id)
                    delay(120)
                }
        }

        pendingPhoto?.let { path ->
            Dialog(onDismissRequest = { pendingPhoto = null }) {
                Column(
                    Modifier.fillMaxWidth().background(colors.bg).border(1.dp, colors.fg.copy(alpha = 0.22f))
                ) {
                    Box(Modifier.fillMaxWidth().height(4.dp).background(colors.accent))
                    Column(Modifier.padding(20.dp)) {
                        Text("发送图片", color = colors.fg, fontFamily = MetroLight, fontSize = 26.sp)
                        Spacer(Modifier.height(6.dp))
                        Text(
                            "压缩发更快、更省流量；原图保真但很占空间",
                            color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp
                        )
                        Spacer(Modifier.height(16.dp))
                        MetroButton("压缩发送", filled = true) {
                            pendingPhoto = null
                            store.shareMedia(chatId, path, "photo.jpg", File(path).length(), photo = true)
                        }
                        Spacer(Modifier.height(8.dp))
                        MetroButton("原图发送", filled = false) {
                            pendingPhoto = null
                            store.shareMedia(chatId, path, "photo.jpg", File(path).length(), photo = true, skipCompress = true)
                        }
                    }
                }
            }
        }

        if (recording) {
            VoiceRecorder(
                onDone = { path, seconds ->
                    recording = false
                    store.sendVoiceFile(chatId, path, seconds)
                },
                onCancel = { recording = false },
            )
        }

        replyTo?.let { q ->
            Row(
                Modifier
                    .fillMaxWidth()
                    .background(Color(0xFF1F1F1F))
                    .padding(horizontal = 16.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Box(Modifier.width(3.dp).height(28.dp).background(colors.accent))
                Spacer(Modifier.width(10.dp))
                Column(Modifier.weight(1f)) {
                    Text(
                        "回复 " + (if (q.fromMe) "我" else store.contact(q.senderId).name),
                        color = colors.accent,
                        fontFamily = MetroRegular,
                        fontSize = 12.sp
                    )
                    Text(
                        q.text.ifBlank { "[非文字消息]" }.take(40),
                        color = colors.subtle,
                        fontFamily = MetroRegular,
                        fontSize = 12.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                }
                Text(
                    "✕",
                    color = colors.dim,
                    fontFamily = MetroRegular,
                    fontSize = 16.sp,
                    modifier = Modifier.clickable { replyTo = null }.padding(8.dp)
                )
            }
        }

        if (mentionPick) {
            val names = chat.memberIds.map { store.contact(it).name }
            MetroListBox(
                visible = true,
                title = "提醒谁",
                items = names + listOf("所有人"),
                onSelect = { idx ->
                    mentionPick = false
                    val who = if (idx < names.size) names[idx] else "所有人"
                    draft = draft + "@" + who + " "
                },
                onDismiss = { mentionPick = false }
            )
        }

        Composer(
            draft = draft,
            onDraft = { draft = it },
            onSend = { sendNow() },
            attachments = attachments,
            onAttach = { label ->
                when (label) {
                    "图片" -> photoPicker.launch(
                        PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)
                    )
                    "文件" -> filePicker.launch(arrayOf("*/*"))
                    else -> {
                        if (ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) ==
                            PackageManager.PERMISSION_GRANTED
                        ) {
                            recording = true
                        } else {
                            audioPermission.launch(Manifest.permission.RECORD_AUDIO)
                        }
                    }
                }
            },
            onMention = if (chat.isGroup) ({ mentionPick = true }) else null,
            onFocus = {
                if (rows.isNotEmpty()) {
                    // 点输入框 = 想看最新消息：重新跟随底部
                    stickToBottom = true
                    scope.launch {
                        listState.animateScrollToItem(rows.lastIndex + if (typing) 1 else 0)
                    }
                }
            }
        )
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun ChatHeader(
    store: ChatStore,
    chat: Chat,
    onLongPress: () -> Unit,
    onBack: () -> Unit,
    typing: Boolean,
    typingSender: String?,
    continuum: Boolean,
    onOpenInfo: (String) -> Unit,
    onOpenProfile: (String) -> Unit,
    onCall: (Boolean) -> Unit,
) {
    val colors = MetroTheme.colors
    val press = remember { MutableInteractionSource() }
    val direct = chat.memberIds.firstOrNull()?.let { store.contact(it) }
    val online = if (chat.isGroup) true else direct?.online == true
    val status = when {
        typing && typingSender != null ->
            if (chat.isGroup) "${store.senderName(chat, typingSender)} 正在输入…" else "正在输入…"
        chat.isGroup -> "${chat.memberIds.size + 1} 人"
        else -> direct?.status ?: ""
    }
    Column(Modifier.fillMaxWidth().padding(end = 16.dp, top = 52.dp)) {
        Row(Modifier.height(44.dp).padding(start = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            BackArrow(onBack)
            Overline(if (chat.isGroup) "群聊" else "消息", color = colors.subtle)
            Spacer(Modifier.width(10.dp))
            OnlineDot(online, 6.dp)
            Spacer(Modifier.width(6.dp))
            MetroSwap(target = status) { text ->
                Text(
                    text,
                    color = if (typing) colors.accent else colors.subtle,
                    fontFamily = MetroRegular,
                    fontSize = 13.sp,
                    maxLines = 1
                )
            }
        }
        Spacer(Modifier.height(3.dp))
        Row(Modifier.padding(start = 22.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(
                chat.title,
                color = colors.fg,
                fontFamily = MetroLight,
                fontSize = 46.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier
                    .weight(1f)
                    .combinedClickable(onClick = {}, onLongClick = onLongPress)
                    .then(
                        if (continuum) {
                            Modifier.metroContinuum("chat-name-${chat.id}")
                        } else {
                            Modifier
                        }
                    )
                    .clickable {
                        if (chat.isGroup) onOpenInfo(chat.id)
                        else chat.memberIds.firstOrNull()?.let(onOpenProfile)
                    }
            )
            Spacer(Modifier.width(6.dp))
            // 视频通话入口。单聊和群聊都放：群聊是「呼叫这个会话」，由服务端广播给成员。
            Box(
                Modifier
                    .size(46.dp)
                    .metroPress(press)
                    .clickable(interactionSource = press, indication = null) { onCall(true) },
                contentAlignment = Alignment.Center
            ) {
                Text("▣", color = colors.fg, fontFamily = MetroLight, fontSize = 22.sp)
            }
            Spacer(Modifier.width(6.dp))
            Box(
                Modifier
                    .size(46.dp)
                    .metroPress(press)
                    .clickable(interactionSource = press, indication = null) {
                        if (chat.isGroup) onOpenInfo(chat.id)
                        else chat.memberIds.firstOrNull()?.let(onOpenProfile)
                    }
            ) {
                ChatAvatar(chat, 46.dp)
            }
        }
        Spacer(Modifier.height(10.dp))
        Hairline()
    }
}

/** The pinned announcement, the WP8 way: a strip under the header, not a dialog. */
@Composable
private fun AnnouncementStrip(chat: Chat, onOpenInfo: (String) -> Unit) {
    val colors = MetroTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .background(colors.accent.copy(alpha = 0.12f))
            .clickable { onOpenInfo(chat.id) }
            .padding(start = 24.dp, end = 16.dp, top = 8.dp, bottom = 8.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Box(Modifier.width(3.dp).height(30.dp).background(colors.accent))
        Spacer(Modifier.width(10.dp))
        Column(Modifier.weight(1f)) {
            Text(
                "群公告",
                color = colors.accent,
                fontFamily = MetroSemilight,
                fontSize = 10.sp,
                letterSpacing = 2.sp
            )
            Text(
                chat.announcement,
                color = colors.fg,
                fontFamily = MetroRegular,
                fontSize = 13.sp,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis
            )
        }
        Spacer(Modifier.width(8.dp))
        Text("›", color = colors.subtle, fontFamily = MetroRegular, fontSize = 20.sp)
    }
}

@Composable
private fun EmptyConversation(
    chat: Chat,
    error: String? = null,
    onRetry: () -> Unit = {},
) {
    val colors = MetroTheme.colors
    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        Column(horizontalAlignment = Alignment.CenterHorizontally) {
            if (error == null) {
                Text(
                    "还没有消息",
                    color = colors.subtle,
                    fontFamily = MetroSemilight,
                    fontSize = 23.sp
                )
                Spacer(Modifier.height(4.dp))
                Text(
                    if (chat.isGroup) "跟大家打个招呼" else "跟 ${chat.title.substringBefore(' ')} 打个招呼",
                    color = colors.dim,
                    fontFamily = MetroRegular,
                    fontSize = 14.sp
                )
            } else {
                // 关键区别：拉取失败 ≠ 没有消息。以前两者都是「还没有消息」，
                // 结果服务端整条查询 500 了好几个小时，从界面上完全看不出来。
                Text(
                    "载入失败",
                    color = colors.subtle,
                    fontFamily = MetroSemilight,
                    fontSize = 23.sp
                )
                Spacer(Modifier.height(4.dp))
                Text(
                    error,
                    color = colors.dim,
                    fontFamily = MetroRegular,
                    fontSize = 13.sp,
                    maxLines = 3,
                    overflow = TextOverflow.Ellipsis,
                    textAlign = TextAlign.Center,
                    modifier = Modifier.padding(horizontal = 32.dp)
                )
                Spacer(Modifier.height(14.dp))
                MetroButton("重试") { onRetry() }
            }
        }
    }
}

@Composable
private fun SystemLine(text: String) {
    val colors = MetroTheme.colors
    Box(Modifier.fillMaxWidth().padding(horizontal = 32.dp, vertical = 8.dp), contentAlignment = Alignment.Center) {
        Text(
            text,
            color = colors.dim,
            fontFamily = MetroRegular,
            fontSize = 12.sp
        )
    }
}

/**
 * 列表顶部的历史状态条：上翻时「正在加载更早的消息…」，翻到底「没有更早的消息了」。
 * 用比正文更小的灰字，不抢气泡的视觉重量。
 */
@Composable
private fun OlderStatus(text: String) {
    val colors = MetroTheme.colors
    Box(Modifier.fillMaxWidth().padding(horizontal = 32.dp, vertical = 10.dp), contentAlignment = Alignment.Center) {
        Text(
            text,
            color = colors.dim,
            fontFamily = MetroRegular,
            fontSize = 12.sp
        )
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun MessageItem(    onReply: (Message) -> Unit,
    store: ChatStore,
    chat: Chat,
    message: Message,
    grouped: Boolean,
    receipt: Boolean,
    fresh: Boolean,
    onOpenProfile: (String) -> Unit,
) {
    var menu by remember { mutableStateOf(false) }
    var forwarding by remember { mutableStateOf(false) }
    val context = LocalContext.current
    val own = message.fromMe
    val items = remember(own) {
        if (own) listOf("回复", "复制", "转发", "撤回", "删除")
        else listOf("回复", "复制", "转发", "拉黑此人", "删除")
    }

    MetroContextMenu(
        expanded = menu,
        items = items,
        onSelect = { index ->
            menu = false
            val label = items[index]
            when (label) {
                "复制" -> {
                    val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                    clipboard.setPrimaryClip(ClipData.newPlainText("消息", message.text))
                }
                "转发" -> forwarding = true
                "回复" -> onReply(message)
                "撤回" -> store.recall(chat.id, message.id)
                "拉黑此人" -> store.blockSender(chat.id, message.id)
                "删除" -> store.deleteMessage(chat.id, message.id)
            }
        },
        onDismiss = { menu = false },
        modifier = Modifier.fillMaxWidth()
    ) {
        MessageBubble(
            store = store,
            chat = chat,
            message = message,
            grouped = grouped,
            receipt = receipt,
            fresh = fresh,
            onLongPress = { menu = true },
        )
    }

    if (forwarding) {
        val targets = store.chats
        MetroListBox(
            visible = true,
            title = "转发到",
            items = targets.map { it.title },
            onSelect = { index ->
                forwarding = false
                targets.getOrNull(index)?.let { store.forward(message, it.id) }
            },
            onDismiss = { forwarding = false }
        )
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun MessageBubble(
    store: ChatStore,
    chat: Chat,
    message: Message,
    grouped: Boolean,
    receipt: Boolean,
    fresh: Boolean,
    onLongPress: () -> Unit,
) {
    val colors = MetroTheme.colors
    val fromMe = message.fromMe
    val bubble = if (fromMe) colors.accent else incomingBubble()
    val ink = if (fromMe) onAccent() else colors.fg
    val press = remember { MutableInteractionSource() }
    val showSender = chat.isGroup && !fromMe && !grouped

    Row(
        Modifier
            .fillMaxWidth()
            .popIn(fresh)
            .padding(
                start = if (fromMe) 56.dp else 16.dp,
                end = if (fromMe) 16.dp else 56.dp,
                top = if (grouped) 3.dp else 12.dp
            ),
        horizontalArrangement = if (fromMe) Arrangement.End else Arrangement.Start,
        verticalAlignment = Alignment.Top
    ) {
        Column(horizontalAlignment = if (fromMe) Alignment.End else Alignment.Start) {
            if (showSender) {
                Text(
                    store.senderName(chat, message.senderId),
                    color = colors.subtle,
                    fontFamily = MetroRegular,
                    fontSize = 11.sp,
                    modifier = Modifier.padding(start = 4.dp, bottom = 3.dp)
                )
            }
            Box {
                // The little notch: a square turned 45°, half hidden behind the bubble.
                Box(
                    Modifier
                        .align(if (fromMe) Alignment.TopEnd else Alignment.TopStart)
                        .offset(x = if (fromMe) (-5).dp else 5.dp, y = (-4).dp)
                        .size(9.dp)
                        .rotate(45f)
                        .background(bubble)
                )
                Box(
                    Modifier
                        .widthIn(max = 292.dp)
                        .background(bubble, RoundedCornerShape(2.dp))
                        .combinedClickable(
                            interactionSource = press,
                            indication = null,
                            onClick = {},
                            onLongClick = onLongPress
                        )
                ) {
                    when (message.kind) {
                        MsgKind.Photo -> PhotoBody(message, ink) { store.fetchMedia(chat.id, message.id) }
                        MsgKind.File -> FileBody(message, ink) { store.fetchMedia(chat.id, message.id) }
                        MsgKind.Voice -> VoiceBody(store, chat.id, message, ink)
                        else -> Text(
                            highlightMentions(message.text),
                            color = ink,
                            fontFamily = MetroRegular,
                            fontSize = 18.sp,
                            lineHeight = 23.sp,
                            modifier = Modifier.padding(horizontal = 13.dp, vertical = 9.dp)
                        )
                    }
                }
            }
            if (message.quoteId > 0 && message.quoteText.isNotBlank()) {
                Row(Modifier.padding(bottom = 4.dp)) {
                    Box(Modifier.width(3.dp).height(24.dp).background(ink.copy(alpha = 0.5f)))
                    Spacer(Modifier.width(8.dp))
                    Column {
                        if (message.quoteWho.isNotBlank()) {
                            Text(
                                message.quoteWho,
                                color = ink.copy(alpha = 0.7f),
                                fontFamily = MetroRegular,
                                fontSize = 10.sp
                            )
                        }
                        Text(
                            message.quoteText,
                            color = ink.copy(alpha = 0.8f),
                            fontFamily = MetroRegular,
                            fontSize = 12.sp,
                            maxLines = 2,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                }
            }
            Row(Modifier.padding(top = 3.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(
                    message.time,
                    color = colors.dim,
                    fontFamily = MetroRegular,
                    fontSize = 10.sp
                )
                if (message.progress in 1..99) {
                    Spacer(Modifier.width(4.dp))
                    Text(
                        "上传中 " + message.progress + "%",
                        color = colors.accent,
                        fontFamily = MetroRegular,
                        fontSize = 10.sp
                    )
                } else if (message.failed) {
                    Spacer(Modifier.width(4.dp))
                    Text(
                        "发送失败 · 点击重试",
                        color = Color(0xFFE51400),
                        fontFamily = MetroRegular,
                        fontSize = 10.sp,
                        modifier = Modifier.clickable { store.retryMessage(chat.id, message.id) }
                    )
                } else if (receipt) {
                    Spacer(Modifier.width(4.dp))
                    Text(
                        if (message.delivery == Delivery.Read) "已读" else "已送达",
                        color = colors.dim,
                        fontFamily = MetroRegular,
                        fontSize = 10.sp
                    )
                }
            }
        }
    }
}

@Composable
private fun PhotoBody(message: Message, ink: Color, onFetch: () -> Unit) {
    // 图片不该等用户点：进来就在后台拉，拉到就画出来。点一下是全屏看，不是下载。
    var bitmap by remember(message.path) { mutableStateOf<androidx.compose.ui.graphics.ImageBitmap?>(null) }
    var loading by remember(message.path) { mutableStateOf(false) }
    var open by remember { mutableStateOf(false) }
    val density = androidx.compose.ui.platform.LocalDensity.current

    LaunchedEffect(message.path) {
        if (message.path.isBlank()) return@LaunchedEffect
        loading = true
        // 按显示尺寸（210dp）降采样：以前按原图 1600px 整张解，一张就要 7.7 MB
        val targetPx = (210f * density.density).toInt().coerceAtLeast(160)
        bitmap = withContext(kotlinx.coroutines.Dispatchers.IO) {
            if (message.path.startsWith("/")) {
                val bytes = runCatching { java.io.File(message.path).readBytes() }.getOrNull()
                bytes?.let { AvatarLoader.decodeTo(it, targetPx)?.asImageBitmap() }
            } else {
                val bytes = HPlus.fetchBytes(message.path) ?: return@withContext null
                AvatarLoader.decodeTo(bytes, targetPx)?.asImageBitmap()
            }
        }
        loading = false
    }

    val shown = bitmap
    Column(Modifier.width(210.dp)) {
        Box(
            Modifier
                .fillMaxWidth()
                .height(if (shown != null) 160.dp else 130.dp)
                .background(if (message.tint == Color.Unspecified) Color(0xFF2A2A2A) else message.tint)
                .clickable { if (shown != null) open = true },
            contentAlignment = Alignment.Center
        ) {
            if (shown != null) {
                Image(
                    bitmap = shown,
                    contentDescription = null,
                    contentScale = ContentScale.Crop,
                    modifier = Modifier.fillMaxSize()
                )
            } else {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text("▣", color = Color.White.copy(alpha = 0.55f), fontFamily = MetroLight, fontSize = 34.sp)
                    Text(
                        if (loading) "加载中…" else "图片还没到",
                        color = Color.White.copy(alpha = 0.5f),
                        fontFamily = MetroRegular,
                        fontSize = 10.sp
                    )
                }
            }
        }
        if (message.text.isNotBlank()) {
            Text(
                message.text,
                color = ink,
                fontFamily = MetroRegular,
                fontSize = 14.sp,
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp)
            )
        }
    }

    // 全屏预览：点开看大图，看完点一下就关
    if (open && shown != null) {
        Dialog(onDismissRequest = { open = false }) {
            Box(
                Modifier.fillMaxWidth().clickable { open = false },
                contentAlignment = Alignment.Center
            ) {
                Image(
                    bitmap = shown,
                    contentDescription = null,
                    contentScale = ContentScale.Fit
                )
            }
        }
    }
}

@Composable
private fun FileBody(message: Message, ink: Color, onFetch: () -> Unit) {
    val context = LocalContext.current
    val local = remember(message.path) { message.path.isNotBlank() && File(message.path).exists() }
    Row(
        Modifier
            .clickable { if (local) openLocalFile(context, message.path) else onFetch() }
            .padding(horizontal = 13.dp, vertical = 11.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text("📎", fontSize = 20.sp)
        Spacer(Modifier.width(10.dp))
        Column(Modifier.widthIn(max = 210.dp)) {
            Text(
                message.fileName.ifBlank { "文件" },
                color = ink,
                fontFamily = MetroRegular,
                fontSize = 15.sp,
                maxLines = 1
            )
            Text(
                if (local) humanSize(message.fileSize) else "后台接收中 · ${humanSize(message.fileSize)}",
                color = ink.copy(alpha = 0.55f),
                fontFamily = MetroRegular,
                fontSize = 11.sp
            )
        }
    }
}

private fun queryDisplayName(context: Context, uri: Uri): String? =
    context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use {
        if (it.moveToFirst()) it.getString(0) else null
    }

private fun querySize(context: Context, uri: Uri): Long =
    context.contentResolver.query(uri, arrayOf(OpenableColumns.SIZE), null, null, null)?.use {
        if (it.moveToFirst() && !it.isNull(0)) it.getLong(0) else 0L
    } ?: 0L

internal fun copyIntoApp(context: Context, uri: Uri, nameHint: String): String? = runCatching {
    val dir = File(context.filesDir, "media").apply { mkdirs() }
    val safe = nameHint.replace(Regex("[^A-Za-z0-9._-]"), "_").ifBlank { "file" }
    val file = File(dir, "${System.currentTimeMillis()}_$safe")
    context.contentResolver.openInputStream(uri)?.use { input ->
        file.outputStream().use { input.copyTo(it) }
    } ?: return null
    file.absolutePath
}.getOrNull()

private fun humanSize(bytes: Long): String = when {
    bytes <= 0 -> "未知大小"
    bytes < 1024 -> "$bytes B"
    bytes < 1024 * 1024 -> "%.1f KB".format(bytes / 1024f)
    bytes < 1024 * 1024 * 1024 -> "%.1f MB".format(bytes / 1024f / 1024f)
    else -> "%.1f GB".format(bytes / 1024f / 1024f / 1024f)
}

private fun openLocalFile(context: Context, path: String) {
    val file = File(path)
    if (!file.exists()) return
    val uri = FileProvider.getUriForFile(context, context.packageName + ".files", file)
    val mime = context.contentResolver.getType(uri) ?: "application/octet-stream"
    val view = Intent(Intent.ACTION_VIEW).setDataAndType(uri, mime)
        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    runCatching { context.startActivity(view) }.onFailure {
        val send = Intent(Intent.ACTION_SEND).setType(mime)
            .putExtra(Intent.EXTRA_STREAM, uri)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        runCatching { context.startActivity(Intent.createChooser(send, "打开文件")) }
    }
}

/** m:ss。总长未知时返回 --:--，不编一个数字出来。 */
private fun clock(ms: Int): String {
    if (ms <= 0) return "--:--"
    val total = ms / 1000
    return "${total / 60}:${(total % 60).toString().padStart(2, '0')}"
}

/**
 * 语音气泡 = 真播放器。
 *
 * 一条音频在整屏里只有一条在响（[VoicePlayer] 是单例），所以这里不持有 MediaPlayer，
 * 只读 [VoicePlayer.playingPath] 决定画 ▶ 还是 ❚❚，并把 100ms 的进度画成波形进度。
 * 文件不在本地（remote path）就先拉下来，拉到自动接着播——不要求用户「点一下下载、再点一下播放」。
 */
@Composable
private fun VoiceBody(store: ChatStore, chatId: String, message: Message, ink: Color) {
    val bars = remember(message.id) {
        List(18) { i -> 4f + ((i * 37 + message.voiceSeconds * 11) % 14) }
    }
    val path = message.path
    // fetchMedia 成功后会把这个字段换成绝对路径；没下载时是 chunk:/hash/url 这类远端描述。
    // remember(path)：别在每次重组时都去碰磁盘。
    val local = remember(path) { path.startsWith("/") && File(path).exists() }
    val playing = VoicePlayer.isPlaying(path)

    var playedMs by remember(message.id) { mutableIntStateOf(0) }
    var probedMs by remember(message.id) { mutableIntStateOf(0) }
    var waiting by remember(message.id) { mutableStateOf(false) }
    val scope = rememberCoroutineScope()

    // 老消息的时长是后端补的假值 / 干脆没有：那就从文件本身读真值，读到才显示
    LaunchedEffect(path) {
        if (!local) return@LaunchedEffect
        if (message.voiceSeconds > 0) return@LaunchedEffect
        probedMs = withContext(kotlinx.coroutines.Dispatchers.IO) { VoicePlayer.probeDurationMs(path) }
    }

    // 停下来（播完或被别的语音顶掉）就把进度归零，气泡回到「只有总长」的样子
    LaunchedEffect(playing) {
        if (!playing) playedMs = 0
    }
    // 下载完成 → 自动开播，用户点的那一下就是「我要听」
    LaunchedEffect(path, waiting) {
        if (waiting && local) {
            waiting = false
            VoicePlayer.play(path, onTick = { playedMs = it }, onDone = { playedMs = 0 })
        }
    }

    val totalMs = when {
        // 播放中用容器里的真总长：服务端存的秒数可能是历史假值（StoreSync 曾写死），
        // 拿它算进度会停在半路
        playing && VoicePlayer.currentDurationMs > 0 -> VoicePlayer.currentDurationMs
        message.voiceSeconds > 0 -> message.voiceSeconds * 1000
        probedMs > 0 -> probedMs
        else -> 0
    }
    val progress = if (playing && totalMs > 0) (playedMs.toFloat() / totalMs).coerceIn(0f, 1f) else 0f

    Row(
        Modifier
            .clickable {
                when {
                    local -> VoicePlayer.toggle(
                        path,
                        onTick = { playedMs = it },
                        onDone = { playedMs = 0 },
                    )
                    // 远端消息：拉下来（拉完上面的 LaunchedEffect 会自动播）
                    path.isNotBlank() && !waiting -> {
                        waiting = true
                        store.fetchMedia(chatId, message.id)
                        // 拉失败不能永远卡在「下载中」：超时就退回「语音还没到」
                        scope.launch {
                            delay(12_000)
                            waiting = false
                        }
                    }
                }
            }
            .padding(horizontal = 13.dp, vertical = 11.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(
            if (playing) "❚❚" else "▶",
            color = ink,
            fontFamily = MetroRegular,
            fontSize = 15.sp
        )
        Spacer(Modifier.width(10.dp))
        Canvas(Modifier.width(120.dp).height(20.dp)) {
            val step = size.width / bars.size
            bars.forEachIndexed { i, h ->
                val barHeight = (h / 18f) * size.height
                // 已播的那段实心、后面的淡下去：一眼看得出播到哪了
                val played = (i + 1).toFloat() / bars.size <= progress
                drawLine(
                    color = ink.copy(alpha = if (played) 0.95f else 0.45f),
                    start = Offset(i * step + step / 2f, size.height / 2f - barHeight / 2f),
                    end = Offset(i * step + step / 2f, size.height / 2f + barHeight / 2f),
                    strokeWidth = step * 0.45f
                )
            }
        }
        Spacer(Modifier.width(10.dp))
        Text(
            when {
                playing -> clock(playedMs) + " / " + clock(totalMs)
                waiting -> "下载中…"
                path.isBlank() -> "语音还没到"
                else -> clock(totalMs)
            },
            color = if (waiting) ink.copy(alpha = 0.7f) else ink,
            fontFamily = MetroRegular,
            fontSize = 12.sp
        )
    }
}

@Composable
private fun TypingBubble(store: ChatStore, chat: Chat, senderId: String?) {
    val colors = MetroTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .popIn(true)
            .padding(start = 16.dp, end = 64.dp, top = 4.dp),
        verticalAlignment = Alignment.Top
    ) {
        Box(
            Modifier
                .background(incomingBubble(), RoundedCornerShape(2.dp))
                .padding(horizontal = 14.dp, vertical = 12.dp)
        ) {
            MetroProgressDots(Modifier.width(132.dp).height(18.dp), color = colors.accent)
        }
    }
}

@Composable
private fun Composer(
    draft: String,
    onDraft: (String) -> Unit,
    onSend: () -> Unit,
    attachments: List<String>,
    onAttach: (String) -> Unit,
    onFocus: () -> Unit,
    onMention: (() -> Unit)? = null,
) {
    val colors = MetroTheme.colors
    var focused by remember { mutableStateOf(false) }
    var attach by remember { mutableStateOf(false) }
    val borderColor by animateColorAsState(
        if (focused) colors.accent else colors.subtle,
        tween(90),
        label = "composer-border"
    )

    Column(Modifier.fillMaxWidth()) {
        Hairline()
        Row(
            Modifier
                .fillMaxWidth()
                .navigationBarsPadding()
                .padding(horizontal = 12.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            onMention?.let { mention ->
                Box(
                    Modifier.size(34.dp).clickable { mention() },
                    contentAlignment = Alignment.Center
                ) {
                    Text("@", color = colors.accent, fontFamily = MetroRegular, fontSize = 20.sp)
                }
            }
            Box(
                Modifier
                    .size(40.dp)
                    .clickable { attach = true },
                contentAlignment = Alignment.Center
            ) {
                Text("+", color = colors.accent, fontFamily = MetroLight, fontSize = 30.sp)
            }
            BasicTextField(
                value = draft,
                onValueChange = onDraft,
                textStyle = TextStyle(
                    color = colors.fg,
                    fontFamily = MetroRegular,
                    fontSize = 19.sp
                ),
                cursorBrush = SolidColor(colors.accent),
                maxLines = 4,
                keyboardOptions = KeyboardOptions(
                    capitalization = KeyboardCapitalization.Sentences,
                    imeAction = ImeAction.Send
                ),
                keyboardActions = KeyboardActions(onSend = { onSend() }),
                modifier = Modifier
                    .weight(1f)
                    .heightIn(min = 48.dp, max = 120.dp)
                    .onFocusChanged {
                        focused = it.isFocused
                        if (it.isFocused) onFocus()
                    }
                    .border(1.dp, borderColor)
                    .padding(horizontal = 14.dp, vertical = 12.dp),
                decorationBox = { inner ->
                    Box {
                        if (draft.isEmpty()) {
                            Text(
                                "输入消息",
                                color = colors.dim,
                                fontFamily = MetroRegular,
                                fontSize = 19.sp
                            )
                        }
                        inner()
                    }
                }
            )
            Spacer(Modifier.width(8.dp))
            SendButton(enabled = draft.isNotBlank(), onClick = onSend)
        }
    }

    MetroListBox(
        visible = attach,
        title = "附件",
        items = attachments,
        onSelect = { index ->
            attach = false
            attachments.getOrNull(index)?.let(onAttach)
        },
        onDismiss = { attach = false }
    )
}

/** 录音面板：点开就录，停止按钮结束并回调本地文件路径 + 秒数。 */
@Composable
private fun VoiceRecorder(onDone: (String, Int) -> Unit, onCancel: () -> Unit) {
    val context = LocalContext.current
    val colors = MetroTheme.colors
    val file = remember { File(context.cacheDir, "voice_${System.currentTimeMillis()}.m4a") }
    var ticks by remember { mutableIntStateOf(0) }
    var finished by remember { mutableStateOf(false) }
    val recorderRef = remember { arrayOfNulls<MediaRecorder>(1) }

    DisposableEffect(Unit) {
        val r = MediaRecorder()
        val ok = runCatching {
            r.setAudioSource(MediaRecorder.AudioSource.MIC)
            // 采集即压缩：跟图片的 ImageShrink.forChat 同一条思路——录下来就是最终体积，
            // 不做后期转码。人声 16kHz 单声道 32kbps AAC 已经够清楚；
            // 系统默认 44.1kHz / 128kbps 是音乐级参数，体积贵 4 倍而人耳在手机上听不出差别。
            r.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)   // .m4a 容器
            r.setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
            r.setAudioEncodingBitRate(32_000)
            r.setAudioSamplingRate(16_000)
            r.setAudioChannels(1)
            r.setOutputFile(file.absolutePath)
            r.prepare()
            r.start()
        }.isSuccess
        if (ok) recorderRef[0] = r else { runCatching { r.release() }; onCancel() }
        onDispose {
            runCatching { recorderRef[0]?.stop() }
            runCatching { recorderRef[0]?.release() }
            recorderRef[0] = null
        }
    }

    LaunchedEffect(Unit) {
        while (true) {
            delay(200)
            ticks += 1
        }
    }

    fun finish(cancel: Boolean) {
        if (finished) return
        finished = true
        runCatching { recorderRef[0]?.stop() }
        runCatching { recorderRef[0]?.release() }
        recorderRef[0] = null
        if (cancel) {
            onCancel()
            return
        }
        // 时长读文件里的真值，不再用 tick 计数估算：编码器启停的那几百毫秒、以及 stop() 之前
        // 还在缓冲里的音频，都会让计时器和实际文件对不上。容器里读不出来（个别机型）才退回计时器，
        // 下限 1 秒，绝不发出「0 秒」的语音。
        val ms = VoicePlayer.probeDurationMs(file.absolutePath)
        val secs = if (ms > 0) ((ms + 500) / 1000).coerceAtLeast(1) else (ticks / 5).coerceAtLeast(1)
        onDone(file.absolutePath, secs)
    }

    Dialog(onDismissRequest = { finish(true) }) {
        Column(
            Modifier
                .fillMaxWidth()
                .background(colors.bg)
                .border(1.dp, colors.fg.copy(alpha = 0.22f))
        ) {
            Box(Modifier.fillMaxWidth().height(4.dp).background(colors.accent))
            Column(Modifier.padding(22.dp)) {
                Text("录音中", color = colors.fg, fontFamily = MetroLight, fontSize = 28.sp)
                Spacer(Modifier.height(8.dp))
                val secs = ticks / 5
                Text(
                    "0:" + secs.toString().padStart(2, '0'),
                    color = colors.accent,
                    fontFamily = MetroRegular,
                    fontSize = 20.sp,
                )
                Spacer(Modifier.height(18.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    MetroButton("停止并发送", filled = true) { finish(false) }
                    MetroButton("取消", filled = false) { finish(true) }
                }
            }
        }
    }
}

@Composable
private fun SendButton(enabled: Boolean, onClick: () -> Unit) {
    val colors = MetroTheme.colors
    val press = remember { MutableInteractionSource() }
    val background by animateColorAsState(
        if (enabled) colors.accent else colors.fg.copy(alpha = 0.08f),
        tween(110),
        label = "send-bg"
    )
    val ink = if (enabled) onAccent() else colors.dim

    Box(
        Modifier
            .size(48.dp)
            .metroPress(press)
            .background(background)
            .clickable(
                enabled = enabled,
                interactionSource = press,
                indication = null,
                onClick = onClick
            ),
        contentAlignment = Alignment.Center
    ) {
        SendArrow(ink, Modifier.size(22.dp))
    }
}

@Composable
private fun incomingBubble(): Color {
    val colors = MetroTheme.colors
    return if (colors.bg.luminance() < 0.5f) Color(0xFF202020) else Color(0xFFE4E4E4)
}

/** 把消息里的 @某人 标成强调色（仅视觉，不影响发送内容）。 */
@Composable
private fun highlightMentions(text: String): androidx.compose.ui.text.AnnotatedString {
    val accent = MetroTheme.colors.accent
    val builder = androidx.compose.ui.text.AnnotatedString.Builder(text)
    Regex("@[^\\s@]{1,20}").findAll(text).forEach { m ->
        builder.addStyle(
            androidx.compose.ui.text.SpanStyle(color = accent, fontWeight = androidx.compose.ui.text.font.FontWeight.Medium),
            m.range.first,
            m.range.last + 1
        )
    }
    return builder.toAnnotatedString()
}
