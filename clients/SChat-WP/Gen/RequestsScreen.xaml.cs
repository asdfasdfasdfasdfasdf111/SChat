// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class RequestsScreen : Page
{
    public RequestsScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L31 行为: val colors = MetroTheme.colors
        // TODO L33 条件渲染: if (store.requests.isEmpty()) / else
        // TODO L34 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L40 行为: itemsIndexed(store.requests) ［ index, request -> Column(Modifier.fi…
        // TODO L72 行为: item ［ MetroBottomInset(extra = 16.dp) ］
        // TODO L32 项目组件 SubPage → C# 同名方法（子节点已展开在里面）
    }
}
