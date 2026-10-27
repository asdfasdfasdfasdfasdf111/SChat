package com.mango.chat.store

import androidx.compose.ui.graphics.Color
import com.mango.chat.core.*
import com.mango.chat.infra.media.ImageShrink
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.net.HPlus
import com.mango.chat.infra.transfer.BlobFetcher
import com.mango.chat.infra.transfer.ChunkTransfer
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.io.File

/** 发消息、撤回、转发、媒体上下行。 */
class StoreMessages(private val b: StoreBase) {
    private val s get() = b.s
    // ---- messaging -------------------------------------------------------------------------
    fun send(chatId: String, raw: String) {
        val text = raw.trim()
        if (text.isEmpty()) return
        val time = b.clock()
        val message = Message(s.nextId++, "me", text, time, "today", Delivery.Sent)
        b.thread(chatId).add(message)
        b.bump(chatId, message)
        scheduleReply(chatId, text)
    }

    fun sendPhoto(chatId: String) {
        val tints = listOf(Color(0xFF00ABA9), Color(0xFFFA6800), Color(0xFF6A00FF), Color(0xFF60A917))
        val message = Message(
            s.nextId++, "me", "from the studio", b.clock(), "today", Delivery.Sent,
            kind = MsgKind.Photo, tint = tints[(s.nextId % tints.size).toInt()],
        )
        b.thread(chatId).add(message)
        b.bump(chatId, message)
        scheduleReply(chatId, "photo")
    }

    fun sharePhoto(chatId: String, path: String, caption: String = "") {
        val message = Message(
            s.nextId++, "me", caption, b.clock(), "today", Delivery.Sent,
            kind = MsgKind.Photo, tint = Color(0xFF2A2A2A), path = path,
        )
        b.thread(chatId).add(message)
        b.bump(chatId, message)
        scheduleReply(chatId, "photo")
    }

    fun shareFile(chatId: String, path: String, name: String, size: Long) {
        val message = Message(
            s.nextId++, "me", name, b.clock(), "today", Delivery.Sent,
            kind = MsgKind.File, path = path, fileName = name, fileSize = size,
        )
        b.thread(chatId).add(message)
        b.bump(chatId, message)
        scheduleReply(chatId, "file")
    }

    fun sendVoice(chatId: String) {
        // 演示模式（没连服务端）才用假时长
        val message = Message(
            s.nextId++, "me", "", b.clock(), "today", Delivery.Sent,
            kind = MsgKind.Voice, voiceSeconds = 7 + (s.nextId % 20).toInt(),
        )
        b.thread(chatId).add(message)
        b.bump(chatId, message)
        scheduleReply(chatId, "voice")
    }

