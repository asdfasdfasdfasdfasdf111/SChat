// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class ChatsScreen : Page
{
    public ChatsScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L93 行为: val colors = MetroTheme.colors
        // TODO L95 行为: var forumOpen by remember ［ mutableStateOf(false) ］
        // TODO L97 padding(start = 24.dp, top = 52.dp)
        // TODO L113 行为: val pivotTitles = UiSpec.pivots.map ［ it.title ］
        // TODO L114 行为: val pivotCount = pivotTitles.size.coerceAtLeast(1)
        // TODO L115 行为: val loopTitles = List(4) ［ pivotTitles ］.flatten()
        // TODO L116 条件渲染: if (forumOpen)
        // TODO L117 ForumScreen(onBack=［ forumOpen = false ］) 的入参要接上
        // TODO L63 行为: val colors = MetroTheme.colors
        // TODO L64 行为: val scope = rememberCoroutineScope()
        // TODO L66 行为: var sort by remember ［ mutableStateOf("hot") ］
        // TODO L67 行为: var posts by remember ［ mutableStateOf<List<ChatApi.ForumPost>>(emp…
        // TODO L68 行为: var loading by remember ［ mutableStateOf(true) ］
        // TODO L69 行为: var error by remember ［ mutableStateOf("") ］
        // TODO L72 行为: var openPost by remember ［ mutableStateOf<ChatApi.ForumPost?>(null) ］
        // TODO L73 行为: var comments by remember ［ mutableStateOf<List<ChatApi.ForumComment…
        // TODO L75 行为: var composing by remember ［ mutableStateOf(false) ］
        // TODO L76 行为: var draftTitle by remember ［ mutableStateOf("") ］
        // TODO L77 行为: var draftBody by remember ［ mutableStateOf("") ］
        // TODO L78 行为: var postMsg by remember ［ mutableStateOf("") ］
        // TODO L80 行为: suspend fun reload() ［ loading = true error = "" val list = ChatApi…
        // TODO L93 行为: LaunchedEffect(sort)
        // TODO L101 项目组件 BackArrow → C# 同名方法（子节点已展开在里面）
        // TODO L103 Text 内容是表达式: if (openPost != null) "帖子" else "官方论坛"
        // TODO L103 modifier:weight
        // TODO L110 modifier:forumPost
        // TODO L110 modifier:forumComments
        // TODO L130 条件渲染: if (openPost != null)
        // TODO L131 DetailBody(post=openPost!!, comments=comments, onRefresh=［ scope.launch ［ val …) 的入参要接上
        // TODO L253 行为: val colors = MetroTheme.colors
        // TODO L258 Text 内容是表达式: post.title
        // TODO L260 Text 内容是表达式: buildString ［ if (post.boardName.isNotBlank()) append(post.boardNam…
        // TODO L269 Text 内容是表达式: post.body
        // TODO L272 项目组件 SectionLabel → C# 同名方法（子节点已展开在里面）
        // TODO L273 条件渲染: if (comments.isEmpty()) / else
        // TODO L274 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L276 行为: comments.forEach ［ c -> Column(Modifier.fillMaxWidth().padding(vert…
        // TODO L141 行为: return@Column
        // TODO L144 条件渲染: if (composing)
        // TODO L145 ComposeBody(title=draftTitle, body=draftBody, msg=postMsg, onTitle=［ draftTitle…) 的入参要接上
        // TODO L298 行为: val colors = MetroTheme.colors
        // TODO L303 项目组件 SectionLabel → C# 同名方法（子节点已展开在里面）
        // TODO L306 项目组件 SectionLabel → C# 同名方法（子节点已展开在里面）
        // TODO L310 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L311 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L313 条件渲染: if (msg.isNotEmpty())
        // TODO L315 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L168 行为: return@Column
        // TODO L180 行为: sort = "hot"
        // TODO L176 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L185 行为: sort = "new"
        // TODO L181 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L186 行为: composing = true
        // TODO L186 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L189 条件渲染: if (loading && posts.isEmpty())
        // TODO L190 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L191 行为: return@Column
        // TODO L193 条件渲染: if (error.isNotEmpty())
        // TODO L194 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L196 条件渲染: if (!loading && posts.isEmpty())
        // TODO L197 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L201 行为: items(posts, key = ［ "p-$［it.id］" ］) ［ p -> PostRow(p) ［ openPost =…
        // TODO L210 行为: item ［ Spacer(Modifier.height(40.dp)) ］
        // TODO L118 行为: return@Column
        // TODO L121 modifier:weight
        // TODO L124 行为: page ->
        // TODO L125 条件渲染: when (page % pivotCount)
        // TODO L125 RecentSection(store, continuum, onOpen) 的入参要接上
        // TODO L244 行为: val colors = MetroTheme.colors
        // TODO L245 行为: val scope = rememberCoroutineScope()
        // TODO L246 行为: val unread = store.chats.sumOf ［ it.unread ］
        // TODO L249 行为: val ordered = store.chats.sortedByDescending ［ if (it.pinned) 1 els…
        // TODO L253 行为: val loading = !store.remote && ordered.isEmpty()
        // TODO L261 Text 内容是表达式: when ［ loading -> "正在加载…" unread > 0 -> "$unread 条未读" else -> "全部已读" ］
        // TODO L272 条件渲染: if (!loading)
        // TODO L282 条件渲染: if (loading)
        // TODO L286 行为: items(5) ［ SkeletonRow() ］
        // TODO L288 行为: return@Column
        // TODO L291 条件渲染: if (store.chats.isEmpty() && store.loadError != null)
        // TODO L292 LoadFailed(store.loadError!!) 的入参要接上
        // TODO L337 行为: val colors = MetroTheme.colors
        // TODO L342 Text 内容是表达式: error
        // TODO L342 Text.textAlign 是表达式: TextAlign.Center
        // TODO L342 padding(horizontal = 32.dp)
        // TODO L353 行为: onRetry()
        // TODO L293 行为: return@Column
        // TODO L297 行为: items(ordered, key = ［ it.id ］) ［ chat -> Box(Modifier.animateItem(…
        // TODO L304 行为: item ［ MetroBottomInset(extra = 8.dp) ］
        // TODO L126 PublicChannel(store) 的入参要接上
        // TODO L164 行为: val colors = MetroTheme.colors
        // TODO L165 行为: val context = LocalContext.current
        // TODO L166 行为: LaunchedEffect(Unit)
        // TODO L168 条件渲染: if (store.hotPosts.isEmpty())
        // TODO L177 行为: return
        // TODO L181 行为: items(store.hotPosts, key = ［ "hot-$［it.id］" ］) ［ p -> Column( Modi…
        // TODO L213 行为: item ［ MetroBottomInset(extra = 8.dp) ］
        // TODO L127 PeopleSection(store, onOpen, onNewChat, onRequests) 的入参要接上
        // TODO L462 行为: val colors = MetroTheme.colors
        // TODO L464 行为: LaunchedEffect(Unit)
        // TODO L465 行为: val online = store.contacts.filter ［ it.online ］
        // TODO L473 条件渲染: if (store.requests.isNotEmpty())
        // TODO L502 条件渲染: if (online.isNotEmpty())
        // TODO L512 行为: online.take(3).forEach ［ contact -> PersonTile(contact, 88.dp) ［ st…
        // TODO L520 行为: val friendList = store.contacts.filter ［ it.isFriend ］
        // TODO L521 行为: val otherList = store.contacts.filter ［ !it.isFriend ］
        // TODO L523 条件渲染: if (friendList.isNotEmpty())
        // TODO L532 行为: friendList.chunked(3).forEach ［ row -> Row(horizontalArrangement = …
        // TODO L544 条件渲染: if (otherList.isNotEmpty())
        // TODO L553 行为: otherList.chunked(3).forEach ［ row -> Row(horizontalArrangement = A…
        // TODO L564 条件渲染: if (friendList.isEmpty() && otherList.isEmpty())
        // TODO L565 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L571 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L128 FeedSection(store, onPost) 的入参要接上
        // TODO L654 行为: val colors = MetroTheme.colors
        // TODO L655 行为: var composing by remember ［ mutableStateOf(false) ］
        // TODO L657 行为: LaunchedEffect(Unit)
        // TODO L673 行为: composing = true
        // TODO L676 条件渲染: if (store.posts.isEmpty())
        // TODO L677 行为: item ［ Text( "还没有动态。\n点上面的「发条动态」，发一条试试。", color = colors.dim, fontF…
        // TODO L688 行为: items(store.posts, key = ［ it.id ］) ［ post -> PostCard(store, post)…
        // TODO L691 行为: item ［ MetroBottomInset(extra = 8.dp) ］
        // TODO L695 条件渲染: if (composing)
        // TODO L696 PostComposer(onDismiss=［ composing = false ］, onPublish=［ text, path -> store.ad…) 的入参要接上
        // TODO L584 行为: val colors = MetroTheme.colors
        // TODO L585 行为: val context = LocalContext.current
        // TODO L586 行为: val scope = rememberCoroutineScope()
        // TODO L587 行为: var text by remember ［ mutableStateOf("") ］
        // TODO L588 行为: var localPath by remember ［ mutableStateOf("") ］
        // TODO L589 行为: var busy by remember ［ mutableStateOf(false) ］
        // TODO L590 行为: var cropSource by remember ［ mutableStateOf<android.graphics.Bitmap…
        // TODO L591 行为: val picker = rememberLauncherForActivityResult(ActivityResultContra…
        // TODO L595 行为: cropSource?.let ［ bmp -> AvatarCropDialog( source = bmp, onCancel =…
        // TODO L622 条件渲染: if (localPath.isNotBlank())
        // TODO L624 项目组件 AvatarImage → C# 同名方法（子节点已展开在里面）
        // TODO L629 行为: picker.launch(PickVisualMediaRequest(ActivityResultContracts.PickVi…
        // TODO L633 条件渲染: if (!busy && (text.isNotBlank() || localPath.isNotBlank()))
        // TODO L634 行为: busy = true
        // TODO L635 行为: scope.launch ［ val uploaded = if (localPath.isNotBlank()) ［ ChatApi…
        // TODO L702 项目组件 InputDialog → C# 同名方法（子节点已展开在里面）
        // TODO L129 MeSection(store, onMe) 的入参要接上
        // TODO L219 行为: val colors = MetroTheme.colors
        // TODO L222 Text 内容是表达式: store.myName.ifBlank ［ "我" ］
        // TODO L231 Text 内容是表达式: if (store.myUid > 0) "#$［store.myUid］" else ""
        // TODO L134 行为: AppBar ［ AppBarButton("+", "新消息", onClick = onNewChat) AppBarButton…
        // TODO L143 行为: LaunchedEffect(store)
    }
}
