package com.mango.chat.store

import androidx.compose.ui.graphics.Color
import com.mango.chat.core.*
import com.mango.chat.infra.net.ChatApi
import kotlinx.coroutines.launch

/** 会话列表与群管理：打开/关闭、未读、置顶、免打扰、改名、成员、转让、导入导出。 */
class StoreChats(
    private val b: StoreBase,
    private val sync: StoreSync,
) {
    private val s get() = b.s
    // ---- opening ---------------------------------------------------------------------------
    fun openChat(id: String) {
        s.activeChat = id
        markRead(id)
    }

    fun closeChat(id: String) {
        if (s.activeChat == id) s.activeChat = null
    }

    fun clearBanner() {
        s.banner = null
    }

    fun markRead(id: String) {
        val i = s.chats.indexOfFirst { it.id == id }
        if (i >= 0 && s.chats[i].unread != 0) s.chats[i] = s.chats[i].copy(unread = 0)
    }

    // ---- chat list actions -----------------------------------------------------------------
    fun togglePin(id: String) = b.update(id) { it.copy(pinned = !it.pinned) }

    fun toggleMute(id: String) = b.update(id) { it.copy(muted = !it.muted) }

    fun toggleMuteAll(id: String) = b.update(id) { it.copy(muteAll = !it.muteAll) }

    fun deleteChat(id: String) {
        s.hidden += id
        s.chats.removeAll { it.id == id }
        s.threads.remove(id)
        s.typing.remove(id)
    }

    fun clearHistory(id: String) {
        b.thread(id).clear()
        b.update(id) { it.copy(preview = "还没有消息", unread = 0) }
    }

    fun renameChat(id: String, name: String) {
        val trimmed = name.trim()
        if (trimmed.isEmpty()) return
        val initials = trimmed.split(Regex("\\s+")).take(2).joinToString("") { it.first().uppercase() }
        b.update(id) { it.copy(title = trimmed, initials = initials) }
        b.thread(id).add(b.system("你把群名改为“$trimmed”", b.clock()))
        b.bumpPreview(id, "你修改了群名", b.clock())
        val conv = b.convIdOf(id)
        if (s.remote && conv > 0) s.scope.launch { ChatApi.groupAction("rename", conv, "title" to trimmed) }
    }

    fun setAnnouncement(id: String, text: String) {
        val trimmed = text.trim()
        b.update(id) { it.copy(announcement = trimmed) }
        b.thread(id).add(b.system("你更新了群公告", b.clock()))
        b.bumpPreview(id, "你更新了群公告", b.clock())
        val conv = b.convIdOf(id)
        if (s.remote && conv > 0) s.scope.launch { ChatApi.groupAction("announce", conv, "text" to trimmed) }
    }

    fun addMembers(id: String, memberIds: List<String>) {
        if (memberIds.isEmpty()) return
        b.update(id) { it.copy(memberIds = (it.memberIds + memberIds).distinct()) }
        b.thread(id).add(b.system("你邀请 ${memberIds.joinToString("、") { b.contact(it).name.substringBefore(' ') }} 加入群聊", b.clock()))
        b.bumpPreview(id, "你邀请了 ${memberIds.size} 人", b.clock())
        val conv = b.convIdOf(id)
        val uids = memberIds.mapNotNull { b.contact(it).uid.takeIf { u -> u > 0 } }
        if (s.remote && conv > 0 && uids.isNotEmpty()) {
            s.scope.launch { ChatApi.groupAction("addmembers", conv, "members" to uids.joinToString(",")) }
        }
    }

    fun removeMember(id: String, memberId: String) {
        b.update(id) {
            it.copy(
                memberIds = it.memberIds - memberId,
                adminIds = it.adminIds - memberId,
            )
        }
        b.thread(id).add(b.system("你把 ${b.contact(memberId).name.substringBefore(' ')} 移出了群聊", b.clock()))
        b.bumpPreview(id, "你移出了一位成员", b.clock())
        val conv = b.convIdOf(id)
        val target = b.contact(memberId).uid
        if (s.remote && conv > 0 && target > 0) {
            s.scope.launch { ChatApi.groupAction("kick", conv, "user_id" to target) }
        }
    }

    fun setAdmin(id: String, memberId: String, admin: Boolean) {
        b.update(id) {
            it.copy(adminIds = if (admin) it.adminIds + memberId else it.adminIds - memberId)
        }
        val name = b.contact(memberId).name.substringBefore(' ')
        b.thread(id).add(b.system(if (admin) "你把 $name 设为管理员" else "你取消了 $name 的管理员", b.clock()))
        b.bumpPreview(id, if (admin) "你把 $name 设为管理员" else "你取消了一位管理员", b.clock())
    }

    fun transferOwner(id: String, memberId: String) {
        b.update(id) { it.copy(ownerId = memberId, adminIds = it.adminIds + "me") }
        val name = b.contact(memberId).name.substringBefore(' ')
        b.thread(id).add(b.system("你把群主转让给了 $name", b.clock()))
        b.bumpPreview(id, "群主已转让", b.clock())
        val conv = b.convIdOf(id)
        val target = b.contact(memberId).uid
        if (s.remote && conv > 0 && target > 0) {
            s.scope.launch { ChatApi.groupAction("transfer", conv, "user_id" to target) }
        }
    }

    /** 改会话背景：本地立刻生效，再对齐服务端。 */
    fun setChatBg(id: String, bg: String) {
        b.update(id) { it.copy(bg = bg) }
        val conv = b.convIdOf(id)
        if (s.remote && conv > 0) s.scope.launch { ChatApi.setBg(conv, bg) }
    }

    fun leaveGroup(id: String) {
        val conv = b.convIdOf(id)
        if (s.remote && conv > 0) {
            s.hidden += id
            s.scope.launch { ChatApi.groupAction("leave", conv) }
        }
        s.chats.removeAll { it.id == id }
        s.threads.remove(id)
        s.typing.remove(id)
    }

    // ---- 首屏缓存 -------------------------------------------------------------------------
    // 这台主机每次冷启动都要重新过 slowAES 挑战，串行请求要十几秒。先把上次的会话列表画出来，
    // 用户立刻看到东西，网络回来再替换——「快」的观感来自这里，不是靠请求更快。
    fun exportChats(): String = runCatching {
        val arr = org.json.JSONArray()
        s.chats.forEach { c ->
            arr.put(
                org.json.JSONObject()
                    .put("id", c.id).put("conv", c.convId)
                    .put("kind", if (c.isGroup) "group" else "direct")
                    .put("title", c.title).put("initials", c.initials)
                    .put("color", c.color.value.toLong())
                    .put("avatar", c.avatar).put("preview", c.preview).put("time", c.time)
                    .put("unread", c.unread).put("pinned", c.pinned).put("muted", c.muted)
                    .put("members", org.json.JSONArray(c.memberIds))
            )
        }
        arr.toString()
    }.getOrDefault("")

    fun importChats(json: String) {
        if (json.isBlank() || s.chats.isNotEmpty()) return
        val arr = runCatching { org.json.JSONArray(json) }.getOrNull() ?: return
        val list = mutableListOf<Chat>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            val members = mutableListOf<String>()
            o.optJSONArray("members")?.let { a -> for (j in 0 until a.length()) members.add(a.optString(j)) }
            list.add(
                Chat(
                    id = o.optString("id"),
                    convId = o.optInt("conv"),
                    kind = if (o.optString("kind") == "group") ChatKind.Group else ChatKind.Direct,
                    title = o.optString("title"),
                    initials = o.optString("initials"),
                    color = Color(o.optLong("color").toULong()),
                    memberIds = members,
                    pinned = o.optBoolean("pinned"),
                    muted = o.optBoolean("muted"),
                    unread = o.optInt("unread"),
                    preview = o.optString("preview"),
                    time = o.optString("time"),
                    avatar = o.optString("avatar"),
                )
            )
        }
        if (list.isNotEmpty()) s.chats.addAll(list)
    }

    fun createGroup(title: String, memberIds: List<String>, onCreated: (String?) -> Unit) {
        val trimmed = title.trim()
        if (trimmed.isEmpty() || memberIds.isEmpty()) {
            onCreated(null)
            return
        }
        if (!s.remote) {
            onCreated(b.localGroup(trimmed, memberIds))
            return
        }
        val uids = memberIds.mapNotNull { id -> b.contact(id).uid.takeIf { it > 0 } }.distinct()
        if (uids.isEmpty()) {
            onCreated(null)
            return
        }
        s.scope.launch {
            val convId = ChatApi.group(trimmed, uids)
            if (convId == null) {
                onCreated(null)
                return@launch
            }
            val members = listOf(ChatApi.Member(s.myUid, "")) +
                uids.map { ChatApi.Member(it, b.contact(b.contactIdFor(it)).name) }
            val conv = ChatApi.Conv(
                id = convId, kind = "group", title = trimmed, ownerId = s.myUid,
                lastText = "群聊已创建", lastKind = "system", lastAt = "",
                members = members, peerId = 0, peerName = "", peerAvatar = "",
            )
            sync.remoteChat(conv, null)?.let { chat ->
                if (s.chats.none { it.id == chat.id }) s.chats.add(0, chat)
            }
            onCreated(b.chatIdFor(convId))
            ChatApi.sync(s.lastMsgId)?.let { sync.applyMessages(it) }
        }
    }
}