    /**
     * 发一条真录音。
     *
     * 跟图片同一条思路（见 docs/FEATURE-GAPS.md「语音 = 图片的同款管线」）：
     * 采集时就已经压成 32kbps/16kHz 单声道 AAC，这里不再转码，只做两件事——
     * 1) 把文件复制进 mediaDir 当本机缓存（杀进程还在，重播不用再从网上拉）；
     * 2) 走 ChunkTransfer 分块中转（不是附件通道），跟文件消息共用一条路。
     */
    fun sendVoiceFile(chatId: String, path: String, seconds: Int) {
        val conv = b.convIdOf(chatId)
        // 只有「本地演示会话」才退回假语音；真会话（有 convId）一律走服务端
        if (conv <= 0) {
            sendVoice(chatId)
            return
        }
        val clientId = java.util.UUID.randomUUID().toString()
        val source = File(path)
        // 录音文件本来在 cacheDir，系统随时会清掉。先复制进 mediaDir：
        // 一是本机「已有」，二是失败重试时原文件还在。
        val cached = s.mediaDir?.let { dir ->
            runCatching {
                dir.mkdirs()
                File(dir, "voice_${clientId.take(8)}.m4a").also { dest ->
                    if (dest.absolutePath == source.absolutePath) return@also
                    source.copyTo(dest, overwrite = true)
                }
            }.getOrNull()
        }
        val file = cached?.takeIf { it.length() > 0 } ?: source
        val local = Message(
            s.nextTemp--, "me", "", b.clock(), "today", Delivery.Sent,
            kind = MsgKind.Voice, voiceSeconds = seconds, path = file.absolutePath,
            fileName = file.name,
            fileSize = file.length(),
            // 媒体也必须带 clientId：后端 uniq_client(user_id, client_id) 上，空串同样占位，
            // 同一用户第二条媒体就会撞唯一键，两条 INSERT 全抛异常。
            clientId = clientId,
        )
        b.thread(chatId).add(local)
        b.bump(chatId, local)
        s.scope.launch {
            // 语音和普通文件一样走分块中转：服务器不长期保存，只有正在传的块
            val ref = ChunkTransfer.send(file) { pct -> markProgress(chatId, local.id, pct) }
            android.util.Log.d("SChatChunk", "语音走分块中转 → ${ref ?: "失败"}")
            val sent = if (ref == null) null else ChatApi.send(
                conv, "voice", text = "",
                filePath = ref,
                // 后缀必须是 .m4a：对端 fetchMedia 落盘时就靠它认出这是能播的音频
                fileName = file.name,
                fileSize = file.length(),
                clientId = local.clientId,
            )
            settle(chatId, local.id, sent, keepPath = file.absolutePath)
            if (sent == null) {
                // 语音不能静默消失：气泡留在屏幕上、标红、可点重试
                markFailed(chatId, local.id)
                android.util.Log.d("SChatChunk", "语音发送失败（本地缓存仍在 ${file.absolutePath}）")
            }
        }
    }

    /** 上传进度：只改自己这条临时消息，别的什么都不碰。 */
    private fun markProgress(chatId: String, messageId: Long, pct: Int) {
        val list = b.thread(chatId)
        val at = list.indexOfFirst { it.id == messageId }
        if (at >= 0) list[at] = list[at].copy(progress = pct)
    }

    /** 标失败，并且把 progress 清掉——否则气泡会一直显示「上传中 40%」而不是失败入口。 */
    private fun markFailed(chatId: String, messageId: Long) {
        val list = b.thread(chatId)
        val at = list.indexOfFirst { it.id == messageId }
        if (at >= 0) list[at] = list[at].copy(failed = true, progress = -1)
    }

    /** 失败重发：复用原来的 clientId，服务端幂等，重试多少次都只有一条。 */
    fun retryMessage(chatId: String, messageId: Long) {
        val list = b.thread(chatId)
        val i = list.indexOfFirst { it.id == messageId }
        if (i < 0) return
        val m = list[i]
        if (!m.failed) return
        list[i] = m.copy(failed = false, delivery = Delivery.Sending)
        val conv = b.convIdOf(chatId)
        if (!s.remote || conv <= 0) return
        s.scope.launch {
            // 媒体重试：原文件还在本地就重走一遍分块 + 发送（clientId 复用，服务端幂等去重）。
            // 语音、图片、文件都是这条路；以前只有语音能重发，图片/文件点了重试什么都不发生。
            if (m.kind != MsgKind.Text && m.kind != MsgKind.System &&
                m.path.startsWith("/") && File(m.path).exists()
            ) {
                val file = File(m.path)
                val cid = m.clientId.ifBlank { java.util.UUID.randomUUID().toString() }
                val ref = ChunkTransfer.send(file) { pct -> markProgress(chatId, messageId, pct) }
                val kindStr = when (m.kind) {
                    MsgKind.Voice -> "voice"
                    MsgKind.Photo -> "photo"
                    else -> "file"
                }
                val resent = if (ref == null) null else ChatApi.send(
                    conv, kindStr,
                    text = if (m.kind == MsgKind.Photo) m.text else "",
                    filePath = ref,
                    fileName = m.fileName.ifBlank { file.name },
                    fileSize = file.length(), clientId = cid,
                )
                if (resent == null) markFailed(chatId, messageId)
                else settle(chatId, messageId, resent, keepPath = file.absolutePath)
                return@launch
            }
            val sent = when (m.kind) {
                MsgKind.Text -> ChatApi.send(conv, "text", m.text, clientId = m.clientId)
                else -> null   // 其他媒体重发要原文件，先不自动重来
            }
            if (sent == null) {
                val at = list.indexOfFirst { it.id == messageId }
                if (at >= 0) list[at] = list[at].copy(failed = true)
            } else {
                settle(chatId, messageId, sent, keepPath = m.path)
            }
        }
    }

