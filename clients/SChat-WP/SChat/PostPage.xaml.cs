using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Text.Json.Nodes;

namespace SChat;

/// <summary>
/// 动态详情（对齐 Android 的 PostScreen）：作者、正文、配图、点赞、评论列表、写评论。
/// </summary>
public sealed partial class PostPage : Page
{
    static readonly Windows.UI.Color Accent = Windows.UI.Color.FromArgb(255, 0x1B, 0xA1, 0xE2);
    static readonly Windows.UI.Color Dim = Windows.UI.Color.FromArgb(255, 0x6B, 0x6B, 0x6B);
    static readonly Windows.UI.Color Subtle = Windows.UI.Color.FromArgb(255, 0x9A, 0x9A, 0x9A);

    int _postId;
    Post? _post;

    public PostPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Load();
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is int id) _postId = id;
    }

    void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(MainPage));
    }

    async Task Load()
    {
        if (_postId <= 0) { BodyText.Text = "动态不存在"; return; }
        var posts = await Api.Posts();
        _post = posts.FirstOrDefault(p => p.Id == _postId);
        if (_post is null)
        {
            // 不是好友/已删除时列表里可能没有，退回只显示评论
            BodyText.Text = "这条动态不在你的可见范围里。";
            AuthorText.Text = "";
            await LoadComments();
            return;
        }

        AuthorText.Text = _post.Username;
        TimeText.Text = _post.Time;
        BodyText.Text = _post.Text;
        CommentCount.Text = "";
        LikeText.Text = "★ " + _post.Likes + (_post.Liked ? "  已赞" : "");
        LikeText.Foreground = new SolidColorBrush(_post.Liked ? Accent : Subtle);

        AvatarHost.Child = new TextBlock
        {
            Text = string.IsNullOrEmpty(_post.Username) ? "?" : _post.Username.Substring(0, 1).ToUpper(),
            Foreground = new SolidColorBrush(Colors.White), FontSize = 17,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        if (!string.IsNullOrEmpty(_post.Avatar))
            _ = ImageCache.FillAsync(AvatarHost, Api.Absolute(_post.Avatar));

        if (!string.IsNullOrEmpty(_post.ImagePath))
        {
            PostImage.Visibility = Visibility.Visible;
            _ = ImageCache.FillAsync(PostImage, Api.Absolute(_post.ImagePath));
        }
        else PostImage.Visibility = Visibility.Collapsed;

        await LoadComments();
    }

    async Task LoadComments()
    {
        CommentBox.Children.Clear();
        var comments = await Api.ForumComments(_postId);
        CommentCount.Text = comments.Count > 0 ? comments.Count + " 条评论" : "";
        if (comments.Count == 0)
        {
            CommentBox.Children.Add(new TextBlock
            {
                Text = "还没有评论，来说一句。", Foreground = new SolidColorBrush(Dim), FontSize = 13
            });
            return;
        }
        foreach (var c in comments)
        {
            var row = new StackPanel { Spacing = 2 };
            row.Children.Add(new TextBlock { Text = c.Author, FontSize = 13, Foreground = new SolidColorBrush(Accent) });
            row.Children.Add(new TextBlock
            {
                Text = c.Body, FontSize = 15, Foreground = new SolidColorBrush(Colors.White), TextWrapping = TextWrapping.Wrap
            });
            CommentBox.Children.Add(row);
        }
    }

    async void Like_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (_post is null) return;
        await Api.Like(_postId);
        await Load();
    }

    async void Send_Click(object sender, RoutedEventArgs e)
    {
        var text = Draft.Text.Trim();
        if (text.Length == 0) return;
        Draft.Text = "";
        await Api.Comment(_postId, text);
        await LoadComments();
    }
}
