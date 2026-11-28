// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class SettingsScreen : Page
{
    public SettingsScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L64 modifier:weight
        // TODO L67 行为: page ->
        // TODO L68 条件渲染: when (page)
        // TODO L68 PersonalisePage(accentIndex, dark, onAccent, onDark) 的入参要接上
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
        // TODO L69 NotificationsPage(prefs) 的入参要接上
        // TODO L211 行为: prefs.typing = it
        // TODO L211 项目组件 ToggleRow → C# 同名方法（子节点已展开在里面）
        // TODO L212 行为: prefs.receipts = it
        // TODO L212 项目组件 ToggleRow → C# 同名方法（子节点已展开在里面）
        // TODO L213 行为: prefs.sounds = it
        // TODO L213 项目组件 ToggleRow → C# 同名方法（子节点已展开在里面）
        // TODO L214 行为: prefs.previews = it
        // TODO L214 项目组件 ToggleRow → C# 同名方法（子节点已展开在里面）
        // TODO L216 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L70 BlockedPage(store) 的入参要接上
        // TODO L92 行为: val colors = MetroTheme.colors
        // TODO L93 行为: val scope = rememberCoroutineScope()
        // TODO L94 行为: LaunchedEffect(Unit)
        // TODO L95 行为: val ids = store.blocked
        // TODO L101 项目组件 SectionLabel → C# 同名方法（子节点已展开在里面）
        // TODO L102 条件渲染: if (ids.isEmpty()) / else
        // TODO L103 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L105 行为: ids.forEach ［ uid -> Row( Modifier.fillMaxWidth().padding(horizonta…
        // TODO L124 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L71 AboutPage(userName, onReset, onLogout) 的入参要接上
        // TODO L234 行为: val diagScope = rememberCoroutineScope()
        // TODO L235 行为: var diagMsg by remember ［ mutableStateOf("") ］
        // TODO L237 行为: diagScope.launch ［ diagMsg = "上传中…" val ok = com.mango.chat.infra.n…
        // TODO L252 padding(horizontal = 24.dp)
        // TODO L258 padding(horizontal = 24.dp)
        // TODO L264 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L63 项目组件 SubPage → C# 同名方法（子节点已展开在里面）
    }
}
