package com.mango.chat

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroBottomInset
import com.metrocompose.MetroLight
import com.metrocompose.MetroPage
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme

/**
 * One search over everything: people, groups, and the words inside messages.
 */
@Composable
fun SearchScreen(
    store: ChatStore,
    onBack: () -> Unit,
    onOpenChat: (String) -> Unit,
    onOpenProfile: (String) -> Unit,
) {
    val colors = MetroTheme.colors
    var query by remember { mutableStateOf("") }
    val hits = remember(query, store.chats.size, store.contacts.size) { store.search(query) }
    val people = hits.filter { it.kind == HitKind.Person }
    val groups = hits.filter { it.kind == HitKind.Group }
    val messages = hits.filter { it.kind == HitKind.Message }

    SubPage("搜索", "搜索", onBack) {
        MetroField(
            value = query,
            onValueChange = { query = it },
            placeholder = "联系人、群聊、消息",
            modifier = Modifier.padding(horizontal = 24.dp, vertical = 4.dp)
        )
        Spacer(Modifier.height(6.dp))

        when {
            query.isBlank() -> {
                Hint(
                    "输入人名、群名或消息里的词。",
                    Modifier.padding(horizontal = 24.dp, vertical = 20.dp)
                )
            }
            hits.isEmpty() -> {
                Hint(
                    "没有找到“$query”。",
                    Modifier.padding(horizontal = 24.dp, vertical = 20.dp)
                )
            }
            else -> {
                LazyColumn(Modifier.weight(1f)) {
                    if (people.isNotEmpty()) {
                        item { SearchHeader("联系人", people.size) }
                        items(people, key = { "p-${it.contactId}" }) { hit ->
                            val contact = store.contact(hit.contactId ?: "")
                            Row(
                                Modifier
                                    .fillMaxWidth()
                                    .clickable { store.openDirect(contact.id, onOpenChat) }
                                    .padding(horizontal = 24.dp, vertical = 8.dp),
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Avatar(contact, 38.dp)
                                Spacer(Modifier.width(12.dp))
                                Column(Modifier.weight(1f)) {
                                    Text(
                                        contact.name,
                                        color = colors.fg,
                                        fontFamily = MetroRegular,
                                        fontSize = 19.sp
                                    )
                                    Text(
                                        contact.status,
                                        color = if (contact.online) colors.accent else colors.subtle,
                                        fontFamily = MetroRegular,
                                        fontSize = 12.sp
                                    )
                                }
                                Text(
                                    "资料",
                                    color = colors.subtle,
                                    fontFamily = MetroRegular,
                                    fontSize = 12.sp,
                                    modifier = Modifier.clickable { onOpenProfile(contact.id) }
                                )
                            }
                        }
                    }
                    if (groups.isNotEmpty()) {
                        item { SearchHeader("群聊", groups.size) }
                        items(groups, key = { "g-${it.chatId}" }) { hit ->
                            val chat = store.chat(hit.chatId ?: "") ?: return@items
                            Row(
                                Modifier
                                    .fillMaxWidth()
                                    .clickable { onOpenChat(chat.id) }
                                    .padding(horizontal = 24.dp, vertical = 8.dp),
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                ChatAvatar(chat, 38.dp)
                                Spacer(Modifier.width(12.dp))
                                Column(Modifier.weight(1f)) {
                                    Text(
                                        chat.title,
                                        color = colors.fg,
                                        fontFamily = MetroRegular,
                                        fontSize = 19.sp,
                                        maxLines = 1,
                                        overflow = TextOverflow.Ellipsis
                                    )
                                    Text(
                                        "${chat.memberIds.size + 1} 人",
                                        color = colors.subtle,
                                        fontFamily = MetroRegular,
                                        fontSize = 12.sp
                                    )
                                }
                                Text("›", color = colors.subtle, fontFamily = MetroRegular, fontSize = 20.sp)
                            }
                        }
                    }
                    if (messages.isNotEmpty()) {
                        item { SearchHeader("消息", messages.size) }
                        items(messages, key = { "m-${it.chatId}-${it.messageId}" }) { hit ->
                            Row(
                                Modifier
                                    .fillMaxWidth()
                                    .clickable { hit.chatId?.let(onOpenChat) }
                                    .padding(horizontal = 24.dp, vertical = 8.dp)
                            ) {
                                Column(Modifier.weight(1f)) {
                                    Text(
                                        hit.title,
                                        color = colors.fg,
                                        fontFamily = MetroRegular,
                                        fontSize = 16.sp,
                                        maxLines = 2,
                                        overflow = TextOverflow.Ellipsis
                                    )
                                    Text(
                                        hit.subtitle,
                                        color = colors.dim,
                                        fontFamily = MetroRegular,
                                        fontSize = 12.sp
                                    )
                                }
                            }
                        }
                    }
                    item { MetroBottomInset(extra = 12.dp) }
                }
            }
        }
    }
}

@Composable
private fun SearchHeader(label: String, count: Int) {
    val colors = MetroTheme.colors
    Row(
        Modifier.fillMaxWidth().padding(start = 24.dp, end = 24.dp, top = 18.dp, bottom = 6.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(
            label,
            color = colors.subtle,
            fontFamily = MetroSemilight,
            fontSize = 21.sp
        )
        Spacer(Modifier.width(8.dp))
        Text(
            "$count",
            color = colors.dim,
            fontFamily = MetroRegular,
            fontSize = 12.sp
        )
    }
}
