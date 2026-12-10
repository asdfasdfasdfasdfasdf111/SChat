package com.mango.chat.app

import com.mango.chat.infra.call.CallManager
import com.mango.chat.feature.call.CallScreen
import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.core.view.WindowCompat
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
import com.mango.chat.infra.net.ChatApi
import com.mango.chat.infra.net.HPlus
import com.mango.chat.infra.prefs.LocalPrefs
import com.mango.chat.infra.service.ChatService
import com.mango.chat.infra.service.Updater
import com.mango.chat.infra.service.ensureChannels
import com.mango.chat.store.ChatStore
import com.metrocompose.MetroAccents
import com.metrocompose.MetroBackStack
import com.metrocompose.MetroLight
import com.metrocompose.MetroNavHost
import com.metrocompose.MetroRegular
import com.metrocompose.MetroRisingPage
import com.metrocompose.MetroTheme
import com.metrocompose.MetroTopBanner
import com.metrocompose.rememberMetroBackStack
import java.io.File
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

@Composable
fun MangoChat(deepLink: MutableState<String?>) {
    val local = LocalPrefs(LocalContext.current)
    var accentIndex by rememberSaveable { mutableIntStateOf(local.int("accent", 4)) } // cyan
    var dark by rememberSaveable { mutableStateOf(local.bool("dark", true)) }
    val (store, prefs, scope) = rememberStore(local)
    val nav = rememberMetroBackStack(Screen.Chats, ::encodeScreen, ::decodeScreen)
    val context = LocalContext.current

    // A cold start is signed out: the app opens on the sign-in page.
    var loggedIn by remember { mutableStateOf(false) }
    var booting by remember { mutableStateOf(true) }
    var myUid by rememberSaveable { mutableIntStateOf(0) }
    var userName by rememberSaveable { mutableStateOf("") }
    var displayName by rememberSaveable { mutableStateOf(local.string("name", "")) }
    var bio by rememberSaveable { mutableStateOf(local.string("bio", "")) }
    var avatarIndex by rememberSaveable { mutableIntStateOf(local.int("avatarIndex", 0)) }
    var avatarPath by rememberSaveable { mutableStateOf(local.string("avatar", "")) }

    // 自动更新：登录后问一次服务端版本，比自己新就弹窗（居中的 Metro 消息框）。
    var update by remember { mutableStateOf<Updater.Release?>(null) }
    var updateBusy by remember { mutableStateOf(false) }
    var updateProgress by remember { mutableIntStateOf(0) }

    /** 会话失效时的收尾：本地不能留下任何账号痕迹，也不能留下一屏别人的旧会话。 */
    fun signOutLocally() {
        HPlus.clearSession(context)
        local.putString("chats_cache", "")
        local.putString("contacts_cache", "")
        local.putInt("uid", 0)
        store.reset()
        ChatService.stop(context)
        // 换账号不能看到上一个人的东西：媒体、缓存、本机档案、草稿一并清干净。
        clearAccountFootprint(context, local)
        nav.replaceAll(Screen.Chats)
        loggedIn = false
    }

    LoginGate(
        local = local,
        store = store,
        loggedIn = loggedIn,
        myUid = myUid,
        userName = userName,
        displayName = displayName,
        onBooting = { booting = it },
        onMyUid = { myUid = it },
        onUserName = { userName = it },
        onDisplayName = { displayName = it },
        onLoggedIn = { loggedIn = it },
        onUpdate = { update = it },
        onSignOut = { signOutLocally() },
    )

    // uid 一确定就存下来，下次冷启动连 me 都不用问
    LaunchedEffect(myUid) {
        if (myUid > 0) local.putInt("uid", myUid)
    }

    // 会话列表一变就落一份缓存，供下次冷启动秒开
    LaunchedEffect(store.chats.toList()) {
        if (store.remote) local.putString("chats_cache", store.exportChats())
        if (store.remote && store.state.contacts.isNotEmpty()) local.putString("contacts_cache", store.exportContacts())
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

    // 网络状态：断了要立刻说出来；前台/后台切换交给横幅而不是系统通知
    val isOnline = rememberOnline(context)
    AppVisibilityEffect()

    // 点通知进来：登录态下直接打开那个会话
    LaunchedEffect(loggedIn, deepLink.value) {
        val target = deepLink.value ?: return@LaunchedEffect
        if (!loggedIn) return@LaunchedEffect
        deepLink.value = null
        nav.push(Screen.Thread(target))
    }

    // The accent is animated at the theme level, so choosing a colour crossfades the whole app.
    val accent by animateColorAsState(
        targetValue = MetroAccents[accentIndex].second,
        animationSpec = tween(320),
        label = "accent"
    )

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
            Navigator(
                store = store,
                nav = nav,
                prefs = prefs,
                userName = userName,
                displayName = displayName,
                bio = bio,
                avatarIndex = avatarIndex,
                avatarPath = avatarPath,
                accentIndex = accentIndex,
                dark = dark,
                onProfileSaved = { name, signature, avatar ->
                    displayName = name
                    bio = signature
                    avatarIndex = avatar
                },
                onAvatarPath = { avatarPath = it },
                onAccent = { accentIndex = it },
                onDark = { dark = it },
                onLogout = {
                    scope.launch { HPlus.logout() }
                    signOutLocally()
                    loggedIn = false
                    nav.replaceAll(Screen.Chats)
                },
            )

        }
        }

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
                // 记住「已跳过的版本」：点了以后下次冷启动就不再弹同一个版本
                onLater = {
                    if (!updateBusy) {
                        local.putInt("skipped_version", pending.code)
                        update = null
                    }
                },
            )
        }
    }
}

