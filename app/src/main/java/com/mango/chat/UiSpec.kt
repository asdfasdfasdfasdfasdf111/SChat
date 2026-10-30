package com.mango.chat

/**
 * 由 tools/gen-ui.py 从 ui/screens.json 生成 —— **不要手改**。
 * Windows Phone 版有一份同源产物（SChat-WP/SChat/UiSpec.cs），两边的数字永远一样。
 */
object UiSpec {
    const val ACCENT = "#1BA1E2"
    const val BACKGROUND = "#000000"

    data class Pivot(val id: String, val title: String, val api: String)
    data class Screen(val id: String, val title: String, val route: String)

    val pivots = listOf(
        Pivot("chats", "最近", "touch.php?action=chats"),
        Pivot("hot", "公共频道", "touch.php?action=hot"),
        Pivot("people", "联系人", "touch.php?action=friends"),
        Pivot("feed", "动态", "touch.php?action=posts"),
        Pivot("me", "我", "touch.php?action=me")
    )

    val screens = listOf(
        Screen("login", "登录", "LoginPage"),
        Screen("thread", "消息", "ChatPage"),
        Screen("post", "动态", "PostPage")
    )

    val bubbleMine = "#1BA1E2"
    val bubbleTheirs = "#1F1F1F"

    const val TITLE_SIZE = 42
    const val PIVOT_SIZE = 34
    const val ROW_HEIGHT = 68
    const val AVATAR = 44
    const val TAB_UNDERLINE = 2

    val backgrounds = listOf("", "#1A1A1A", "#101C2B", "#10241C", "#1E1428", "#0E1A26")

    /** 和 Windows 版同源：都从 app/build.gradle.kts 读。 */
    const val VERSION_CODE = 50
    const val VERSION_NAME = "Beta 3.1"
}
