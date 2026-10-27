package com.mango.chat.feature.chat

import com.mango.chat.store.ChatStore

import androidx.compose.foundation.background
import androidx.compose.foundation.border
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
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroBottomInset
import com.metrocompose.MetroButton
import com.metrocompose.MetroLight
import com.metrocompose.MetroPage
import com.metrocompose.MetroRegular
import com.metrocompose.MetroTextBox
import com.metrocompose.MetroTheme
import com.mango.chat.ui.Avatar
import com.mango.chat.ui.SubPage
import com.mango.chat.ui.onAccent

/** Create a group: a name, the people, and a button. */
@Composable
fun CreateGroupScreen(store: ChatStore, onBack: () -> Unit, onCreated: (String) -> Unit) {
    val colors = MetroTheme.colors
    var name by remember { mutableStateOf("") }
    LaunchedEffect(Unit) { store.ensureContacts() }
    var busy by remember { mutableStateOf(false) }
    var failed by remember { mutableStateOf(false) }
    val selected = remember { mutableStateListOf<String>() }

    SubPage("群聊", "新建群聊", onBack) {
        MetroTextBox(
            value = name,
            onValueChange = { name = it },
            placeholder = "群名称",
            modifier = Modifier.padding(horizontal = 24.dp, vertical = 4.dp)
        )
        Row(
            Modifier.fillMaxWidth().padding(start = 24.dp, end = 24.dp, top = 10.dp, bottom = 2.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                "已选 ${selected.size} 人",
                color = if (selected.isEmpty()) colors.subtle else colors.accent,
                fontFamily = MetroRegular,
                fontSize = 14.sp
            )
            Spacer(Modifier.weight(1f))
            Text(
                "你将担任群主",
                color = colors.dim,
                fontFamily = MetroRegular,
                fontSize = 12.sp
            )
        }

        LazyColumn(Modifier.weight(1f)) {
            items(store.contacts, key = { it.id }) { contact ->
                val checked = contact.id in selected
                Row(
                    Modifier
                        .fillMaxWidth()
                        .clickable {
                            if (checked) selected.remove(contact.id) else selected.add(contact.id)
                        }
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
                            fontSize = 20.sp,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                        Text(
                            contact.status,
                            color = colors.subtle,
                            fontFamily = MetroRegular,
                            fontSize = 12.sp
                        )
                    }
                    Box(
                        Modifier
                            .size(24.dp)
                            .background(if (checked) colors.accent else colors.bg)
                            .border(2.dp, if (checked) colors.accent else colors.subtle),
                        contentAlignment = Alignment.Center
                    ) {
                        if (checked) {
                            Text("✓", color = onAccent(), fontFamily = MetroRegular, fontSize = 14.sp)
                        }
                    }
                }
            }
            item { MetroBottomInset(extra = 8.dp) }
        }

        Box(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 10.dp)) {
            MetroButton(
                if (busy) "创建中…" else "创建群聊",
                filled = true,
                onClick = {
                    if (!busy && name.isNotBlank() && selected.isNotEmpty()) {
                        busy = true
                        failed = false
                        store.createGroup(name, selected.toList()) { id ->
                            busy = false
                            if (id != null) onCreated(id) else failed = true
                        }
                    }
                }
            )
        }
        if (name.isBlank() || selected.isEmpty()) {
            Text(
                "需要群名称和至少一位成员",
                color = colors.dim,
                fontFamily = MetroRegular,
                fontSize = 12.sp,
                modifier = Modifier.padding(start = 24.dp, bottom = 10.dp)
            )
        } else if (failed) {
            Text(
                "建群失败：服务器没答应，检查网络后重试",
                color = colors.accent,
                fontFamily = MetroRegular,
                fontSize = 12.sp,
                modifier = Modifier.padding(start = 24.dp, bottom = 10.dp)
            )
        }
    }
}
