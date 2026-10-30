package com.mango.chat.feature.chats

import com.mango.chat.store.ChatStore
import com.mango.chat.UiSpec

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.border
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.activity.result.PickVisualMediaRequest
import androidx.compose.ui.unit.sp
import androidx.compose.ui.text.style.TextAlign
import com.metrocompose.AppBar
import com.metrocompose.AppBarButton
import com.metrocompose.MetroBottomInset
import com.metrocompose.MetroButton
import com.metrocompose.MetroContextMenu
import com.metrocompose.MetroIcon
import com.metrocompose.MetroLight
import com.metrocompose.MetroPivot
import com.metrocompose.MetroLineIcon
import com.metrocompose.MetroPanorama
import com.metrocompose.MetroPanoramaSection
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroSwap
import com.mango.chat.core.Chat
import com.mango.chat.core.Post
import com.metrocompose.MetroTextBox
import com.metrocompose.MetroTheme
import com.metrocompose.metroContinuum
import com.metrocompose.metroTilt
import kotlinx.coroutines.launch
import java.io.File
import kotlinx.coroutines.delay
import com.mango.chat.feature.forum.ForumScreen
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.ui.Avatar
import com.mango.chat.ui.AvatarCropDialog
import com.mango.chat.ui.AvatarImage
import com.mango.chat.ui.Hairline
import com.mango.chat.ui.Hint
import com.mango.chat.ui.InputDialog
import com.mango.chat.ui.PersonTile
import com.mango.chat.ui.UnreadBadge
import com.mango.chat.ui.metroPress
import com.mango.chat.ui.onAccent
import com.mango.chat.ui.ChatAvatar

/**
 * The Start screen, as a panorama: recent conversations, pinned conversations as live tiles, the
 * people you talk to, and the feed. The sections are values so the panorama can be circular and
 * lazy, and the next section's header always leans in.
 */
@Composable
fun ChatsScreen(
    store: ChatStore,
    continuum: Boolean,
    onOpen: (String) -> Unit,
    onNewChat: () -> Unit,
    onSearch: () -> Unit,
    onSettings: () -> Unit,
    onMe: () -> Unit,
    meGlyph: String,
    onRequests: () -> Unit,
    onPost: (Long) -> Unit,
) {
    val colors = MetroTheme.colors
    // 论坛页是否展开（App 内原生页面，不走浏览器）
    var forumOpen by remember { mutableStateOf(false) }
    Column(Modifier.fillMaxSize().background(colors.bg)) {
        Text(
            "SChat",
            color = colors.fg,
            fontFamily = MetroSemilight,
            fontSize = 13.sp,
            letterSpacing = 2.sp,
            modifier = Modifier.padding(start = 24.dp, top = 52.dp)
        )
        // 分类页的标题来自 ui/screens.json —— 和 Windows Phone 版读的是同一份清单，
        // 两边页面完全一样，不再有「只有 Android 有」的分页。
        // 注：试过给 MetroPivot 传一个「页数无限」的 PagerState 来实现循环滑动，
        // 但它的标题栏是按自己内部的 PagerState 算偏移的，传外部 state 会让整条
        // 标题栏画不出来（只剩内容）。所以这里仍用组件默认行为，循环改由标题栏手势实现。
        // 循环 Pivot：把标题列表**复制多份**填进去，页码按 % 真实页数 映射回同一页内容。
        // 两份只够滑一圈，滑到「我」之后再动一点就又回到「我」，手感上像卡住；
        // 这里放四份，前后余量足够，怎么滑都不会立刻撞到边。
        val pivotTitles = UiSpec.pivots.map { it.title }
        val pivotCount = pivotTitles.size.coerceAtLeast(1)
        val loopTitles = List(4) { pivotTitles }.flatten()
        if (forumOpen) {
            ForumScreen(onBack = { forumOpen = false })
            return@Column
        }

        MetroPivot(
            titles = loopTitles,
            modifier = Modifier.weight(1f)
        ) { page ->
            when (page % pivotCount) {
                0 -> RecentSection(store, continuum, onOpen)
                1 -> PublicChannel(store) { forumOpen = true }
                2 -> PeopleSection(store, onOpen, onNewChat, onRequests)
                3 -> FeedSection(store, onPost)
                else -> MeSection(store, onMe)
            }
        }
        Hairline()
        AppBar {
            AppBarButton("+", "新消息", onClick = onNewChat)
            AppBarButton("⌕", "搜索", onClick = onSearch)
            AppBarButton("⚙", "设置", onClick = onSettings)
            AppBarButton(meGlyph, "我", onClick = onMe)
        }
    }

    // The other side is alive: a message arrives now and then, and the banner says so.
    LaunchedEffect(store) {
        while (true) {
            delay(42_000)
        }
    }
}

