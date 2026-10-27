package com.mango.chat.feature.contacts

import com.mango.chat.store.ChatStore

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroButton
import com.metrocompose.MetroListSort
import com.metrocompose.MetroLongList
import com.metrocompose.MetroPage
import com.metrocompose.MetroLight
import com.metrocompose.MetroPivot
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.core.Chat
import com.mango.chat.core.Contact
import com.mango.chat.ui.Avatar
import com.mango.chat.ui.ChatAvatar
import com.mango.chat.ui.MetroField
import com.mango.chat.ui.OnlineDot
import com.mango.chat.ui.SubPage
import com.mango.chat.ui.metroPress
import com.mango.chat.ui.onAccent

/**
 * New message: the people LongListSelector and the groups you are in, behind one pivot, with the
 * search box applying to both.
 */
@Composable
fun NewChatScreen(
    store: ChatStore,
    onBack: () -> Unit,
    onOpen: (String) -> Unit,
    onNewGroup: () -> Unit,
    onRequests: () -> Unit,
) {
    var query by remember { mutableStateOf("") }
    LaunchedEffect(Unit) { store.ensureContacts() }
    val pager = rememberPagerState { 2 }
    val people = remember(query) {
        if (query.isBlank()) store.contacts
        else store.contacts.filter {
            it.name.contains(query, true) || it.status.contains(query, true)
        }
    }
    val groups = remember(query, store.chats.size) {
        store.chats.filter { it.isGroup && (query.isBlank() || it.title.contains(query, true)) }
    }
    val sort = remember { MetroListSort.alphabetical<Contact>("name") { it.name } }
    // 服务端搜人：用户名片段或号码都行，只在「用过 App 的人」里找
    var found by remember { mutableStateOf<List<ChatApi.Found>>(emptyList()) }
    var busy by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    LaunchedEffect(query) {
        if (query.isBlank()) {
            found = emptyList()
            return@LaunchedEffect
        }
        delay(280)
        found = ChatApi.find(query).orEmpty()
    }

    SubPage("联系人", "新消息", onBack) {
        MetroField(
            value = query,
            onValueChange = { query = it },
            placeholder = "搜索联系人和群聊",
            modifier = Modifier.padding(start = 24.dp, end = 24.dp, top = 4.dp)
        )

        if (store.requests.isNotEmpty()) {
            Row(
                Modifier
                    .fillMaxWidth()
                    .clickable(onClick = onRequests)
                    .padding(start = 24.dp, end = 24.dp, top = 12.dp, bottom = 2.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Box(Modifier.size(30.dp).background(MetroTheme.colors.accent), contentAlignment = Alignment.Center) {
                    Text("+", color = onAccent(), fontFamily = MetroLight, fontSize = 20.sp)
                }
                Spacer(Modifier.width(10.dp))
                Text(
                    "${store.requests.size} 条好友申请",
                    color = MetroTheme.colors.accent,
                    fontFamily = MetroRegular,
                    fontSize = 15.sp
                )
                Spacer(Modifier.weight(1f))
                Text("›", color = MetroTheme.colors.subtle, fontFamily = MetroRegular, fontSize = 20.sp)
            }
        }

        MetroPivot(
            titles = listOf("联系人", "群聊"),
            state = pager,
            modifier = Modifier.weight(1f)
        ) { index ->
            if (index == 0) {
                if (query.isNotBlank() && found.isNotEmpty()) {
                    LazyColumn(Modifier.fillMaxSize()) {
                        items(found, key = { "f-${it.id}" }) { f ->
                            FoundRow(
                                found = f,
                                busy = busy,
                                onAdd = {
                                    if (!busy) {
                                        busy = true
                                        scope.launch {
                                            ChatApi.requestFriend(f.id)
                                            found = ChatApi.find(query).orEmpty()
                                            busy = false
                                        }
                                    }
                                },
                                onOpen = { onOpen(store.chatIdFor(f.id)) },
                            )
                        }
                    }
                } else if (people.isEmpty()) {
                    Text(
                        "没有找到“$query”。",
                        color = MetroTheme.colors.dim,
                        fontFamily = MetroRegular,
                        fontSize = 18.sp,
                        modifier = Modifier.padding(horizontal = 24.dp, vertical = 32.dp)
                    )
                } else {
                    MetroLongList(
                        items = people,
                        key = { it.id },
                        sort = sort,
                        modifier = Modifier.fillMaxSize()
                    ) { contact ->
                        PersonRow(contact) { store.openDirect(contact.id, onOpen) }
                    }
                }
            } else {
                Column(Modifier.fillMaxSize()) {
                    LazyColumn(Modifier.weight(1f)) {
                        items(groups, key = { it.id }) { chat ->
                            GroupRow(chat) { onOpen(chat.id) }
                        }
                        item { Spacer(Modifier.height(4.dp)) }
                    }
                    Box(Modifier.padding(horizontal = 24.dp, vertical = 10.dp)) {
                        MetroButton("新建群聊", filled = true, onClick = onNewGroup)
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun PersonRow(contact: Contact, onClick: () -> Unit) {
    val colors = MetroTheme.colors
    val press = remember { MutableInteractionSource() }
    Row(
        Modifier
            .fillMaxWidth()
            .metroPress(press)
            .clickable(interactionSource = press, indication = null, onClick = onClick)
            .padding(horizontal = 24.dp, vertical = 9.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Avatar(contact, 40.dp)
        Spacer(Modifier.width(13.dp))
        Column(Modifier.weight(1f)) {
            Text(
                contact.name,
                color = colors.fg,
                fontFamily = MetroRegular,
                fontSize = 21.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
            // 号码（就是论坛的 user id），可以照着它搜人
            Text(
                buildString {
                    if (contact.uid > 0) append("#").append(contact.uid)
                    if (contact.status.isNotBlank()) {
                        if (isNotEmpty()) append("   ·   ")
                        append(contact.status)
                    }
                },
                color = if (contact.online) colors.accent else colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 13.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
        }
        OnlineDot(contact.online, 6.dp)
    }
}

@Composable
private fun FoundRow(
    found: ChatApi.Found,
    busy: Boolean,
    onAdd: () -> Unit,
    onOpen: () -> Unit,
) {
    val colors = MetroTheme.colors
    val contact = Contact(
        id = "u${found.id}", name = found.username,
        initials = found.username.take(2).uppercase(),
        color = colors.accent, status = "", online = false,
        phone = "", email = "", uid = found.id, avatar = found.avatar,
    )
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 9.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Avatar(contact, 40.dp)
        Spacer(Modifier.width(13.dp))
        Column(Modifier.weight(1f)) {
            Text(found.username, color = colors.fg, fontFamily = MetroRegular, fontSize = 20.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text("#${found.id}", color = colors.subtle, fontFamily = MetroRegular, fontSize = 12.sp)
        }
        when (found.relation) {
            "friend" -> Text("好友", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
            "requested" -> Text("已申请", color = colors.dim, fontFamily = MetroRegular, fontSize = 13.sp)
            "incoming" -> Text("待你处理", color = colors.accent, fontFamily = MetroRegular, fontSize = 13.sp)
            else -> MetroButton(if (busy) "…" else "加好友", filled = true, onClick = onAdd)
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun GroupRow(chat: Chat, onClick: () -> Unit) {
    val colors = MetroTheme.colors
    val press = remember { MutableInteractionSource() }
    Row(
        Modifier
            .fillMaxWidth()
            .metroPress(press)
            .clickable(interactionSource = press, indication = null, onClick = onClick)
            .padding(horizontal = 24.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        ChatAvatar(chat, 44.dp)
        Spacer(Modifier.width(13.dp))
        Column(Modifier.weight(1f)) {
            Text(
                chat.title,
                color = colors.fg,
                fontFamily = MetroRegular,
                fontSize = 21.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
            Text(
                "${chat.memberIds.size + 1} 人 · ${chat.announcement.ifBlank { "暂无公告" }}",
                color = colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 13.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
        }
        Text("›", color = colors.subtle, fontFamily = MetroRegular, fontSize = 20.sp)
    }
}
