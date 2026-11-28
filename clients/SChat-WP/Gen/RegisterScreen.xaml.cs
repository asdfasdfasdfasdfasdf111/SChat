// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class RegisterScreen : Page
{
    public RegisterScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L189 行为: val colors = MetroTheme.colors
        // TODO L190 行为: var username by rememberSaveable ［ mutableStateOf("") ］
        // TODO L191 行为: var email by rememberSaveable ［ mutableStateOf("") ］
        // TODO L192 行为: var code by rememberSaveable ［ mutableStateOf("") ］
        // TODO L193 行为: var password by rememberSaveable ［ mutableStateOf("") ］
        // TODO L194 行为: var confirm by rememberSaveable ［ mutableStateOf("") ］
        // TODO L195 行为: var error by remember ［ mutableStateOf("") ］
        // TODO L196 行为: var hint by remember ［ mutableStateOf("") ］
        // TODO L197 行为: var busy by remember ［ mutableStateOf(false) ］
        // TODO L198 行为: var sending by remember ［ mutableStateOf(false) ］
        // TODO L199 行为: val scope = rememberCoroutineScope()
        // TODO L211 项目组件 BackArrow → C# 同名方法（子节点已展开在里面）
        // TODO L215 padding(top = 2.dp, bottom = 6.dp)
        // TODO L222 padding(bottom = 22.dp)
        // TODO L244 modifier:weight
        // TODO L251 Text 内容是表达式: if (sending) "发送中…" else "发送验证码"
        // TODO L251 event:clickable
        // TODO L251 modifier:contains
        // TODO L251 modifier:sendCode
        // TODO L251 padding(vertical = 6.dp)
        // TODO L297 条件渲染: if (hint.isNotEmpty())
        // TODO L298 Text 内容是表达式: hint
        // TODO L298 padding(top = 10.dp)
        // TODO L306 条件渲染: if (error.isNotEmpty())
        // TODO L307 Text 内容是表达式: error
        // TODO L307 padding(top = 10.dp)
        // TODO L317 AuthButton(text=if (busy) "创建中…" else "注册并登录", enabled=!busy, onClick=［ when ［…) 的入参要接上
        // TODO L381 行为: val colors = MetroTheme.colors
        // TODO L382 行为: val press = remember ［ androidx.compose.foundation.interaction.Muta…
        // TODO L397 Text 内容是表达式: text
        // TODO L342 padding(vertical = 6.dp)
        // TODO L353 ServerLine(useDev, onToggleServer) 的入参要接上
        // TODO L366 行为: val colors = MetroTheme.colors
        // TODO L367 Text 内容是表达式: if (useDev) "服务器：本地 10.0.2.2:8080（开发）" else "服务器：线上 h-plus.gt.tc"
        // TODO L367 event:clickable
        // TODO L367 padding(vertical = 6.dp)
    }
}