/** 公共频道：论坛的热门帖子，一列排下来，不做任何分类。 */
@Composable
private fun PublicChannel(store: ChatStore, onOpenForum: () -> Unit) {
    val colors = MetroTheme.colors
    val context = LocalContext.current
    LaunchedEffect(Unit) { store.refreshHot() }

    if (store.hotPosts.isEmpty()) {
        Box(Modifier.fillMaxWidth().fillMaxHeight(), contentAlignment = Alignment.Center) {
            Text(
                "还没有热门帖子",
                color = colors.dim,
                fontFamily = MetroRegular,
                fontSize = 15.sp
            )
        }
        return
    }

    LazyColumn(Modifier.fillMaxWidth().fillMaxHeight()) {
        items(store.hotPosts, key = { "hot-${it.id}" }) { p ->
            Column(
                Modifier
                    .fillMaxWidth()
                    // 以前这里是 ACTION_VIEW 甩到系统浏览器，等于没有客户端。
                    // 现在开 App 自己的论坛页（原生 WP 风格，内容与网页一致）。
                    .clickable { onOpenForum() }
                    .padding(horizontal = 24.dp, vertical = 13.dp)
            ) {
                Text(
                    p.title,
                    color = colors.fg,
                    fontFamily = MetroRegular,
                    fontSize = 19.sp,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis
                )
                Spacer(Modifier.height(5.dp))
                Text(
                    buildString {
                        append(p.author.ifBlank { "匿名" })
                        append("   ·   ★ ").append(p.votes)
                        append("   ·   ").append(p.comments).append(" 条评论")
                    },
                    color = colors.subtle,
                    fontFamily = MetroRegular,
                    fontSize = 12.sp,
                    maxLines = 1
                )
            }
            Hairline()
        }
        item { MetroBottomInset(extra = 8.dp) }
    }
}

@Composable
private fun MeSection(store: ChatStore, onMe: () -> Unit) {
    val colors = MetroTheme.colors

    Column(Modifier.fillMaxWidth().fillMaxHeight().padding(24.dp)) {
        Text(
            store.myName.ifBlank { "我" },
            color = colors.fg,
            fontFamily = MetroLight,
            fontSize = 40.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
        )
        Spacer(Modifier.height(4.dp))
        Text(
            if (store.myUid > 0) "#${store.myUid}" else "",
            color = colors.subtle,
            fontFamily = MetroRegular,
            fontSize = 13.sp
        )
        Spacer(Modifier.height(24.dp))
        MetroButton("个人资料", filled = true, onClick = onMe)
    }
}

