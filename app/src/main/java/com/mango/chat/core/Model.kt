package com.mango.chat.core

import androidx.compose.runtime.Immutable
import androidx.compose.ui.graphics.Color

// ---------------------------------------------------------------------------------------------
// Model
// ---------------------------------------------------------------------------------------------

data class Contact(
    val id: String,
    val name: String,
    val initials: String,
    val color: Color,
    val status: String,
    val online: Boolean,
    val phone: String,
    val email: String,
    /** 服务端的 users.id；0 表示这个人只存在于本地演示数据里，不能真的给他发消息。 */
    val uid: Int = 0,
    /** 论坛那边的头像相对路径（backend/uploads/avatars/xxx.jpg），空就是没设置。 */
    val avatar: String = "",
    /**
     * 是不是真好友（chat_friends 双向表里存在）。
     * false 只代表「站内有这个人」，可以发好友申请，但还不是好友。
     */
    val isFriend: Boolean = false,
)

enum class ChatKind { Direct, Group }

@Immutable
data class Chat(
    val id: String,
    /** 服务端会话 id；0 表示这条会话只在本地。真发送必须有它。 */
    val convId: Int = 0,
    /** 对端的论坛头像路径；群聊为空，仍用色块。 */
    val avatar: String = "",
    /** 会话背景：空=默认，"#RRGGBB"=纯色，其余=图片相对路径。 */
    val bg: String = "",
    val kind: ChatKind,
    val title: String,
    val initials: String,
    val color: Color,
    val memberIds: List<String> = emptyList(),
    val ownerId: String = "me",
    val adminIds: Set<String> = emptySet(),
    val announcement: String = "",
    val muted: Boolean = false,
    val pinned: Boolean = false,
    val unread: Int = 0,
    val preview: String = "",
    val time: String = "",
    val muteAll: Boolean = false,
    val created: String = "",
) {
    val isGroup: Boolean get() = kind == ChatKind.Group
}

enum class Delivery { Sending, Sent, Read }

enum class MsgKind { Text, Photo, Voice, File, System }

@Immutable
data class Message(
    val id: Long,
    val senderId: String,
    val text: String,
    val time: String,
    val day: String = "today",
    val delivery: Delivery = Delivery.Read,
    val kind: MsgKind = MsgKind.Text,
    val tint: Color = Color.Unspecified,
    val voiceSeconds: Int = 0,
    val path: String = "",
    /** 发送方给的同网直连地址，空表示只能走服务器。 */
    val p2p: String = "",
    /** 客户端消息 ID：弱网重试时服务端靠它去重，避免同一句发三遍。 */
    val clientId: String = "",
    /** 上传进度 0..100，只有自己正在发的媒体消息会用到。 */
    val progress: Int = -1,
    /** 引用回复：被引的那条消息 id 和摘要。 */
    val quoteId: Long = 0,
    val quoteText: String = "",
    val quoteWho: String = "",
    val fileName: String = "",
    val fileSize: Long = 0,
    val recalled: Boolean = false,
    /** 真的发出去了吗：网络失败时气泡要诚实地保留在屏幕上并标出来。 */
    val failed: Boolean = false,
) {
    val fromMe: Boolean get() = senderId == "me"
}

data class Incoming(val chatId: String, val title: String, val text: String, val seq: Long)

data class FriendRequest(val contact: Contact, val note: String, val requestId: Int = 0)

@Immutable
data class Comment(val authorId: String, val text: String)

@Immutable
data class Post(
    val id: Long,
    val authorId: String,
    val text: String,
    val tint: Color?,
    val time: String,
    val likes: Int,
    val liked: Boolean = false,
    val comments: List<Comment> = emptyList(),
    /** 图片的相对路径（backend/uploads/attachments/xxx），空就是纯文字。 */
    val imagePath: String = "",
)

enum class HitKind { Person, Group, Message }

data class SearchHit(
    val kind: HitKind,
    val title: String,
    val subtitle: String,
    val chatId: String? = null,
    val contactId: String? = null,
    val messageId: Long? = null,
)
