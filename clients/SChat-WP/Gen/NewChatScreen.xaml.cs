// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class NewChatScreen : Page
{
    public NewChatScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L62 行为: var query by remember ［ mutableStateOf("") ］
        // TODO L63 行为: LaunchedEffect(Unit)
        // TODO L64 行为: val pager = rememberPagerState ［ 2 ］
        // TODO L65 行为: val people = remember(query) ［ if (query.isBlank()) store.contacts …
        // TODO L71 行为: val groups = remember(query, store.chats.size) ［ store.chats.filter…
        // TODO L74 行为: val sort = remember ［ MetroListSort.alphabetical<Contact>("name") ［…
        // TODO L76 行为: var found by remember ［ mutableStateOf<List<ChatApi.Found>>(emptyLi…
        // TODO L77 行为: var busy by remember ［ mutableStateOf(false) ］
        // TODO L78 行为: val scope = rememberCoroutineScope()
        // TODO L79 行为: LaunchedEffect(query)
        // TODO L89 padding(start = 24.dp, end = 24.dp, top = 4.dp)
        // TODO L96 条件渲染: if (store.requests.isNotEmpty())
        // TODO L119 modifier:weight
        // TODO L123 行为: index ->
        // TODO L124 条件渲染: if (index == 0) / else
        // TODO L125 条件渲染: if (query.isNotBlank() && found.isNotEmpty()) / else
        // TODO L127 行为: items(found, key = ［ "f-$［it.id］" ］) ［ f -> FoundRow( found = f, bu…
        // TODO L145 行为: (people.isEmpty()) ［ Text( "没有找到“$query”。", color = MetroTheme.colo…
        // TODO L166 行为: items(groups, key = ［ it.id ］) ［ chat -> GroupRow(chat) ［ onOpen(ch…
        // TODO L169 行为: item ［ Spacer(Modifier.height(4.dp)) ］
        // TODO L88 项目组件 SubPage → C# 同名方法（子节点已展开在里面）
    }
}
