package com.mango.chat.store

import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.snapshots.SnapshotStateList
import androidx.compose.ui.graphics.Color
import com.mango.chat.core.*
import com.mango.chat.infra.net.ChatApi
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.LocalTime
import java.time.format.DateTimeFormatter

/**
 * 子 Store 的共用底座：跨域被两个以上 Store 调用的查找、写入、预览与格式化工具。
 * 状态本身不在这里，全部在 [StoreState]。
 */
open class StoreBase(val s: StoreState) {
    // ---- lookups ---------------------------------------------------------------------------
    fun contact(id: String): Contact =
        s.contacts.firstOrNull { it.id == id }
            ?: Sample.contacts.firstOrNull { it.id == id }
            ?: Sample.pendingContacts.firstOrNull { it.id == id }
            ?: if (id == "me") {
                Sample.me
            } else {
                // 找不到这个人（缓存里有会话但联系人还没拉回来、或 cookie 过期拉不到）时，
                // 以前一律兜底成 Sample.me —— 它的 name 是 "you"，于是**所有名字都显示成 you**。
                // 现在给一个明确可辨认的占位，名字里带 id，一眼能看出是缺数据而不是真叫这个。
                val short = id.removePrefix("u").removePrefix("g-new-")
                Contact(
                    id = id,
                    name = "用户 $short",
                    initials = "?",
                    color = colorFor(id),
                    status = "",
                    online = false,
                    phone = "",
                    email = "",
                )
            }

    fun chat(id: String): Chat? = s.chats.firstOrNull { it.id == id }

    fun thread(chatId: String): SnapshotStateList<Message> =
        s.threads.getOrPut(chatId) { mutableStateListOf<Message>() }

    fun directChatWith(contactId: String): String {
        s.chats.firstOrNull { it.kind == ChatKind.Direct && it.memberIds.firstOrNull() == contactId }
            ?.let { return it.id }
        val contact = contact(contactId)
        val id = "d-$contactId"
        s.chats.add(
            0,
            Chat(
                id = id, kind = ChatKind.Direct, title = contact.name, initials = contact.initials,
                color = contact.color, memberIds = listOf(contactId), preview = "还没有消息",
            )
        )
        return id
    }

    fun senderName(chat: Chat, senderId: String): String = when (senderId) {
        "me" -> "我"
        "system" -> ""
        else -> contact(senderId).name.substringBefore(' ')
    }

    fun senderInitials(senderId: String): String = if (senderId == "me") "ME" else contact(senderId).initials

    fun senderColor(senderId: String): Color = if (senderId == "me") Color(0xFF1BA1E2) else contact(senderId).color

    fun canManage(chat: Chat): Boolean = chat.ownerId == "me" || "me" in chat.adminIds

    fun isOwner(chat: Chat): Boolean = chat.ownerId == "me"

    // ---------------------------------------------------------------------------------------------
    // Server session: real conversations, real sending, real groups.
    //
    // The demo world above stays as the offline fallback. Until the first successful load the store
    // behaves exactly as it always did, and a failed poll changes nothing — it never invents a
    // conversation that the server does not have, and it never pretends a send succeeded.
    // ---------------------------------------------------------------------------------------------
    /** One conversation, one id: the server's conversation id is the only stable identity. */
    fun chatIdFor(convId: Int): String = "c$convId"

    fun convIdOf(chatId: String): Int =
        if (chatId.length > 1 && chatId[0] == 'c') chatId.substring(1).toIntOrNull() ?: 0 else 0

    fun contactIdFor(uid: Int): String = "u$uid"

    fun colorFor(key: String): Color = s.palette[(key.hashCode() and 0x7fffffff) % s.palette.size]

    fun initialsOf(name: String): String {
        val trimmed = name.trim()
        if (trimmed.isEmpty()) return "?"
        val words = trimmed.split(Regex("\\s+")).filter { it.isNotBlank() }
        val first = words.first()
        // Latin names take one letter from each of the first two words; CJK takes the first two
        // characters, which is what a Chinese contact tile has always shown.
        return if (first[0].code < 0x2E80 && words.size >= 2) {
            (first.take(1) + words[1].take(1)).uppercase()
        } else {
            trimmed.take(2).uppercase()
        }
    }

