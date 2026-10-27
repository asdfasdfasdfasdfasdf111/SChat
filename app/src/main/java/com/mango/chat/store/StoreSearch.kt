package com.mango.chat.store

import com.mango.chat.core.*
import com.mango.chat.infra.net.ChatApi

/** 本地搜索 + 服务端搜聊天记录。 */
class StoreSearch(private val b: StoreBase) {
    private val s get() = b.s
    // ---- search ----------------------------------------------------------------------------
    fun search(raw: String): List<SearchHit> {
        val query = raw.trim()
        if (query.isEmpty()) return emptyList()
        val hits = mutableListOf<SearchHit>()
        s.contacts.filter { it.name.contains(query, true) || it.status.contains(query, true) }
            .forEach { c ->
                hits.add(SearchHit(HitKind.Person, c.name, c.status, contactId = c.id))
            }
        s.chats.filter { it.isGroup && (it.title.contains(query, true) || it.announcement.contains(query, true)) }
            .forEach { c ->
                hits.add(
                    SearchHit(
                        HitKind.Group, c.title,
                        "${c.memberIds.size + 1} members · ${c.announcement.ifBlank { "no announcement" }}",
                        chatId = c.id,
                    )
                )
            }
        s.chats.forEach { c ->
            b.thread(c.id).filter {
                it.kind != MsgKind.System && !it.recalled && it.text.contains(query, true)
            }.take(6).forEach { message ->
                hits.add(
                    SearchHit(
                        HitKind.Message,
                        "${b.senderName(c, message.senderId)}: ${message.text}",
                        c.title,
                        chatId = c.id,
                        messageId = message.id,
                    )
                )
            }
        }
        return hits
    }

    /** 服务端搜聊天记录：少于两个字不值得发请求，直接给空。 */
    suspend fun remoteSearch(q: String): List<SearchHit> {
        val text = q.trim()
        if (text.length < 2) return emptyList()
        if (!s.remote) return emptyList()
        val hits = ChatApi.searchMessages(text) ?: return emptyList()
        // 服务端只给会话 id，标题在本地；补上去，用户才知道这条消息在哪
        return hits.map { hit ->
            val title = b.chat(hit.chatId ?: "")?.title.orEmpty()
            if (title.isBlank()) hit else hit.copy(subtitle = "${hit.subtitle} · $title")
        }
    }
}
