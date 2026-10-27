package com.mango.chat.app

sealed interface Screen {
    data object Chats : Screen
    data class Thread(val chatId: String) : Screen
    data object NewChat : Screen
    data object CreateGroup : Screen
    data class GroupInfo(val chatId: String) : Screen
    data object Search : Screen
    data object Requests : Screen
    data class Post(val postId: Long) : Screen
    data object Me : Screen
    data object Settings : Screen
}

fun encodeScreen(screen: Screen): String = when (screen) {
    Screen.Chats -> "chats"
    Screen.NewChat -> "new"
    Screen.CreateGroup -> "create"
    Screen.Search -> "search"
    Screen.Requests -> "requests"
    Screen.Me -> "me"
    Screen.Settings -> "settings"
    is Screen.Thread -> "thread|${screen.chatId}"
    is Screen.GroupInfo -> "info|${screen.chatId}"
    is Screen.Post -> "post|${screen.postId}"
}

fun decodeScreen(encoded: String): Screen {
    val parts = encoded.split("|")
    return when (parts[0]) {
        "new" -> Screen.NewChat
        "create" -> Screen.CreateGroup
        "search" -> Screen.Search
        "requests" -> Screen.Requests
        "me" -> Screen.Me
        "settings" -> Screen.Settings
        "thread" -> Screen.Thread(parts.getOrElse(1) { "d-maya" })
        "info" -> Screen.GroupInfo(parts.getOrElse(1) { "g-studio" })
        "post" -> Screen.Post(parts.getOrNull(1)?.toLongOrNull() ?: 1L)
        else -> Screen.Chats
    }
}
