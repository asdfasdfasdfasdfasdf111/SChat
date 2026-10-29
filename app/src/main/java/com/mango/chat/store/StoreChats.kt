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

    fun toggleMuteAll(id: String) {
        val chat = b.chat(id) ?: return
        val on = !chat.muteAll
        val conv = b.convIdOf(id)
        if (!s.remote || conv <= 0) {
            b.update(id) { it.copy(muteAll = on) }
            return
        }
        s.scope.launch {
            val err = ChatApi.groupActionError("muteall", conv, "on" to on)
            if (err.isEmpty()) {
                b.update(id) { it.copy(muteAll = on) }
            } else {
                s.banner = Incoming(id, if (on) "开启全员禁言失败" else "关闭全员禁言失败", err, ++s.seq)
            }
        }
    }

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

    /**
     * 设 / 取消管理员。服务端认下之后才改本地：界面显示一个服务端并不存在的管理员，
     * 比操作失败更糟 —— 对方其实拿不到管理入口，我却以为给了他权限。
     * memberId 是本地 "u<uid>"，服务端要的是 uid，所以先过一遍 contact(...).uid。
     */
    fun setAdmin(id: String, memberId: String, admin: Boolean) {
        val conv = b.convIdOf(id)
        val target = b.contact(memberId).uid
        if (!s.remote || conv <= 0 || target <= 0) {
            // 本地演示会话，或者还不知道对方的服务端 id：只有本地能改
            applyAdmin(id, memberId, admin)
            return
        }
        s.scope.launch {
            if (ChatApi.setAdmin(conv, target, admin)) {
                applyAdmin(id, memberId, admin)
            } else {
                s.banner = Incoming(
                    id,
                    if (admin) "设置管理员失败" else "取消管理员失败",
                    "服务端没有接受这次改动，检查网络或确认你仍是群主后再试",
                    ++s.seq,
                )
            }
        }
    }

    /** 改本地管理员名单 + 一条系统消息。只在服务端点头（或没有服务端）时调用。 */
    private fun applyAdmin(id: String, memberId: String, admin: Boolean) {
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

    /**
     * 退群。群主退群会被服务端 409 拒掉（必须先转让或解散），所以本地一律等服务端
     * 点头之后才删 —— 失败就什么都不动，只把服务端那句话原样提示出来。
     */
    fun leaveGroup(id: String) {
        val conv = b.convIdOf(id)
        if (!s.remote || conv <= 0) {
            dropChat(id)
            return
        }
        s.scope.launch {
            val error = ChatApi.groupActionError("leave", conv)
            if (error.isEmpty()) {
                s.hidden += id
                dropChat(id)
            } else {
                s.banner = Incoming(id, "退群失败", error, ++s.seq)
            }
        }
    }

    /** 真解散（只有群主）。成功才删掉本地会话；失败留在原地并说明原因。 */
    fun dissolveGroup(id: String, onDone: (Boolean) -> Unit = {}) {
        val conv = b.convIdOf(id)
        if (!s.remote || conv <= 0) {
            dropChat(id)
            onDone(true)
            return
        }
        s.scope.launch {
            val ok = ChatApi.dissolve(conv)
            if (ok) {
                s.hidden += id
                dropChat(id)
            } else {
                s.banner = Incoming(id, "解散失败", "只有群主能解散这个群；检查网络后再试", ++s.seq)
            }
            onDone(ok)
        }
    }

    /** 本地抹掉一条会话：列表、消息、输入状态。服务端那边由调用方负责。 */
    private fun dropChat(id: String) {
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
                    // 群管理状态也要一起活过冷启动：少了这几个字段，缓存画出来的群
                    // 会短暂显示「我是群主 / 没有公告 / 没有管理员」。
                    .put("ownerId", c.ownerId)
                    .put("adminIds", org.json.JSONArray(c.adminIds.toList()))
                    .put("announcement", c.announcement)
                    .put("bg", c.bg)
                    .put("muteAll", c.muteAll)
            )
        }
        arr.toString()
    }.getOrDefault("")

    /**
     * 联系人缓存。会话列表活过了冷启动、联系人却没有，界面就会拿会话里的 senderId
     * 去 contact() 找一个不存在的人 —— 这是「所有人名字都变成 you」的直接原因之一。
     */
    fun exportContacts(): String = runCatching {
        val arr = org.json.JSONArray()
        s.contacts.forEach { c ->
            arr.put(
                org.json.JSONObject()
                    .put("id", c.id).put("uid", c.uid).put("name", c.name)
                    .put("initials", c.initials).put("color", c.color.value.toLong())
                    .put("status", c.status).put("online", c.online)
                    .put("phone", c.phone).put("email", c.email).put("isFriend", c.isFriend)
            )
        }
        arr.toString()
    }.getOrDefault("")

    fun importContacts(json: String) {
        if (json.isBlank() || s.contacts.isNotEmpty()) return
        runCatching {
            val arr = org.json.JSONArray(json)
            val list = mutableListOf<Contact>()
            for (i in 0 until arr.length()) {
                val o = arr.optJSONObject(i) ?: continue
                val cid = o.optString("id")
                if (cid.isBlank()) continue
                list.add(
                    Contact(
                        id = cid,
                        name = o.optString("name"),
                        initials = o.optString("initials"),
                        color = Color(o.optLong("color")),
                        status = o.optString("status"),
                        online = o.optBoolean("online"),
                        phone = o.optString("phone"),
                        email = o.optString("email"),
                        uid = o.optInt("uid"),
                        isFriend = o.optBoolean("isFriend"),
                    )
                )
            }
            if (list.isNotEmpty()) s.contacts.addAll(list)
        }
    }

    fun importChats(json: String) {
        if (json.isBlank() || s.chats.isNotEmpty()) return
        val arr = runCatching { org.json.JSONArray(json) }.getOrNull() ?: return
        val list = mutableListOf<Chat>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            val members = mutableListOf<String>()
            o.optJSONArray("members")?.let { a -> for (j in 0 until a.length()) members.add(a.optString(j)) }
            val admins = mutableSetOf<String>()
            o.optJSONArray("adminIds")?.let { a ->
                for (j in 0 until a.length()) {
                    val who = a.optString(j)
                    if (who.isNotBlank()) admins.add(who)
                }
            }
            val group = o.optString("kind") == "group"
            list.add(
                Chat(
                    id = o.optString("id"),
                    convId = o.optInt("conv"),
                    kind = if (group) ChatKind.Group else ChatKind.Direct,
                    title = o.optString("title"),
                    initials = o.optString("initials"),
                    color = Color(o.optLong("color").toULong()),
                    memberIds = members,
                    // 老缓存里没有 ownerId：群聊读回来是空串（谁都不是群主），
                    // 绝不回落到「me」——那会让每个群都长出一套群主按钮。
                    ownerId = o.optString("ownerId").ifBlank { if (group) "" else "me" },
                    adminIds = admins,
                    announcement = o.optString("announcement"),
                    bg = o.optString("bg"),
                    muteAll = o.optBoolean("muteAll"),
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
