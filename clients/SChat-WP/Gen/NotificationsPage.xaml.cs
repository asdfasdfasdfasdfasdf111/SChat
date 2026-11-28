// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class NotificationsPage : Page
{
    public NotificationsPage()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L211 行为: prefs.typing = it
        // TODO L211 项目组件 ToggleRow → C# 同名方法（子节点已展开在里面）
        // TODO L212 行为: prefs.receipts = it
        // TODO L212 项目组件 ToggleRow → C# 同名方法（子节点已展开在里面）
        // TODO L213 行为: prefs.sounds = it
        // TODO L213 项目组件 ToggleRow → C# 同名方法（子节点已展开在里面）
        // TODO L214 行为: prefs.previews = it
        // TODO L214 项目组件 ToggleRow → C# 同名方法（子节点已展开在里面）
        // TODO L216 项目组件 Hint → C# 同名方法（子节点已展开在里面）
    }
}
