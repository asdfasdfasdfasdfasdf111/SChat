// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class SearchScreen : Page
{
    public SearchScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L49 行为: val colors = MetroTheme.colors
        // TODO L50 行为: var query by remember ［ mutableStateOf("") ］
        // TODO L51 行为: val hits = remember(query, store.chats.size, store.contacts.size) ［…
        // TODO L52 行为: val people = hits.filter ［ it.kind == HitKind.Person ］
        // TODO L53 行为: val groups = hits.filter ［ it.kind == HitKind.Group ］
        // TODO L54 行为: val messages = hits.filter ［ it.kind == HitKind.Message ］
        // TODO L58 行为: val remoteQuery = query.trim()
        // TODO L59 行为: var remoteHits by remember ［ mutableStateOf<List<SearchHit>>(emptyL…
        // TODO L60 行为: var remoteLoading by remember ［ mutableStateOf(false) ］
        // TODO L61 行为: LaunchedEffect(remoteQuery)
        // TODO L74 padding(horizontal = 24.dp, vertical = 4.dp)
        // TODO L82 行为: when ［ query.isBlank() -> ［ Hint( "输入人名、群名或消息里的词。", Modifier.paddin…
        // TODO L73 项目组件 SubPage → C# 同名方法（子节点已展开在里面）
    }
}
