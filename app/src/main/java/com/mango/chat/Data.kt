package com.mango.chat

import androidx.compose.runtime.Immutable
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.SnapshotStateList
import androidx.compose.ui.graphics.Color
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.io.File
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.LocalTime
import java.time.format.DateTimeFormatter
import com.mango.chat.infra.media.ImageShrink
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.net.HPlus
import com.mango.chat.infra.transfer.BlobFetcher
import com.mango.chat.infra.transfer.ChunkTransfer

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

// ---------------------------------------------------------------------------------------------
// Demo data
// ---------------------------------------------------------------------------------------------

object Sample {

    val me = Contact(
        id = "me", name = "you", initials = "ME", color = Color(0xFF1BA1E2),
        status = "在线", online = true, phone = "", email = ""
    )

    val contacts = listOf(
        Contact("maya", "Maya Chen", "MC", Color(0xFF00ABA9), "在工作室", true, "+1 415 555 0132", "maya@studio.co"),
        Contact("jonas", "Jonas Weber", "JW", Color(0xFF60A917), "在线", true, "+49 30 555 0187", "jonas@weber.dev"),
        Contact("priya", "Priya Raman", "PR", Color(0xFFAA00FF), "2 小时前在线", false, "+44 20 7946 0321", "priya@raman.io"),
        Contact("theo", "Theo Laurent", "TL", Color(0xFFFA6800), "通话中", true, "+33 1 55 55 0198", "theo@laurent.fr"),
        Contact("amara", "Amara Okafor", "AO", Color(0xFF008A00), "刚落地", true, "+234 803 555 0144", "amara@okafor.ng"),
        Contact("sofia", "Sofia Alvarez", "SA", Color(0xFFD80073), "离开", false, "+34 91 555 0126", "sofia@alvarez.es"),
        Contact("kenji", "Kenji Watanabe", "KW", Color(0xFF0050EF), "会议中", false, "+81 3 5555 0173", "kenji@watanabe.jp"),
        Contact("nina", "Nina Petrova", "NP", Color(0xFF6A00FF), "在线", true, "+7 495 555 0119", "nina@petrova.ru"),
        Contact("luca", "Luca Rossi", "LR", Color(0xFFE51400), "昨天在线", false, "+39 06 555 0158", "luca@rossi.it"),
        Contact("owen", "Owen Blake", "OB", Color(0xFFF0A30A), "离开", false, "+1 212 555 0164", "owen@blake.com"),
        Contact("hana", "Hana Kim", "HK", Color(0xFFF472D0), "在线", true, "+82 2 555 0122", "hana@kim.kr"),
        Contact("felix", "Felix Novak", "FN", Color(0xFF647687), "离线", false, "+43 1 555 0177", "felix@novak.at"),
    )

    val pendingContacts = listOf(
        Contact("iris", "Iris Fontaine", "IF", Color(0xFF825A2C), "想和你聊天", true, "+32 2 555 0148", "iris@fontaine.be"),
        Contact("marco", "Marco Silva", "MS", Color(0xFF76608A), "聚会上认识", true, "+351 21 555 0193", "marco@silva.pt"),
    )

    val chats = listOf(
        Chat(
            id = "g-studio", kind = ChatKind.Group, title = "工作室", initials = "工",
            color = Color(0xFF00ABA9),
            memberIds = listOf("maya", "jonas", "amara", "priya"),
            ownerId = "me", adminIds = setOf("maya"),
            announcement = "拍摄改到 14:00——带上长焦。车停后面。",
            pinned = true, unread = 3, preview = "maya：就这张", time = "09:20", created = "3 月 12 日创建",
        ),
        Chat(
            id = "d-maya", kind = ChatKind.Direct, title = "Maya Chen", initials = "MC",
            color = Color(0xFF00ABA9), memberIds = listOf("maya"),
            pinned = true, unread = 2, preview = "还有咖啡。必须的", time = "09:15",
        ),
        Chat(
            id = "d-jonas", kind = ChatKind.Direct, title = "Jonas Weber", initials = "JW",
            color = Color(0xFF60A917), memberIds = listOf("jonas"),
            preview = "一个空指针。永远都是", time = "08:42",
        ),
        Chat(
            id = "d-priya", kind = ChatKind.Direct, title = "Priya Raman", initials = "PR",
            color = Color(0xFFAA00FF), memberIds = listOf("priya"),
            pinned = true, unread = 1, preview = "记得带芒果蛋糕的方子", time = "08:06",
        ),
        Chat(
            id = "d-theo", kind = ChatKind.Direct, title = "Theo Laurent", initials = "TL",
            color = Color(0xFFFA6800), memberIds = listOf("theo"),
            pinned = true, preview = "行，五分钟", time = "07:58",
        ),
        Chat(
            id = "g-dinner", kind = ChatKind.Group, title = "周五晚餐", initials = "晚",
            color = Color(0xFFFA6800),
            memberIds = listOf("priya", "theo", "nina"),
            ownerId = "priya", adminIds = setOf("me"),
            announcement = "六人桌，19:30。别带手机。",
            preview = "nina：我带酒", time = "07:31", created = "6 月 2 日创建",
        ),
        Chat(
            id = "d-amara", kind = ChatKind.Direct, title = "Amara Okafor", initials = "AO",
            color = Color(0xFF008A00), memberIds = listOf("amara"),
            pinned = true, preview = "回来真好", time = "07:12",
        ),
        Chat(
            id = "d-sofia", kind = ChatKind.Direct, title = "Sofia Alvarez", initials = "SA",
            color = Color(0xFFD80073), memberIds = listOf("sofia"),
            preview = "第三首单曲循环", time = "昨天",
        ),
        Chat(
            id = "g-crit", kind = ChatKind.Group, title = "设计评审", initials = "评",
            color = Color(0xFF6A00FF),
            memberIds = listOf("sofia", "kenji", "hana", "luca", "felix"),
            ownerId = "sofia", adminIds = setOf("sofia", "kenji"),
            announcement = "周四 10:00 · 带一个你讨厌的东西。",
            unread = 1, preview = "sofia：我已经选好了", time = "昨天", created = "4 月 4 日创建",
        ),
        Chat(
            id = "d-kenji", kind = ChatKind.Direct, title = "Kenji Watanabe", initials = "KW",
            color = Color(0xFF0050EF), memberIds = listOf("kenji"),
            preview = "渲染图很锐利", time = "昨天",
        ),
        Chat(
            id = "d-nina", kind = ChatKind.Direct, title = "Nina Petrova", initials = "NP",
            color = Color(0xFF6A00FF), memberIds = listOf("nina"),
            preview = "就九点", time = "昨天",
        ),
        Chat(
            id = "d-luca", kind = ChatKind.Direct, title = "Luca Rossi", initials = "LR",
            color = Color(0xFFE51400), memberIds = listOf("luca"),
            preview = "真的。", time = "周一",
        ),
        Chat(
            id = "d-owen", kind = ChatKind.Direct, title = "Owen Blake", initials = "OB",
            color = Color(0xFFF0A30A), memberIds = listOf("owen"),
            preview = "一定到", time = "周一",
        ),
        Chat(
            id = "d-hana", kind = ChatKind.Direct, title = "Hana Kim", initials = "HK",
            color = Color(0xFFF472D0), memberIds = listOf("hana"),
            preview = "下次来我家", time = "周日",
        ),
        Chat(
            id = "d-felix", kind = ChatKind.Direct, title = "Felix Novak", initials = "FN",
            color = Color(0xFF647687), memberIds = listOf("felix"),
            preview = "挺好。忙。你呢？", time = "周六",
        ),
    )

