package com.mango.chat.store

import androidx.compose.ui.graphics.Color
import com.mango.chat.core.*
import com.mango.chat.infra.Diag
import com.mango.chat.infra.net.ChatApi
import kotlinx.coroutines.launch

/** 服务端会话映射与轮询：首屏会话、消息回收、单轮 poll、直开会话、演示环境的 ambient。 */
class StoreSync(
    private val b: StoreBase,
    private val people: StorePeople,
) {
    private val s get() = b.s

    /** 正在往上翻的会话：同一次手势里并发触发两次 loadOlder 只会白跑一个请求。 */
    private val paging = mutableSetOf<String>()

    /** 服务端已经明确说「没有更早的了」的会话，别每次都再问一遍。 */
    private val exhausted = mutableSetOf<String>()

    /** 一页比 `sync` 增量返的 500 条小得多：往上翻是用户点着等的，要快。 */
    private val pageSize = 50

    /** 冷启动灌库时每个会话最多先摆多少条，太多会让首帧卡住。 */
    private val hydrateLimit = 200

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
            // 群一律用 WP 那个天蓝（#1BA1E2），人还是走调色板——
            // 这样"官方群/反馈群"这种固定群不会因为 id 变化变成红色。
            color = if (group) androidx.compose.ui.graphics.Color(0xFF1BA1E2)
                    else (peer?.color ?: b.colorFor("c:${conv.id}")),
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
        // 这一批真正落到 thread 里的消息，按会话收集，全部处理完再一次性写库。
        val fresh = LinkedHashMap<Int, MutableList<Message>>()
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
            fresh.getOrPut(m.convId) { mutableListOf() }.add(message)
            if (message.kind == MsgKind.System) {
                b.bumpPreview(chatId, message.text, message.time)
            } else {
                b.bump(chatId, message, unread = if (mine || s.activeChat == chatId) 0 else 1)
            }
            if (!mine && message.kind != MsgKind.System && s.activeChat != chatId) {
                s.banner = Incoming(chatId, chat.title, message.text.ifBlank { "新消息" }, ++s.seq)
            }
        }
        persist(fresh)
        return unknown
    }

    /**
     * 双写：内存（thread）是第一现场，同一个批次的落库在后台补上，绝不挡 UI 也不挡轮询。
     * 游标跟着一批写完再写，顺序反了的话下次冷启动会漏消息。
     */
    private fun persist(fresh: Map<Int, List<Message>>) {
        val db = s.messages ?: return
        if (fresh.isEmpty()) return
        val cursor = s.lastMsgId
        s.scope.launch {
            for ((convId, list) in fresh) db.save(convId, list)
            db.setLastMsgId(cursor)
        }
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

    /**
     * 冷启动第 0 步：把库里的历史先摆进 threads。
     *
     * 只填 thread，不碰 chats、不涨未读数、不弹横幅 —— 会话列表和预览仍由服务端的 chats 决定，
     * 本地这些只是「先让你看见字」，网络回来后 applyRemote 覆盖掉标题/成员/预览。
     * 内存里已经有的（首屏缓存那点新消息）按 id 去重合并，不会重复。
     */
    private suspend fun hydrateFromLocal() {
        val db = s.messages ?: return
        // P0-2：游标从库里读，冷启动不再从 0 开始（否则每次都拉回最古早的 500 条）
        val cursor = db.lastMsgId()
        if (cursor > s.lastMsgId) s.lastMsgId = cursor
        for (convId in db.convIds()) {
            val chatId = b.chatIdFor(convId)
            if (chatId in s.hidden) continue
            val saved = db.load(convId, hydrateLimit)
            if (saved.isEmpty()) continue
            val list = b.thread(chatId)
            if (list.isEmpty()) {
                list.addAll(saved)
                continue
            }
            val known = list.mapTo(mutableSetOf()) { it.id }
            val extra = saved.filter { it.id !in known }
            if (extra.isEmpty()) continue
            val merged = (list + extra).sortedBy { it.id }
            list.clear()
            list.addAll(merged)
        }
    }

    /** The first breath after sign-in: directory, conversations, history. On failure: do nothing. */
    suspend fun startSession(fallbackUid: Int) {
        // uid 先不定：boot 会把「我是谁」一起带回来，不用为了 uid 单独打一次 me()。
        var uid = fallbackUid
        // 注意：这里**不能**因为 uid 拿不到就 return。
        // 以前写成 if (uid <= 0) return，结果 me() 一失败（或 auth 对某些账号返回 0）
        // 整个会话启动就中断了，chats() 根本没发出去 → 一直 remote=false →
        // 「最近」空白、「联系人」被 ensureContacts 的 !remote 拦住也空白，
        // 只有走独立接口的「公共频道」还有内容。这正是用户报的「两个 tab 全白」。
        // chats 本身不需要 uid（服务端按 cookie 判断我是谁），继续往下走。
        // 1) 先本地：库里的消息立刻上屏（杀进程再进来不再是一屏空白），顺带把游标捞回来
        hydrateFromLocal()

        // 2) 一次往返拿全：我 + 会话 + 消息 + 好友申请 + 备注 + 拉黑。
        //    这台主机每个请求固定要 1 秒多，五个请求串起来就是五秒起步，
        //    所以「少发请求」是这里唯一有意义的优化。
        val boot = ChatApi.boot(s.lastMsgId)
        if (boot != null) {
            if (boot.uid > 0) uid = boot.uid
            s.myUid = uid
            if (boot.uid > 0) s.myUid = boot.uid
            if (boot.name.isNotBlank()) s.myName = boot.name
            Diag.log("boot", "会话 " + boot.chats.size + " 个，消息 " + boot.messages.size +
                " 条，申请 " + boot.requests.size + " 条，uid=" + s.myUid)
            applyRemote(boot.chats)
            applyMessages(boot.messages)
            people.applyRequests(boot.requests)
            people.applyRemarks(boot.remarks)
            if (boot.friends.isNotEmpty()) {
                people.applyFriends(boot.friends)
                friendsLoaded = true
            }
            s.loadError = if (boot.errors.isEmpty()) null else boot.errors.joinToString("；")
            if (s.loadError != null) Diag.error("boot", s.loadError!!)
            return
        }

        // 3) boot 整个失败（老后端 / 极端网络）：退回逐请求的旧路径，功能不退化
        Diag.error("boot", "boot 失败，退回逐请求加载：" + (ChatApi.lastSyncError ?: "原因未知"))
        // 只有走到这里、并且本地也没有 uid 时，才值得花一个往返去问 me
        if (uid <= 0) {
            uid = ChatApi.me()?.first ?: 0
            s.myUid = uid
        }
        val convs = ChatApi.chats()
        if (convs == null) {
            s.loadError = ChatApi.lastSyncError ?: "会话列表拉取失败"
            Diag.error("chats", "ChatApi.chats() 返回 null（登录态失效或服务端报错）")
            return
        }
        Diag.log("chats", "拉到 " + convs.size + " 个会话，uid=" + s.myUid)
        applyRemote(convs)
        val pulled = ChatApi.sync(s.lastMsgId)
        if (pulled == null) {
            s.loadError = ChatApi.lastSyncError ?: "消息拉取失败"
        } else {
            s.loadError = null
            applyMessages(pulled)
        }
        people.refreshRequests()
        people.loadRemarks()
    }

    /**
     * 往上翻一页历史。
     *
     * 游标取「这个会话里最小的服务端 id」：内存里可能有本地系统消息（id 从 10000 起）和
     * 发送中的临时消息（负数），所以不能直接拿 `list.first().id`；库里那份（只有服务端消息）
     * 和内存里能取到的最小正值里取更小的那个，两个来源都不会漏。
     *
     * 回调参数 = 还有没有更早的消息。false 包括三种情况：演示会话（没有服务端历史）、
     * 服务端确实没有更早的了、以及**网络失败**（这种情况不写 exhausted，下次还能再试）。
     */
    suspend fun loadOlder(chatId: String, onDone: (Boolean) -> Unit = {}) {
        val convId = b.convIdOf(chatId)
        // 本地演示会话没有服务端历史可翻
        if (convId <= 0) { onDone(false); return }
        if (chatId in paging || chatId in exhausted) { onDone(false); return }
        val list = b.thread(chatId)
        val before = oldestServerId(convId, list)
        if (before <= 0L) { onDone(false); return }
        paging += chatId
        val fetched = runCatching { ChatApi.sync(since = 0, before = before) }.getOrNull()
        paging -= chatId
        if (fetched == null) { onDone(false); return }   // 网络失败：不记 exhausted，下次重试
        val page = fetched.filter { it.id > 0 && it.id < before && it.convId == convId }
        if (page.isEmpty()) { exhausted += chatId; onDone(false); return }
        // 去重：服务端可能把已经在内存里的消息再发一遍（重试、游标边界都会撞上）
        val known = list.mapTo(mutableSetOf()) { it.id }
        val added = page.filter { it.id !in known }.map { toMessage(it) }.sortedBy { it.id }
        if (added.isEmpty()) {
            // 一整页全是已经有了的：说明服务端这一段的 id 空间见底了，别再来回空转
            exhausted += chatId
            onDone(false)
            return
        }
        list.addAll(0, added)          // 插到头部；LazyColumn 按 key 锚定，视觉上不会跳
        s.messages?.save(convId, added)
        if (page.size < pageSize) exhausted += chatId
        onDone(page.size >= pageSize)
    }

    /** 这个会话「还该往前翻」的位置：最小服务端 id。0 表示翻不动。 */
    private suspend fun oldestServerId(convId: Int, list: List<Message>): Long {
        val inMemory = list.asSequence().map { it.id }.filter { it > 0L }.minOrNull() ?: 0L
        val inDb = s.messages?.firstId(convId) ?: 0L
        return when {
            inDb > 0L && inMemory > 0L -> minOf(inDb, inMemory)
            inDb > 0L -> inDb
            else -> inMemory
        }
    }

    /** boot 已经把好友列表带回来了，就不用再为「联系人」标签单独发一个请求。 */
    private var friendsLoaded = false

    /** 联系人目录按需加载：首屏不等它，进「联系人」页或需要选人的时候才拉。 */
    suspend fun ensureContacts(force: Boolean = false) {
        if (!s.remote) return
        if (!force && friendsLoaded) return
        if (!force && s.contacts.isNotEmpty()) return
        friendsLoaded = true
        // 这里必须用「真好友列表」，不能用全站用户目录：
        // 以前调 ChatApi.users()（空查询返回所有注册用户），于是每个人一注册/登录，
        // 就会出现在所有人的联系人里 —— 用户看到的就是「所有人默认都是我好友、还删不掉」。
        // 只拉「好友」。全站用户目录**不能**进联系人 —— 那会让每个人的联系人里
        // 凭空出现所有注册用户（用户报的「默认所有人都加了我好友」就是这么来的）。
        // 「和我有会话的人」由 remoteChat 里的 ensureContact 自动进来，所以列表不会空。
        // 想找没聊过的人加好友，走「新消息」里的搜索。
        ChatApi.friends()?.let { people.applyFriends(it) }
    }

    /**
     * 用户手动重试：把会话列表和历史重新拉一遍。
     * 失败的原因写进 [StoreState.loadError]，聊天页据此显示「载入失败」+ 重试按钮，
     * 而不是一句假的「还没有消息」。
     */
    suspend fun reload() {
        val convs = ChatApi.chats()
        if (convs == null) {
            s.loadError = "会话列表拉取失败（登录态失效或服务端报错）"
            Diag.error("reload", s.loadError!!)
            return
        }
        applyRemote(convs)
        val msgs = ChatApi.sync(s.lastMsgId)
        if (msgs == null) {
            s.loadError = ChatApi.lastSyncError ?: "消息拉取失败"
            Diag.error("reload", s.loadError!!)
            return
        }
        s.loadError = null
        applyMessages(msgs)
    }

    /**
     * One poll. Messages are cheap and go every tick; the conversation list (titles, members, last
     * line) is heavier and only every few ticks.
     */
    suspend fun pollOnce(full: Boolean = false) {
        if (!s.remote) return
        // 一次往返拿全：新消息 + 当前会话的撤回清单（+ 需要时带会话列表）。
        // 原来是 sync + recalls 两个请求，聊着天等于每轮多等一秒多。
        val activeConv = s.activeChat?.let { b.convIdOf(it) } ?: 0
        val r = ChatApi.poll(s.lastMsgId, activeConv, full)
        if (r == null) {
            s.loadError = ChatApi.lastSyncError ?: "消息拉取失败"
            return
        }
        val unknown = applyMessages(r.messages)
        s.loadError = if (r.error == null) null else r.error
        // 撤回是「已存在消息的状态变化」，sync 只会返回新消息，所以服务端单独给了清单
        if (activeConv > 0 && r.recalled.isNotEmpty()) {
            s.activeChat?.let { applyRecalls(it, r.recalled) }
        }
        r.chats?.let { applyRemote(it) }
        // 有新会话的消息进来、但我们手上没有这个会话时，下一轮（游标还在后面）会补上
        if (unknown > 0 && r.chats == null) ChatApi.chats()?.let { applyRemote(it) }
    }

    /**
     * 把服务端已撤回的消息在本地也标成「撤回了一条消息」。
     * 以前 recall 只在服务端把 deleted 置 1，而 sync 过滤 deleted=0，
     * 所以对端永远留着原消息 —— 撤回等于没撤回。
     */
    suspend fun syncRecalls(chatId: String) {
        if (!s.remote) return
        val conv = b.convIdOf(chatId)
        if (conv <= 0) return
        val ids = ChatApi.recalls(conv) ?: return
        applyRecalls(chatId, ids)
    }

    /** 把服务端给的撤回 id 落到本地消息上。轮询把清单合并在 poll 响应里，直接走这里，省一个往返。 */
    fun applyRecalls(chatId: String, ids: List<Long>) {
        if (ids.isEmpty()) return
        val set = ids.toHashSet()
        val list = b.thread(chatId)
        for (i in list.indices) {
            val m = list[i]
            if (!set.contains(m.id) || m.recalled) continue
            list[i] = m.copy(
                senderId = "system",
                text = "撤回了一条消息",
                kind = MsgKind.System,
                recalled = true,
            )
        }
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

    // ---- reset -----------------------------------------------------------------------------
    fun reset() {
        // 分页状态跟着账号走：换人登录后老的 exhausted 会让新会话翻不动历史
        paging.clear()
        exhausted.clear()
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
