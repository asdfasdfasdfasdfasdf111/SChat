package com.mango.chat.feature.feed

import com.mango.chat.store.ChatStore

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroBottomInset
import com.metrocompose.MetroButton
import com.metrocompose.MetroIcon
import com.metrocompose.MetroLineIcon
import com.metrocompose.MetroPage
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import com.mango.chat.ui.Avatar
import com.mango.chat.ui.AvatarImage
import com.mango.chat.ui.Hairline
import com.mango.chat.ui.SubPage

/** One moment and its comments. */
@Composable
fun PostScreen(
    store: ChatStore,
    postId: Long,
    onBack: () -> Unit,
    onOpenProfile: (String) -> Unit,
) {
    val colors = MetroTheme.colors
    val post = store.posts.firstOrNull { it.id == postId } ?: return
    val author = store.contact(post.authorId)
    var draft by remember { mutableStateOf("") }

    SubPage(
        overline = "动态",
        title = "详情",
        onBack = onBack,
        modifier = Modifier.imePadding()
    ) {
        Hairline()
        LazyColumn(Modifier.weight(1f)) {
            item {
                Column(Modifier.padding(horizontal = 24.dp, vertical = 16.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Avatar(author, 42.dp, fontSize = 14.sp)
                        Spacer(Modifier.width(12.dp))
                        Column(Modifier.weight(1f)) {
                            Text(
                                if (post.authorId == "me") "我" else author.name,
                                color = colors.fg,
                                fontFamily = MetroRegular,
                                fontSize = 19.sp
                            )
                            Text(
                                post.time,
                                color = colors.dim,
                                fontFamily = MetroRegular,
                                fontSize = 12.sp
                            )
                        }
                    }
                    Spacer(Modifier.height(12.dp))
                    Text(
                        post.text,
                        color = colors.fg,
                        fontFamily = MetroRegular,
                        fontSize = 17.sp,
                        lineHeight = 24.sp
                    )
                    if (post.imagePath.isNotBlank()) {
                        AvatarImage(post.imagePath, "", colors.subtle, 280.dp, Modifier, 12.sp)
                    } else if (post.tint != null) {
                        Spacer(Modifier.height(12.dp))
                        Box(Modifier.fillMaxWidth().height(180.dp).background(post.tint))
                    }
                    Spacer(Modifier.height(12.dp))
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(
                            Modifier
                                .size(28.dp)
                                .clickable { store.toggleLike(post.id) },
                            contentAlignment = Alignment.Center
                        ) {
                            MetroLineIcon(
                                icon = if (post.liked) MetroIcon.StarFilled else MetroIcon.Star,
                                color = if (post.liked) colors.accent else colors.subtle,
                                modifier = Modifier.size(18.dp)
                            )
                        }
                        Spacer(Modifier.width(6.dp))
                        Text(
                            "赞",
                            color = if (post.liked) colors.accent else colors.subtle,
                            fontFamily = MetroRegular,
                            fontSize = 13.sp,
                            modifier = Modifier.padding(end = 14.dp)
                        )
                        Text(
                            "${post.likes}",
                            color = colors.subtle,
                            fontFamily = MetroRegular,
                            fontSize = 13.sp
                        )
                        Spacer(Modifier.weight(1f))
                        Text(
                            "${post.comments.size} 条评论",
                            color = colors.subtle,
                            fontFamily = MetroRegular,
                            fontSize = 13.sp
                        )
                    }
                }
                Hairline()
                Text(
                    "评论",
                    color = colors.subtle,
                    fontFamily = MetroSemilight,
                    fontSize = 21.sp,
                    modifier = Modifier.padding(start = 24.dp, top = 14.dp, bottom = 4.dp)
                )
            }
            items(post.comments) { comment ->
                Row(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 8.dp)) {
                    Avatar(store.contact(comment.authorId), 32.dp, fontSize = 10.sp)
                    Spacer(Modifier.width(10.dp))
                    Column(Modifier.weight(1f)) {
                        Text(
                            if (comment.authorId == "me") "我" else store.contact(comment.authorId).name,
                            color = store.contact(comment.authorId).color,
                            fontFamily = MetroRegular,
                            fontSize = 12.sp
                        )
                        Text(
                            comment.text,
                            color = colors.fg,
                            fontFamily = MetroRegular,
                            fontSize = 16.sp,
                            lineHeight = 21.sp
                        )
                    }
                }
            }
            item { MetroBottomInset(extra = 8.dp) }
        }

        Hairline()
        Row(
            Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            BasicTextField(
                value = draft,
                onValueChange = { draft = it },
                textStyle = TextStyle(color = colors.fg, fontFamily = MetroRegular, fontSize = 17.sp),
                cursorBrush = SolidColor(colors.accent),
                maxLines = 3,
                modifier = Modifier
                    .weight(1f)
                    .heightIn(min = 44.dp)
                    .background(colors.fg.copy(alpha = 0.06f))
                    .padding(horizontal = 12.dp, vertical = 11.dp),
                decorationBox = { inner ->
                    Box {
                        if (draft.isEmpty()) {
                            Text("写评论", color = colors.dim, fontFamily = MetroRegular, fontSize = 17.sp)
                        }
                        inner()
                    }
                }
            )
            Spacer(Modifier.width(10.dp))
            MetroButton("发送", filled = true) {
                store.addComment(post.id, draft)
                draft = ""
            }
        }
    }
}
