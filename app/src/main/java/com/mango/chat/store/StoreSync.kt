package com.mango.chat.store

import androidx.compose.ui.graphics.Color
import com.mango.chat.core.*
import com.mango.chat.infra.net.ChatApi
import kotlinx.coroutines.launch

/** 服务端会话映射与轮询：首屏会话、消息回收、单轮 poll、直开会话、演示环境的 ambient。 */
class StoreSync(
    private val b: StoreBase,
    private val people: StorePeople,
) {
    private val s get() = b.s
    internal fun remoteChat(conv: ChatApi.Conv, old: Chat?): Chat? {
        if (conv.id <= 0) return null
        val group = conv.isGroup
        val others = conv.members.filter { it.id > 0 && it.id != s.myUid }
        others.forEach { people.ensureContact(it.id, it.username, it.avatar) }
        val peerUid = conv.peerId.takeIf { it > 0 } ?: others.firstOrNull()?.id ?: 0
        val peerName = conv.peerName.ifBlank {
            conv.members.firstOrNull { it.id == peerUid }?.username ?: ""
        }
        val peerAvatar = conv.peerAvatar.ifBlank {
            conv.members.firstOrNull { it.id == peerUid }?.avatar ?: ""
        }
        val peer = if (peerUid > 0) people.ensureContact(peerUid, peerName, peerAvatar) else null
        val title = if (group) {
            conv.title.ifBlank { "群聊" }
        } else {
            peerName.ifBlank { peer?.name ?: "会话" }
        }
        // 群主是谁：服务端给了 owner_id 就照它算；给不出（0/负数）时宁可留空 ——
        // 空串不是「我」，isOwner 于是为 false，界面上不会凭空长出群主按钮。
        val ownerId = when {
            !group -> "me"
            conv.ownerId <= 0 -> ""
            conv.ownerId == s.myUid -> "me"
            else -> b.contactIdFor(conv.ownerId)
        }
        // 管理员：chats 里每个成员的 admin=0|1；我自己在名单里时记成 "me"。
        val adminIds = if (group) {
            conv.members
                .filter { it.admin && it.id > 0 }
                .mapTo(mutableSetOf()) { if (it.id == s.myUid) "me" else b.contactIdFor(it.id) }
        } else {
            emptySet()
        }
        return Chat(
            id = b.chatIdFor(conv.id),
            convId = conv.id,
            avatar = if (group) "" else peerAvatar,
            bg = conv.bg,
            kind = if (group) ChatKind.Group else ChatKind.Direct,
            title = title,
            initials = if (group) b.initialsOf(title) else (peer?.initials ?: b.initialsOf(title)),
            color = if (group) b.colorFor("g:${conv.id}") else (peer?.color ?: b.colorFor("c:${conv.id}")),
            memberIds = if (group) others.map { b.contactIdFor(it.id) } else listOfNotNull(peer?.id),
            ownerId = ownerId,
            adminIds = adminIds,
            announcement = if (group) conv.announcement else "",
            pinned = old?.pinned ?: false,
            muted = old?.muted ?: false,
            muteAll = if (group) conv.muteAll else false,
            unread = old?.unread ?: 0,
            preview = b.previewOf(conv),
            time = b.timeLabel(conv.lastAt),
        )
    }

    fun applyRemote(list: List<ChatApi.Conv>) {
        val previous = s.chats.associateBy { it.id }
        val next = list
            .mapNotNull { remoteChat(it, previous[b.chatIdFor(it.id)]) }
            .filter { it.id !in s.hidden }
        s.chats.clear()
        s.chats.addAll(next)
        if (s.activeChat != null && s.chats.none { it.id == s.activeChat }) s.activeChat = null
        s.remote = true
    }

    /** Returns how many messages belonged to a conversation the client has not loaded yet. */
    fun applyMessages(msgs: List<ChatApi.Msg>): Int {
        var unknown = 0
        for (m in msgs) {
            if (m.id <= 0) continue
            val chatId = b.chatIdFor(m.convId)
            // A conversation we have not listed yet: leave the cursor where it is so this message
            // comes back after the list refresh, instead of being skipped for good.
            val chat = b.chat(chatId)
            if (chat == null) {
                // 本地删掉的会话就不再追了；没列出来的会话留着游标，下一轮补
                if (chatId in s.hidden) {
                    s.lastMsgId = maxOf(s.lastMsgId, m.id)
                } else {
                    unknown++
                }
                continue
            }
            s.lastMsgId = maxOf(s.lastMsgId, m.id)
            val list = b.thread(chatId)
            if (list.any { it.id == m.id }) continue
            val message = toMessage(m)
            val mine = m.userId == s.myUid
            list.add(message)
            if (list.size > 1 && list.zipWithNext().any { (a, b) -> a.id > b.id }) {
                val sorted = list.sortedBy { it.id }
                list.clear()
                list.addAll(sorted)
            }
            if (message.kind == MsgKind.System) {
                b.bumpPreview(chatId, message.text, message.time)
            } else {
                b.bump(chatId, message, unread = if (mine || s.activeChat == chatId) 0 else 1)
            }
            if (!mine && message.kind != MsgKind.System && s.activeChat != chatId) {
                s.banner = Incoming(chatId, chat.title, message.text.ifBlank { "新消息" }, ++s.seq)
            }
        }
        return unknown
    }

    private fun toMessage(m: ChatApi.Msg): Message {
        val kind = when (m.kind) {
            "photo" -> MsgKind.Photo
            "file" -> MsgKind.File
            "voice" -> MsgKind.Voice
            "system" -> MsgKind.System
            else -> MsgKind.Text
        }
        val senderId = when {
            kind == MsgKind.System -> "system"
            m.userId == s.myUid -> "me"
            m.userId > 0 -> people.ensureContact(m.userId, m.username).id
            else -> "me"
        }
        val (time, day) = b.stampOf(m.createdAt)
        return Message(
            id = m.id,
            senderId = senderId,
            text = m.text,
            time = time,
            day = day,
            delivery = Delivery.Read,
            kind = kind,
            tint = if (kind == MsgKind.Photo) Color(0xFF2A2A2A) else Color.Unspecified,
            // 服务端目前不存时长，写死 12 会让对方永远看到 0:12。
            // 给 0 表示「未知」，UI 会退回本地探测（文件下载后用 MediaMetadataRetriever 读真值）。
            voiceSeconds = 0,
            path = m.filePath,
            p2p = m.p2p,
            quoteId = m.quoteId,
            quoteText = m.quoteText,
            quoteWho = m.quoteWho,
            fileName = m.fileName,
            fileSize = m.fileSize,
        )
    }

    /** The first breath after sign-in: directory, conversations, history. On failure: do nothing. */
    suspend fun startSession(fallbackUid: Int) {
        // 优先用本地存下来的 uid（auth.php 对 founder 返回 0，真实 id 早就问过一次了）；
        // 只有确实没有时才多花一个往返去问 me。
        val uid = if (fallbackUid > 0) fallbackUid else (ChatApi.me()?.first ?: 0)
        if (uid <= 0) return
        s.myUid = uid
        // 首屏只要会话列表 + 一轮消息；联系人目录按需再拉（见 ensureContacts）。
        val convs = ChatApi.chats() ?: return
        applyRemote(convs)
        ChatApi.sync(0)?.let { applyMessages(it) }
        people.refreshRequests()
        people.loadRemarks()
    }

    /** 联系人目录按需加载：首屏不等它，进「联系人」页或需要选人的时候才拉。 */
    suspend fun ensureContacts(force: Boolean = false) {
        if (!s.remote) return
        if (!force && s.contacts.isNotEmpty()) return
        ChatApi.users()?.let { people.applyContacts(it) }
    }

    /**
     * One poll. Messages are cheap and go every tick; the conversation list (titles, members, last
     * line) is heavier and only every few ticks.
     */
    suspend fun pollOnce(full: Boolean = false) {
        if (!s.remote) return
        if (full) ChatApi.chats()?.let { applyRemote(it) }
        val unknown = ChatApi.sync(s.lastMsgId)?.let { applyMessages(it) } ?: 0
        // Something arrived for a conversation we did not know about: list them now, and the next
        // poll (still behind the cursor) will pick the message up.
        if (unknown > 0) ChatApi.chats()?.let { applyRemote(it) }
    }

    /** Opening a person: reuse the existing conversation, or ask the server to make one. */
    fun openDirect(contactId: String, onOpen: (String) -> Unit) {
        s.chats.firstOrNull { it.kind == ChatKind.Direct && it.memberIds.contains(contactId) }?.let {
            onOpen(it.id)
            return
        }
        val contact = b.contact(contactId)
        if (!s.remote || contact.uid <= 0) {
            onOpen(b.directChatWith(contactId))
            return
        }
        s.scope.launch {
            val convId = ChatApi.start(contact.uid)
            if (convId == null) {
                onOpen(b.directChatWith(contactId))
                return@launch
            }
            val conv = ChatApi.Conv(
                id = convId, kind = "direct", title = "", ownerId = s.myUid,
                lastText = "", lastKind = "", lastAt = "",
                members = listOf(
                    ChatApi.Member(s.myUid, ""),
                    ChatApi.Member(contact.uid, contact.name),
                ),
                peerId = contact.uid, peerName = contact.name, peerAvatar = "",
            )
            val chat = remoteChat(conv, null) ?: return@launch
            if (s.chats.none { it.id == chat.id }) s.chats.add(0, chat)
            onOpen(chat.id)
        }
    }

    // ---- ambient ---------------------------------------------------------------------------
    fun ambient() {
        if (s.remote) return
        val candidates = s.chats.filter { !it.muted && it.id != s.activeChat }
        val chat = candidates.randomOrNull() ?: return
        val senderId = chat.memberIds.randomOrNull() ?: return
        val text = Replies.ambient(s.seq.toInt())
        val time = b.clock()
        b.thread(chat.id).add(Message(s.nextId++, senderId, text, time))
        val message = b.thread(chat.id).last()
        b.bump(chat.id, message, unread = 1)
        s.banner = Incoming(chat.id, chat.title, text, ++s.seq)
    }

    // ---- reset -----------------------------------------------------------------------------
    fun reset() {
        s.chats.clear()
        s.threads.clear()
        s.typing.clear()
        s.pending.clear()
        s.requests.clear()
        s.posts.clear()
        s.remarks.clear()
        s.banner = null
        s.activeChat = null
        s.nextId = 10_000L
        s.seq = 0L
        s.nextGroup = 1L
        s.nextPost = 100L
        s.replyIndex.clear()
        s.contacts.clear()
        s.remote = false
        s.myUid = 0
        s.lastMsgId = 0L
        s.nextTemp = -1L
        s.hidden.clear()
    }
}
