// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class ProfilePage : Page
{
    public ProfilePage()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L59 行为: val colors = MetroTheme.colors
        // TODO L60 行为: val contact = store.contact(contactId)
        // TODO L61 行为: val chat = store.chats.firstOrNull ［ it.kind == ChatKind.Direct && …
        // TODO L64 行为: val muted = chat?.muted == true
        // TODO L65 行为: val dismiss = rememberMetroDismiss(onDismiss = onClose)
        // TODO L66 行为: var confirmClear by remember ［ mutableStateOf(false) ］
        // TODO L68 行为: val scope = rememberCoroutineScope()
        // TODO L70 行为: val remark = if (contact.uid > 0) store.remarkOf(contact.uid) else ""
        // TODO L71 行为: var remarkOpen by remember ［ mutableStateOf(false) ］
        // TODO L72 行为: var reportOpen by remember ［ mutableStateOf(false) ］
        // TODO L74 行为: var notice by remember ［ mutableStateOf<Notice?>(null) ］
        // TODO L75 行为: var deleteOpen by remember ［ mutableStateOf(false) ］
        // TODO L98 项目组件 BackArrow → C# 同名方法（子节点已展开在里面）
        // TODO L100 Text 内容是表达式: contact.initials
        // TODO L100 modifier:align
        // TODO L119 Text 内容是表达式: contact.name
        // TODO L126 条件渲染: if (remark.isNotBlank())
        // TODO L136 项目组件 OnlineDot → C# 同名方法（子节点已展开在里面）
        // TODO L138 Text 内容是表达式: contact.status
        // TODO L152 行为: onMessage()
        // TODO L152 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L154 行为: chat?.let ［ store.toggleMute(it.id) ］
        // TODO L153 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L157 行为: confirmClear = true
        // TODO L156 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L173 条件渲染: if (contact.uid > 0) / else
        // TODO L174 行为: remarkOpen = true
        // TODO L176 行为: notice = Notice("无法设置备注", "这个联系人只存在于本机，没有可保存备注的账号。")
        // TODO L168 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L180 条件渲染: if (contact.uid > 0) / else
        // TODO L181 行为: reportOpen = true
        // TODO L183 行为: notice = Notice("无法举报", "这个联系人只存在于本机，没有可举报的账号。")
        // TODO L179 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L188 条件渲染: if (remark.isNotBlank() && contact.uid > 0)
        // TODO L190 行为: scope.launch ［ store.setRemark(contact.uid, "") ］
        // TODO L189 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L196 条件渲染: if (contact.uid > 0)
        // TODO L203 行为: deleteOpen = true
        // TODO L202 项目组件 ActionTile → C# 同名方法（子节点已展开在里面）
        // TODO L208 项目组件 SectionLabel → C# 同名方法（子节点已展开在里面）
        // TODO L214 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L219 padding(horizontal = 24.dp)
        // TODO L229 条件渲染: if (deleteOpen)
        // TODO L251 MetroMessageBox.visible 是表达式: confirmClear
        // TODO L265 项目组件 InputDialog → C# 同名方法（子节点已展开在里面）
        // TODO L279 项目组件 InputDialog → C# 同名方法（子节点已展开在里面）
        // TODO L298 行为: val tip = notice
        // TODO L299 MetroMessageBox.visible 是表达式: tip != null
        // TODO L299 MetroMessageBox.title 是表达式: tip?.title.orEmpty()
    }
}
