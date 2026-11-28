// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class ForumScreen : Page
{
    public ForumScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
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
    }
}
