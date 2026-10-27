package com.mango.chat.store

import com.mango.chat.core.*
import com.mango.chat.infra.net.ChatApi
import kotlinx.coroutines.launch

/** 动态流、点赞、评论。 */
class StoreFeed(
    private val b: StoreBase,
    private val people: StorePeople,
) {
    private val s get() = b.s
    // ---- feed ------------------------------------------------------------------------------
    // ---- 动态：全部走服务端 --------------------------------------------------------------
    suspend fun refreshHot() {
        if (!s.remote) return
        val list = ChatApi.hot() ?: return
        s.hotPosts.clear()
        s.hotPosts.addAll(list)
    }

    suspend fun refreshPosts() {
        if (!s.remote) return
        val list = ChatApi.posts()
        android.util.Log.d("SChatFeed", "posts() -> ${list?.size ?: "null"}")
        if (list == null) return
        val mapped = list.map { p ->
            val who = people.ensureContact(p.userId, p.username, p.avatar)
            Post(
                id = p.id.toLong(),
                authorId = if (p.userId == s.myUid) "me" else who.id,
                text = p.text,
                tint = null,
                time = b.stampOf(p.createdAt).let { (t, d) -> if (d == "today") t else d },
                likes = p.likes,
                liked = p.liked,
                comments = p.comments.map { c ->
                    val a = people.ensureContact(c.userId, c.username, "")
                    Comment(if (c.userId == s.myUid) "me" else a.id, c.text)
                },
                imagePath = p.imagePath,
            )
        }
        s.posts.clear()
        s.posts.addAll(mapped)
    }

    /** 发一条动态；imagePath 是已经上传好的服务端路径。 */
    fun addPost(text: String, imagePath: String = "", onDone: () -> Unit = {}) {
        val trimmed = text.trim()
        if (trimmed.isEmpty() && imagePath.isBlank()) return
        if (!s.remote) { onDone(); return }
        s.scope.launch {
            val ok = ChatApi.createPost(trimmed, imagePath)
            android.util.Log.d("SChatFeed", "createPost ok=$ok text=${trimmed.take(20)} img=$imagePath")
            refreshPosts()
            onDone()
        }
    }

    fun toggleLike(postId: Long) {
        val i = s.posts.indexOfFirst { it.id == postId }
        if (i < 0) return
        val p = s.posts[i]
        // 先动界面（点了就得有反应），再让服务端对齐
        s.posts[i] = p.copy(liked = !p.liked, likes = p.likes + if (p.liked) -1 else 1)
        if (!s.remote) return
        s.scope.launch {
            val r = ChatApi.likePost(postId.toInt()) ?: return@launch
            val at = s.posts.indexOfFirst { it.id == postId }
            if (at >= 0) s.posts[at] = s.posts[at].copy(liked = r.first, likes = r.second)
        }
    }

    fun addComment(postId: Long, text: String) {
        val trimmed = text.trim()
        if (trimmed.isEmpty()) return
        val i = s.posts.indexOfFirst { it.id == postId }
        if (i < 0) return
        s.posts[i] = s.posts[i].copy(comments = s.posts[i].comments + Comment("me", trimmed))
        if (!s.remote) return
        s.scope.launch {
            ChatApi.commentPost(postId.toInt(), trimmed)
            refreshPosts()
        }
    }
}
