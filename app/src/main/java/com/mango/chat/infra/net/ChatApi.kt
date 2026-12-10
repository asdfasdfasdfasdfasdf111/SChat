package com.mango.chat.infra.net

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import com.mango.chat.core.HitKind
import com.mango.chat.core.Message
import com.mango.chat.core.SearchHit
import com.mango.chat.infra.Diag
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/**
 * The client half of backend/chat.php: one conversation id space, one message id space.
 *
 * Every read returns `null` when the request did not happen (network, challenge, not signed in)
 * and an empty list when the server really has nothing. The distinction matters: the app keeps
 * showing its local sample data until the first successful load, and a poll that fails must not
 * be read as "you have no conversations".
 */
object ChatApi {

    /**
     * 一个成员。`admin` 是服务端 chats 里新给的 0|1：群主本身不一定在 admin 列表里
     * （群主就是最高权限），所以这个标记只表示「被设为管理员」。
     */
    data class Member(
        val id: Int,
        val username: String,
        val avatar: String = "",
        val admin: Boolean = false,
    )

    data class Conv(
        val id: Int,
        val kind: String,
        val title: String,
        val ownerId: Int,
        val lastText: String,
        val lastKind: String,
        val lastAt: String,
        val members: List<Member>,
        val announcement: String = "",
        val bg: String = "",
        val muteAll: Boolean = false,
        val peerId: Int,
        val peerName: String,
        val peerAvatar: String,
    ) {
        val isGroup: Boolean get() = kind == "group"
    }

    data class Msg(
        val id: Long,
        val convId: Int,
        val userId: Int,
        val username: String,
        val kind: String,
        val text: String,
        val fileName: String,
        val fileSize: Long,
        val filePath: String,
        /** 发送方的局域网直连地址（内网IP:端口/token），空表示没提供。 */
        val p2p: String = "",
        val quoteId: Long = 0,
        val quoteText: String = "",
        val quoteWho: String = "",
        val createdAt: String,
    )

    /**
     * 哪个文件真的在跑。免费主机偶尔会把某个 .php 挡在门外（403 在 PHP 之前就发生了），
     * 所以这里带几个候选：谁的任务 ping 回 ok 就用谁。换文件名不用重装 App。
     */
    private val candidates = listOf(
        "/touch.php",          // 主机挡新 .php，聊天接口挂在已存在的 touch.php 上
        "/backend/chat.php",   // 等主机放行后会自动切回这里
        "/backend/chat2.php",
        "/backend/chatapi.php",
    )

    @Volatile
    private var resolved: String? = null

    /**
     * 串行化探测。
     *
     * 启动时 ChatService 和界面协程几乎同时第一次调用 endpoint()，
     * 两边都看到 resolved == null 就各 ping 了一次 —— 这台主机一次 ping 一秒多，
     * 白白多一个往返。用 Mutex 做双检，只探一次。
     */
    private val endpointLock = Mutex()

    suspend fun endpoint(): String {
        resolved?.let { return it }
        return endpointLock.withLock {
            resolved?.let { return@withLock it }   // 双检：等锁期间别人可能已经探好了
            // 用短超时探测：正式请求是 15s×3，候选里已经下线的路径（backend/chat.php 之类）
            // 会一直握手超时，按正式超时等就是 45 秒 —— 冷启动卡在这儿，界面只在放本地缓存。
            for (base in candidates) {
                val body = runCatching {
                    HPlus.call("GET", "$base?action=ping", null, timeoutMs = 6_000)
                }.getOrDefault("")
                if (body.contains("\"build\"")) {
                    resolved = base
                    return@withLock base
                }
                // 首选都没答上来就别再挨个试死路径了，直接用首选发正式请求
                if (body.isBlank()) break
            }
            val fallback = candidates.first()
            resolved = fallback
            fallback
        }
    }

    internal suspend fun action(name: String): String = endpoint() + "?action=" + name

    private fun json(body: String): JSONObject? =
        if (body.isBlank()) null else runCatching { JSONObject(body) }.getOrNull()

    /** 服务端认下的我是谁。founder 在 auth.php 里是 user_id=0 的虚拟账号，这里拿到真实 id。 */
    suspend fun me(): Pair<Int, String>? {
        val root = json(HPlus.call("GET", action("me"), null)) ?: return null
        val id = root.optInt("id", 0)
        if (id <= 0) return null
        return id to root.optString("username")
    }

    /** 群管理 / 撤回这些「一次动作」的通用入口。 */
    suspend fun groupAction(name: String, convId: Int, vararg extra: Pair<String, Any>): Boolean =
        groupActionError(name, convId, *extra).isEmpty()

    /**
     * 同 [groupAction]，但把服务端拒绝的原文交回来："" 表示成功。
     * 退群的 409（群主不能直接退群）必须原样给用户看，一个 Boolean 说不出为什么。
     */
    suspend fun groupActionError(name: String, convId: Int, vararg extra: Pair<String, Any>): String {
        if (convId <= 0) return "会话无效"
        val payload = JSONObject().put("conv_id", convId)
        extra.forEach { (k, v) -> payload.put(k, v) }
        val root = json(HPlus.call("POST", action(name), payload.toString()))
            ?: return "网络不可用，请稍后再试"
        if (!root.has("error")) return ""
        return root.optString("error").ifBlank { "操作失败" }
    }

    /** 真解散（只有群主）：服务端会删掉成员、管理员和会话本身。 */
    suspend fun dissolve(convId: Int): Boolean = groupAction("dissolve", convId)

