// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class BlockedPage : Page
{
    public BlockedPage()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L92 行为: val colors = MetroTheme.colors
        // TODO L93 行为: val scope = rememberCoroutineScope()
        // TODO L94 行为: LaunchedEffect(Unit)
        // TODO L95 行为: val ids = store.blocked
        // TODO L101 项目组件 SectionLabel → C# 同名方法（子节点已展开在里面）
        // TODO L102 条件渲染: if (ids.isEmpty()) / else
        // TODO L103 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L105 行为: ids.forEach ［ uid -> Row( Modifier.fillMaxWidth().padding(horizonta…
        // TODO L124 项目组件 Hint → C# 同名方法（子节点已展开在里面）
    }
}
