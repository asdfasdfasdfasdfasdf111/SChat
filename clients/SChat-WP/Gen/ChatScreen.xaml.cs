// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class ChatScreen : Page
{
    public ChatScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L139 行为: val colors = MetroTheme.colors
        // TODO L140 行为: val chat = store.chat(chatId) ?: return
        // TODO L141 行为: val messages = store.thread(chatId)
        // TODO L142 行为: val typingSender = store.typing[chatId]
        // TODO L143 行为: val typing = typingSender != null && showTyping
        // TODO L145 行为: val listState = rememberLazyListState()
        // TODO L146 行为: val scope = rememberCoroutineScope()
        // TODO L148 行为: val draftCtx = LocalContext.current
        // TODO L149 行为: val draftStore = remember ［ draftCtx.getSharedPreferences("schat_dr…
        // TODO L150 行为: var draft by rememberSaveable(chatId) ［ mutableStateOf(draftStore.g…
        // TODO L151 行为: var replyTo by remember(chatId) ［ mutableStateOf<Message?>(null) ］
        // TODO L152 行为: var mentionPick by remember(chatId) ［ mutableStateOf(false) ］
        // TODO L153 行为: LaunchedEffect(chatId, draft)
        // TODO L156 行为: var scrolledOnce by remember(chatId) ［ mutableStateOf(false) ］
        // TODO L157 行为: val baseline = remember(chatId) ［ messages.maxOfOrNull ［ it.id ］ ?:…
        // TODO L159 行为: DisposableEffect(chatId)
        // TODO L174 行为: val rowsState = remember(chatId, messages) ［ derivedStateOf ［ build…
        // TODO L188 行为: val rows = rowsState.value
        // TODO L190 行为: val lastOutgoing = remember(chatId, messages) ［ derivedStateOf ［ me…
        // TODO L197 行为: var stickToBottom by remember(chatId) ［ mutableStateOf(true) ］
        // TODO L198 行为: LaunchedEffect(listState)
        // TODO L211 行为: LaunchedEffect(rows.size, typing, lastOutgoing)
        // TODO L224 行为: var loadingOlder by remember(chatId) ［ mutableStateOf(false) ］
        // TODO L225 行为: var noMoreHistory by remember(chatId) ［ mutableStateOf(false) ］
        // TODO L226 行为: var olderSession by remember(chatId) ［ mutableStateOf(false) ］
        // TODO L227 行为: val atTop by remember(chatId, listState) ［ derivedStateOf ［ listSta…
        // TODO L234 行为: LaunchedEffect(chatId, atTop, messages.size)
        // TODO L251 行为: var recording by remember ［ mutableStateOf(false) ］
        // TODO L252 行为: val audioPermission = rememberLauncherForActivityResult(ActivityRes…
        // TODO L256 行为: fun sendNow() ［ val quoted = replyTo replyTo = null if (draft.isNot…
        // TODO L268 行为: val bgColor = remember(chat.bg) ［ if (chat.bg.startsWith("#")) ［ ru…
        // TODO L273 行为: var bgPicker by remember(chatId) ［ mutableStateOf(false) ］
        // TODO L276 条件渲染: if (chat.bg.isNotBlank() && !chat.bg.startsWith("#"))
        // TODO L277 项目组件 AvatarImage → C# 同名方法（子节点已展开在里面）
        // TODO L287 条件渲染: if (bgPicker)
        // TODO L301 ChatHeader(store=store, chat=chat, onLongPress=［ bgPicker = true ］, onBack=onB…) 的入参要接上
        // TODO L542 行为: val colors = MetroTheme.colors
        // TODO L543 行为: val press = remember ［ MutableInteractionSource() ］
        // TODO L544 行为: val direct = chat.memberIds.firstOrNull()?.let ［ store.contact(it) ］
        // TODO L545 行为: val online = if (chat.isGroup) true else direct?.online == true
        // TODO L546 行为: val status = when ［ typing && typingSender != null -> if (chat.isGr…
        // TODO L554 项目组件 BackArrow → C# 同名方法（子节点已展开在里面）
        // TODO L555 项目组件 Overline → C# 同名方法（子节点已展开在里面）
        // TODO L557 项目组件 OnlineDot → C# 同名方法（子节点已展开在里面）
        // TODO L571 Text 内容是表达式: chat.title
        // TODO L571 modifier:weight
        // TODO L571 event:combinedClickable
        // TODO L571 modifier:then
        // TODO L571 modifier:firstOrNull
        // TODO L571 modifier:let
        // TODO L603 项目组件 ChatAvatar → C# 同名方法（子节点已展开在里面）
        // TODO L313 条件渲染: if (chat.isGroup && chat.announcement.isNotBlank())
        // TODO L314 AnnouncementStrip(chat, onOpenInfo) 的入参要接上
        // TODO L624 行为: val colors = MetroTheme.colors
        // TODO L643 Text 内容是表达式: chat.announcement
        // TODO L318 条件渲染: if (rows.isEmpty() && !typing)
        // TODO L319 EmptyConversation(chat=chat, error=store.loadError, onRetry=［ scope.launch ［ store.re…) 的入参要接上
        // TODO L659 行为: val colors = MetroTheme.colors
        // TODO L662 条件渲染: if (error == null) / else
        // TODO L670 Text 内容是表达式: if (chat.isGroup) "跟大家打个招呼" else "跟 $［chat.title.substringBefore(' …
        // TODO L686 Text 内容是表达式: error
        // TODO L686 Text.textAlign 是表达式: TextAlign.Center
        // TODO L686 padding(horizontal = 32.dp)
        // TODO L697 行为: onRetry()
        // TODO L331 条件渲染: if (loadingOlder || noMoreHistory)
        // TODO L332 行为: item(key = "older-status") ［ OlderStatus(if (loadingOlder) "正在加载更早的…
        // TODO L336 行为: itemsIndexed( items = rows, key = ［ _, row -> when (row) ［ is ChatR…
        // TODO L370 条件渲染: if (typing)
        // TODO L371 行为: item(key = "typing") ［ TypingBubble(store, chat, typingSender) ］
        // TODO L376 行为: val context = LocalContext.current
        // TODO L378 行为: var pendingPhoto by remember ［ mutableStateOf<String?>(null) ］
        // TODO L379 行为: val photoPicker = rememberLauncherForActivityResult(ActivityResultC…
        // TODO L384 行为: val filePicker = rememberLauncherForActivityResult(ActivityResultCo…
        // TODO L393 行为: val attachments = listOf("图片", "文件", "语音")
        // TODO L397 行为: LaunchedEffect(chatId, store.thread(chatId).size)
        // TODO L406 行为: pendingPhoto?.let ［ path -> Dialog(onDismissRequest = ［ pendingPhot…
        // TODO L434 条件渲染: if (recording)
        // TODO L435 VoiceRecorder(onDone=［ path, seconds -> recording = false store.sendVoiceFile(cha…) 的入参要接上
        // TODO L1338 行为: val context = LocalContext.current
        // TODO L1339 行为: val colors = MetroTheme.colors
        // TODO L1340 行为: val file = remember ［ File(context.cacheDir, "voice_$［System.curren…
        // TODO L1341 行为: var ticks by remember ［ mutableIntStateOf(0) ］
        // TODO L1342 行为: var finished by remember ［ mutableStateOf(false) ］
        // TODO L1343 行为: val recorderRef = remember ［ arrayOfNulls<MediaRecorder>(1) ］
        // TODO L1345 行为: DisposableEffect(Unit)
        // TODO L1369 行为: LaunchedEffect(Unit)
        // TODO L1376 行为: fun finish(cancel: Boolean) ［ if (finished) return finished = true …
        // TODO L1405 行为: val secs = ticks / 5
        // TODO L1406 Text 内容是表达式: "0:" + secs.toString().padStart(2, '0')
        // TODO L1414 行为: finish(false)
        // TODO L1415 行为: finish(true)
        // TODO L444 行为: replyTo?.let ［ q -> Row( Modifier .fillMaxWidth() .background(Color…
        // TODO L480 条件渲染: if (mentionPick)
        // TODO L481 行为: val names = chat.memberIds.map ［ store.contact(it).name ］
        // TODO L495 Composer(draft=draft, onDraft=［ draft = it ］, onSend=［ sendNow() ］, attachme…) 的入参要接上
        // TODO L1238 行为: val colors = MetroTheme.colors
        // TODO L1239 行为: var focused by remember ［ mutableStateOf(false) ］
        // TODO L1240 行为: var attach by remember ［ mutableStateOf(false) ］
        // TODO L1241 行为: val borderColor by animateColorAsState( if (focused) colors.accent …
        // TODO L1256 行为: onMention?.let ［ mention -> Box( Modifier.size(34.dp).clickable ［ m…
        // TODO L1272 modifier:weight
        // TODO L1272 modifier:heightIn
        // TODO L1272 border(1.dp, borderColor)
        // TODO L1272 padding(horizontal = 14.dp, vertical = 12.dp)
        // TODO L1311 SendButton(enabled=draft.isNotBlank(), onClick=onSend) 的入参要接上
        // TODO L1424 行为: val colors = MetroTheme.colors
        // TODO L1425 行为: val press = remember ［ MutableInteractionSource() ］
        // TODO L1426 行为: val background by animateColorAsState( if (enabled) colors.accent e…
        // TODO L1431 行为: val ink = if (enabled) onAccent() else colors.dim
        // TODO L1446 项目组件 SendArrow → C# 同名方法（子节点已展开在里面）
        // TODO L1315 MetroListBox.visible 是表达式: attach
    }
}
