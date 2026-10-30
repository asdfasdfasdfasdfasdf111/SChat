package com.mango.chat.store

import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.SnapshotStateList
import androidx.compose.ui.graphics.Color
import com.mango.chat.core.*
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.store.MessageStore
import kotlinx.coroutines.CoroutineScope
import java.io.File

/**
 * 拆 Data.kt 的先行决策：原来散在 ChatStore 里、会被子 Store 交叉读写的可变状态全部收在这里。
 * 子 Store 自己不持有状态，一律通过 `s.` 读写这里的字段；类型与默认值照抄原 ChatStore。
 *
 * 可见性：原来 private 的改成 public —— 子 Store 在别的文件里，必须能直接访问。
 * banner / activeChat 原来的 `private set` 改成普通 var，对外只读由门面 ChatStore 负责。
 */
@Stable
class StoreState(
    val scope: CoroutineScope,
    /** 收到别人的图片/文件时落盘的位置；null 表示这个 store 不下载附件。 */
    val mediaDir: File? = null,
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

    /**
     * 消息本地库（`filesDir/messages.db`）。null = 这个 store 不落盘（构造时没给 mediaDir）。
     *
     * 库文件路径是从 [mediaDir] 反推的：`App.rememberStore` 传进来的就是
     * `File(context.filesDir, "media")`，上一级正好是 filesDir。这里刻意不引 Context，
     * 原因见 [MessageStore] 顶部的说明。
     */
    val messages: MessageStore? = mediaDir?.parentFile?.let { MessageStore.forFilesDir(it) }

    val threads = mutableStateMapOf<String, SnapshotStateList<Message>>()
    val pending = mutableStateMapOf<String, Int>()
    val typing = mutableStateMapOf<String, String?>()

    /** 备注名：用户 id → 备注，只有设置者自己看得见；没有条目就是没备注。 */
    val remarks = mutableStateMapOf<Int, String>()

    var banner by mutableStateOf<Incoming?>(null)
    var activeChat by mutableStateOf<String?>(null)
    var nextId = 10_000L
    var seq = 0L
    var nextGroup = 1L
    var nextPost = 100L
    val replyIndex = mutableMapOf<String, Int>()
    var myUid: Int = 0

    /** 当前登录者显示名，给「我」这一页用。 */
    var myName: String = ""

    /** True once the server has actually answered: sending goes over the wire from then on. */
    var remote by mutableStateOf(false)

    /**
     * 消息/会话**没拉到**的原因（null = 没出错）。
     *
     * 存在的理由：sync 失败和「这个会话确实没有消息」以前在界面上都是同一句「还没有消息」，
     * 结果服务端 500 了好几个小时没人看得出来。空态必须能区分这两件事。
     */
    var loadError by mutableStateOf<String?>(null)

    var lastMsgId = 0L
    var nextTemp = -1L
    val hidden = mutableSetOf<String>()

    val palette = listOf(
        Color(0xFF00ABA9), Color(0xFF60A917), Color(0xFFAA00FF), Color(0xFFFA6800),
        Color(0xFF008A00), Color(0xFFD80073), Color(0xFF0050EF), Color(0xFF6A00FF),
        Color(0xFFE51400), Color(0xFFF0A30A), Color(0xFFF472D0), Color(0xFF647687),
    )
}
