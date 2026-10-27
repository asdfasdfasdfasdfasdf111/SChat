package com.mango.chat

import android.Manifest
import android.graphics.Color as AndroidColor
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.enableEdgeToEdge
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.border
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLifecycleOwner
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.core.view.WindowCompat
import com.metrocompose.MetroAccents
import com.mango.chat.core.Incoming
import com.metrocompose.MetroButton
import com.metrocompose.MetroLight
import com.metrocompose.MetroNavHost
import com.metrocompose.MetroRegular
import com.metrocompose.MetroRisingPage
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import com.metrocompose.MetroTopBanner
import com.metrocompose.rememberMetroBackStack
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.io.File
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.net.HPlus
import com.mango.chat.infra.prefs.LocalPrefs
import com.mango.chat.infra.service.ChatService
import com.mango.chat.infra.service.Updater
import com.mango.chat.infra.service.ensureChannels
import com.mango.chat.infra.transfer.BlobFetcher
import com.mango.chat.store.ChatStore
import com.mango.chat.ui.onAccent
import com.mango.chat.feature.auth.AuthFlow
import com.mango.chat.feature.chat.ChatScreen
import com.mango.chat.feature.chat.CreateGroupScreen
import com.mango.chat.feature.chat.GroupInfoScreen
import com.mango.chat.feature.chats.ChatsScreen
import com.mango.chat.feature.chats.SearchScreen
import com.mango.chat.feature.contacts.NewChatScreen
import com.mango.chat.feature.contacts.RequestsScreen
import com.mango.chat.feature.feed.PostScreen
import com.mango.chat.feature.profile.MeScreen
import com.mango.chat.feature.profile.Prefs
import com.mango.chat.feature.profile.ProfilePage
import com.mango.chat.feature.profile.SettingsScreen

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

class MainActivity : ComponentActivity() {

    /** 点通知进来时要打开的那个会话；单例，onNewIntent 时刷新。 */
    private val deepLink = mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        deepLink.value = intent?.getStringExtra(ChatService.EXTRA_CHAT_ID)
        // Transparent bars, not the default scrim: on a black page the scrim reads as a pale strip
        // along the bottom edge, which is exactly what a full-bleed Metro page must not have.
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.auto(AndroidColor.TRANSPARENT, AndroidColor.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.auto(AndroidColor.TRANSPARENT, AndroidColor.TRANSPARENT)
        )
        if (Build.VERSION.SDK_INT >= 29) {
            window.isNavigationBarContrastEnforced = false
        }
        setContent { MangoChat(deepLink) }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        intent.getStringExtra(ChatService.EXTRA_CHAT_ID)?.let { deepLink.value = it }
    }
}

