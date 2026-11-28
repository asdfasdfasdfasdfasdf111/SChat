// 由 tools/transpile-ui.py 生成，不要手改。
// 布局已经转好了，行为要靠手写：下面 TODO 是转译器点名没翻过去的部分。
using Microsoft.UI.Xaml.Controls;

namespace SChat.Gen;

public sealed partial class MeScreen : Page
{
    public MeScreen()
    {
        InitializeComponent();
        WireEvents();
    }

    void WireEvents()
    {
        // TODO L58 行为: val colors = MetroTheme.colors
        // TODO L59 行为: val context = LocalContext.current
        // TODO L60 行为: val scope = rememberCoroutineScope()
        // TODO L61 行为: var source by remember ［ mutableStateOf<Bitmap?>(null) ］
        // TODO L62 行为: var uploading by remember ［ mutableStateOf(false) ］
        // TODO L63 行为: var avatarError by remember ［ mutableStateOf("") ］
        // TODO L64 行为: val picker = rememberLauncherForActivityResult(ActivityResultContra…
        // TODO L71 行为: LaunchedEffect(Unit)
        // TODO L77 行为: var editName by rememberSaveable ［ mutableStateOf(name) ］
        // TODO L78 行为: var editBio by rememberSaveable ［ mutableStateOf(bio) ］
        // TODO L79 行为: var editAvatar by rememberSaveable ［ mutableIntStateOf(avatarIndex) ］
        // TODO L92 项目组件 AvatarImage → C# 同名方法（子节点已展开在里面）
        // TODO L100 Text 内容是表达式: when ［ uploading -> "上传中…" avatarPath.isNotBlank() -> "点击头像更换图片" el…
        // TODO L110 条件渲染: if (avatarError.isNotEmpty())
        // TODO L111 Text 内容是表达式: avatarError
        // TODO L111 padding(top = 6.dp)
        // TODO L148 行为: Column ［ MetroAccents.chunked(6).forEachIndexed ［ rowIndex, row -> …
        // TODO L81 项目组件 SubPage → C# 同名方法（子节点已展开在里面）
        // TODO L178 行为: source?.let ［ bitmap -> AvatarCropDialog( source = bitmap, onCancel…
    }
}
