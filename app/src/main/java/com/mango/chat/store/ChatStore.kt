package com.mango.chat.store

import androidx.compose.runtime.Stable
import androidx.compose.runtime.snapshots.SnapshotStateList
import androidx.compose.ui.graphics.Color
import com.mango.chat.core.*
import com.mango.chat.infra.net.ChatApi
import kotlinx.coroutines.CoroutineScope
import java.io.File

/**
 * 门面：对外 API 与拆之前的 ChatStore 完全一致，一个签名都没变 —— 十几个 UI 文件还在按
 * `store.xxx(...)` 调用它。内部按域委托给 store/ 下的子 Store，真正的状态在 [StoreState]。
 */
@Stable
class ChatStore(
    scope: CoroutineScope,
    mediaDir: File? = null,
) {
    val state = StoreState(scope, mediaDir)

    private val base = StoreBase(state)
    private val people = StorePeople(base)
    private val syncOps = StoreSync(base, people)
    private val chatOps = StoreChats(base, syncOps)
    private val msgOps = StoreMessages(base)
    private val feedOps = StoreFeed(base, people)
    private val searchOps = StoreSearch(base)

    // ---- 原来直接暴露的属性：读写都还在（banner / activeChat 只读，写入由方法负责）-----------
    val contacts get() = state.contacts
    val chats get() = state.chats
    val requests get() = state.requests
    val posts get() = state.posts
    val hotPosts get() = state.hotPosts
    val typing get() = state.typing

    val banner get() = state.banner
    val activeChat get() = state.activeChat

    val myUid: Int get() = state.myUid
    var myName: String
        get() = state.myName
        set(value) { state.myName = value }
    val remote: Boolean get() = state.remote

    /** 当前同步游标。前台服务用它续上进度，避免每次重启都从 0 重拉一遍。 */
    val lastMsgId: Long get() = state.lastMsgId

    /** 消息没拉到的原因（null = 正常）。空态用它区分「真没有」和「没拉到」。 */
    val loadError: String? get() = state.loadError

    // ---- 记忆 / 查找（原样转发给 StoreBase） ----------------------------------------------
    fun contact(id: String): Contact = base.contact(id)
    fun chat(id: String): Chat? = base.chat(id)
    fun thread(chatId: String): SnapshotStateList<Message> = base.thread(chatId)
    fun directChatWith(contactId: String): String = base.directChatWith(contactId)
    fun senderName(chat: Chat, senderId: String): String = base.senderName(chat, senderId)
    fun senderInitials(senderId: String): String = base.senderInitials(senderId)
    fun senderColor(senderId: String): Color = base.senderColor(senderId)
    fun canManage(chat: Chat): Boolean = base.canManage(chat)
    fun isOwner(chat: Chat): Boolean = base.isOwner(chat)
    fun chatIdFor(convId: Int): String = base.chatIdFor(convId)
    fun convIdOf(chatId: String): Int = base.convIdOf(chatId)

    // ---- 会话列表与群管理 --------------------------------------------------------------
    fun openChat(id: String) = chatOps.openChat(id)
    fun closeChat(id: String) = chatOps.closeChat(id)
    fun clearBanner() = chatOps.clearBanner()
    fun markRead(id: String) = chatOps.markRead(id)
    fun togglePin(id: String) = chatOps.togglePin(id)
    fun toggleMute(id: String) = chatOps.toggleMute(id)
    fun toggleMuteAll(id: String) = chatOps.toggleMuteAll(id)
    fun deleteChat(id: String) = chatOps.deleteChat(id)
    fun clearHistory(id: String) = chatOps.clearHistory(id)
    fun renameChat(id: String, name: String) = chatOps.renameChat(id, name)
    fun setAnnouncement(id: String, text: String) = chatOps.setAnnouncement(id, text)
    fun addMembers(id: String, memberIds: List<String>) = chatOps.addMembers(id, memberIds)
    fun removeMember(id: String, memberId: String) = chatOps.removeMember(id, memberId)
    fun setAdmin(id: String, memberId: String, admin: Boolean) = chatOps.setAdmin(id, memberId, admin)
    fun transferOwner(id: String, memberId: String) = chatOps.transferOwner(id, memberId)
    fun setChatBg(id: String, bg: String) = chatOps.setChatBg(id, bg)
    fun leaveGroup(id: String) = chatOps.leaveGroup(id)
    fun dissolveGroup(id: String, onDone: (Boolean) -> Unit = {}) = chatOps.dissolveGroup(id, onDone)
    fun exportChats(): String = chatOps.exportChats()
    fun importChats(json: String) = chatOps.importChats(json)
    fun createGroup(title: String, memberIds: List<String>, onCreated: (String?) -> Unit) = chatOps.createGroup(title, memberIds, onCreated)

    // ---- 发消息 / 撤回 / 转发 / 媒体 ----------------------------------------------------
    fun send(chatId: String, raw: String) = msgOps.send(chatId, raw)
    fun sendPhoto(chatId: String) = msgOps.sendPhoto(chatId)
    fun sharePhoto(chatId: String, path: String, caption: String = "") = msgOps.sharePhoto(chatId, path, caption)
    fun shareFile(chatId: String, path: String, name: String, size: Long) = msgOps.shareFile(chatId, path, name, size)
    fun sendVoice(chatId: String) = msgOps.sendVoice(chatId)
    fun sendVoiceFile(chatId: String, path: String, seconds: Int) = msgOps.sendVoiceFile(chatId, path, seconds)
    fun retryMessage(chatId: String, messageId: Long) = msgOps.retryMessage(chatId, messageId)
    fun blockSender(chatId: String, messageId: Long) = msgOps.blockSender(chatId, messageId)
    fun recall(chatId: String, messageId: Long) = msgOps.recall(chatId, messageId)
    fun deleteMessage(chatId: String, messageId: Long) = msgOps.deleteMessage(chatId, messageId)
    fun forward(message: Message, targetChatId: String) = msgOps.forward(message, targetChatId)
    fun sendText(chatId: String, raw: String, quote: Message? = null) = msgOps.sendText(chatId, raw, quote)
    fun shareMedia(chatId: String, path: String, name: String, size: Long, photo: Boolean, skipCompress: Boolean = false) = msgOps.shareMedia(chatId, path, name, size, photo, skipCompress)
    fun fetchMedia(chatId: String, messageId: Long) = msgOps.fetchMedia(chatId, messageId)

    // ---- 联系人 / 好友申请 / 备注 / 举报 --------------------------------------------------
    suspend fun refreshRequests() = people.refreshRequests()
    fun acceptRequest(index: Int) = people.acceptRequest(index)
    fun declineRequest(index: Int) = people.declineRequest(index)
    fun applyContacts(list: List<ChatApi.Member>) = people.applyContacts(list)
    suspend fun setRemark(userId: Int, text: String) = people.setRemark(userId, text)
    suspend fun loadRemarks() = people.loadRemarks()
    fun remarkOf(userId: Int): String = people.remarkOf(userId)
    suspend fun submitReport(kind: String, target: String, reason: String): String = people.submitReport(kind, target, reason)

    // ---- 动态流 -------------------------------------------------------------------
    suspend fun refreshHot() = feedOps.refreshHot()
    suspend fun refreshPosts() = feedOps.refreshPosts()
    fun addPost(text: String, imagePath: String = "", onDone: () -> Unit = {}) = feedOps.addPost(text, imagePath, onDone)
    fun toggleLike(postId: Long) = feedOps.toggleLike(postId)
    fun addComment(postId: Long, text: String) = feedOps.addComment(postId, text)

    // ---- 搜索 --------------------------------------------------------------------
    fun search(raw: String): List<SearchHit> = searchOps.search(raw)
    suspend fun remoteSearch(q: String): List<SearchHit> = searchOps.remoteSearch(q)

    // ---- 服务端会话映射与轮询 ------------------------------------------------------------
    fun applyRemote(list: List<ChatApi.Conv>) = syncOps.applyRemote(list)
    fun applyMessages(msgs: List<ChatApi.Msg>): Int = syncOps.applyMessages(msgs)
    suspend fun startSession(fallbackUid: Int) = syncOps.startSession(fallbackUid)
    suspend fun ensureContacts(force: Boolean = false) = syncOps.ensureContacts(force)
    suspend fun pollOnce(full: Boolean = false) = syncOps.pollOnce(full)
    suspend fun reload() = syncOps.reload()
    fun openDirect(contactId: String, onOpen: (String) -> Unit) = syncOps.openDirect(contactId, onOpen)
    /**
     * 聊天界面上翻：往会话头部再插一页更早的消息（每页 50 条）。
     * 回调参数 = 还有没有更早的；false 时界面显示「没有更早的消息了」。
     */
    suspend fun loadOlder(chatId: String, onDone: (Boolean) -> Unit = {}) = syncOps.loadOlder(chatId, onDone)

    fun exportContacts(): String = chatOps.exportContacts()
    fun importContacts(json: String) = chatOps.importContacts(json)

    val blocked get() = people.blocked
    suspend fun removeFriend(userId: Int) = people.removeFriend(userId)
    suspend fun loadBlocks() = people.loadBlocks()
    suspend fun unblock(userId: Int) = people.unblock(userId)
    fun reset() = syncOps.reset()
}