    val requests = listOf(
        FriendRequest(pendingContacts[0], "我们在字体聚会上见过——照片发你"),
        FriendRequest(pendingContacts[1], "工作室参观时认识的"),
    )

    private var nextSeedId = 1L

    private fun m(senderId: String, text: String, time: String, day: String = "today") =
        Message(nextSeedId++, senderId, text, time, day)

    private fun photo(senderId: String, caption: String, time: String, tint: Color, day: String = "today") =
        Message(nextSeedId++, senderId, caption, time, day, kind = MsgKind.Photo, tint = tint)

    private fun voice(senderId: String, seconds: Int, time: String, day: String = "today") =
        Message(nextSeedId++, senderId, "", time, day, kind = MsgKind.Voice, voiceSeconds = seconds)

    private fun system(text: String, time: String, day: String = "today") =
        Message(nextSeedId++, "system", text, time, day, kind = MsgKind.System)

    fun seed(chatId: String): List<Message> = when (chatId) {
        "d-maya" -> listOf(
            m("maya", "你到工作室了吗？", "09:12"),
            m("me", "刚进来。今天的光太好了", "09:13"),
            m("maya", "布置好了拍张照给我", "09:14"),
            m("maya", "还有咖啡。必须的", "09:15"),
        )
        "d-jonas" -> listOf(
            m("jonas", "构建又绿了", "08:40"),
            m("me", "终于。什么问题？", "08:41"),
            m("jonas", "一个空指针。永远都是", "08:42"),
        )
        "d-priya" -> listOf(
            m("priya", "周五还算数吗？", "08:02"),
            m("me", "当然", "08:05"),
            m("priya", "记得带芒果蛋糕的方子", "08:06"),
        )
        "d-theo" -> listOf(
            m("me", "在吗？", "07:55"),
            m("theo", "给我十分钟", "07:56"),
            m("theo", "行，五分钟", "07:58"),
        )
        "d-amara" -> listOf(
            m("amara", "落地了。这城市闻起来像下雨", "07:10"),
            m("me", "欢迎回家", "07:11"),
            m("amara", "回来真好", "07:12"),
        )
        "d-sofia" -> listOf(
            m("sofia", "那个歌单太棒了", "19:44", "昨天"),
            m("me", "就知道你会喜欢", "19:46", "昨天"),
            m("sofia", "第三首单曲循环", "19:47", "昨天"),
        )
        "d-kenji" -> listOf(
            m("me", "文件发你了", "16:20", "昨天"),
            m("kenji", "收到了，谢谢", "16:24", "昨天"),
            m("kenji", "渲染图很锐利", "16:25", "昨天"),
        )
        "d-nina" -> listOf(
            m("nina", "明天咖啡？", "12:02", "昨天"),
            m("me", "好。九点？", "12:03", "昨天"),
            m("nina", "就九点", "12:04", "昨天"),
        )
        "d-luca" -> listOf(
            m("luca", "你的照片上首页了", "18:10", "周一"),
            m("me", "不会吧", "18:12", "周一"),
            m("luca", "真的。", "18:12", "周一"),
        )
        "d-owen" -> listOf(
            m("owen", "活动见", "09:30", "周一"),
            m("me", "一定到", "09:31", "周一"),
        )
        "d-hana" -> listOf(
            m("hana", "那天晚上真开心", "21:15", "周日"),
            m("me", "确实", "21:16", "周日"),
            m("hana", "下次来我家", "21:16", "周日"),
        )
        "d-felix" -> listOf(
            m("felix", "好久不见", "11:00", "周六"),
            m("me", "太久了。你怎么样？", "11:02", "周六"),
            m("felix", "挺好。忙。你呢？", "11:03", "周六"),
        )
        "g-studio" -> listOf(
            system("maya 邀请 amara 加入群聊", "09:02"),
            m("maya", "拍摄改到 14:00，光线更好", "09:03"),
            m("jonas", "我没问题", "09:05"),
            m("me", "我带长焦", "09:06"),
            photo("amara", "试拍一张", "09:18", Color(0xFF00ABA9)),
            m("maya", "就这张", "09:20"),
        )
        "g-dinner" -> listOf(
            m("priya", "六人桌，19:30", "07:28"),
            m("theo", "不带手机，收到", "07:30"),
            m("nina", "我带酒", "07:31"),
        )
        "g-crit" -> listOf(
            system("sofia 邀请 felix 加入群聊", "10:02", "昨天"),
            m("sofia", "周四 10:00 · 带一个你讨厌的东西", "10:03", "昨天"),
            m("kenji", "我有一堆可以选", "10:05", "昨天"),
            m("me", "我已经选好了", "10:06", "昨天"),
            voice("sofia", 14, "10:12", "昨天"),
        )
        else -> emptyList()
    }

    val posts = listOf(
        Post(
            id = 1, authorId = "maya",
            text = "工作室的第一缕光。城市还没醒，我也一样。",
            tint = Color(0xFF00ABA9), time = "今天 · 07:40", likes = 12,
            comments = listOf(Comment("jonas", "这个颜色绝了"), Comment("amara", "早起值了")),
        ),
        Post(
            id = 2, authorId = "priya",
            text = "芒果蛋糕的方子终于写下来了。主要是黄油。",
            tint = null, time = "昨天 · 20:10", likes = 8,
            comments = listOf(Comment("me", "发我"), Comment("nina", "主要是黄油就对了")),
        ),
        Post(
            id = 3, authorId = "kenji",
            text = "同一张海报改了三版。第三版才是对的。",
            tint = Color(0xFF0050EF), time = "昨天 · 16:02", likes = 15,
            comments = listOf(Comment("sofia", "我觉得第二版更好")),
        ),
        Post(
            id = 4, authorId = "nina",
            text = "九点的咖啡是我唯一不会错过的约。",
            tint = null, time = "周一 · 09:04", likes = 6,
        ),
    )
}

/** Canned answers, picked from what was said. Local on purpose: nothing leaves the device. */
object Replies {
    private val generic = listOf(
        "哈哈，好",
        "等我一下",
        "可以",
        "真的吗？",
        "我去",
        "太好了",
        "刚看到——太棒了",
        "就这么办",
        "马上到",
        "先喝咖啡，必须的",
        "你太厉害了",
        "快跟我说说",
    )