@Composable
private fun RecentSection(
    store: ChatStore,
    continuum: Boolean,
    onOpen: (String) -> Unit,
) {
    val colors = MetroTheme.colors
    val scope = rememberCoroutineScope()
    val unread = store.chats.sumOf { it.unread }
    // 置顶的排前面。sortedByDescending 是稳定排序，同一个桶里仍按 store 原本的顺序
    // （服务端按最后消息时间给的顺序），所以置顶之间也不会互相跳。
    val ordered = store.chats.sortedByDescending { if (it.pinned) 1 else 0 }
    // 首屏还没拿到服务端数据时，不要显示「全部已读 / 0 个会话」——
    // 那看起来像「你没有任何会话」，而其实只是 boot 还没回来（这台主机一次要一秒多）。
    // 首次登录尤其明显：登录成功后立刻是一片空白加「0 个会话」。
    val loading = !store.remote && ordered.isEmpty()
    Column(Modifier.fillMaxWidth().fillMaxHeight()) {
        Row(
            Modifier
                .fillMaxWidth()
                .padding(start = 24.dp, end = 24.dp, bottom = 6.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                when {
                    loading -> "正在加载…"
                    unread > 0 -> "$unread 条未读"
                    else -> "全部已读"
                },
                color = if (unread > 0 && !loading) colors.accent else colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 13.sp
            )
            Spacer(Modifier.weight(1f))
            if (!loading) {
                Text(
                    "${store.chats.size} 个会话",
                    color = colors.dim,
                    fontFamily = MetroRegular,
                    fontSize = 13.sp
                )
            }
        }

        if (loading) {
            // 骨架行：形状和真实会话行一致（44dp 方块 + 两行文字位），
            // 数据回来时直接原地替换，不会有布局跳动。
            LazyColumn(Modifier.fillMaxWidth().weight(1f)) {
                items(5) { SkeletonRow() }
            }
            return@Column
        }

        if (store.chats.isEmpty() && store.loadError != null) {
            LoadFailed(store.loadError!!) { scope.launch { store.reload() } }
            return@Column
        }

        LazyColumn(Modifier.fillMaxWidth().weight(1f)) {
            items(ordered, key = { it.id }) { chat ->
                // A new message lifts its conversation to the top; the rows slide into place
                // instead of jumping, the way the phone's list settled.
                Box(Modifier.animateItem()) {
                    ConversationRow(store, chat, continuum) { onOpen(chat.id) }
                }
            }
            item { MetroBottomInset(extra = 8.dp) }
        }
    }
}

/** 骨架行：只是一个占位形状，让用户知道「在加载」而不是「没有」。 */
@Composable
private fun SkeletonRow() {
    val colors = MetroTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .height(68.dp)
            .padding(horizontal = 24.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Box(Modifier.size(44.dp).background(colors.subtle.copy(alpha = 0.18f)))
        Spacer(Modifier.width(13.dp))
        Column(Modifier.weight(1f)) {
            Box(Modifier.fillMaxWidth(0.45f).height(15.dp).background(colors.subtle.copy(alpha = 0.18f)))
            Spacer(Modifier.height(7.dp))
            Box(Modifier.fillMaxWidth(0.7f).height(11.dp).background(colors.subtle.copy(alpha = 0.10f)))
        }
    }
}