    /** 拉黑：对方的消息不再出现在我的同步结果里（服务端 sync 已过滤）。 */
    fun blockSender(chatId: String, messageId: Long) {
        val list = b.thread(chatId)
        val i = list.indexOfFirst { it.id == messageId }
        if (i < 0) return
        val m = list[i]
        if (m.fromMe) return
        val target = b.contact(m.senderId).uid
        if (target <= 0) return
        val name = b.contact(m.senderId).name
        list.add(b.system("已拉黑 $name，TA 的消息不会再出现", b.clock()))
        s.scope.launch {
            ChatApi.block(target, true)
            // 立刻把已加载的这个人发的消息清掉，不用等下次同步
            val keep = list.filterNot { !it.fromMe && b.contact(it.senderId).uid == target }
            if (keep.size != list.size) {
                list.clear()
                list.addAll(keep)
            }
        }
    }

    fun recall(chatId: String, messageId: Long) {
        val list = b.thread(chatId)
        val i = list.indexOfFirst { it.id == messageId }
        if (i < 0 || list[i].senderId != "me") return
        list[i] = Message(
            id = list[i].id, senderId = "system", text = "你撤回了一条消息",
            time = list[i].time, day = list[i].day, kind = MsgKind.System, recalled = true,
        )
        b.bumpPreview(chatId, "你撤回了一条消息", b.clock())
        if (s.remote && messageId > 0) s.scope.launch { ChatApi.recall(messageId) }
    }

    fun deleteMessage(chatId: String, messageId: Long) {
        val list = b.thread(chatId)
        list.removeAll { it.id == messageId }
        val last = list.lastOrNull { it.kind != MsgKind.System }
        b.bumpPreview(
            chatId,
            when {
                last == null -> "还没有消息"
                last.kind == MsgKind.File -> "📎 ${last.fileName}"
                last.kind == MsgKind.Photo -> "📷 图片"
                last.kind == MsgKind.Voice -> "🎤 语音"
                else -> last.text.ifBlank { "消息" }
            },
            last?.time ?: ""
        )
    }

    fun forward(message: Message, targetChatId: String) {
        val conv = b.convIdOf(targetChatId)
        if (!s.remote || conv <= 0) {
            // 本地演示会话：没有服务端可言，维持原来的本地拷贝
            val copy = message.copy(
                id = s.nextId++, senderId = "me", time = b.clock(), day = "today",
                delivery = Delivery.Sent, recalled = false,
            )
            b.thread(targetChatId).add(copy)
            b.bump(targetChatId, copy)
            return
        }
        // 真转发：按类型重走一遍发送链路，否则只有自己本机多一条，对方永远收不到。
        when (message.kind) {
            MsgKind.Text -> sendText(targetChatId, message.text)
            MsgKind.Photo -> if (message.path.isNotBlank()) {
                shareMedia(targetChatId, message.path, message.fileName, message.fileSize, photo = true)
            }
            MsgKind.File -> if (message.path.isNotBlank()) {
                shareMedia(
                    targetChatId, message.path,
                    message.fileName.ifBlank { "文件" }, message.fileSize, photo = false
                )
            }
            MsgKind.Voice -> if (message.path.isNotBlank()) {
                sendVoiceFile(targetChatId, message.path, message.voiceSeconds)
            }
            MsgKind.System -> Unit
        }
    }

