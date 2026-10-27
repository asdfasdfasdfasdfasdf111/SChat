package com.mango.chat.feature.contacts

import com.mango.chat.store.ChatStore

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroBottomInset
import com.metrocompose.MetroButton
import com.metrocompose.MetroPage
import com.metrocompose.MetroRegular
import com.metrocompose.MetroTheme
import com.mango.chat.ui.Avatar
import com.mango.chat.ui.Hint
import com.mango.chat.ui.SubPage

/** Friend requests: accept adds the person to the address book and opens the chat. */
@Composable
fun RequestsScreen(store: ChatStore, onBack: () -> Unit, onOpenChat: (String) -> Unit) {
    val colors = MetroTheme.colors
    SubPage("联系人", "好友申请", onBack) {
        if (store.requests.isEmpty()) {
            Hint(
                "暂无好友申请。",
                Modifier.padding(horizontal = 24.dp, vertical = 24.dp)
            )
        } else {
            LazyColumn(Modifier.weight(1f)) {
                itemsIndexed(store.requests) { index, request ->
                    Column(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 12.dp)) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Avatar(request.contact, 44.dp)
                            Spacer(Modifier.width(13.dp))
                            Column(Modifier.weight(1f)) {
                                Text(
                                    request.contact.name,
                                    color = colors.fg,
                                    fontFamily = MetroRegular,
                                    fontSize = 20.sp
                                )
                                Text(
                                    request.note,
                                    color = colors.subtle,
                                    fontFamily = MetroRegular,
                                    fontSize = 13.sp
                                )
                            }
                        }
                        Spacer(Modifier.height(10.dp))
                        Row {
                            MetroButton("接受", filled = true) {
                                val id = request.contact.id
                                store.acceptRequest(index)
                                store.openDirect(id, onOpenChat)
                            }
                            Spacer(Modifier.width(10.dp))
                            MetroButton("拒绝") { store.declineRequest(index) }
                        }
                    }
                }
                item { MetroBottomInset(extra = 16.dp) }
            }
        }
    }
}
