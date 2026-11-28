// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class PostScreen : Page
{
    public PostScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L49 行为: val colors = MetroTheme.colors
        // TODO L50 行为: val post = store.posts.firstOrNull ［ it.id == postId ］ ?: return
        // TODO L51 行为: val author = store.contact(post.authorId)
        // TODO L52 行为: var draft by remember ［ mutableStateOf("") ］
        // TODO L62 行为: item ［ Column(Modifier.padding(horizontal = 24.dp, vertical = 16.dp…
        // TODO L142 行为: items(post.comments) ［ comment -> Row(Modifier.fillMaxWidth().paddi…
        // TODO L163 行为: item ［ MetroBottomInset(extra = 8.dp) ］
        // TODO L173 modifier:weight
        // TODO L173 modifier:heightIn
        // TODO L173 padding(horizontal = 12.dp, vertical = 11.dp)
        // TODO L195 行为: store.addComment(post.id, draft)
        // TODO L196 行为: draft = ""
        // TODO L54 项目组件 SubPage → C# 同名方法（子节点已展开在里面）
    }
}