    private val questions = listOf(
        "好问题——我想想",
        "说实话，不知道",
        "对，肯定",
        "嗯，明天？",
    )

    fun pick(text: String, index: Int): String {
        val t = text.lowercase()
        return when {
            t.contains("photo") || t.contains("pic") || t.contains("照片") || t.contains("图") -> "这构图不错，光也在帮忙"
            t.contains("voice") || t.contains("语音") -> "收到，正听"
            t.contains("coffee") || t.contains("咖啡") -> "当然。老地方？"
            t.contains("hello") || t.contains("hey") || t.contains("hi ") ||
                t.contains("你好") || t.contains("嘿") || t.contains("在吗") -> "嘿！今天怎么样？"
            t.contains("mango") || t.contains("芒果") -> "芒果蛋糕是家传秘方"
            t.contains("friday") || t.contains("tomorrow") || t.contains("tonight") ||
                t.contains("周五") || t.contains("明天") || t.contains("今晚") -> "我会到"
            t.contains("love") || t.contains("喜欢") -> "你最好"
            t.contains("bye") || t.contains("再见") -> "回头聊！"
            t.trim().endsWith("?") || t.trim().endsWith("？") -> questions[index.mod(questions.size)]
            else -> generic[index.mod(generic.size)]
        }
    }

    private val ambient = listOf(
        "还醒着吗？",
        "刚看到照片——太美了",
        "晚点喝咖啡？",
        "看新闻了吗？",
        "新店开了",
        "有空把链接发我",
        "我在楼下了",
        "晚五分钟",
        "那是个好主意",
        "看窗外——天",
    )

    fun ambient(index: Int) = ambient[index.mod(ambient.size)]
}

// ---------------------------------------------------------------------------------------------
// Store
// ---------------------------------------------------------------------------------------------