    fun sendText(chatId: String, raw: String, quote: Message? = null) {
        val text = raw.trim()
        if (text.isEmpty()) return
        val conv = b.convIdOf(chatId)
        if (!s.remote || conv <= 0) {
            send(chatId, text)
            return
        }
        val local = Message(
            s.nextTemp--, "me", text, b.clock(), "today", Delivery.Sent,
            clientId = java.util.UUID.randomUUID().toString(),
            quoteId = quote?.id ?: 0,
            quoteText = quote?.text?.take(60) ?: "",
            quoteWho = quote?.let { if (it.fromMe) "我" else b.contact(it.senderId).name } ?: "",
        )
        b.thread(chatId).add(local)
        b.bump(chatId, local)
        s.scope.launch {
            val sent = ChatApi.send(conv, "text", text, clientId = local.clientId, quoteId = local.quoteId)
            settle(chatId, local.id, sent, keepPath = null)
        }
    }

    /** Photo or file: upload first, then the message carries the server-side path. */
    fun shareMedia(chatId: String, path: String, name: String, size: Long, photo: Boolean, skipCompress: Boolean = false) {
        val conv = b.convIdOf(chatId)
        if (!s.remote || conv <= 0) {
            if (photo) sharePhoto(chatId, path) else shareFile(chatId, path, name, size)
            return
        }
        val local = Message(
            s.nextTemp--, "me", if (photo) "" else name, b.clock(), "today", Delivery.Sent,
            kind = if (photo) MsgKind.Photo else MsgKind.File,
            tint = if (photo) Color(0xFF2A2A2A) else Color.Unspecified,
            path = path,
            fileName = if (photo) "" else name,
            fileSize = size,
            // 媒体同样要带 clientId，理由见 sendVoiceFile：空串在 uniq_client 上一样占位，
            // 同一用户第二条媒体就撞唯一键。clientId 存在 Message 上，重试时复用同一个值。
            clientId = java.util.UUID.randomUUID().toString(),
        )
        b.thread(chatId).add(local)
        b.bump(chatId, local)
        val uploadName = name.ifBlank { if (photo) "photo.jpg" else "file" }
        s.scope.launch {
            // 图片小、要能随时看 → 照旧上传，服务器留 5 天
            // 其他文件 → 分块中转，服务器只暂存正在传的块，不长期占存储
            val ref: String?
            var sentSize = size
            if (photo) {
                // 上传前压一遍；用户明确要原图就不压
                val cache = java.io.File(path).parentFile ?: java.io.File("/tmp")
                val shrunk = if (skipCompress) null else ImageShrink.forChat(java.io.File(path), cache)
                val toSend = shrunk?.file ?: java.io.File(path)
                val (stored, bytes) = ChatApi.upload(toSend, uploadName)
                if (shrunk != null && shrunk.bytes < shrunk.originalBytes) {
                    android.util.Log.d("SChatImage", "省了 ${shrunk.savedPercent}% 流量")
                }
                ref = stored
                if (bytes > 0) sentSize = bytes
            } else {
                ref = ChunkTransfer.send(File(path)) { pct ->
                    val at = b.thread(chatId).indexOfFirst { it.id == local.id }
                    if (at >= 0) b.thread(chatId)[at] = b.thread(chatId)[at].copy(progress = pct)
                }
                android.util.Log.d("SChatChunk", "文件走分块中转 → ${ref ?: "失败"}")
            }
            val sent = if (ref == null) null else ChatApi.send(
                conv,
                if (photo) "photo" else "file",
                text = "",
                filePath = ref,
                fileName = uploadName,
                fileSize = sentSize,
                clientId = local.clientId,
            )
            settle(chatId, local.id, sent, keepPath = path)
        }
    }