    /** 会话背景："" 是默认，"#RRGGBB" 是纯色，其余当作图片相对路径。 */
    suspend fun setBg(convId: Int, bg: String): Boolean {
        if (convId <= 0) return false
        val payload = JSONObject().put("conv_id", convId).put("bg", bg)
        val root = json(HPlus.call("POST", action("setbg"), payload.toString())) ?: return false
        return !root.has("error")
    }

    suspend fun block(userId: Int, on: Boolean): Boolean {
        if (userId <= 0) return false
        val payload = JSONObject().put("user_id", userId).put("on", on)
        val root = json(HPlus.call("POST", action("block"), payload.toString())) ?: return false
        return !root.has("error")
    }

    /** 服务端已撤回的消息 id 清单（按会话）。用来让「对方撤回了一条消息」真正传到对端。 */
    suspend fun recalls(conv: Int): List<Long>? {
        if (conv <= 0) return null
        val root = json(HPlus.call("GET", action("recalls") + "&conv=" + conv, null)) ?: return null
        if (root.has("error")) return null
        val arr = root.optJSONArray("recalled") ?: return emptyList()
        val out = mutableListOf<Long>()
        for (i in 0 until arr.length()) out.add(arr.optLong(i))
        return out
    }

    suspend fun blockList(): List<Int>? {
        val root = json(HPlus.call("GET", action("blocks"), null)) ?: return null
        if (root.has("error")) return null
        val arr = root.optJSONArray("blocks") ?: return arrayListOf()
        val out = mutableListOf<Int>()
        for (i in 0 until arr.length()) {
            val id = arr.optJSONObject(i)?.optInt("user_id") ?: 0
            if (id > 0) out.add(id)
        }
        return out
    }

    // ---- 备注名 / 举报 / 服务端搜消息 -------------------------------------------------------

    /** 备注名：只有设置者自己看得见。text 传空串就是清除。 */
    suspend fun remark(target: Int, text: String): Boolean {
        if (target <= 0) return false
        val payload = JSONObject().put("target", target).put("text", text.trim().take(32))
        val root = json(HPlus.call("POST", action("remark"), payload.toString())) ?: return false
        return !root.has("error")
    }

    /** 一次拉全部备注：用户 id → 备注（服务端可能给出空串）。 */
    suspend fun remarks(): Map<Int, String>? {
        val root = json(HPlus.call("GET", action("remarks"), null)) ?: return null
        if (root.has("error")) return null
        val obj = root.optJSONObject("remarks") ?: return emptyMap()
        val out = mutableMapOf<Int, String>()
        obj.keys().forEach { key ->
            val uid = key.toIntOrNull() ?: return@forEach
            if (uid > 0) out[uid] = obj.optString(key)
        }
        return out
    }

    /** 举报。成功（含 24 小时内重复举报）返回空串，失败返回可以直接显示给用户的文本。 */
    suspend fun report(kind: String, target: String, reason: String): String {
        val id = target.trim()
        if (id.isEmpty()) return "对象无效"
        val payload = JSONObject()
            .put("kind", kind)
            .put("target", id)
            .put("reason", reason.trim().take(500))
        val root = json(HPlus.call("POST", action("report"), payload.toString()))
            ?: return "网络不可用，请稍后再试"
        if (root.has("error")) return root.optString("error").ifBlank { "举报失败" }
        return ""
    }