/** 列表级错误态：和聊天页同一个语气（载入失败 + 原因 + 重试）。 */
@Composable
private fun LoadFailed(error: String, onRetry: () -> Unit) {
    val colors = MetroTheme.colors
    Box(Modifier.fillMaxWidth().fillMaxHeight(), contentAlignment = Alignment.Center) {
        Column(horizontalAlignment = Alignment.CenterHorizontally) {
            Text("载入失败", color = colors.subtle, fontFamily = MetroSemilight, fontSize = 23.sp)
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

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun ConversationRow(
    store: ChatStore,
    chat: Chat,
    continuum: Boolean,
    onOpen: () -> Unit,
) {
    val colors = MetroTheme.colors
    var menu by remember { mutableStateOf(false) }
    val press = remember { MutableInteractionSource() }
    val items = remember(chat.pinned, chat.muted) {
        listOf(
            if (chat.pinned) "取消置顶" else "置顶",
            "标为已读",
            if (chat.muted) "取消静音" else "静音",
            "删除",
        )
    }

    MetroContextMenu(
        expanded = menu,
        items = items,
        onSelect = { index ->
            menu = false
            when (index) {
                0 -> store.togglePin(chat.id)
                1 -> store.markRead(chat.id)
                2 -> store.toggleMute(chat.id)
                3 -> store.deleteChat(chat.id)
            }
        },
        onDismiss = { menu = false },
        disabledItems = if (chat.unread == 0) setOf(1) else emptySet(),
        modifier = Modifier.fillMaxWidth()
    ) {
        Row(
            Modifier
                .fillMaxWidth()
                .metroPress(press)
                .combinedClickable(
                    interactionSource = press,
                    indication = null,
                    onClick = onOpen,
                    onLongClick = { menu = true }
                )
                .padding(horizontal = 24.dp, vertical = 9.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            ChatAvatar(chat, 46.dp)
            Spacer(Modifier.width(13.dp))
            Column(Modifier.weight(1f)) {
                Text(
                    chat.title,
                    color = colors.fg,
                    fontFamily = MetroRegular,
                    fontSize = 23.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = if (continuum) {
                        Modifier.metroContinuum("chat-name-${chat.id}")
                    } else {
                        Modifier
                    }
                )
                // The preview turns over rather than sliding: WP8 replaces the words in place.
                MetroSwap(target = chat.preview) { preview ->
                    Text(
                        preview,
                        color = if (chat.muted) colors.dim else colors.subtle,
                        fontFamily = MetroRegular,
                        fontSize = 14.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                }
            }
            Spacer(Modifier.width(10.dp))
            Column(horizontalAlignment = Alignment.End) {
                Text(
                    chat.time,
                    color = colors.dim,
                    fontFamily = MetroRegular,
                    fontSize = 12.sp
                )
                if (chat.unread > 0) {
                    Spacer(Modifier.height(5.dp))
                    UnreadBadge(chat.unread, chat.muted)
                } else if (chat.isGroup) {
                    Spacer(Modifier.height(4.dp))
                    Text(
                        "${chat.memberIds.size + 1} 人",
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
private fun PeopleSection(
    store: ChatStore,
    onOpen: (String) -> Unit,
    onNewChat: () -> Unit,
    onRequests: () -> Unit,
) {
    val colors = MetroTheme.colors
    // 首屏不等联系人目录（省一个往返），进这页才拉
    LaunchedEffect(Unit) { store.ensureContacts() }
    val online = store.contacts.filter { it.online }
    Column(
        Modifier
            .fillMaxWidth()
            .fillMaxHeight()
            .verticalScroll(rememberScrollState())
            .padding(start = 24.dp, end = 8.dp)
    ) {
        if (store.requests.isNotEmpty()) {
            Row(
                Modifier
                    .fillMaxWidth()
                    .clickable(onClick = onRequests)
                    .padding(vertical = 6.dp, horizontal = 2.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Box(
                    Modifier.size(38.dp).background(colors.accent),
                    contentAlignment = Alignment.Center
                ) {
                    Text("+", color = onAccent(), fontFamily = MetroLight, fontSize = 24.sp)
                }
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text("好友申请", color = colors.fg, fontFamily = MetroRegular, fontSize = 19.sp)
                    Text(
                        "${store.requests.size} 条待处理",
                        color = colors.accent,
                        fontFamily = MetroRegular,
                        fontSize = 12.sp
                    )
                }
                Text("›", color = colors.subtle, fontFamily = MetroRegular, fontSize = 22.sp)
            }
            Spacer(Modifier.height(16.dp))
        }

        if (online.isNotEmpty()) {
            Text(
                "在线",
                color = colors.subtle,
                fontFamily = MetroSemilight,
                fontSize = 12.sp,
                letterSpacing = 2.sp
            )
            Spacer(Modifier.height(10.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                online.take(3).forEach { contact ->
                    PersonTile(contact, 88.dp) { store.openDirect(contact.id, onOpen) }
                }
            }
            Spacer(Modifier.height(22.dp))
        }
        // 好友和「站内其他用户」分开列：前者是真正互加过的，后者只是站内有这个人，
        // 点开可以发好友申请。以前不区分，用户会以为「全站所有人都是我好友」。
        val friendList = store.contacts.filter { it.isFriend }
        val otherList = store.contacts.filter { !it.isFriend }

        if (friendList.isNotEmpty()) {
            Text(
                "好友 · ${friendList.size}",
                color = colors.subtle,
                fontFamily = MetroSemilight,
                fontSize = 12.sp,
                letterSpacing = 2.sp
            )
            Spacer(Modifier.height(10.dp))
            friendList.chunked(3).forEach { row ->
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    row.forEach { contact ->
                        PersonTile(contact, 88.dp) { store.openDirect(contact.id, onOpen) }
                    }
                    repeat(3 - row.size) { Spacer(Modifier.width(88.dp)) }
                }
                Spacer(Modifier.height(12.dp))
            }
            Spacer(Modifier.height(10.dp))
        }

        if (otherList.isNotEmpty()) {
            Text(
                "聊过但还没加好友 · ${otherList.size}",
                color = colors.subtle,
                fontFamily = MetroSemilight,
                fontSize = 12.sp,
                letterSpacing = 2.sp
            )
            Spacer(Modifier.height(10.dp))
            otherList.chunked(3).forEach { row ->
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    row.forEach { contact ->
                        PersonTile(contact, 88.dp) { store.openDirect(contact.id, onOpen) }
                    }
                    repeat(3 - row.size) { Spacer(Modifier.width(88.dp)) }
                }
                Spacer(Modifier.height(12.dp))
            }
        }

        if (friendList.isEmpty() && otherList.isEmpty()) {
            Hint("还没有联系人。点下面的「新消息」搜索用户，发好友申请。", Modifier.padding(vertical = 8.dp))
        }

        Spacer(Modifier.height(6.dp))
        MetroButton("新消息", filled = true, onClick = onNewChat)
        Spacer(Modifier.height(4.dp))
        Hint("点探进来的标题也能进入——下一段永远是一种走法。")
        MetroBottomInset(extra = 8.dp)
    }
}

/** 发动态：文字 + 可选配图（相册选完先上传，拿到服务端路径再发）。 */
@Composable
private fun PostComposer(
    onDismiss: () -> Unit,
    onPublish: (String, String) -> Unit,
) {
    val colors = MetroTheme.colors
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var text by remember { mutableStateOf("") }
    var localPath by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var cropSource by remember { mutableStateOf<android.graphics.Bitmap?>(null) }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri ->
        // 选完先进裁剪（和换头像一样），裁好再落盘
        if (uri != null) cropSource = decodeImage(context, uri)
    }
    cropSource?.let { bmp ->
        AvatarCropDialog(
            source = bmp,
            onCancel = { cropSource = null },
            onReady = { picked ->
                localPath = saveCropped(context, picked).orEmpty()
                cropSource = null
            },
        )
    }
    Dialog(onDismissRequest = { if (!busy) onDismiss() }) {
        Column(
            Modifier
                .fillMaxWidth()
                .background(colors.bg)
                .border(1.dp, colors.fg.copy(alpha = 0.22f))
        ) {
            Box(Modifier.fillMaxWidth().height(4.dp).background(colors.accent))
            Column(Modifier.padding(20.dp)) {
                Text("发条动态", color = colors.fg, fontFamily = MetroLight, fontSize = 26.sp)
                Spacer(Modifier.height(12.dp))
                MetroTextBox(
                    value = text,
                    onValueChange = { text = it },
                    placeholder = "说点什么…",
                    modifier = Modifier.fillMaxWidth()
                )
                if (localPath.isNotBlank()) {
                    Spacer(Modifier.height(12.dp))
                    AvatarImage(localPath, "", colors.subtle, 140.dp)
                }
                Spacer(Modifier.height(16.dp))
                Row(verticalAlignment = Alignment.CenterVertically) {
                    MetroButton("配图", filled = false) {
                        picker.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly))
                    }
                    Spacer(Modifier.weight(1f))
                    MetroButton(if (busy) "发布中…" else "发布", filled = true) {
                        if (!busy && (text.isNotBlank() || localPath.isNotBlank())) {
                            busy = true
                            scope.launch {
                                val uploaded = if (localPath.isNotBlank()) {
                                    ChatApi.upload(File(localPath), "post.jpg").first.orEmpty()
                                } else ""
                                onPublish(text, uploaded)
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun FeedSection(store: ChatStore, onPost: (Long) -> Unit) {
    val colors = MetroTheme.colors
    var composing by remember { mutableStateOf(false) }
    // 进这一页就从服务端拉一次（动态在服务端，没有本地演示数据了）
    LaunchedEffect(Unit) { store.refreshPosts() }
    Column(Modifier.fillMaxWidth().fillMaxHeight()) {
        // 「发条动态」必须固定在顶部：挂在列表末尾的话，动态一多就永远划不到。
        Row(
            Modifier
                .fillMaxWidth()
                .padding(start = 24.dp, end = 24.dp, bottom = 6.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                "朋友的动态",
                color = colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 13.sp
            )
            Spacer(Modifier.weight(1f))
            MetroButton("发条动态", filled = true) { composing = true }
        }
        LazyColumn(Modifier.fillMaxWidth().weight(1f)) {
            if (store.posts.isEmpty()) {
                item {
                    Text(
                        "还没有动态。\n点上面的「发条动态」，发一条试试。",
                        color = colors.dim,
                        fontFamily = MetroRegular,
                        fontSize = 15.sp,
                        lineHeight = 22.sp,
                        modifier = Modifier.padding(horizontal = 24.dp, vertical = 28.dp)
                    )
                }
            }
            items(store.posts, key = { it.id }) { post ->
                PostCard(store, post) { onPost(post.id) }
            }
            item { MetroBottomInset(extra = 8.dp) }
        }
    }

    if (composing) {
        PostComposer(
            onDismiss = { composing = false },
            onPublish = { text, path -> store.addPost(text, path) { composing = false } },
        )
    }

    InputDialog(
        visible = false,
        title = "发条动态",
        placeholder = "在想什么？",
        confirm = "发布",
        onConfirm = { text ->
            composing = false
            store.addPost(text)
        },
        onDismiss = { composing = false }
    )
}

@Composable
fun PostCard(store: ChatStore, post: Post, onOpen: () -> Unit) {
    val colors = MetroTheme.colors
    val author = store.contact(post.authorId)
    Column(
        Modifier
            .fillMaxWidth()
            .clickable(onClick = onOpen)
            .padding(horizontal = 24.dp, vertical = 12.dp)
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Avatar(author, 34.dp, fontSize = 11.sp)
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f)) {
                Text(
                    if (post.authorId == "me") "我" else author.name,
                    color = colors.fg,
                    fontFamily = MetroRegular,
                    fontSize = 17.sp
                )
                Text(
                    post.time,
                    color = colors.dim,
                    fontFamily = MetroRegular,
                    fontSize = 11.sp
                )
            }
        }
        Spacer(Modifier.height(8.dp))
        Text(
            post.text,
            color = colors.fg,
            fontFamily = MetroRegular,
            fontSize = 15.sp,
            lineHeight = 21.sp
        )
        if (post.imagePath.isNotBlank()) {
            Spacer(Modifier.height(8.dp))
            AvatarImage(post.imagePath, "", colors.subtle, 200.dp, Modifier, 12.sp)
        } else if (post.tint != null) {
            Spacer(Modifier.height(9.dp))
            Box(Modifier.fillMaxWidth().height(112.dp).background(post.tint))
        }
        Spacer(Modifier.height(9.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(
                Modifier
                    .size(26.dp)
                    .clickable { store.toggleLike(post.id) },
                contentAlignment = Alignment.Center
            ) {
                MetroLineIcon(
                    icon = if (post.liked) MetroIcon.StarFilled else MetroIcon.Star,
                    color = if (post.liked) colors.accent else colors.subtle,
                    modifier = Modifier.size(18.dp)
                )
            }
            Spacer(Modifier.width(4.dp))
            Text("${post.likes}", color = colors.subtle, fontFamily = MetroRegular, fontSize = 12.sp)
            Spacer(Modifier.width(18.dp))
            Text("评论", color = colors.subtle, fontFamily = MetroRegular, fontSize = 12.sp)
            Spacer(Modifier.width(5.dp))
            Text("${post.comments.size}", color = colors.subtle, fontFamily = MetroRegular, fontSize = 12.sp)
        }
        Spacer(Modifier.height(6.dp))
        Hairline(colors.fg.copy(alpha = 0.08f))
    }
}

/** 选来的图先解码成 Bitmap，交给 AvatarCropDialog 裁。 */
private fun decodeImage(context: android.content.Context, uri: android.net.Uri): android.graphics.Bitmap? =
    runCatching {
        context.contentResolver.openInputStream(uri)?.use { android.graphics.BitmapFactory.decodeStream(it) }
    }.getOrNull()

/** 裁剪结果落成 jpg，供上传用。 */
private fun saveCropped(context: android.content.Context, bmp: android.graphics.Bitmap): String? =
    runCatching {
        val f = File(context.cacheDir, "post_${System.currentTimeMillis()}.jpg")
        f.outputStream().use { bmp.compress(android.graphics.Bitmap.CompressFormat.JPEG, 90, it) }
        f.absolutePath
    }.getOrNull()
