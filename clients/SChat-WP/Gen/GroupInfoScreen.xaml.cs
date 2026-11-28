// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class GroupInfoScreen : Page
{
    public GroupInfoScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L64 行为: val chat = store.chat(chatId) ?: return
        // TODO L65 行为: val colors = MetroTheme.colors
        // TODO L66 行为: val manage = store.canManage(chat)
        // TODO L67 行为: val owner = store.isOwner(chat)
        // TODO L69 行为: var rename by remember ［ mutableStateOf(false) ］
        // TODO L70 行为: var editAnnouncement by remember ［ mutableStateOf(false) ］
        // TODO L71 行为: var addMembers by remember ［ mutableStateOf(false) ］
        // TODO L72 行为: var transfer by remember ［ mutableStateOf(false) ］
        // TODO L73 行为: var leaveConfirm by remember ［ mutableStateOf(false) ］
        // TODO L74 行为: var dissolveConfirm by remember ［ mutableStateOf(false) ］
        // TODO L75 行为: var clearConfirm by remember ［ mutableStateOf(false) ］
        // TODO L76 行为: var memberActions by remember ［ mutableStateOf<Contact?>(null) ］
        // TODO L91 项目组件 BackArrow → C# 同名方法（子节点已展开在里面）
        // TODO L93 Text 内容是表达式: chat.initials
        // TODO L93 modifier:align
        // TODO L112 Text 内容是表达式: chat.title
        // TODO L138 Text 内容是表达式: chat.announcement.ifBlank ［ "no announcement yet." ］
        // TODO L148 GroupToggleRow("消息免打扰", chat.muted) 的入参要接上
        // TODO L380 行为: val colors = MetroTheme.colors
        // TODO L386 Text 内容是表达式: title
        // TODO L387 Text 内容是表达式: if (checked) "开" else "关"
        // TODO L149 GroupToggleRow("全员禁言", chat.muteAll) 的入参要接上
        // TODO L380 行为: val colors = MetroTheme.colors
        // TODO L386 Text 内容是表达式: title
        // TODO L387 Text 内容是表达式: if (checked) "开" else "关"
        // TODO L150 GroupToggleRow("置顶会话", chat.pinned) 的入参要接上
        // TODO L380 行为: val colors = MetroTheme.colors
        // TODO L386 Text 内容是表达式: title
        // TODO L387 Text 内容是表达式: if (checked) "开" else "关"
        // TODO L152 padding(start = 24.dp, top = 22.dp, bottom = 8.dp)
        // TODO L160 MemberRow(name="我", initials="ME", color=colors.accent, role=when ［ owner -> …) 的入参要接上
        // TODO L400 行为: val colors = MetroTheme.colors
        // TODO L409 Text 内容是表达式: initials
        // TODO L412 Text 内容是表达式: name
        // TODO L412 modifier:weight
        // TODO L421 条件渲染: if (role != "成员")
        // TODO L422 Text 内容是表达式: role
        // TODO L171 行为: chat.memberIds.forEach ［ id -> val contact = store.contact(id) Memb…
        // TODO L190 行为: val groupFiles = store.thread(chatId)
        // TODO L191 行为: .asReversed()
        // TODO L192 行为: .filter ［ it.kind == MsgKind.File && !it.recalled ］
        // TODO L193 项目组件 SectionLabel → C# 同名方法（子节点已展开在里面）
        // TODO L194 条件渲染: if (groupFiles.isEmpty()) / else
        // TODO L195 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L200 行为: groupFiles.take(GROUP_FILES_LIMIT).forEach ［ message -> GroupFileRo…
        // TODO L206 条件渲染: if (groupFiles.size > GROUP_FILES_LIMIT)
        // TODO L207 项目组件 Hint → C# 同名方法（子节点已展开在里面）
        // TODO L217 条件渲染: if (manage)
        // TODO L217 行为: rename = true
        // TODO L218 条件渲染: if (owner)
        // TODO L219 行为: transfer = true
        // TODO L221 行为: clearConfirm = true
        // TODO L233 行为: AppBar ［ if (manage) ［ AppBarButton("✎", "编辑", onClick = ［ editAnno…
        // TODO L249 项目组件 InputDialog → C# 同名方法（子节点已展开在里面）
        // TODO L261 项目组件 InputDialog → C# 同名方法（子节点已展开在里面）
        // TODO L274 行为: val candidates = store.contacts.filter ［ it.id !in chat.memberIds ］
        // TODO L275 MetroListBox.visible 是表达式: addMembers
        // TODO L286 MetroListBox.visible 是表达式: transfer
        // TODO L297 行为: val target = memberActions
        // TODO L298 条件渲染: if (target != null)
        // TODO L299 行为: val actions = buildList ［ add("查看资料") if (owner) ［ add(if (target.i…
        // TODO L309 MetroListBox.title 是表达式: target.name
        // TODO L326 MetroMessageBox.visible 是表达式: leaveConfirm
        // TODO L341 MetroMessageBox.visible 是表达式: dissolveConfirm
        // TODO L356 MetroMessageBox.visible 是表达式: clearConfirm
    }
}