    /** 服务端搜消息：只在我参与的会话里找。conv<=0 表示不限会话。 */
    suspend fun searchMessages(q: String, conv: Int = 0): List<SearchHit>? {
        val text = q.trim()
        if (text.isEmpty()) return emptyList()
        val payload = JSONObject().put("q", text.take(64))
        if (conv > 0) payload.put("conv", conv)
        val root = json(HPlus.call("POST", action("search"), payload.toString())) ?: return null
        if (root.has("error")) return null
        val arr = root.optJSONArray("hits") ?: return null
        val out = mutableListOf<SearchHit>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            val msgId = o.optLong("msg_id")
            if (msgId <= 0) continue
            val convId = o.optInt("conv")
            val body = o.optString("body")
            val name = o.optString("name")
            out.add(
                SearchHit(
                    kind = HitKind.Message,
                    // 跟本地搜索一样的排版：「谁: 正文片段」
                    title = (if (name.isBlank()) "" else "$name: ") +
                        (if (body.length > 80) body.take(80) + "…" else body),
                    subtitle = o.optString("ts"),
                    // 和 ChatStore.chatIdFor 同一个约定："c" + 会话 id
                    chatId = "c$convId",
                    messageId = msgId,
                )
            )
        }
        return out
    }

    suspend fun setAdmin(convId: Int, userId: Int, on: Boolean): Boolean {
        if (convId <= 0 || userId <= 0) return false
        val payload = JSONObject().put("conv_id", convId).put("user_id", userId).put("on", on)
        val root = json(HPlus.call("POST", action("setadmin"), payload.toString())) ?: return false
        return !root.has("error")
    }

    suspend fun recall(id: Long): Boolean {
        if (id <= 0) return false
        val root = json(HPlus.call("POST", action("recall"), JSONObject().put("id", id).toString())) ?: return false
        return !root.has("error")
    }

    /** 论坛的热门帖子（公共频道用），不分板块。 */
    /** tracker 的回答：服务器还留着吗、还有谁在做种。 */
    // ---- 分块中转：文件本体不落服务器，只暂存正在传的块 ----
    suspend fun chunkPut(blob: String, idx: Int, total: Int, data: ByteArray): Boolean =
        withContext(Dispatchers.IO) {
            runCatching {
                val url = action("chunk_put") + "&blob=" + blob + "&idx=" + idx + "&total=" + total
                val conn = (java.net.URL(HPlus.base + "/" + url).openConnection() as HttpURLConnection).apply {
                    requestMethod = "POST"
                    doOutput = true
                    connectTimeout = 15000
                    readTimeout = 30000
                    setRequestProperty("Content-Type", "application/octet-stream")
                    setRequestProperty("User-Agent", "SChat/1.0 (Android)")
                    setRequestProperty("X-Client", "schat")
                    setRequestProperty("Connection", "close")
                    HPlus.cookieHeader()?.let { setRequestProperty("Cookie", it) }
                    setFixedLengthStreamingMode(data.size)
                }
                try {
                    conn.outputStream.use { it.write(data) }
                    val code = conn.responseCode
                    val body = if (code in 200..299) {
                        conn.inputStream.use { it.readBytes().decodeToString().take(120) }
                    } else {
                        runCatching { conn.errorStream?.use { s2 -> s2.readBytes().decodeToString().take(160) } }.getOrNull() ?: ""
                    }
                    android.util.Log.d("SChatChunk", "chunk_put[$idx/$total] code=$code body=$body")
                    code in 200..299
                } finally {
                    conn.disconnect()
                }
            }.getOrDefault(false)
        }

    suspend fun chunkGet(blob: String, idx: Int): ByteArray? = withContext(Dispatchers.IO) {
        runCatching {
            val url = action("chunk_get") + "&blob=" + blob + "&idx=" + idx
            val conn = (java.net.URL(HPlus.base + "/" + url).openConnection() as HttpURLConnection).apply {
                connectTimeout = 15000
                readTimeout = 60000
                setRequestProperty("User-Agent", "SChat/1.0 (Android)")
                setRequestProperty("X-Client", "schat")
                setRequestProperty("Connection", "close")
                HPlus.cookieHeader()?.let { setRequestProperty("Cookie", it) }
            }
            try {
                if (conn.responseCode !in 200..299) null
                else conn.inputStream.use { it.readBytes() }
            } finally {
                conn.disconnect()
            }
        }.getOrNull()
    }

    suspend fun chunkDone(blob: String) {
        withContext(Dispatchers.IO) {
            runCatching { HPlus.call("GET", action("chunk_done") + "&blob=" + blob, null) }
        }
    }

    data class SeedPlan(
        val hash: String,
        val hosted: Boolean,
        val path: String,
        val size: Long,
        val peers: List<String>,
    )

    suspend fun seeds(hash: String): SeedPlan? {
        if (hash.length < 16) return null
        val root = json(HPlus.call("GET", action("seeds") + "&hash=" + hash, null)) ?: return null
        if (root.has("error")) return null
        val peers = mutableListOf<String>()
        root.optJSONArray("peers")?.let { arr ->
            for (i in 0 until arr.length()) {
                val a = arr.optJSONObject(i)?.optString("addr") ?: continue
                if (a.isBlank()) continue
                // addr 可能形如 "192.168.1.5:4321,[2408:...]:4321"（双栈通告），拆成独立候选
                for (part in a.split(',')) {
                    val one = part.trim()
                    if (one.isNotEmpty() && !peers.contains(one)) peers.add(one)
                }
            }
        }
        return SeedPlan(
            hash = root.optString("hash"),
            hosted = root.optBoolean("hosted"),
            path = root.optString("path"),
            size = root.optLong("size"),
            peers = peers,
        )
    }

    /** 打洞信令：登记「我要这份，来连我这个地址」。 */
    suspend fun wantPush(hash: String, addr: String): Boolean {
        if (hash.length < 16 || addr.isBlank()) return false
        val payload = JSONObject().put("hash", hash).put("addr", addr)
        val root = json(HPlus.call("POST", action("want"), payload.toString())) ?: return false
        return !root.has("error")
    }

    /** 做种方取待办：返回 (hash, addr) 列表。 */
    suspend fun pendingWants(hashes: List<String>): List<Pair<String, String>> {
        if (hashes.isEmpty()) return emptyList()
        val root = json(HPlus.call("GET", action("wants") + "&hash=" + hashes.joinToString(","), null))
            ?: return emptyList()
        val arr = root.optJSONArray("wants") ?: return emptyList()
        val out = ArrayList<Pair<String, String>>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            val h = o.optString("hash")
            val a = o.optString("addr")
            if (h.length >= 16 && a.isNotBlank()) out.add(h to a)
        }
        return out
    }

    /**
     * 对面接受了就删通道：接收方拿到完整文件后调一次，
     * 这个 hash 的 seed / want 记录一起删掉，tracker 上立刻消失。
     * 失败不影响本地已落盘的文件，只是通道多留一会儿（会被 TTL 清掉）。
     */
    suspend fun seedDone(hash: String): Boolean {
        if (hash.length < 16) return false
        val payload = JSONObject().put("hash", hash)
        val root = json(HPlus.call("POST", action("seeddone"), payload.toString())) ?: return false
        return !root.has("error")
    }

    /** 告诉 tracker「我这儿有这份文件」。 */
    suspend fun announceSeed(hash: String, addr: String): Boolean {
        if (hash.length < 16 || addr.isBlank()) return false
        val payload = JSONObject().put("hash", hash).put("addr", addr)
        val root = json(HPlus.call("POST", action("seed"), payload.toString())) ?: return false
        return !root.has("error")
    }

    data class HotPost(
        val id: Long,
        val title: String,
        val author: String,
        val authorAvatar: String,
        val votes: Int,
        val comments: Int,
        val tags: String,
        val attachment: String,
        val ts: Long,
    )

    suspend fun hot(): List<HotPost>? {
        val root = json(HPlus.call("GET", action("hot"), null)) ?: return null
        if (root.has("error")) return null
        val arr = root.optJSONArray("posts") ?: return null
        val out = mutableListOf<HotPost>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            out.add(
                HotPost(
                    id = o.optLong("id"),
                    title = o.optString("title"),
                    author = o.optString("author"),
                    authorAvatar = o.optString("author_avatar"),
                    votes = o.optInt("votes"),
                    comments = o.optInt("comment_count"),
                    tags = o.optString("tags"),
                    attachment = o.optString("attachment"),
                    ts = o.optLong("ts"),
                )
            )
        }
        return out
    }

    data class ApiPost(
        val id: Int,
        val userId: Int,
        val username: String,
        val avatar: String,
        val text: String,
        val imagePath: String,
        val createdAt: String,
        val likes: Int,
        val liked: Boolean,
        val comments: List<ApiComment>,
    )

    data class ApiComment(
        val id: Int,
        val userId: Int,
        val username: String,
        val text: String,
    )

    suspend fun posts(): List<ApiPost>? {
        val root = json(HPlus.call("GET", action("posts"), null)) ?: return null
        if (root.has("error")) return null
        val arr = root.optJSONArray("posts") ?: return null
        val out = mutableListOf<ApiPost>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            val comments = mutableListOf<ApiComment>()
            o.optJSONArray("comments")?.let { cs ->
                for (j in 0 until cs.length()) {
                    val c = cs.optJSONObject(j) ?: continue
                    comments.add(
                        ApiComment(
                            id = c.optInt("id"),
                            userId = c.optInt("user_id"),
                            username = c.optString("username"),
                            text = c.optString("text"),
                        )
                    )
                }
            }
            out.add(
                ApiPost(
                    id = o.optInt("id"),
                    userId = o.optInt("user_id"),
                    username = o.optString("username"),
                    avatar = o.optString("avatar"),
                    text = if (o.isNull("text")) "" else o.optString("text").takeIf { it != "null" }.orEmpty(),
                    imagePath = o.optString("image_path"),
                    createdAt = o.optString("created_at"),
                    likes = o.optInt("likes"),
                    liked = o.optBoolean("liked"),
                    comments = comments,
                )
            )
        }
        return out
    }

    suspend fun createPost(text: String, imagePath: String): Boolean {
        val payload = JSONObject().put("text", text).put("image_path", imagePath)
        val root = json(HPlus.call("POST", action("post"), payload.toString())) ?: return false
        return !root.has("error")
    }

    /** 返回 (liked, likes)。 */
    suspend fun likePost(id: Int): Pair<Boolean, Int>? {
        if (id <= 0) return null
        val root = json(HPlus.call("POST", action("like"), JSONObject().put("id", id).toString())) ?: return null
        if (root.has("error")) return null
        return root.optBoolean("liked") to root.optInt("likes")
    }

    suspend fun commentPost(id: Int, text: String): Boolean {
        if (id <= 0 || text.isBlank()) return false
        val payload = JSONObject().put("id", id).put("text", text)
        val root = json(HPlus.call("POST", action("comment"), payload.toString())) ?: return false
        return !root.has("error")
    }

    data class FriendReq(
        val id: Int,
        val fromId: Int,
        val username: String,
        val avatar: String,
        val note: String,
    )

    data class Found(
        val id: Int,
        val username: String,
        val avatar: String,
        val relation: String,   // friend / requested / incoming / none
    )

    suspend fun requests(): List<FriendReq>? {
        val root = json(HPlus.call("GET", action("requests"), null)) ?: return null
        if (root.has("error")) return null
        val arr = root.optJSONArray("requests") ?: return null
        val out = mutableListOf<FriendReq>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            out.add(
                FriendReq(
                    id = o.optInt("id"),
                    fromId = o.optInt("from_id"),
                    username = o.optString("username"),
                    avatar = o.optString("avatar"),
                    note = o.optString("note"),
                )
            )
        }
        return out
    }

    /** 发好友申请。对方此前申请过我时，服务端会直接互相成为好友。 */
    suspend fun requestFriend(toId: Int, note: String = ""): Boolean {
        if (toId <= 0) return false
        val payload = JSONObject().put("to_id", toId).put("note", note)
        val root = json(HPlus.call("POST", action("request"), payload.toString())) ?: return false
        return !root.has("error")
    }

    suspend fun acceptFriend(id: Int): Boolean = answerRequest(id, "accept")

    suspend fun declineFriend(id: Int): Boolean = answerRequest(id, "decline")

    private suspend fun answerRequest(id: Int, name: String): Boolean {
        if (id <= 0) return false
        val root = json(HPlus.call("POST", action(name), JSONObject().put("id", id).toString())) ?: return false
        return !root.has("error")
    }

    /** 搜人：用户名片段，或者直接输号码（就是 users.id）。只在 App 用户里搜。 */
    suspend fun find(q: String): List<Found>? {
        if (q.isBlank()) return emptyList()
        val root = json(HPlus.call("GET", action("find") + "&q=" + URLEncoder.encode(q, "UTF-8"), null)) ?: return null
        if (root.has("error")) return null
        val arr = root.optJSONArray("users") ?: return null
        val out = mutableListOf<Found>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            val id = o.optInt("id")
            if (id <= 0) continue
            out.add(Found(id, o.optString("username"), o.optString("avatar"), o.optString("relation")))
        }
        return out
    }

    suspend fun chats(): List<Conv>? {
        val root = json(HPlus.call("GET", action("chats"), null)) ?: return null
        if (root.has("error")) return null
        val array = root.optJSONArray("chats") ?: return null
        val out = mutableListOf<Conv>()
        for (i in 0 until array.length()) {
            val o = array.optJSONObject(i) ?: continue
            if (o.optInt("id") <= 0) continue
            out.add(conv(o))
        }
        return out
    }

    private fun conv(o: JSONObject): Conv {
        val members = mutableListOf<Member>()
        o.optJSONArray("members")?.let { array ->
            for (i in 0 until array.length()) {
                val m = array.optJSONObject(i) ?: continue
                members.add(
                    Member(
                        id = m.optInt("id"),
                        username = m.optString("username"),
                        avatar = m.optString("avatar"),
                        // 服务端给的是 0|1；字段缺席或别的值一律当「不是管理员」，绝不当成是。
                        admin = m.optInt("admin") == 1,
                    )
                )
            }
        }
        return Conv(
            id = o.optInt("id"),
            kind = o.optString("kind", "direct"),
            title = o.optString("title"),
            ownerId = o.optInt("owner_id"),
            // org.json 的坑：值是 JSON null 时 optString 返回的是字符串 "null"，
            // 于是会话预览会直接显示成 "null"。这里显式判空。
            lastText = if (o.isNull("last_text")) "" else o.optString("last_text").takeIf { it != "null" }.orEmpty(),
            lastKind = if (o.isNull("last_kind")) "" else o.optString("last_kind").takeIf { it != "null" }.orEmpty(),
            lastAt = o.optString("last_at"),
            members = members,
            announcement = o.optString("announcement"),
            bg = o.optString("bg"),
            muteAll = o.optInt("mute_all") == 1,
            peerId = o.optInt("peer_id"),
            peerName = o.optString("peer_name"),
            peerAvatar = o.optString("peer_avatar"),
        )
    }

    /** Who you can start a conversation with: real accounts, never a local address book. */
    /** 真好友列表（chat_friends 双向表），不是全站用户目录。 */
    // ---- 论坛（backend/api.php，REST 风格）-----------------------------------------------
    // 以前「官方论坛」只是点一条就跳到系统浏览器，等于没做。这里直连论坛自己的 API，
    // 用原生页面显示，和网页看到的内容一致。

    data class ForumPost(
        val id: Int,
        val title: String,
        val body: String,
        val author: String,
        val authorAvatar: String,
        val authorRole: String,
        val boardName: String,
        val boardSlug: String,
        val commentCount: Int,
        val votes: Int,
        val createdAt: Long,
        val tags: List<String> = emptyList(),
    )

    data class ForumComment(
        val id: Int,
        val author: String,
        val authorAvatar: String,
        val body: String,
        val createdAt: Long,
    )

    private fun forumPostOf(o: JSONObject) = ForumPost(
        id = o.optInt("id"),
        title = o.optString("title"),
        body = o.optString("body"),
        author = o.optString("author"),
        authorAvatar = o.optString("author_avatar"),
        authorRole = o.optString("author_role"),
        boardName = o.optString("board_name"),
        boardSlug = o.optString("board_slug"),
        commentCount = o.optInt("comment_count"),
        votes = o.optInt("votes"),
        createdAt = o.optLong("created_at"),
        tags = runCatching {
            val a = o.optJSONArray("tags") ?: return@runCatching emptyList()
            (0 until a.length()).map { a.optString(it) }
        }.getOrDefault(emptyList()),
    )

    /** 帖子列表。sort = hot|top|new|all，board = all 或板块 slug。 */
    suspend fun forumPosts(sort: String = "hot", board: String = "all", page: Int = 1): List<ForumPost>? {
        val path = "/backend/api.php/posts?sort=" + sort + "&board=" + board + "&page=" + page
        val root = json(HPlus.call("GET", path, null)) ?: return null
        if (root.has("error")) return null
        val arr = root.optJSONArray("data") ?: return emptyList()
        val out = mutableListOf<ForumPost>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            out.add(forumPostOf(o))
        }
        return out
    }

    /** 单个帖子（含完整正文）。 */
    suspend fun forumPost(id: Int): ForumPost? {
        if (id <= 0) return null
        val root = json(HPlus.call("GET", "/backend/api.php/posts/" + id, null)) ?: return null
        val o = root.optJSONObject("data") ?: root.optJSONObject("post") ?: root
        if (o.has("error")) return null
        return forumPostOf(o).takeIf { it.id > 0 }
    }

    /** 某帖的评论。 */
    suspend fun forumComments(postId: Int): List<ForumComment>? {
        if (postId <= 0) return null
        val root = json(HPlus.call("GET", "/backend/api.php/posts/" + postId + "/comments", null)) ?: return null
        val arr = root.optJSONArray("data") ?: root.optJSONArray("comments") ?: return emptyList()
        val out = mutableListOf<ForumComment>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            out.add(
                ForumComment(
                    id = o.optInt("id"),
                    author = o.optString("author"),
                    authorAvatar = o.optString("author_avatar"),
                    body = o.optString("body"),
                    createdAt = o.optLong("created_at"),
                )
            )
        }
        return out
    }

    /** 发帖。 */
    suspend fun forumCreatePost(title: String, body: String, board: String = "all"): String {
        if (title.isBlank() || body.isBlank()) return "标题和内容都不能为空"
        val payload = JSONObject().put("title", title.trim()).put("body", body.trim()).put("board", board)
        val root = json(HPlus.call("POST", "/backend/api.php/posts", payload.toString())) ?: return "网络不可用"
        if (root.has("error")) return root.optString("error").ifBlank { "发帖失败" }
        return ""
    }

    /** 上传诊断日志，服务端存成 backend/uploads/logs/log_<uid>_<时间>.txt。 */
    suspend fun uploadLog(text: String, note: String = ""): Boolean {
        if (text.isBlank()) return false
        val payload = JSONObject().put("text", text.take(200_000)).put("note", note.take(200))
        val root = json(HPlus.call("POST", action("uploadlog"), payload.toString())) ?: return false
        return !root.has("error")
    }

    suspend fun friends(): List<Member>? {
        val root = json(HPlus.call("GET", action("friends"), null)) ?: return null
        if (root.has("error")) return null
        val arr = root.optJSONArray("friends") ?: return emptyList()
        val out = mutableListOf<Member>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            val id = o.optInt("id")
            if (id <= 0) continue
            out.add(Member(id = id, username = o.optString("username"), avatar = o.optString("avatar")))
        }
        return out
    }

    /** 删除好友（双向）。 */
    suspend fun unfriend(userId: Int): Boolean {
        if (userId <= 0) return false
        val payload = JSONObject().put("user_id", userId)
        val root = json(HPlus.call("POST", action("unfriend"), payload.toString())) ?: return false
        return !root.has("error")
    }

    suspend fun users(query: String = ""): List<Member>? {
        val path = if (query.isBlank()) {
            action("users")
        } else {
            action("users") + "&q=" + URLEncoder.encode(query, "UTF-8")
        }
        val root = json(HPlus.call("GET", path, null)) ?: return null
        if (root.has("error")) return null
        val array = root.optJSONArray("users") ?: return null
        val out = mutableListOf<Member>()
        for (i in 0 until array.length()) {
            val o = array.optJSONObject(i) ?: continue
            val id = o.optInt("id")
            if (id <= 0) continue
            out.add(Member(id, o.optString("username"), o.optString("avatar")))
        }
        return out
    }

    /**
     * 增量拉取：`since` 是游标，返回 id > since 的消息。
     *
     * [before] > 0 时改问「比它更早的最近 50 条」（服务端按 id DESC 返回，这里翻回升序），
     * 也就是聊天界面往上翻历史要的那一页。不传就是原来的行为 —— 既有调用点零改动。
     */
    /**
     * 最近一次 sync 失败的原因；成功即清空。
     * 聊天页靠它区分「真的没有消息」和「根本没拉到」——这两件事在界面上必须长得不一样。
     */
    @Volatile
    var lastSyncError: String? = null
        private set

    suspend fun sync(since: Long, before: Long = 0): List<Msg>? {
        val url = buildString {
            append(action("sync"))
            append("&since=").append(since)
            if (before > 0L) append("&before=").append(before)
        }
        val root = json(HPlus.call("GET", url, null))
        if (root == null) {
            lastSyncError = "sync 响应不是 JSON"
            Diag.error("sync", lastSyncError!!)
            return null
        }
        if (root.has("error")) {
            // 服务端 500 时这里会带上 error/db 两个字段。以前一律 return null，
            // 界面上就只剩「还没有消息」——看起来像对方没发过消息，实际是整条查询炸了。
            lastSyncError = root.optString("error") + " " + root.optString("db")
            Diag.error("sync", lastSyncError!!)
            return null
        }
        val array = root.optJSONArray("messages") ?: return null
        lastSyncError = null
        return parseMessages(array)
    }

    private fun parseMessages(array: JSONArray): List<Msg> {
        val out = mutableListOf<Msg>()
        for (i in 0 until array.length()) {
            val o = array.optJSONObject(i) ?: continue
            if (o.optLong("id") <= 0) continue
            out.add(
                Msg(
                    id = o.optLong("id"),
                    convId = o.optInt("conv_id"),
                    userId = o.optInt("user_id"),
                    username = o.optString("username"),
                    kind = o.optString("kind", "text"),
                    text = if (o.isNull("text")) "" else o.optString("text").takeIf { it != "null" }.orEmpty(),
                    fileName = o.optString("file_name"),
                    fileSize = o.optLong("file_size"),
                    filePath = o.optString("file_path"),
                    // 后端一直返回这四个字段，但 sync 这条路径以前没解析：
                    // 结果引用回复只在发送方本机看得到，接收方和重启后全丢；p2p 直连地址也恒空。
                    p2p = o.optString("p2p"),
                    quoteId = o.optLong("quote_id"),
                    quoteText = o.optString("quote_text"),
                    quoteWho = o.optString("quote_who"),
                    createdAt = o.optString("created_at"),
                )
            )
        }
        return out
    }

    /**
     * 冷启动一次拿全。
     *
     * 这台主机每个请求的固定开销就有 1.1–1.3 秒（TLS + PHP 进程 + MySQL 连接），
     * 端点里查几张表完全淹没在噪声里 —— 实测连「一行库都不查」的 version 都不比 chats 快。
     * 所以冷启动真正的优化不是让查询更快，而是**少发请求**：
     * 原来是 me→chats→sync→requests→remarks 五个往返，现在一个。
     */
    data class Boot(
        val uid: Int,
        val name: String,
        val chats: List<Conv>,
        val messages: List<Msg>,
        val requests: List<FriendReq>,
        val remarks: Map<Int, String>,
        val blocks: List<Int>,
        val friends: List<Member>,
        val release: ReleaseInfo?,
        val errors: List<String>,
    )

    /** 后端随 boot 一起带回来的版本信息。Updater 优先用它，省掉启动时的一次往返。 */
    data class ReleaseInfo(
        val code: Int,
        val name: String,
        val url: String,
        val size: Long,
        val notes: String,
        val at: Long = System.currentTimeMillis(),
    )

    /** boot 拿到的版本信息放在这儿，Updater.check() 直接复用（超过 10 分钟才重新问）。 */
    @Volatile
    var lastRelease: ReleaseInfo? = null
        private set

    suspend fun boot(since: Long): Boot? {
        val root = json(HPlus.call("GET", action("boot") + "&since=" + since, null))
        if (root == null) {
            lastSyncError = "boot 响应不是 JSON"
            Diag.error("boot", lastSyncError!!)
            return null
        }
        if (root.has("error")) {
            lastSyncError = root.optString("error") + " " + root.optString("db")
            Diag.error("boot", lastSyncError!!)
            return null
        }
        val errors = mutableListOf<String>()
        root.optString("chats_error").takeIf { it.isNotBlank() }?.let { errors.add("chats: " + it) }
        root.optString("messages_error").takeIf { it.isNotBlank() }?.let { errors.add("messages: " + it) }
        root.optString("extra_error").takeIf { it.isNotBlank() }?.let { errors.add("extra: " + it) }
        val me = root.optJSONObject("me")
        return Boot(
            uid = me?.optInt("id", 0) ?: 0,
            name = me?.optString("username").orEmpty(),
            chats = parseConvs(root),
            messages = root.optJSONArray("messages")?.let { parseMessages(it) } ?: emptyList(),
            requests = parseRequests(root),
            remarks = parseRemarks(root),
            blocks = root.optJSONArray("blocks")?.let { arr ->
                (0 until arr.length()).map { arr.optInt(it) }.filter { it > 0 }
            } ?: emptyList(),
            friends = root.optJSONArray("friends")?.let { arr ->
                (0 until arr.length()).mapNotNull { i ->
                    val o = arr.optJSONObject(i) ?: return@mapNotNull null
                    val id = o.optInt("id")
                    if (id <= 0) null
                    else Member(id, o.optString("username"), o.optString("avatar"), false)
                }
            } ?: emptyList(),
            release = root.optJSONObject("release")?.let { r ->
                val code = r.optInt("versionCode", 0)
                if (code <= 0) null
                else ReleaseInfo(
                    code = code,
                    name = r.optString("versionName"),
                    url = r.optString("url"),
                    size = r.optLong("size"),
                    notes = r.optString("notes"),
                )
            },
            errors = errors,
        ).also {
            lastSyncError = if (errors.isEmpty()) null else errors.joinToString("；")
            if (lastSyncError != null) Diag.error("boot", lastSyncError!!)
            lastRelease = it.release
        }
    }

    /** 一轮轮询：新消息 + 当前会话撤回清单（+ 需要时带会话列表）。原来这是两个往返。 */
    data class PollResult(
        val messages: List<Msg>,
        val recalled: List<Long>,
        val chats: List<Conv>?,
        val error: String?,
    )

    suspend fun poll(since: Long, conv: Int = 0, full: Boolean = false): PollResult? {
        val url = buildString {
            append(action("poll")).append("&since=").append(since)
            if (conv > 0) append("&conv=").append(conv)
            if (full) append("&full=1")
        }
        val root = json(HPlus.call("GET", url, null))
        if (root == null) {
            lastSyncError = "poll 响应不是 JSON"
            Diag.error("poll", lastSyncError!!)
            return null
        }
        val err = root.optString("error").takeIf { it.isNotBlank() }
        if (root.has("error")) {
            lastSyncError = err + " " + root.optString("db")
            Diag.error("poll", lastSyncError!!)
        } else {
            lastSyncError = null
        }
        return PollResult(
            messages = root.optJSONArray("messages")?.let { parseMessages(it) } ?: emptyList(),
            recalled = root.optJSONArray("recalled")?.let { arr ->
                (0 until arr.length()).map { arr.optLong(it) }.filter { it > 0 }
            } ?: emptyList(),
            chats = if (root.has("chats")) parseConvs(root) else null,
            error = err,
        )
    }

    private fun parseConvs(root: JSONObject): List<Conv> {
        val array = root.optJSONArray("chats") ?: return emptyList()
        val out = mutableListOf<Conv>()
        for (i in 0 until array.length()) {
            val o = array.optJSONObject(i) ?: continue
            if (o.optInt("id") <= 0) continue
            out.add(conv(o))
        }
        return out
    }

    private fun parseRequests(root: JSONObject): List<FriendReq> {
        val arr = root.optJSONArray("requests") ?: return emptyList()
        val out = mutableListOf<FriendReq>()
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            out.add(
                FriendReq(
                    id = o.optInt("id"),
                    fromId = o.optInt("from_id"),
                    username = o.optString("username"),
                    avatar = o.optString("avatar"),
                    note = o.optString("note"),
                )
            )
        }
        return out
    }

    private fun parseRemarks(root: JSONObject): Map<Int, String> {
        val obj = root.optJSONObject("remarks") ?: return emptyMap()
        val out = mutableMapOf<Int, String>()
        obj.keys().forEach { key ->
            val uid = key.toIntOrNull() ?: return@forEach
            if (uid > 0) out[uid] = obj.optString(key)
        }
        return out
    }

    suspend fun send(
        convId: Int,
        kind: String = "text",
        text: String = "",
        filePath: String = "",
        fileName: String = "",
        fileSize: Long = 0,
        p2p: String = "",
        clientId: String = "",
        quoteId: Long = 0,
    ): Msg? {
        if (convId <= 0) return null
        val payload = JSONObject()
            .put("conv_id", convId)
            .put("kind", kind)
            .put("text", text)
            .put("file_path", filePath)
            .put("file_name", fileName)
            .put("file_size", fileSize)
        if (p2p.isNotBlank()) payload.put("p2p", p2p)
        if (clientId.isNotBlank()) payload.put("client_id", clientId)
        if (quoteId > 0) payload.put("quote_id", quoteId)
        val root = json(HPlus.call("POST", action("send"), payload.toString())) ?: return null
        if (root.has("error")) return null
        val o = root.optJSONObject("message") ?: return null
        val id = o.optLong("id")
        if (id <= 0) return null
        return Msg(
            id = id,
            convId = o.optInt("conv_id"),
            userId = o.optInt("user_id"),
            username = o.optString("username"),
            kind = o.optString("kind", "text"),
            text = if (o.isNull("text")) "" else o.optString("text").takeIf { it != "null" }.orEmpty(),
            fileName = o.optString("file_name"),
            fileSize = o.optLong("file_size"),
            filePath = o.optString("file_path"),
            p2p = o.optString("p2p"),
            quoteId = o.optLong("quote_id"),
            quoteText = o.optString("quote_text"),
            quoteWho = o.optString("quote_who"),
            createdAt = o.optString("created_at"),
        )
    }

    suspend fun start(userId: Int): Int? {
        if (userId <= 0) return null
        val root = json(
            HPlus.call("POST", action("start"), JSONObject().put("user_id", userId).toString())
        ) ?: return null
        val id = root.optInt("conv_id")
        return if (id > 0) id else null
    }

    suspend fun group(title: String, members: List<Int>): Int? {
        val ids = members.filter { it > 0 }.distinct()
        if (title.isBlank() || ids.isEmpty()) return null
        val payload = JSONObject().put("title", title).put("members", ids.joinToString(","))
        val root = json(HPlus.call("POST", action("group"), payload.toString())) ?: return null
        val id = root.optInt("conv_id")
        return if (id > 0) id else null
    }

    /**
     * Multipart upload to the forum's own attachment endpoint (api.php?r=upload-attachment).
     * It is part of the forum, so it is already known to run on the host, and it validates the
     * extension whitelist. Returns the stored relative path plus the byte count.
     */
    suspend fun upload(file: File, name: String): Pair<String?, Long> = withContext(Dispatchers.IO) {
        if (!file.exists()) return@withContext null to 0L
        val boundary = "----SChat" + System.nanoTime()
        val safe = name.ifBlank { file.name }.substringAfterLast('/')
        val conn = runCatching {
            // 这条没走 HPlus.call()，所以要自己拼 sharecode。
            // 不带的话边缘层回 403 的 HTML，解析不出 path，发图会静默失败。
            (URL(
                HPlus.base + "/backend/api.php?r=upload-attachment" +
                    if (HPlus.shareCode.isNotEmpty()) "&sharecode=" + HPlus.shareCode else ""
            ).openConnection() as HttpURLConnection)
        }.getOrNull() ?: return@withContext null to 0L
        val text = try {
            conn.requestMethod = "POST"
            conn.connectTimeout = 20000
            conn.readTimeout = 60000
            conn.doOutput = true
            conn.setRequestProperty("Content-Type", "multipart/form-data; boundary=$boundary")
            conn.setRequestProperty("User-Agent", "SChat/1.0 (Android)")
            HPlus.cookieHeader()?.let { conn.setRequestProperty("Cookie", it) }
            conn.outputStream.use { out ->
                out.write(
                    ("--$boundary\r\nContent-Disposition: form-data; name=\"file\"; filename=\"$safe\"\r\n" +
                        "Content-Type: application/octet-stream\r\n\r\n").toByteArray()
                )
                file.inputStream().use { it.copyTo(out) }
                out.write("\r\n--$boundary--\r\n".toByteArray())
            }
            val code = conn.responseCode
            val stream = if (code in 200..299) conn.inputStream else conn.errorStream
            stream?.bufferedReader()?.use { it.readText() }.orEmpty()
        } catch (e: Exception) {
            ""
        } finally {
            conn.headerFields?.forEach { (field, values) ->
                if (field != null && field.equals("Set-Cookie", ignoreCase = true)) {
                    values?.forEach { HPlus.rememberCookie(it) }
                }
            }
            conn.disconnect()
        }
        val root = json(text) ?: return@withContext null to 0L
        if (root.has("error")) return@withContext null to 0L
        val path = root.optString("path").ifBlank { root.optString("file_path") }
        if (path.isBlank()) return@withContext null to 0L
        path to root.optLong("size")
    }
}