    /** Replace the optimistic bubble with the server's own id, or mark it as not sent. */
    private fun settle(chatId: String, tempId: Long, sent: ChatApi.Msg?, keepPath: String?) {
        val list = b.thread(chatId)
        val index = list.indexOfFirst { it.id == tempId }
        if (sent == null) {
            if (index >= 0) list[index] = list[index].copy(failed = true)
            return
        }
        s.lastMsgId = maxOf(s.lastMsgId, sent.id)
        if (index >= 0) {
            // 时间也以服务端为准：设备时钟和服务器差得远时，「今天/昨天」会分错组。
            val (sentTime, sentDay) = b.stampOf(sent.createdAt)
            list[index] = list[index].copy(
                id = sent.id,
                delivery = Delivery.Read,
                failed = false,
                time = sentTime.ifBlank { list[index].time },
                day = if (sentTime.isBlank()) list[index].day else sentDay,
                path = keepPath ?: list[index].path,
                fileName = list[index].fileName.ifBlank { sent.fileName },
                fileSize = if (list[index].fileSize > 0) list[index].fileSize else sent.fileSize,
            )
        }
    }

    /** Pull one attached file into local storage so a received photo can actually be shown. */
    fun fetchMedia(chatId: String, messageId: Long) {
        val dir = s.mediaDir ?: return
        val list = b.thread(chatId)
        val index = list.indexOfFirst { it.id == messageId }
        if (index < 0) return
        val message = list[index]
        if (message.path.isBlank() || File(message.path).exists()) return
        val remote = message.path
        val safe = message.fileName.ifBlank { "chat_$messageId" }
            .replace(Regex("[^A-Za-z0-9._-]"), "_")
            .ifBlank { "chat_$messageId" }
        // 语音必须带能认出来的音频后缀：老消息的 fileName 可能是空的或是 voice.mp4，
        // 落成无后缀文件时部分机型 MediaPlayer 会直接拒绝打开（setDataSource 就抛）。
        val named = if (message.kind == MsgKind.Voice &&
            !safe.lowercase().endsWith(".m4a") && !safe.lowercase().endsWith(".aac")
        ) safe.substringBeforeLast('.') + ".m4a" else safe
        val file = File(dir.apply { mkdirs() }, "${messageId}_$named")
        s.scope.launch {
            // 三种来源：分块中转 / 服务器上的图片（5 天）/ 老的单文件
            val ticket = ChunkTransfer.parse(remote)
            val ok = when {
                ticket != null -> ChunkTransfer.receive(ticket, file)
                BlobFetcher.hashOfPath(remote).length >= 16 -> BlobFetcher.fetch(BlobFetcher.hashOfPath(remote), file)
                else -> {
                    val bytes = HPlus.fetchBytes(remote) ?: return@launch
                    runCatching { file.writeBytes(bytes) }.isSuccess
                }
            }
            if (!ok) return@launch
            val at = list.indexOfFirst { it.id == messageId }
            if (at >= 0) list[at] = list[at].copy(path = file.absolutePath)
        }
    }

    // ---- internals -------------------------------------------------------------------------
    private fun scheduleReply(chatId: String, text: String) {
        val chat = b.chat(chatId) ?: return
        val responder = if (chat.isGroup) chat.memberIds.randomOrNull() ?: return else chat.memberIds.firstOrNull() ?: return
        s.pending[chatId] = (s.pending[chatId] ?: 0) + 1
        s.scope.launch {
            try {
                delay(560)
                s.typing[chatId] = responder
                delay(1250L + (0..850).random())
                val index = s.replyIndex.getOrDefault(chatId, 0)
                s.replyIndex[chatId] = index + 1
                val reply = Replies.pick(text, index)
                val time = b.clock()
                val message = Message(s.nextId++, responder, reply, time)
                b.thread(chatId).add(message)
                // The receipt is the reply: until the other side answers, the message says sent.
                val list = b.thread(chatId)
                for (i in list.indices) {
                    val m = list[i]
                    if (m.fromMe && m.delivery == Delivery.Sent) list[i] = m.copy(delivery = Delivery.Read)
                }
                b.bump(chatId, message, unread = if (s.activeChat == chatId) 0 else 1)
                if (s.activeChat != chatId) s.banner = Incoming(chatId, chat.title, reply, ++s.seq)
            } finally {
                val left = (s.pending[chatId] ?: 1) - 1
                s.pending[chatId] = left
                s.typing[chatId] = if (left > 0) responder else null
            }
        }
    }
}
