// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class PersonalisePage : Page
{
    public PersonalisePage()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L133 行为: val colors = MetroTheme.colors
        // TODO L139 项目组件 SectionLabel → C# 同名方法（子节点已展开在里面）
        // TODO L150 行为: onDark(true)
        // TODO L144 项目组件 ThemeTile → C# 同名方法（子节点已展开在里面）
        // TODO L157 行为: onDark(false)
        // TODO L151 项目组件 ThemeTile → C# 同名方法（子节点已展开在里面）
        // TODO L160 项目组件 SectionLabel → C# 同名方法（子节点已展开在里面）
        // TODO L161 AccentGrid(accentIndex, onAccent) 的入参要接上
        // TODO L188 行为: MetroAccents.chunked(6).forEachIndexed ［ rowIndex, row -> Row(horiz…
        // TODO L162 行为: androidx.compose.material3.Text( accentNamesZh.getOrElse(accentInde…
        // TODO L171 项目组件 Hint → C# 同名方法（子节点已展开在里面）
    }
}
