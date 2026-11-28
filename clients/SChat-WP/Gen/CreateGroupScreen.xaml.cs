// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class CreateGroupScreen : Page
{
    public CreateGroupScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L46 行为: val colors = MetroTheme.colors
        // TODO L47 行为: var name by remember ［ mutableStateOf("") ］
        // TODO L48 行为: LaunchedEffect(Unit)
        // TODO L49 行为: var busy by remember ［ mutableStateOf(false) ］
        // TODO L50 行为: var failed by remember ［ mutableStateOf(false) ］
        // TODO L51 行为: val selected = remember ［ mutableStateListOf<String>() ］
        // TODO L54 padding(horizontal = 24.dp, vertical = 4.dp)
        // TODO L80 行为: items(store.contacts, key = ［ it.id ］) ［ contact -> val checked = c…
        // TODO L122 行为: item ［ MetroBottomInset(extra = 8.dp) ］
        // TODO L141 条件渲染: if (name.isBlank() || selected.isEmpty()) / else
        // TODO L142 padding(start = 24.dp, bottom = 10.dp)
        // TODO L149 行为: (failed) ［ Text( "建群失败：服务器没答应，检查网络后重试", color = colors.accent, font…
        // TODO L53 项目组件 SubPage → C# 同名方法（子节点已展开在里面）
    }
}
