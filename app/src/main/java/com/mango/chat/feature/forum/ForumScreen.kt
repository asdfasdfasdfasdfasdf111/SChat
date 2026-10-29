package com.mango.chat.feature.forum

import androidx.compose.foundation.background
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
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.ui.ActionTile
import com.mango.chat.ui.BackArrow
import com.mango.chat.ui.Hairline
import com.mango.chat.ui.Hint
import com.mango.chat.ui.MetroField
import com.mango.chat.ui.SectionLabel
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import kotlinx.coroutines.launch
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * 官方论坛（H+ 论坛）的原生页面。
 *
 * 以前「公共频道」点一条帖子就 `startActivity(ACTION_VIEW)` 甩到系统浏览器，等于没做客户端。
 * 这里直接调论坛自己的 REST API（backend/api.php），用 WP 风格的列表/详情把它重画一遍：
 * 帖子列表（可刷新、可切换 热门/最新）、帖子正文、评论、发帖。
 */
private val fmt = SimpleDateFormat("MM-dd HH:mm", Locale.CHINA)

private fun whenText(ts: Long): String =
    if (ts <= 0) "" else fmt.format(Date(ts * 1000L))

@Composable
fun ForumScreen(onBack: () -> Unit) {
    val colors = MetroTheme.colors
    val scope = rememberCoroutineScope()

    var sort by remember { mutableStateOf("hot") }
    var posts by remember { mutableStateOf<List<ChatApi.ForumPost>>(emptyList()) }
    var loading by remember { mutableStateOf(true) }
    var error by remember { mutableStateOf("") }

    // 详情页状态
    var openPost by remember { mutableStateOf<ChatApi.ForumPost?>(null) }
    var comments by remember { mutableStateOf<List<ChatApi.ForumComment>>(emptyList()) }
    // 发帖状态
    var composing by remember { mutableStateOf(false) }
    var draftTitle by remember { mutableStateOf("") }
    var draftBody by remember { mutableStateOf("") }
    var postMsg by remember { mutableStateOf("") }

    suspend fun reload() {
        loading = true
        error = ""
        val list = ChatApi.forumPosts(sort = sort)
        loading = false
        if (list == null) {
            error = "帖子加载失败，检查网络后点右上角刷新"
        } else {
            posts = list
            error = ""
        }
    }

    LaunchedEffect(sort) { reload() }

    Column(Modifier.fillMaxSize().background(colors.bg).statusBarsPadding()) {
        // ---- 顶栏：返回 / 标题 / 刷新 ----
        Row(
            Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = 8.dp, bottom = 8.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            BackArrow(onBack)
            Spacer(Modifier.width(14.dp))
            Text(
                if (openPost != null) "帖子" else "官方论坛",
                color = colors.fg,
                fontFamily = MetroLight,
                fontSize = 30.sp,
                modifier = Modifier.weight(1f)
            )
            Text(
                "刷新",
                color = colors.accent,
                fontFamily = MetroRegular,
                fontSize = 15.sp,
                modifier = Modifier.clickable {
                    if (openPost != null) {
                        val p = openPost!!
                        scope.launch {
                            ChatApi.forumPost(p.id)?.let { openPost = it }
                            comments = ChatApi.forumComments(p.id) ?: emptyList()
                        }
                    } else {
                        scope.launch { reload() }
                    }
                }
            )
        }
        Hairline()

        if (openPost != null) {
            DetailBody(
                post = openPost!!,
                comments = comments,
                onRefresh = {
                    scope.launch {
                        val p = openPost!!
                        ChatApi.forumPost(p.id)?.let { openPost = it }
                    }
                },
            )
            return@Column
        }

        if (composing) {
            ComposeBody(
                title = draftTitle,
                body = draftBody,
                msg = postMsg,
                onTitle = { draftTitle = it },
                onBody = { draftBody = it },
                onCancel = { composing = false; postMsg = "" },
                onSubmit = {
                    scope.launch {
                        postMsg = "发送中…"
                        val err = ChatApi.forumCreatePost(draftTitle, draftBody)
                        if (err.isEmpty()) {
                            composing = false
                            draftTitle = ""
                            draftBody = ""
                            postMsg = ""
                            reload()
                        } else {
                            postMsg = err
                        }
                    }
                },
            )
            return@Column
        }

        // ---- 排序切换 + 发帖 ----
        Row(
            Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            ActionTile(
                if (sort == "hot") "热门 ✓" else "热门",
                colors.fg.copy(alpha = 0.14f),
                Modifier.weight(1f)
            ) { sort = "hot" }
            ActionTile(
                if (sort == "new") "最新 ✓" else "最新",
                colors.fg.copy(alpha = 0.14f),
                Modifier.weight(1f)
            ) { sort = "new" }
            ActionTile("发帖", colors.accent, Modifier.weight(1f)) { composing = true }
        }

        if (loading && posts.isEmpty()) {
            Hint("加载中…", Modifier.padding(16.dp))
            return@Column
        }
        if (error.isNotEmpty()) {
            Hint(error, Modifier.padding(16.dp))
        }
        if (!loading && posts.isEmpty()) {
            Hint("论坛还没有帖子。", Modifier.padding(16.dp))
        }

        LazyColumn(Modifier.fillMaxSize()) {
            items(posts, key = { "p-${it.id}" }) { p ->
                PostRow(p) {
                    openPost = p
                    scope.launch {
                        ChatApi.forumPost(p.id)?.let { openPost = it }
                        comments = ChatApi.forumComments(p.id) ?: emptyList()
                    }
                }
            }
            item { Spacer(Modifier.height(40.dp)) }
        }
    }
}

