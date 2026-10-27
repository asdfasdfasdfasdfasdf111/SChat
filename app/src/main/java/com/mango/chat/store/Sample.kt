package com.mango.chat.store

import androidx.compose.ui.graphics.Color
import com.mango.chat.core.*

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