@Composable
fun MangoChat(deepLink: MutableState<String?>) {
    val local = LocalPrefs(LocalContext.current)
    var accentIndex by rememberSaveable { mutableIntStateOf(local.int("accent", 4)) } // cyan
    var dark by rememberSaveable { mutableStateOf(local.bool("dark", true)) }
    val prefs = remember {
        Prefs().also {
            it.typing = local.bool("typing", true)
            it.receipts = local.bool("receipts", true)
            it.sounds = local.bool("sounds", true)
            it.previews = local.bool("previews", true)
        }
    }
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    val store = remember(scope) { ChatStore(scope, File(context.filesDir, "media")) }
    val nav = rememberMetroBackStack(Screen.Chats, ::encodeScreen, ::decodeScreen)

    // A cold start is signed out: the app opens on the sign-in page.
    var loggedIn by remember { mutableStateOf(false) }
    var booting by remember { mutableStateOf(true) }
    var myUid by rememberSaveable { mutableIntStateOf(0) }
    var userName by rememberSaveable { mutableStateOf("") }
    var displayName by rememberSaveable { mutableStateOf(local.string("name", "")) }
    var bio by rememberSaveable { mutableStateOf(local.string("bio", "")) }
    var avatarIndex by rememberSaveable { mutableIntStateOf(local.int("avatarIndex", 0)) }
    var avatarPath by rememberSaveable { mutableStateOf(local.string("avatar", "")) }

    // 冷启动先试着复用上次的登录态（cookie 六小时有效）：省掉一次 slowAES 挑战和整轮登录。
    // 这一步期间显示启动页，别先闪一下登录页。
    LaunchedEffect(Unit) {
        if (HPlus.restoreSession(context)) {
            // 先把上次的会话列表摆出来（毫秒级），网络回来再换成真数据
            store.importChats(local.string("chats_cache", ""))
            val savedUid = local.int("uid", 0)
            val savedName = local.string("account", "")
            if (savedUid > 0 && savedName.isNotBlank()) {
                myUid = savedUid
                userName = savedName
                displayName = local.string("name", "").ifBlank { savedName }
                loggedIn = true
            } else {
                // 老版本升上来的，没有存 uid，只好问一次
                val me = ChatApi.me()
                if (me != null) {
                    myUid = me.first
                    userName = me.second
                    displayName = local.string("name", "").ifBlank { me.second }
                    loggedIn = true
                } else {
                    HPlus.clearSession(context)
                }
            }
        }
        booting = false
    }

    // uid 一确定就存下来，下次冷启动连 me 都不用问
    LaunchedEffect(myUid) {
        if (myUid > 0) local.putInt("uid", myUid)
    }

    // 会话列表一变就落一份缓存，供下次冷启动秒开
    LaunchedEffect(store.chats.toList()) {
        if (store.remote) local.putString("chats_cache", store.exportChats())
    }

    LaunchedEffect(accentIndex, dark) {
        local.putInt("accent", accentIndex)
        local.putBool("dark", dark)
    }
    LaunchedEffect(prefs.typing, prefs.receipts, prefs.sounds, prefs.previews) {
        local.putBool("typing", prefs.typing)
        local.putBool("receipts", prefs.receipts)
        local.putBool("sounds", prefs.sounds)
        local.putBool("previews", prefs.previews)
    }
    LaunchedEffect(userName, displayName, bio, avatarIndex, avatarPath) {
        if (userName.isNotBlank()) {
            local.putString("account", userName)
            local.putString("name", displayName)
            local.putString("bio", bio)
            local.putInt("avatarIndex", avatarIndex)
            local.putString("avatar", avatarPath)
        }
    }

    // 自动更新：登录后问一次服务端版本，比自己新就弹窗（居中的 Metro 消息框）。
    var update by remember { mutableStateOf<Updater.Release?>(null) }
    var updateBusy by remember { mutableStateOf(false) }
    var updateProgress by remember { mutableIntStateOf(0) }

    // 通知权限（Android 13+ 要运行时问一次）
    val notifPermission = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { }

    LaunchedEffect(loggedIn) {
        if (!loggedIn) {
            ChatService.stop(context)
            return@LaunchedEffect
        }
        ensureChannels(context)
        if (Build.VERSION.SDK_INT >= 33 &&
            ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) !=
            PackageManager.PERMISSION_GRANTED
        ) {
            notifPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
        }
        ChatService.start(context)
        val release = Updater.check() ?: return@LaunchedEffect
        if (release.code > Updater.installedVersionCode(context)) update = release
    }

    // 前台/后台切换：前台时通知交给界面里的横幅，不再弹系统通知
    // 网络状态：断了要立刻说出来，不能让用户以为软件卡死
    var isOnline by remember { mutableStateOf(true) }
    DisposableEffect(Unit) {
        val cm = context.getSystemService(android.content.Context.CONNECTIVITY_SERVICE)
            as android.net.ConnectivityManager
        val cb = object : android.net.ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: android.net.Network) { isOnline = true }
            override fun onLost(network: android.net.Network) { isOnline = false }
            override fun onUnavailable() { isOnline = false }
        }
        runCatching { cm.registerDefaultNetworkCallback(cb) }
        onDispose { runCatching { cm.unregisterNetworkCallback(cb) } }
    }

    val lifecycleOwner = LocalLifecycleOwner.current
    DisposableEffect(lifecycleOwner) {
        val observer = LifecycleEventObserver { _, event ->
            when (event) {
                Lifecycle.Event.ON_START -> {
                    ChatService.appVisible = true
                    BlobFetcher.foreground = true   // 前台放开跑满带宽
                }
                Lifecycle.Event.ON_STOP -> {
                    ChatService.appVisible = false
                    BlobFetcher.foreground = false  // 后台降档，但做种不停
                }
                else -> Unit
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
    }

    // 点通知进来：登录态下直接打开那个会话
    LaunchedEffect(loggedIn, deepLink.value) {
        val target = deepLink.value ?: return@LaunchedEffect
        if (!loggedIn) return@LaunchedEffect
        deepLink.value = null
        nav.push(Screen.Thread(target))
    }

    // Signing in opens the real conversation list; from then on the app polls for new messages
    // instead of making them up. A failed poll leaves the screen exactly as it was.
    /** 会话失效时的收尾：本地不能留下任何账号痕迹，也不能留下一屏别人的旧会话。 */
    fun signOutLocally() {
        HPlus.clearSession(context)
        local.putString("chats_cache", "")
        local.putInt("uid", 0)
        store.reset()
        ChatService.stop(context)
        nav.replaceAll(Screen.Chats)
        loggedIn = false
    }

    LaunchedEffect(loggedIn, myUid) {
        if (!loggedIn) return@LaunchedEffect
        store.myName = displayName.ifBlank { userName }
        store.startSession(myUid)
        // 第一轮就可能撞上过期：立刻判一次，别等到下一个轮询周期
        if (HPlus.consumeUnauthorized()) {
            signOutLocally()
            return@LaunchedEffect
        }
        var tick = 0
        while (true) {
            delay(3_000)
            // 服务器说「请先登录」= cookie 过期。带着一屏缓存假装在线是错的，
            // 立刻退回登录页并清掉本地账号数据。
            if (HPlus.consumeUnauthorized()) {
                signOutLocally()
                return@LaunchedEffect
            }
            tick++
            store.pollOnce(full = tick % 5 == 0)
        }
    }

    // The accent is animated at the theme level, so choosing a colour crossfades the whole app.
    val accent by animateColorAsState(
        targetValue = MetroAccents[accentIndex].second,
        animationSpec = tween(320),
        label = "accent"
    )

    var profileContact by remember { mutableStateOf<String?>(null) }
    var profileOpen by remember { mutableStateOf(false) }

    val view = LocalView.current
    val activity = LocalContext.current as ComponentActivity
    SideEffect {
        WindowCompat.getInsetsController(activity.window, view).apply {
            isAppearanceLightStatusBars = !dark
            isAppearanceLightNavigationBars = !dark
        }
    }

    MetroTheme(accent = accent, dark = dark) {
        if (!isOnline) {
            Box(
                Modifier
                    .fillMaxWidth()
                    .background(androidx.compose.ui.graphics.Color(0xFFE51400))
                    .padding(vertical = 6.dp),
                contentAlignment = Alignment.Center
            ) {
                Text(
                    "无网络连接",
                    color = androidx.compose.ui.graphics.Color.White,
                    fontFamily = MetroRegular,
                    fontSize = 12.sp
                )
            }
        }

        if (!loggedIn && booting) {
            Box(Modifier.fillMaxSize().background(MetroTheme.colors.bg), contentAlignment = Alignment.Center) {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text("SChat", color = MetroTheme.colors.fg, fontFamily = MetroLight, fontSize = 40.sp)
                    Spacer(Modifier.height(8.dp))
                    Text("正在连接…", color = MetroTheme.colors.subtle, fontFamily = MetroRegular, fontSize = 14.sp)
                }
            }
        } else if (!loggedIn) {
            AuthFlow(onLoggedIn = { user ->
                val same = local.string("account", "") == user.username
                myUid = user.id
                HPlus.persistSession(context)
                userName = user.username
                displayName = if (same && local.string("name", "").isNotBlank()) {
                    local.string("name", "")
                } else {
                    user.username.ifBlank { user.email }
                }
                bio = if (same) local.string("bio", "") else ""
                avatarIndex = if (same) local.int("avatarIndex", 0) else 0
                avatarPath = if (user.avatar.isNotBlank()) user.avatar else if (same) local.string("avatar", "") else ""
                nav.replaceAll(Screen.Chats)
                loggedIn = true
            })
        } else {
        Box(Modifier.fillMaxSize().background(MetroTheme.colors.bg)) {
            MetroNavHost(
                backStack = nav,
                modifier = Modifier.fillMaxSize()
            ) { screen ->
                when (screen) {
                    Screen.Chats -> ChatsScreen(
                        store = store,
                        continuum = !nav.isPopping,
                        onOpen = { nav.push(Screen.Thread(it)) },
                        onNewChat = { nav.push(Screen.NewChat) },
                        onSearch = { nav.push(Screen.Search) },
                        onSettings = { nav.push(Screen.Settings) },
                        onMe = { nav.push(Screen.Me) },
                        meGlyph = displayName.take(1).ifBlank { "我" },
                        onRequests = { nav.push(Screen.Requests) },
                        onPost = { nav.push(Screen.Post(it)) }
                    )
                    is Screen.Thread -> ChatScreen(
                        store = store,
                        chatId = screen.chatId,
                        showTyping = prefs.typing,
                        continuum = !nav.isPopping,
                        onBack = { nav.pop() },
                        onOpenInfo = { nav.push(Screen.GroupInfo(it)) },
                        onOpenProfile = {
                            profileContact = it
                            profileOpen = true
                        }
                    )
                    Screen.NewChat -> NewChatScreen(
                        store = store,
                        onBack = { nav.pop() },
                        onOpen = { nav.push(Screen.Thread(it)) },
                        onNewGroup = { nav.push(Screen.CreateGroup) },
                        onRequests = { nav.push(Screen.Requests) }
                    )
                    Screen.CreateGroup -> CreateGroupScreen(
                        store = store,
                        onBack = { nav.pop() },
                        onCreated = { id ->
                            nav.popTo(Screen.Chats)
                            nav.push(Screen.Thread(id))
                        }
                    )
                    is Screen.GroupInfo -> GroupInfoScreen(
                        store = store,
                        chatId = screen.chatId,
                        onBack = { nav.pop() },
                        onLeft = { nav.popTo(Screen.Chats) },
                        onOpenProfile = {
                            profileContact = it
                            profileOpen = true
                        },
                        onOpenChat = { nav.push(Screen.Thread(it)) }
                    )
                    Screen.Search -> SearchScreen(
                        store = store,
                        onBack = { nav.pop() },
                        onOpenChat = { nav.push(Screen.Thread(it)) },
                        onOpenProfile = {
                            profileContact = it
                            profileOpen = true
                        }
                    )
                    Screen.Requests -> RequestsScreen(
                        store = store,
                        onBack = { nav.pop() },
                        onOpenChat = { nav.push(Screen.Thread(it)) }
                    )
                    is Screen.Post -> PostScreen(
                        store = store,
                        postId = screen.postId,
                        onBack = { nav.pop() },
                        onOpenProfile = {
                            profileContact = it
                            profileOpen = true
                        }
                    )
                    Screen.Me -> MeScreen(
                        account = userName,
                        name = displayName.ifBlank { userName },
                        bio = bio,
                        avatarIndex = avatarIndex,
                        avatarPath = avatarPath,
                        onAvatarChanged = { avatarPath = it },
                        onBack = { nav.pop() },
                        onSave = { name, signature, avatar ->
                            displayName = name.ifBlank { userName }
                            bio = signature
                            avatarIndex = avatar
                        }
                    )
                    Screen.Settings -> SettingsScreen(
                        prefs = prefs,
                        onBack = { nav.pop() },
                        accentIndex = accentIndex,
                        dark = dark,
                        userName = userName,
                        onAccent = { accentIndex = it },
                        onDark = { dark = it },
                        onReset = { store.reset() },
                        onLogout = {
                            scope.launch { HPlus.logout() }
                            signOutLocally()
                            loggedIn = false
                            nav.replaceAll(Screen.Chats)
                        }
                    )
                }
            }

            // The contact card rises from the bottom edge and can be pushed back down. It is an
            // overlay, not a destination: the conversation underneath is never torn down.
            MetroRisingPage(
                visible = profileOpen,
                fromHeight = 0.dp,
                modifier = Modifier.fillMaxSize()
            ) {
                val contactId = profileContact
                if (contactId != null) {
                    ProfilePage(
                        store = store,
                        contactId = contactId,
                        onClose = { profileOpen = false },
                        onMessage = {
                            profileOpen = false
                            store.openDirect(contactId) { nav.push(Screen.Thread(it)) }
                        }
                    )
                }
            }
            BackHandler(enabled = profileOpen) { profileOpen = false }

            update?.let { pending ->
                UpdateDialog(
                    pending = pending,
                    currentCode = Updater.installedVersionCode(context),
                    busy = updateBusy,
                    progress = updateProgress,
                    onUpdate = {
                        if (!updateBusy) {
                            updateBusy = true
                            updateProgress = 0
                            scope.launch {
                                val file = Updater.download(context, pending) { p -> updateProgress = p }
                                updateBusy = false
                                if (file != null) {
                                    update = null
                                    Updater.install(context, file)
                                }
                            }
                        }
                    },
                    onLater = { if (!updateBusy) update = null },
                )
            }

            val banner = store.banner
            MetroTopBanner(
                visible = banner != null,
                onHide = { store.clearBanner() },
                resetKey = banner?.seq
            ) {
                if (banner != null) {
                    IncomingBanner(
                        store = store,
                        incoming = banner,
                        onOpen = {
                            store.clearBanner()
                            profileOpen = false
                            nav.push(Screen.Thread(banner.chatId))
                        }
                    )
                }
            }
        }
        }
    }
}