/**
 * 装配：偏好与水印只读一次，Store 跟着 composition 的 scope 走。
 * 返回 (store, prefs, scope)。
 */
@Composable
private fun rememberStore(local: LocalPrefs): Triple<ChatStore, Prefs, CoroutineScope> {
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    val prefs = remember {
        Prefs().also {
            it.typing = local.bool("typing", true)
            it.receipts = local.bool("receipts", true)
            it.sounds = local.bool("sounds", true)
            it.previews = local.bool("previews", true)
        }
    }
    val store = remember(scope) { ChatStore(scope, File(context.filesDir, "media")) }
    return Triple(store, prefs, scope)
}

/**
 * 登录/轮询状态机：冷启动复用登录态、登录后拉起前台服务与版本检查、
 * 登录态下每 3 秒拉一次消息（每 5 轮一次全量）。cookie 过期就交给 onSignOut 收尾。
 */
@Composable
private fun LoginGate(
    local: LocalPrefs,
    store: ChatStore,
    loggedIn: Boolean,
    myUid: Int,
    userName: String,
    displayName: String,
    onBooting: (Boolean) -> Unit,
    onMyUid: (Int) -> Unit,
    onUserName: (String) -> Unit,
    onDisplayName: (String) -> Unit,
    onLoggedIn: (Boolean) -> Unit,
    onUpdate: (Updater.Release?) -> Unit,
    onSignOut: () -> Unit,
) {
    val context = LocalContext.current

    // 冷启动先试着复用上次的登录态（cookie 六小时有效）：省掉一次 slowAES 挑战和整轮登录。
    // 这一步期间显示启动页，别先闪一下登录页。
    LaunchedEffect(Unit) {
        if (HPlus.restoreSession(context)) {
            // 先把上次的会话列表摆出来（毫秒级），网络回来再换成真数据
            store.importChats(local.string("chats_cache", ""))
            store.importContacts(local.string("contacts_cache", ""))
            val savedUid = local.int("uid", 0)
            val savedName = local.string("account", "")
            if (savedUid > 0 && savedName.isNotBlank()) {
                onMyUid(savedUid)
                onUserName(savedName)
                onDisplayName(local.string("name", "").ifBlank { savedName })
                onLoggedIn(true)
            } else {
                // 老版本升上来的，没有存 uid，只好问一次
                val me = ChatApi.me()
                if (me != null) {
                    onMyUid(me.first)
                    onUserName(me.second)
                    onDisplayName(local.string("name", "").ifBlank { me.second })
                    onLoggedIn(true)
                } else {
                    HPlus.clearSession(context)
                }
            }
        }
        onBooting(false)
    }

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
        // 先拉远程开关（sharecode 等），失败就静默跳过；不阻塞任何现有流程
        runCatching { com.mango.chat.infra.net.HPlus.loadRemoteConfig() }
        // 立刻问一次版本（action=version 不需要登录态）。
        // 以前这里先等 boot 落地才查，结果是「没登录的旧版用户永远看不到更新弹窗」。
        val release = Updater.check() ?: return@LaunchedEffect
        val installed = Updater.installedVersionCode(context)
        // 用户点过「以后」的版本就别再弹了，否则每次冷启动都弹同一个版本。
        val skipped = local.int("skipped_version", 0)
        if (release.code > installed && release.code > skipped) onUpdate(release)
    }

    // Signing in opens the real conversation list; from then on the app polls for new messages
    // instead of making them up. A failed poll leaves the screen exactly as it was.
    LaunchedEffect(loggedIn, myUid) {
        if (!loggedIn) return@LaunchedEffect
        store.myName = displayName.ifBlank { userName }
        store.startSession(myUid)
        // boot 一落地就把游标和 uid 落盘：前台服务（后台收消息）起来时直接续上，
        // 不必再从 sync(0) 摸一次历史、也不必再问一次 me()。
        local.putString("sync_cursor", store.lastMsgId.toString())
        if (store.myUid > 0) local.putInt("uid", store.myUid)
        // 第一轮就可能撞上过期：立刻判一次，别等到下一个轮询周期
        if (HPlus.consumeUnauthorized()) {
            onSignOut()
            return@LaunchedEffect
        }
        var lastFullAt = 0L
        while (true) {
            // 自适应间隔：这台主机单请求实测 1.1–6 秒（抖动见过 19 秒），
            // 死写 3 秒只会让请求排队排到天荒地老。按上一轮实测耗时定下一次：
            // 至少 3 秒，至少是耗时的 2 倍，最多 20 秒。
            val t0 = System.nanoTime()
            // 会话列表比消息重，按时间而不是按轮数拉：30 秒一次
            val now = System.currentTimeMillis()
            val wantFull = now - lastFullAt > 30_000
            if (wantFull) lastFullAt = now
            store.pollOnce(full = wantFull)
            // 服务器说「请先登录」= cookie 过期。带着一屏缓存假装在线是错的，
            // 立刻退回登录页并清掉本地账号数据。
            if (HPlus.consumeUnauthorized()) {
                onSignOut()
                return@LaunchedEffect
            }
            // 把游标落盘：前台服务（后台收消息）重启时接着这个位置拉，
            // 不然它每次都要 sync(0) 把历史重拉一遍 —— 那是一次完整的往返。
            local.putString("sync_cursor", store.lastMsgId.toString())
            val spent = (System.nanoTime() - t0) / 1_000_000
            delay((spent * 2).coerceIn(3_000L, 20_000L))
        }
    }
}

