// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class LoginScreen : Page
{
    public LoginScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L88 行为: val colors = MetroTheme.colors
        // TODO L89 行为: var account by rememberSaveable ［ mutableStateOf("") ］
        // TODO L90 行为: var password by rememberSaveable ［ mutableStateOf("") ］
        // TODO L91 行为: var error by remember ［ mutableStateOf("") ］
        // TODO L92 行为: var busy by remember ［ mutableStateOf(false) ］
        // TODO L93 行为: val scope = rememberCoroutineScope()
        // TODO L105 padding(top = 2.dp, bottom = 6.dp)
        // TODO L112 padding(bottom = 30.dp)
        // TODO L134 条件渲染: if (error.isNotEmpty())
        // TODO L135 Text 内容是表达式: error
        // TODO L135 padding(top = 10.dp)
        // TODO L145 AuthButton(text=if (busy) "登录中…" else "登录", enabled=!busy, onClick=［ if (accou…) 的入参要接上
        // TODO L381 行为: val colors = MetroTheme.colors
        // TODO L382 行为: val press = remember ［ androidx.compose.foundation.interaction.Muta…
        // TODO L397 Text 内容是表达式: text
        // TODO L165 padding(horizontal = 4.dp, vertical = 6.dp)
        // TODO L177 ServerLine(useDev, onToggleServer) 的入参要接上
        // TODO L366 行为: val colors = MetroTheme.colors
        // TODO L367 Text 内容是表达式: if (useDev) "服务器：本地 10.0.2.2:8080（开发）" else "服务器：线上 h-plus.gt.tc"
        // TODO L367 event:clickable
        // TODO L367 padding(vertical = 6.dp)
    }
}