@Composable
private fun PostRow(p: ChatApi.ForumPost, onClick: () -> Unit) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .clickable(onClick = onClick)
            .padding(horizontal = 20.dp, vertical = 12.dp)
    ) {
        Text(
            p.title,
            color = colors.fg,
            fontFamily = MetroRegular,
            fontSize = 19.sp,
            maxLines = 2,
            overflow = TextOverflow.Ellipsis
        )
        Spacer(Modifier.height(6.dp))
        Text(
            buildString {
                if (p.boardName.isNotBlank()) append(p.boardName).append(" · ")
                append(p.author.ifBlank { "匿名" })
                append(" · ").append(whenText(p.createdAt))
                if (p.commentCount > 0) append(" · ").append(p.commentCount).append(" 回复")
                if (p.votes > 0) append(" · ").append(p.votes).append(" 赞")
            },
            color = colors.subtle,
            fontFamily = MetroSemilight,
            fontSize = 12.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
        )
    }
    Hairline()
}

@Composable
private fun DetailBody(
    post: ChatApi.ForumPost,
    comments: List<ChatApi.ForumComment>,
    onRefresh: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp)
    ) {
        Spacer(Modifier.height(14.dp))
        Text(post.title, color = colors.fg, fontFamily = MetroLight, fontSize = 26.sp)
        Spacer(Modifier.height(8.dp))
        Text(
            buildString {
                if (post.boardName.isNotBlank()) append(post.boardName).append(" · ")
                append(post.author.ifBlank { "匿名" })
                append(" · ").append(whenText(post.createdAt))
            },
            color = colors.subtle, fontFamily = MetroSemilight, fontSize = 12.sp
        )
        Spacer(Modifier.height(14.dp))
        Text(post.body, color = colors.fg, fontFamily = MetroRegular, fontSize = 16.sp)
        Spacer(Modifier.height(20.dp))
        Hairline()
        SectionLabel("回复 · ${comments.size}")
        if (comments.isEmpty()) {
            Hint("还没有回复。", Modifier.padding(vertical = 8.dp))
        } else {
            comments.forEach { c ->
                Column(Modifier.fillMaxWidth().padding(vertical = 10.dp)) {
                    Text(
                        c.author.ifBlank { "匿名" } + " · " + whenText(c.createdAt),
                        color = colors.subtle, fontFamily = MetroSemilight, fontSize = 12.sp
                    )
                    Spacer(Modifier.height(4.dp))
                    Text(c.body, color = colors.fg, fontFamily = MetroRegular, fontSize = 15.sp)
                }
                Hairline()
            }
        }
        Spacer(Modifier.height(40.dp))
    }
}

@Composable
private fun ComposeBody(
    title: String,
    body: String,
    msg: String,
    onTitle: (String) -> Unit,
    onBody: (String) -> Unit,
    onCancel: () -> Unit,
    onSubmit: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp)
    ) {
        Spacer(Modifier.height(14.dp))
        SectionLabel("标题")
        MetroField(value = title, onValueChange = onTitle, placeholder = "一句话说清")
        Spacer(Modifier.height(14.dp))
        SectionLabel("内容")
        MetroField(value = body, onValueChange = onBody, placeholder = "想说点什么")
        Spacer(Modifier.height(18.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            ActionTile("发布", colors.accent, Modifier.weight(1f), onClick = onSubmit)
            ActionTile("取消", colors.fg.copy(alpha = 0.14f), Modifier.weight(1f), onClick = onCancel)
        }
        if (msg.isNotEmpty()) {
            Spacer(Modifier.height(10.dp))
            Hint(msg)
        }
        Spacer(Modifier.height(40.dp))
    }
}