/** 导航分发：登录之后的整棵页面树，外加联系人卡片浮层。 */
@Composable
private fun Navigator(
    store: ChatStore,
    nav: MetroBackStack<Screen>,
    prefs: Prefs,
    userName: String,
    displayName: String,
    bio: String,
    avatarIndex: Int,
    avatarPath: String,
    accentIndex: Int,
    dark: Boolean,
    onProfileSaved: (name: String, bio: String, avatar: Int) -> Unit,
    onAvatarPath: (String) -> Unit,
    onAccent: (Int) -> Unit,
    onDark: (Boolean) -> Unit,
    onLogout: () -> Unit,
) {
    var profileContact by remember { mutableStateOf<String?>(null) }
    var profileOpen by remember { mutableStateOf(false) }

    // 通话界面盖在一切之上：只要 CallManager 不在 Idle，就全屏接管。
    val callState = CallManager.state
    Box(Modifier.fillMaxSize()) {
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
                onAvatarChanged = { onAvatarPath(it) },
                onBack = { nav.pop() },
                onSave = { name, signature, avatar ->
                    onProfileSaved(name.ifBlank { userName }, signature, avatar)
                }
            )
            Screen.Settings -> SettingsScreen(
                prefs = prefs,
                onBack = { nav.pop() },
                accentIndex = accentIndex,
                dark = dark,
                userName = userName,
                onAccent = { onAccent(it) },
                onDark = { onDark(it) },
                onReset = { store.reset() },
                onLogout = { onLogout() },
                store = store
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
    // 通话中：盖在整个导航之上，返回键不穿透
    if (callState !is CallManager.State.Idle) {
        CallScreen(onClose = {})
    }
    }
}