    /** "2026-10-20 23:39:01" → ("23:39", "today"). Anything unparseable collapses to empty. */
    fun stampOf(raw: String): Pair<String, String> {
        if (raw.isBlank()) return "" to "today"
        val parsed = runCatching {
            LocalDateTime.parse(raw.trim().replace(' ', 'T'), StampFormat)
        }.getOrNull() ?: return "" to "today"
        val date = parsed.toLocalDate()
        val today = LocalDate.now()
        val day = when {
            date == today -> "today"
            date == today.minusDays(1) -> "昨天"
            date.year == today.year -> "${date.monthValue}月${date.dayOfMonth}日"
            else -> "${date.year}年${date.monthValue}月${date.dayOfMonth}日"
        }
        return parsed.format(TimeFormat) to day
    }

    fun timeLabel(raw: String): String {
        val (time, day) = stampOf(raw)
        return if (day == "today") time else day
    }

    fun previewOf(conv: ChatApi.Conv): String = when {
        conv.lastKind == "photo" -> "📷 图片"
        conv.lastKind == "voice" -> "🎤 语音"
        conv.lastKind == "file" -> "📎 文件"
        conv.lastText.isNotBlank() && conv.lastText != "null" -> conv.lastText
        conv.lastKind.isNotBlank() && conv.lastKind != "null" -> "[" + conv.lastKind + "]"
        else -> "还没有消息"
    }

    // ---- group management ------------------------------------------------------------------
    fun localGroup(name: String, memberIds: List<String>): String {
        val id = "g-new-${s.nextGroup++}"
        val initials = name.trim().split(Regex("\\s+")).filter { it.isNotBlank() }
            .take(2).joinToString("") { it.first().uppercase() }.ifBlank { "G" }
        val colors = listOf(Color(0xFF00ABA9), Color(0xFFFA6800), Color(0xFF6A00FF), Color(0xFF60A917))
        val chat = Chat(
            id = id, kind = ChatKind.Group, title = name.trim(), initials = initials,
            color = colors[(s.nextGroup.toInt()) % colors.size],
            memberIds = memberIds, ownerId = "me", adminIds = emptySet(),
            preview = "你创建了群聊", time = clock(), created = "刚刚创建",
        )
        s.chats.add(0, chat)
        thread(id).add(system("你创建了群聊", clock()))
        if (memberIds.isNotEmpty()) {
            thread(id).add(system("你邀请 ${memberIds.joinToString("、") { contact(it).name.substringBefore(' ') }} 加入群聊", clock()))
        }
        return id
    }

    fun update(chatId: String, block: (Chat) -> Chat) {
        val i = s.chats.indexOfFirst { it.id == chatId }
        if (i >= 0) s.chats[i] = block(s.chats[i])
    }

    fun bump(chatId: String, message: Message, unread: Int = 0) {
        val i = s.chats.indexOfFirst { it.id == chatId }
        if (i < 0) return
        val chat = s.chats[i]
        val preview = when {
            message.kind == MsgKind.System -> message.text
            message.kind == MsgKind.Photo -> "📷 图片"
            message.kind == MsgKind.Voice -> "🎤 语音"
            message.kind == MsgKind.File -> "📎 ${message.fileName}"
            chat.isGroup && !message.fromMe -> "${senderName(chat, message.senderId)}：${message.text}"
            else -> message.text
        }
        val next = chat.copy(
            preview = preview,
            time = message.time,
            unread = if (s.activeChat == chatId) 0 else chat.unread + unread,
        )
        s.chats.removeAt(i)
        s.chats.add(0, next)
    }

    fun bumpPreview(chatId: String, preview: String, time: String) {
        val i = s.chats.indexOfFirst { it.id == chatId }
        if (i < 0) return
        s.chats[i] = s.chats[i].copy(preview = preview, time = time)
    }

    fun system(text: String, time: String) =
        Message(s.nextId++, "system", text, time, kind = MsgKind.System)

    fun clock(): String = LocalTime.now().format(TimeFormat)

    private companion object {
        val TimeFormat: DateTimeFormatter = DateTimeFormatter.ofPattern("HH:mm")
        val StampFormat: DateTimeFormatter = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ss")
    }
}
