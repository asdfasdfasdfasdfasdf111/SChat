package com.mango.chat.store

import androidx.compose.runtime.mutableStateListOf
import com.mango.chat.core.*
import com.mango.chat.infra.net.ChatApi
import kotlinx.coroutines.launch

/** 联系人、好友申请、备注名、举报。 */
class StorePeople(private val b: StoreBase) {
    private val s get() = b.s
    // ---- 黑名单 ---------------------------------------------------------------------------
    /** 被我拉黑的用户（服务端 id）。拉黑是单向的，这里只存我拉黑的人。 */
    val blocked = mutableStateListOf<Int>()

    /** 拉一次黑名单（进黑名单页时）。 */
    suspend fun loadBlocks() {
        if (!s.remote) return
        val list = ChatApi.blockList() ?: return
        blocked.clear()
        blocked.addAll(list)
    }

    /** 解除拉黑。后端 block 端点本来就支持 on=false，以前前端从没调过。 */
    suspend fun unblock(userId: Int): Boolean {
        if (userId <= 0) return false
        val ok = ChatApi.block(userId, on = false)
        if (ok) blocked.remove(userId)
        return ok
    }

    // ---- friend requests -------------------------------------------------------------------
    /** 拉一次待处理的好友申请（登录后、进申请页时）。 */
    suspend fun refreshRequests() {
        if (!s.remote) return
        val list = ChatApi.requests() ?: return
        applyRequests(list)
    }

    /** 把一批好友申请灌进状态。单独抽出来，是为了让 boot 的合并响应能直接复用，不再多发一个请求。 */
    fun applyRequests(list: List<ChatApi.FriendReq>) {
        s.requests.clear()
        list.forEach { r ->
            val c = ensureContact(r.fromId, r.username, r.avatar)
            s.requests.add(FriendRequest(c, r.note, r.id))
        }
    }

    fun acceptRequest(index: Int) {
        val request = s.requests.getOrNull(index) ?: return
        s.requests.removeAt(index)
        s.scope.launch {
            ChatApi.acceptFriend(request.requestId)
            // 成了好友，联系人要跟着变
            ChatApi.users()?.let { applyContacts(it) }
        }
    }

    fun declineRequest(index: Int) {
        val request = s.requests.getOrNull(index) ?: return
        s.requests.removeAt(index)
        s.scope.launch { ChatApi.declineFriend(request.requestId) }
    }

    /** A person seen on the server is a contact even before the directory knows them. */
    internal fun ensureContact(uid: Int, name: String, avatar: String = "", isFriend: Boolean = false): Contact {
        val id = b.contactIdFor(uid)
        val known = s.contacts.firstOrNull { it.id == id }
        if (known != null) {
            // 头像可能后补上来（用户换了论坛头像），有值就更新
            if (avatar.isNotBlank() && known.avatar != avatar) {
                val updated = known.copy(avatar = avatar)
                s.contacts[s.contacts.indexOf(known)] = updated
                return updated
            }
            // 已经是好友的话，这次拉目录也别把标记冲掉
            if (isFriend && !known.isFriend) {
                val updated = known.copy(isFriend = true)
                s.contacts[s.contacts.indexOf(known)] = updated
                return updated
            }
            return known
        }
        val label = name.ifBlank { "用户 $uid" }
        val contact = Contact(
            id = id, name = label, initials = b.initialsOf(label), color = b.colorFor("u:$uid"),
            status = "", online = false, phone = "", email = "", uid = uid, avatar = avatar,
            isFriend = isFriend,
        )
        s.contacts.add(contact)
        return contact
    }

    /** The people you can actually message: the server's directory, not the demo address book. */
    /** 好友列表：标记 isFriend=true，并把已经不在好友里的标记清掉。 */
    fun applyFriends(list: List<ChatApi.Member>) {
        val ids = list.map { it.id }.toSet()
        val updated = s.contacts.map { c ->
            if (c.uid <= 0) c else c.copy(isFriend = c.uid in ids)
        }
        s.contacts.clear()
        s.contacts.addAll(updated)
        list.forEach { ensureContact(it.id, it.username, it.avatar, isFriend = true) }
    }

    /** 站内用户目录：全部加进来但 isFriend=false，可以发申请但不是好友。 */
    fun applyDirectory(list: List<ChatApi.Member>) {
        list.forEach { ensureContact(it.id, it.username, it.avatar, isFriend = false) }
    }

    fun applyContacts(list: List<ChatApi.Member>) {
        val next = list.map { ensureContact(it.id, it.username, it.avatar) }
        val nextIds = next.map { it.id }.toSet()
        // 只保留「好友」和「我确实跟他有会话」的人。以前无条件保留所有 uid>0 的联系人，
        // 于是历史遗留的全站用户永远清不掉。
        val inChats = s.chats.flatMap { it.memberIds }.toSet()
        val extra = s.contacts.filter { it.uid > 0 && it.id !in nextIds && it.id in inChats }
        s.contacts.clear()
        s.contacts.addAll(next + extra)
    }

    /** 删除好友：双向解除，之后对方从联系人里消失。 */
    suspend fun removeFriend(userId: Int): Boolean {
        if (userId <= 0) return false
        val ok = ChatApi.unfriend(userId)
        if (ok) {
            val id = b.contactIdFor(userId)
            s.contacts.removeAll { it.id == id }
        }
        return ok
    }

    // ---- 备注名 / 举报 / 服务端搜消息 --------------------------------------------------------
    /**
     * 设置备注名。空串等于清除。服务端认下之后才改本地，失败只提示不动数据——
     * 让界面显示一个服务器上并不存在的备注是最坏的结果。
     */
    suspend fun setRemark(userId: Int, text: String) {
        val clean = text.trim().take(32)
        if (userId <= 0) return
        if (!ChatApi.remark(userId, clean)) {
            val cid = s.chats.firstOrNull {
                it.kind == ChatKind.Direct && it.memberIds.contains(b.contactIdFor(userId))
            }?.id
            s.banner = Incoming(cid ?: "", "备注", "备注没能保存，检查网络后再试", ++s.seq)
            return
        }
        if (clean.isEmpty()) s.remarks.remove(userId) else s.remarks[userId] = clean
    }

    /** 启动时拉一次全部备注；失败就保持现状，不把已有备注清掉。 */
    suspend fun loadRemarks() {
        if (!s.remote) return
        val map = ChatApi.remarks() ?: return
        applyRemarks(map)
    }

    /** 同 applyRequests：让 boot 的合并响应能直接灌进来。 */
    fun applyRemarks(map: Map<Int, String>) {
        s.remarks.clear()
        map.forEach { (uid, text) -> if (uid > 0 && text.isNotBlank()) s.remarks[uid] = text }
    }

    /** 我对这个人的备注；没设过返回空串，调用方回落到原昵称。 */
    fun remarkOf(userId: Int): String = s.remarks[userId] ?: ""

    /** 举报。成功返回空串，失败返回可以直接显示的错误文本（24 小时内重复举报也算成功）。 */
    suspend fun submitReport(kind: String, target: String, reason: String): String {
        val id = target.trim()
        if (id.isEmpty()) return "对象无效"
        return ChatApi.report(kind, id, reason.trim().take(500))
    }
}