/** The strip that drops over the top when a message arrives while you are elsewhere. */
@Composable
private fun IncomingBanner(
    store: ChatStore,
    incoming: Incoming,
    onOpen: () -> Unit,
) {
    val colors = MetroTheme.colors
    Row(
        Modifier.fillMaxWidth().clickable(onClick = onOpen),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Box(
            Modifier
                .size(34.dp)
                .background(store.chat(incoming.chatId)?.color ?: colors.accent),
            contentAlignment = Alignment.Center
        ) {
            Text(
                store.chat(incoming.chatId)?.initials ?: "MC",
                color = androidx.compose.ui.graphics.Color.White,
                fontFamily = MetroSemilight,
                fontSize = 13.sp
            )
        }
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(
                "新消息 · ${incoming.title}",
                color = colors.fg,
                fontFamily = MetroSemilight,
                fontSize = 14.sp,
                maxLines = 1
            )
            Text(
                incoming.text,
                color = colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 14.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
        }
        Spacer(Modifier.width(10.dp))
        Text("›", color = colors.subtle, fontFamily = MetroRegular, fontSize = 22.sp)
    }
}

/**
 * 居中的更新提示：直角面板、顶部一条主色、MetroLight 大标题、直角按钮。
 * 不用库里的 MetroMessageBox —— 那个是 WP 的全屏面板，内容贴在左上；
 * 这里要的是屏幕正中间那一块。
 */