@Stable
class ChatStore(
    private val scope: CoroutineScope,
    /** 收到别人的图片/文件时落盘的位置；null 表示这个 store 不下载附件。 */
    private val mediaDir: File? = null,
) {

    // 全部从空开始：服务端返回之前宁可是空的，也不能先摆一屏别人看不懂的演示会话。
    // （以前这里以 Sample 开头，冷启动会闪一下 15 个假会话，看起来像是「所有用户共享的历史」）
    val contacts = mutableStateListOf<Contact>()
    val chats = mutableStateListOf<Chat>()
    val requests = mutableStateListOf<FriendRequest>()
    // 动态还没有服务端接口，先不摆演示数据：宁可空着说「还没有动态」，也不放别人看不懂的假图。
    val posts = mutableStateListOf<Post>()
    /** 公共频道：论坛热门帖子，不分板块，单纯按票数和回复排。 */
    val hotPosts = mutableStateListOf<ChatApi.HotPost>()

    private val threads = mutableStateMapOf<String, SnapshotStateList<Message>>()
    private val pending = mutableStateMapOf<String, Int>()
    val typing = mutableStateMapOf<String, String?>()
    /** 备注名：用户 id → 备注，只有设置者自己看得见；没有条目就是没备注。 */
    private val remarks = mutableStateMapOf<Int, String>()

    var banner by mutableStateOf<Incoming?>(null)
        private set

    var activeChat by mutableStateOf<String?>(null)
        private set

    private var nextId = 10_000L
    private var seq = 0L
    private var nextGroup = 1L
    private var nextPost = 100L
    private val replyIndex = mutableMapOf<String, Int>()

    // ---- lookups ---------------------------------------------------------------------------

    fun contact(id: String): Contact =
        contacts.firstOrNull { it.id == id }
            ?: Sample.contacts.firstOrNull { it.id == id }
            ?: Sample.pendingContacts.firstOrNull { it.id == id }
            ?: Sample.me

    fun chat(id: String): Chat? = chats.firstOrNull { it.id == id }

    fun thread(chatId: String): SnapshotStateList<Message> =
        threads.getOrPut(chatId) { mutableStateListOf<Message>() }

    fun directChatWith(contactId: String): String {
        chats.firstOrNull { it.kind == ChatKind.Direct && it.memberIds.firstOrNull() == contactId }
            ?.let { return it.id }
        val contact = contact(contactId)
        val id = "d-$contactId"
        chats.add(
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

    // ---- opening ---------------------------------------------------------------------------

    fun openChat(id: String) {
        activeChat = id
        markRead(id)
    }

    fun closeChat(id: String) {
        if (activeChat == id) activeChat = null
    }

    fun clearBanner() {
        banner = null
    }

    fun markRead(id: String) {
        val i = chats.indexOfFirst { it.id == id }
        if (i >= 0 && chats[i].unread != 0) chats[i] = chats[i].copy(unread = 0)
    }

    // ---- chat list actions -----------------------------------------------------------------

    fun togglePin(id: String) = update(id) { it.copy(pinned = !it.pinned) }

    fun toggleMute(id: String) = update(id) { it.copy(muted = !it.muted) }

    fun toggleMuteAll(id: String) = update(id) { it.copy(muteAll = !it.muteAll) }

    fun deleteChat(id: String) {
        hidden += id
        chats.removeAll { it.id == id }
        threads.remove(id)
        typing.remove(id)
    }

    fun clearHistory(id: String) {
        thread(id).clear()
        update(id) { it.copy(preview = "还没有消息", unread = 0) }
    }

    // ---- group management ------------------------------------------------------------------

    private fun localGroup(name: String, memberIds: List<String>): String {
        val id = "g-new-${nextGroup++}"
        val initials = name.trim().split(Regex("\\s+")).filter { it.isNotBlank() }
            .take(2).joinToString("") { it.first().uppercase() }.ifBlank { "G" }
        val colors = listOf(Color(0xFF00ABA9), Color(0xFFFA6800), Color(0xFF6A00FF), Color(0xFF60A917))
        val chat = Chat(
            id = id, kind = ChatKind.Group, title = name.trim(), initials = initials,
            color = colors[(nextGroup.toInt()) % colors.size],
            memberIds = memberIds, ownerId = "me", adminIds = emptySet(),
            preview = "你创建了群聊", time = clock(), created = "刚刚创建",
        )
        chats.add(0, chat)
        thread(id).add(system("你创建了群聊", clock()))
        if (memberIds.isNotEmpty()) {
            thread(id).add(system("你邀请 ${memberIds.joinToString("、") { contact(it).name.substringBefore(' ') }} 加入群聊", clock()))
        }
        return id
    }

    fun renameChat(id: String, name: String) {
        val trimmed = name.trim()
        if (trimmed.isEmpty()) return
        val initials = trimmed.split(Regex("\\s+")).take(2).joinToString("") { it.first().uppercase() }
        update(id) { it.copy(title = trimmed, initials = initials) }
        thread(id).add(system("你把群名改为“$trimmed”", clock()))
        bumpPreview(id, "你修改了群名", clock())
        val conv = convIdOf(id)
        if (remote && conv > 0) scope.launch { ChatApi.groupAction("rename", conv, "title" to trimmed) }
    }

    fun setAnnouncement(id: String, text: String) {
        val trimmed = text.trim()
        update(id) { it.copy(announcement = trimmed) }
        thread(id).add(system("你更新了群公告", clock()))
        bumpPreview(id, "你更新了群公告", clock())
        val conv = convIdOf(id)
        if (remote && conv > 0) scope.launch { ChatApi.groupAction("announce", conv, "text" to trimmed) }
    }

    fun addMembers(id: String, memberIds: List<String>) {
        if (memberIds.isEmpty()) return
        update(id) { it.copy(memberIds = (it.memberIds + memberIds).distinct()) }
        thread(id).add(system("你邀请 ${memberIds.joinToString("、") { contact(it).name.substringBefore(' ') }} 加入群聊", clock()))
        bumpPreview(id, "你邀请了 ${memberIds.size} 人", clock())
        val conv = convIdOf(id)
        val uids = memberIds.mapNotNull { contact(it).uid.takeIf { u -> u > 0 } }
        if (remote && conv > 0 && uids.isNotEmpty()) {
            scope.launch { ChatApi.groupAction("addmembers", conv, "members" to uids.joinToString(",")) }
        }
    }

    fun removeMember(id: String, memberId: String) {
        update(id) {
            it.copy(
                memberIds = it.memberIds - memberId,
                adminIds = it.adminIds - memberId,
            )
        }
        thread(id).add(system("你把 ${contact(memberId).name.substringBefore(' ')} 移出了群聊", clock()))
        bumpPreview(id, "你移出了一位成员", clock())
        val conv = convIdOf(id)
        val target = contact(memberId).uid
        if (remote && conv > 0 && target > 0) {
            scope.launch { ChatApi.groupAction("kick", conv, "user_id" to target) }
        }
    }

    fun setAdmin(id: String, memberId: String, admin: Boolean) {
        update(id) {
            it.copy(adminIds = if (admin) it.adminIds + memberId else it.adminIds - memberId)
        }
        val name = contact(memberId).name.substringBefore(' ')
        thread(id).add(system(if (admin) "你把 $name 设为管理员" else "你取消了 $name 的管理员", clock()))
        bumpPreview(id, if (admin) "你把 $name 设为管理员" else "你取消了一位管理员", clock())
    }

    fun transferOwner(id: String, memberId: String) {
        update(id) { it.copy(ownerId = memberId, adminIds = it.adminIds + "me") }
        val name = contact(memberId).name.substringBefore(' ')
        thread(id).add(system("你把群主转让给了 $name", clock()))
        bumpPreview(id, "群主已转让", clock())
        val conv = convIdOf(id)
        val target = contact(memberId).uid
        if (remote && conv > 0 && target > 0) {
            scope.launch { ChatApi.groupAction("transfer", conv, "user_id" to target) }
        }
    }

    /** 改会话背景：本地立刻生效，再对齐服务端。 */
    fun setChatBg(id: String, bg: String) {
        update(id) { it.copy(bg = bg) }
        val conv = convIdOf(id)
        if (remote && conv > 0) scope.launch { ChatApi.setBg(conv, bg) }
    }

    fun leaveGroup(id: String) {
        val conv = convIdOf(id)
        if (remote && conv > 0) {
            hidden += id
            scope.launch { ChatApi.groupAction("leave", conv) }
        }
        chats.removeAll { it.id == id }
        threads.remove(id)
        typing.remove(id)
    }

    // ---- messaging -------------------------------------------------------------------------

    fun send(chatId: String, raw: String) {
        val text = raw.trim()
        if (text.isEmpty()) return
        val time = clock()
        val message = Message(nextId++, "me", text, time, "today", Delivery.Sent)
        thread(chatId).add(message)
        bump(chatId, message)
        scheduleReply(chatId, text)
    }

    fun sendPhoto(chatId: String) {
        val tints = listOf(Color(0xFF00ABA9), Color(0xFFFA6800), Color(0xFF6A00FF), Color(0xFF60A917))
        val message = Message(
            nextId++, "me", "from the studio", clock(), "today", Delivery.Sent,
            kind = MsgKind.Photo, tint = tints[(nextId % tints.size).toInt()],
        )
        thread(chatId).add(message)
        bump(chatId, message)
        scheduleReply(chatId, "photo")
    }

    fun sharePhoto(chatId: String, path: String, caption: String = "") {
        val message = Message(
            nextId++, "me", caption, clock(), "today", Delivery.Sent,
            kind = MsgKind.Photo, tint = Color(0xFF2A2A2A), path = path,
        )
        thread(chatId).add(message)
        bump(chatId, message)
        scheduleReply(chatId, "photo")
    }

    fun shareFile(chatId: String, path: String, name: String, size: Long) {
        val message = Message(
            nextId++, "me", name, clock(), "today", Delivery.Sent,
            kind = MsgKind.File, path = path, fileName = name, fileSize = size,
        )
        thread(chatId).add(message)
        bump(chatId, message)
        scheduleReply(chatId, "file")
    }

    fun sendVoice(chatId: String) {
        // 演示模式（没连服务端）才用假时长
        val message = Message(
            nextId++, "me", "", clock(), "today", Delivery.Sent,
            kind = MsgKind.Voice, voiceSeconds = 7 + (nextId % 20).toInt(),
        )
        thread(chatId).add(message)
        bump(chatId, message)
        scheduleReply(chatId, "voice")
    }

    /** 发一条真录音：本地文件先上网盘，再带路径发出去。 */
    fun sendVoiceFile(chatId: String, path: String, seconds: Int) {
        val conv = convIdOf(chatId)
        // 只有「本地演示会话」才退回假语音；真会话（有 convId）一律走服务端
        if (conv <= 0) {
            sendVoice(chatId)
            return
        }
        val local = Message(
            nextTemp--, "me", "", clock(), "today", Delivery.Sent,
            kind = MsgKind.Voice, voiceSeconds = seconds, path = path,
        )
        thread(chatId).add(local)
        bump(chatId, local)
        scope.launch {
            // 语音和普通文件一样走分块中转：服务器不长期保存，只有正在传的块
            val ref = ChunkTransfer.send(File(path))
            android.util.Log.d("SChatChunk", "语音走分块中转 → ${ref ?: "失败"}")
            val sent = if (ref == null) null else ChatApi.send(
                conv, "voice", text = "",
                filePath = ref,
                fileName = "voice.mp4",
                fileSize = File(path).length(),
            )
            settle(chatId, local.id, sent, keepPath = path)
        }
    }

    /** 失败重发：复用原来的 clientId，服务端幂等，重试多少次都只有一条。 */
    fun retryMessage(chatId: String, messageId: Long) {
        val list = thread(chatId)
        val i = list.indexOfFirst { it.id == messageId }
        if (i < 0) return
        val m = list[i]
        if (!m.failed) return
        list[i] = m.copy(failed = false, delivery = Delivery.Sending)
        val conv = convIdOf(chatId)
        if (!remote || conv <= 0) return
        scope.launch {
            val sent = when (m.kind) {
                MsgKind.Text -> ChatApi.send(conv, "text", m.text, clientId = m.clientId)
                else -> null   // 媒体重发要原文件，先不自动重来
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
        val list = thread(chatId)
        val i = list.indexOfFirst { it.id == messageId }
        if (i < 0) return
        val m = list[i]
        if (m.fromMe) return
        val target = contact(m.senderId).uid
        if (target <= 0) return
        val name = contact(m.senderId).name
        list.add(system("已拉黑 $name，TA 的消息不会再出现", clock()))
        scope.launch {
            ChatApi.block(target, true)
            // 立刻把已加载的这个人发的消息清掉，不用等下次同步
            val keep = list.filterNot { !it.fromMe && contact(it.senderId).uid == target }
            if (keep.size != list.size) {
                list.clear()
                list.addAll(keep)
            }
        }
    }

    fun recall(chatId: String, messageId: Long) {
        val list = thread(chatId)
        val i = list.indexOfFirst { it.id == messageId }
        if (i < 0 || list[i].senderId != "me") return
        list[i] = Message(
            id = list[i].id, senderId = "system", text = "你撤回了一条消息",
            time = list[i].time, day = list[i].day, kind = MsgKind.System, recalled = true,
        )
        bumpPreview(chatId, "你撤回了一条消息", clock())
        if (remote && messageId > 0) scope.launch { ChatApi.recall(messageId) }
    }

    fun deleteMessage(chatId: String, messageId: Long) {
        val list = thread(chatId)
        list.removeAll { it.id == messageId }
        val last = list.lastOrNull { it.kind != MsgKind.System }
        bumpPreview(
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
        val copy = message.copy(
            id = nextId++, senderId = "me", time = clock(), day = "today",
            delivery = Delivery.Sent, recalled = false,
        )
        thread(targetChatId).add(copy)
        bump(targetChatId, copy)
    }

    // ---- friend requests -------------------------------------------------------------------

    /** 拉一次待处理的好友申请（登录后、进申请页时）。 */
    suspend fun refreshRequests() {
        if (!remote) return
        val list = ChatApi.requests() ?: return
        requests.clear()
        list.forEach { r ->
            val c = ensureContact(r.fromId, r.username, r.avatar)
            requests.add(FriendRequest(c, r.note, r.id))
        }
    }

    fun acceptRequest(index: Int) {
        val request = requests.getOrNull(index) ?: return
        requests.removeAt(index)
        scope.launch {
            ChatApi.acceptFriend(request.requestId)
            // 成了好友，联系人要跟着变
            ChatApi.users()?.let { applyContacts(it) }
        }
    }

    fun declineRequest(index: Int) {
        val request = requests.getOrNull(index) ?: return
        requests.removeAt(index)
        scope.launch { ChatApi.declineFriend(request.requestId) }
    }

    // ---- feed ------------------------------------------------------------------------------

    // ---- 动态：全部走服务端 --------------------------------------------------------------

    suspend fun refreshHot() {
        if (!remote) return
        val list = ChatApi.hot() ?: return
        hotPosts.clear()
        hotPosts.addAll(list)
    }

    suspend fun refreshPosts() {
        if (!remote) return
        val list = ChatApi.posts()
        android.util.Log.d("SChatFeed", "posts() -> ${list?.size ?: "null"}")
        if (list == null) return
        val mapped = list.map { p ->
            val who = ensureContact(p.userId, p.username, p.avatar)
            Post(
                id = p.id.toLong(),
                authorId = if (p.userId == myUid) "me" else who.id,
                text = p.text,
                tint = null,
                time = stampOf(p.createdAt).let { (t, d) -> if (d == "today") t else d },
                likes = p.likes,
                liked = p.liked,
                comments = p.comments.map { c ->
                    val a = ensureContact(c.userId, c.username, "")
                    Comment(if (c.userId == myUid) "me" else a.id, c.text)
                },
                imagePath = p.imagePath,
            )
        }
        posts.clear()
        posts.addAll(mapped)
    }

    /** 发一条动态；imagePath 是已经上传好的服务端路径。 */
    fun addPost(text: String, imagePath: String = "", onDone: () -> Unit = {}) {
        val trimmed = text.trim()
        if (trimmed.isEmpty() && imagePath.isBlank()) return
        if (!remote) { onDone(); return }
        scope.launch {
            val ok = ChatApi.createPost(trimmed, imagePath)
            android.util.Log.d("SChatFeed", "createPost ok=$ok text=${trimmed.take(20)} img=$imagePath")
            refreshPosts()
            onDone()
        }
    }

    fun toggleLike(postId: Long) {
        val i = posts.indexOfFirst { it.id == postId }
        if (i < 0) return
        val p = posts[i]
        // 先动界面（点了就得有反应），再让服务端对齐
        posts[i] = p.copy(liked = !p.liked, likes = p.likes + if (p.liked) -1 else 1)
        if (!remote) return
        scope.launch {
            val r = ChatApi.likePost(postId.toInt()) ?: return@launch
            val at = posts.indexOfFirst { it.id == postId }
            if (at >= 0) posts[at] = posts[at].copy(liked = r.first, likes = r.second)
        }
    }

    fun addComment(postId: Long, text: String) {
        val trimmed = text.trim()
        if (trimmed.isEmpty()) return
        val i = posts.indexOfFirst { it.id == postId }
        if (i < 0) return
        posts[i] = posts[i].copy(comments = posts[i].comments + Comment("me", trimmed))
        if (!remote) return
        scope.launch {
            ChatApi.commentPost(postId.toInt(), trimmed)
            refreshPosts()
        }
    }

    // ---- search ----------------------------------------------------------------------------

    fun search(raw: String): List<SearchHit> {
        val query = raw.trim()
        if (query.isEmpty()) return emptyList()
        val hits = mutableListOf<SearchHit>()
        contacts.filter { it.name.contains(query, true) || it.status.contains(query, true) }
            .forEach { c ->
                hits.add(SearchHit(HitKind.Person, c.name, c.status, contactId = c.id))
            }
        chats.filter { it.isGroup && (it.title.contains(query, true) || it.announcement.contains(query, true)) }
            .forEach { c ->
                hits.add(
                    SearchHit(
                        HitKind.Group, c.title,
                        "${c.memberIds.size + 1} members · ${c.announcement.ifBlank { "no announcement" }}",
                        chatId = c.id,
                    )
                )
            }
        chats.forEach { c ->
            thread(c.id).filter {
                it.kind != MsgKind.System && !it.recalled && it.text.contains(query, true)
            }.take(6).forEach { message ->
                hits.add(
                    SearchHit(
                        HitKind.Message,
                        "${senderName(c, message.senderId)}: ${message.text}",
                        c.title,
                        chatId = c.id,
                        messageId = message.id,
                    )
                )
            }
        }
        return hits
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
            val cid = chats.firstOrNull {
                it.kind == ChatKind.Direct && it.memberIds.contains(contactIdFor(userId))
            }?.id
            banner = Incoming(cid ?: "", "备注", "备注没能保存，检查网络后再试", ++seq)
            return
        }
        if (clean.isEmpty()) remarks.remove(userId) else remarks[userId] = clean
    }

    /** 启动时拉一次全部备注；失败就保持现状，不把已有备注清掉。 */
    suspend fun loadRemarks() {
        if (!remote) return
        val map = ChatApi.remarks() ?: return
        remarks.clear()
        map.forEach { (uid, text) -> if (uid > 0 && text.isNotBlank()) remarks[uid] = text }
    }

    /** 我对这个人的备注；没设过返回空串，调用方回落到原昵称。 */
    fun remarkOf(userId: Int): String = remarks[userId] ?: ""

    /** 举报。成功返回空串，失败返回可以直接显示的错误文本（24 小时内重复举报也算成功）。 */
    suspend fun submitReport(kind: String, target: String, reason: String): String {
        val id = target.trim()
        if (id.isEmpty()) return "对象无效"
        return ChatApi.report(kind, id, reason.trim().take(500))
    }

    /** 服务端搜聊天记录：少于两个字不值得发请求，直接给空。 */
    suspend fun remoteSearch(q: String): List<SearchHit> {
        val text = q.trim()
        if (text.length < 2) return emptyList()
        if (!remote) return emptyList()
        val hits = ChatApi.searchMessages(text) ?: return emptyList()
        // 服务端只给会话 id，标题在本地；补上去，用户才知道这条消息在哪
        return hits.map { hit ->
            val title = chat(hit.chatId ?: "")?.title.orEmpty()
            if (title.isBlank()) hit else hit.copy(subtitle = "${hit.subtitle} · $title")
        }
    }

    // ---- ambient ---------------------------------------------------------------------------

    fun ambient() {
        if (remote) return
        val candidates = chats.filter { !it.muted && it.id != activeChat }
        val chat = candidates.randomOrNull() ?: return
        val senderId = chat.memberIds.randomOrNull() ?: return
        val text = Replies.ambient(seq.toInt())
        val time = clock()
        thread(chat.id).add(Message(nextId++, senderId, text, time))
        val message = thread(chat.id).last()
        bump(chat.id, message, unread = 1)
        banner = Incoming(chat.id, chat.title, text, ++seq)
    }

    // ---- reset -----------------------------------------------------------------------------

    fun reset() {
        chats.clear()
        threads.clear()
        typing.clear()
        pending.clear()
        requests.clear()
        posts.clear()
        remarks.clear()
        banner = null
        activeChat = null
        nextId = 10_000L
        seq = 0L
        nextGroup = 1L
        nextPost = 100L
        replyIndex.clear()
        contacts.clear()
        remote = false
        myUid = 0
        lastMsgId = 0L
        nextTemp = -1L
        hidden.clear()
    }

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

    private fun contactIdFor(uid: Int): String = "u$uid"

    var myUid: Int = 0
        private set
    /** 当前登录者显示名，给「我」这一页用。 */
    var myName: String = ""

    /** True once the server has actually answered: sending goes over the wire from then on. */
    var remote by mutableStateOf(false)
        private set

    private var lastMsgId = 0L
    private var nextTemp = -1L
    private val hidden = mutableSetOf<String>()

    private val palette = listOf(
        Color(0xFF00ABA9), Color(0xFF60A917), Color(0xFFAA00FF), Color(0xFFFA6800),
        Color(0xFF008A00), Color(0xFFD80073), Color(0xFF0050EF), Color(0xFF6A00FF),
        Color(0xFFE51400), Color(0xFFF0A30A), Color(0xFFF472D0), Color(0xFF647687),
    )

    private fun colorFor(key: String): Color = palette[(key.hashCode() and 0x7fffffff) % palette.size]

    private fun initialsOf(name: String): String {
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
    private fun stampOf(raw: String): Pair<String, String> {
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

    private fun timeLabel(raw: String): String {
        val (time, day) = stampOf(raw)
        return if (day == "today") time else day
    }

    /** A person seen on the server is a contact even before the directory knows them. */
    private fun ensureContact(uid: Int, name: String, avatar: String = ""): Contact {
        val id = contactIdFor(uid)
        val known = contacts.firstOrNull { it.id == id }
        if (known != null) {
            // 头像可能后补上来（用户换了论坛头像），有值就更新
            if (avatar.isNotBlank() && known.avatar != avatar) {
                val updated = known.copy(avatar = avatar)
                contacts[contacts.indexOf(known)] = updated
                return updated
            }
            return known
        }
        val label = name.ifBlank { "用户 $uid" }
        val contact = Contact(
            id = id, name = label, initials = initialsOf(label), color = colorFor("u:$uid"),
            status = "", online = false, phone = "", email = "", uid = uid, avatar = avatar,
        )
        contacts.add(contact)
        return contact
    }

    private fun previewOf(conv: ChatApi.Conv): String = when {
        conv.lastKind == "photo" -> "📷 图片"
        conv.lastKind == "voice" -> "🎤 语音"
        conv.lastKind == "file" -> "📎 文件"
        conv.lastText.isNotBlank() -> conv.lastText
        else -> "还没有消息"
    }

    private fun remoteChat(conv: ChatApi.Conv, old: Chat?): Chat? {
        if (conv.id <= 0) return null
        val group = conv.isGroup
        val others = conv.members.filter { it.id > 0 && it.id != myUid }
        others.forEach { ensureContact(it.id, it.username, it.avatar) }
        val peerUid = conv.peerId.takeIf { it > 0 } ?: others.firstOrNull()?.id ?: 0
        val peerName = conv.peerName.ifBlank {
            conv.members.firstOrNull { it.id == peerUid }?.username ?: ""
        }
        val peerAvatar = conv.peerAvatar.ifBlank {
            conv.members.firstOrNull { it.id == peerUid }?.avatar ?: ""
        }
        val peer = if (peerUid > 0) ensureContact(peerUid, peerName, peerAvatar) else null
        val title = if (group) {
            conv.title.ifBlank { "群聊" }
        } else {
            peerName.ifBlank { peer?.name ?: "会话" }
        }
        val ownerId = when {
            !group -> "me"
            conv.ownerId == myUid || conv.ownerId <= 0 -> "me"
            else -> contactIdFor(conv.ownerId)
        }
        return Chat(
            id = chatIdFor(conv.id),
            convId = conv.id,
            avatar = if (group) "" else peerAvatar,
            bg = conv.bg,
            kind = if (group) ChatKind.Group else ChatKind.Direct,
            title = title,
            initials = if (group) initialsOf(title) else (peer?.initials ?: initialsOf(title)),
            color = if (group) colorFor("g:${conv.id}") else (peer?.color ?: colorFor("c:${conv.id}")),
            memberIds = if (group) others.map { contactIdFor(it.id) } else listOfNotNull(peer?.id),
            ownerId = ownerId,
            announcement = if (group) conv.announcement else "",
            pinned = old?.pinned ?: false,
            muted = old?.muted ?: false,
            muteAll = old?.muteAll ?: false,
            unread = old?.unread ?: 0,
            preview = previewOf(conv),
            time = timeLabel(conv.lastAt),
        )
    }

    // ---- 首屏缓存 -------------------------------------------------------------------------
    // 这台主机每次冷启动都要重新过 slowAES 挑战，串行请求要十几秒。先把上次的会话列表画出来，
    // 用户立刻看到东西，网络回来再替换——「快」的观感来自这里，不是靠请求更快。

    fun exportChats(): String = runCatching {
        val arr = org.json.JSONArray()
        chats.forEach { c ->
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
        if (json.isBlank() || chats.isNotEmpty()) return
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
        if (list.isNotEmpty()) chats.addAll(list)
    }

    /** The people you can actually message: the server's directory, not the demo address book. */
    fun applyContacts(list: List<ChatApi.Member>) {
        val next = list.map { ensureContact(it.id, it.username, it.avatar) }
        val extra = contacts.filter { it.uid > 0 && next.none { known -> known.id == it.id } }
        contacts.clear()
        contacts.addAll(next + extra)
    }

    fun applyRemote(list: List<ChatApi.Conv>) {
        val previous = chats.associateBy { it.id }
        val next = list
            .mapNotNull { remoteChat(it, previous[chatIdFor(it.id)]) }
            .filter { it.id !in hidden }
        chats.clear()
        chats.addAll(next)
        if (activeChat != null && chats.none { it.id == activeChat }) activeChat = null
        remote = true
    }

    /** Returns how many messages belonged to a conversation the client has not loaded yet. */
    fun applyMessages(msgs: List<ChatApi.Msg>): Int {
        var unknown = 0
        for (m in msgs) {
            if (m.id <= 0) continue
            val chatId = chatIdFor(m.convId)
            // A conversation we have not listed yet: leave the cursor where it is so this message
            // comes back after the list refresh, instead of being skipped for good.
            val chat = chat(chatId)
            if (chat == null) {
                // 本地删掉的会话就不再追了；没列出来的会话留着游标，下一轮补
                if (chatId in hidden) {
                    lastMsgId = maxOf(lastMsgId, m.id)
                } else {
                    unknown++
                }
                continue
            }
            lastMsgId = maxOf(lastMsgId, m.id)
            val list = thread(chatId)
            if (list.any { it.id == m.id }) continue
            val message = toMessage(m)
            val mine = m.userId == myUid
            list.add(message)
            if (list.size > 1 && list.zipWithNext().any { (a, b) -> a.id > b.id }) {
                val sorted = list.sortedBy { it.id }
                list.clear()
                list.addAll(sorted)
            }
            if (message.kind == MsgKind.System) {
                bumpPreview(chatId, message.text, message.time)
            } else {
                bump(chatId, message, unread = if (mine || activeChat == chatId) 0 else 1)
            }
            if (!mine && message.kind != MsgKind.System && activeChat != chatId) {
                banner = Incoming(chatId, chat.title, message.text.ifBlank { "新消息" }, ++seq)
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
            m.userId == myUid -> "me"
            m.userId > 0 -> ensureContact(m.userId, m.username).id
            else -> "me"
        }
        val (time, day) = stampOf(m.createdAt)
        return Message(
            id = m.id,
            senderId = senderId,
            text = m.text,
            time = time,
            day = day,
            delivery = Delivery.Read,
            kind = kind,
            tint = if (kind == MsgKind.Photo) Color(0xFF2A2A2A) else Color.Unspecified,
            voiceSeconds = if (kind == MsgKind.Voice) 12 else 0,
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
        myUid = uid
        // 首屏只要会话列表 + 一轮消息；联系人目录按需再拉（见 ensureContacts）。
        val convs = ChatApi.chats() ?: return
        applyRemote(convs)
        ChatApi.sync(0)?.let { applyMessages(it) }
        refreshRequests()
        loadRemarks()
    }

    /** 联系人目录按需加载：首屏不等它，进「联系人」页或需要选人的时候才拉。 */
    suspend fun ensureContacts(force: Boolean = false) {
        if (!remote) return
        if (!force && contacts.isNotEmpty()) return
        ChatApi.users()?.let { applyContacts(it) }
    }

    /**
     * One poll. Messages are cheap and go every tick; the conversation list (titles, members, last
     * line) is heavier and only every few ticks.
     */
    suspend fun pollOnce(full: Boolean = false) {
        if (!remote) return
        if (full) ChatApi.chats()?.let { applyRemote(it) }
        val unknown = ChatApi.sync(lastMsgId)?.let { applyMessages(it) } ?: 0
        // Something arrived for a conversation we did not know about: list them now, and the next
        // poll (still behind the cursor) will pick the message up.
        if (unknown > 0) ChatApi.chats()?.let { applyRemote(it) }
    }

    /** Opening a person: reuse the existing conversation, or ask the server to make one. */
    fun openDirect(contactId: String, onOpen: (String) -> Unit) {
        chats.firstOrNull { it.kind == ChatKind.Direct && it.memberIds.contains(contactId) }?.let {
            onOpen(it.id)
            return
        }
        val contact = contact(contactId)
        if (!remote || contact.uid <= 0) {
            onOpen(directChatWith(contactId))
            return
        }
        scope.launch {
            val convId = ChatApi.start(contact.uid)
            if (convId == null) {
                onOpen(directChatWith(contactId))
                return@launch
            }
            val conv = ChatApi.Conv(
                id = convId, kind = "direct", title = "", ownerId = myUid,
                lastText = "", lastKind = "", lastAt = "",
                members = listOf(
                    ChatApi.Member(myUid, ""),
                    ChatApi.Member(contact.uid, contact.name),
                ),
                peerId = contact.uid, peerName = contact.name, peerAvatar = "",
            )
            val chat = remoteChat(conv, null) ?: return@launch
            if (chats.none { it.id == chat.id }) chats.add(0, chat)
            onOpen(chat.id)
        }
    }

    fun sendText(chatId: String, raw: String, quote: Message? = null) {
        val text = raw.trim()
        if (text.isEmpty()) return
        val conv = convIdOf(chatId)
        if (!remote || conv <= 0) {
            send(chatId, text)
            return
        }
        val local = Message(
            nextTemp--, "me", text, clock(), "today", Delivery.Sent,
            clientId = java.util.UUID.randomUUID().toString(),
            quoteId = quote?.id ?: 0,
            quoteText = quote?.text?.take(60) ?: "",
            quoteWho = quote?.let { if (it.fromMe) "我" else contact(it.senderId).name } ?: "",
        )
        thread(chatId).add(local)
        bump(chatId, local)
        scope.launch {
            val sent = ChatApi.send(conv, "text", text, clientId = local.clientId, quoteId = local.quoteId)
            settle(chatId, local.id, sent, keepPath = null)
        }
    }

    /** Photo or file: upload first, then the message carries the server-side path. */
    fun shareMedia(chatId: String, path: String, name: String, size: Long, photo: Boolean, skipCompress: Boolean = false) {
        val conv = convIdOf(chatId)
        if (!remote || conv <= 0) {
            if (photo) sharePhoto(chatId, path) else shareFile(chatId, path, name, size)
            return
        }
        val local = Message(
            nextTemp--, "me", if (photo) "" else name, clock(), "today", Delivery.Sent,
            kind = if (photo) MsgKind.Photo else MsgKind.File,
            tint = if (photo) Color(0xFF2A2A2A) else Color.Unspecified,
            path = path,
            fileName = if (photo) "" else name,
            fileSize = size,
        )
        thread(chatId).add(local)
        bump(chatId, local)
        val uploadName = name.ifBlank { if (photo) "photo.jpg" else "file" }
        scope.launch {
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
                    val at = thread(chatId).indexOfFirst { it.id == local.id }
                    if (at >= 0) thread(chatId)[at] = thread(chatId)[at].copy(progress = pct)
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
            )
            settle(chatId, local.id, sent, keepPath = path)
        }
    }

    /** Replace the optimistic bubble with the server's own id, or mark it as not sent. */
    private fun settle(chatId: String, tempId: Long, sent: ChatApi.Msg?, keepPath: String?) {
        val list = thread(chatId)
        val index = list.indexOfFirst { it.id == tempId }
        if (sent == null) {
            if (index >= 0) list[index] = list[index].copy(failed = true)
            return
        }
        lastMsgId = maxOf(lastMsgId, sent.id)
        if (index >= 0) {
            // 时间也以服务端为准：设备时钟和服务器差得远时，「今天/昨天」会分错组。
            val (sentTime, sentDay) = stampOf(sent.createdAt)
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

    fun createGroup(title: String, memberIds: List<String>, onCreated: (String?) -> Unit) {
        val trimmed = title.trim()
        if (trimmed.isEmpty() || memberIds.isEmpty()) {
            onCreated(null)
            return
        }
        if (!remote) {
            onCreated(localGroup(trimmed, memberIds))
            return
        }
        val uids = memberIds.mapNotNull { id -> contact(id).uid.takeIf { it > 0 } }.distinct()
        if (uids.isEmpty()) {
            onCreated(null)
            return
        }
        scope.launch {
            val convId = ChatApi.group(trimmed, uids)
            if (convId == null) {
                onCreated(null)
                return@launch
            }
            val members = listOf(ChatApi.Member(myUid, "")) +
                uids.map { ChatApi.Member(it, contact(contactIdFor(it)).name) }
            val conv = ChatApi.Conv(
                id = convId, kind = "group", title = trimmed, ownerId = myUid,
                lastText = "群聊已创建", lastKind = "system", lastAt = "",
                members = members, peerId = 0, peerName = "", peerAvatar = "",
            )
            remoteChat(conv, null)?.let { chat ->
                if (chats.none { it.id == chat.id }) chats.add(0, chat)
            }
            onCreated(chatIdFor(convId))
            ChatApi.sync(lastMsgId)?.let { applyMessages(it) }
        }
    }

    /** Pull one attached file into local storage so a received photo can actually be shown. */
    fun fetchMedia(chatId: String, messageId: Long) {
        val dir = mediaDir ?: return
        val list = thread(chatId)
        val index = list.indexOfFirst { it.id == messageId }
        if (index < 0) return
        val message = list[index]
        if (message.path.isBlank() || File(message.path).exists()) return
        val remote = message.path
        val safe = message.fileName.ifBlank { "chat_$messageId" }
            .replace(Regex("[^A-Za-z0-9._-]"), "_")
            .ifBlank { "chat_$messageId" }
        val file = File(dir.apply { mkdirs() }, "${messageId}_$safe")
        scope.launch {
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
        val chat = chat(chatId) ?: return
        val responder = if (chat.isGroup) chat.memberIds.randomOrNull() ?: return else chat.memberIds.firstOrNull() ?: return
        pending[chatId] = (pending[chatId] ?: 0) + 1
        scope.launch {
            try {
                delay(560)
                typing[chatId] = responder
                delay(1250L + (0..850).random())
                val index = replyIndex.getOrDefault(chatId, 0)
                replyIndex[chatId] = index + 1
                val reply = Replies.pick(text, index)
                val time = clock()
                val message = Message(nextId++, responder, reply, time)
                thread(chatId).add(message)
                // The receipt is the reply: until the other side answers, the message says sent.
                val list = thread(chatId)
                for (i in list.indices) {
                    val m = list[i]
                    if (m.fromMe && m.delivery == Delivery.Sent) list[i] = m.copy(delivery = Delivery.Read)
                }
                bump(chatId, message, unread = if (activeChat == chatId) 0 else 1)
                if (activeChat != chatId) banner = Incoming(chatId, chat.title, reply, ++seq)
            } finally {
                val left = (pending[chatId] ?: 1) - 1
                pending[chatId] = left
                typing[chatId] = if (left > 0) responder else null
            }
        }
    }

    private fun bump(chatId: String, message: Message, unread: Int = 0) {
        val i = chats.indexOfFirst { it.id == chatId }
        if (i < 0) return
        val chat = chats[i]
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
            unread = if (activeChat == chatId) 0 else chat.unread + unread,
        )
        chats.removeAt(i)
        chats.add(0, next)
    }

    private fun bumpPreview(chatId: String, preview: String, time: String) {
        val i = chats.indexOfFirst { it.id == chatId }
        if (i < 0) return
        chats[i] = chats[i].copy(preview = preview, time = time)
    }

    private fun update(chatId: String, block: (Chat) -> Chat) {
        val i = chats.indexOfFirst { it.id == chatId }
        if (i >= 0) chats[i] = block(chats[i])
    }

    private fun system(text: String, time: String) =
        Message(nextId++, "system", text, time, kind = MsgKind.System)

    private fun clock(): String = LocalTime.now().format(TimeFormat)

    private companion object {
        val TimeFormat: DateTimeFormatter = DateTimeFormatter.ofPattern("HH:mm")
        val StampFormat: DateTimeFormatter = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ss")
    }
}