@Composable
private fun UpdateDialog(
    pending: Updater.Release,
    currentCode: Int,
    busy: Boolean,
    progress: Int,
    onUpdate: () -> Unit,
    onLater: () -> Unit,
) {
    val colors = MetroTheme.colors
    Dialog(onDismissRequest = { if (!busy) onLater() }) {
        Column(
            Modifier
                .fillMaxWidth()
                .background(colors.bg)
                .border(1.dp, colors.fg.copy(alpha = 0.22f))
        ) {
            Box(Modifier.fillMaxWidth().height(4.dp).background(colors.accent))
            Column(Modifier.padding(22.dp)) {
                Text(
                    "新版本 ${pending.name}",
                    color = colors.fg,
                    fontFamily = MetroLight,
                    fontSize = 30.sp,
                    lineHeight = 34.sp,
                )
                Spacer(Modifier.height(6.dp))
                Text(
                    buildString {
                        append("当前 " + currentCode + "   \u2192   " + pending.code)
                        if (pending.size > 0) append("   \u00b7   ${pending.size / 1024 / 1024} MB")
                    },
                    color = colors.subtle,
                    fontFamily = MetroRegular,
                    fontSize = 13.sp,
                )
                if (pending.notes.isNotBlank()) {
                    Spacer(Modifier.height(16.dp))
                    Text(
                        pending.notes,
                        color = colors.fg,
                        fontFamily = MetroRegular,
                        fontSize = 15.sp,
                        lineHeight = 22.sp,
                    )
                }
                if (busy) {
                    Spacer(Modifier.height(16.dp))
                    Text(
                        "下载中 $progress%",
                        color = colors.accent,
                        fontFamily = MetroRegular,
                        fontSize = 14.sp,
                    )
                    Spacer(Modifier.height(6.dp))
                    Box(
                        Modifier
                            .fillMaxWidth()
                            .height(3.dp)
                            .background(colors.fg.copy(alpha = 0.14f))
                    ) {
                        Box(
                            Modifier
                                .fillMaxWidth((progress.coerceIn(0, 100)) / 100f)
                                .height(3.dp)
                                .background(colors.accent)
                        )
                    }
                }
                Spacer(Modifier.height(20.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    MetroButton(if (busy) "下载中" else "更新", filled = true, onClick = onUpdate)
                    MetroButton("以后", filled = false, onClick = onLater)
                }
            }
        }
    }
}
