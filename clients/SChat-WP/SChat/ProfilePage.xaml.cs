using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage;

namespace SChat;

public sealed partial class ProfilePage : Page
{
    public ProfilePage() { InitializeComponent(); Loaded += (_, _) => Load(); }

    async void Load()
    {
        var s = ApplicationData.Current.LocalSettings;
        var nick = s.Values.TryGetValue("nick", out var n) ? n as string ?? "" : "";
        var bio = s.Values.TryGetValue("bio", out var b) ? b as string ?? "" : "";
        NameText.Text = nick.Length > 0 ? nick : Api.MyName;
        NumberText.Text = "#" + Api.MyId;
        BioText.Text = bio;
        AvatarBox.Child = new TextBlock
        {
            Text = Api.MyName.Length > 0 ? Api.MyName.Substring(0, 1).ToUpper() : "?",
            FontSize = 40,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        // 真实的头像（以前这里只画首字母，根本没拉过头像）
        var avatar = await Api.MyAvatar();
        if (!string.IsNullOrEmpty(avatar))
            await ImageCache.FillAsync(AvatarBox, Api.Absolute(avatar));
    }

    private async void ChangeAvatar_Click(object sender, RoutedEventArgs e)
    {
        if (App.MainWindow is null) return;
        AvatarHint.Text = "选图 → 裁剪 → 上传…";
        var (path, error) = await AvatarCrop.RunAsync(App.MainWindow);
        if (path is null)
        {
            AvatarHint.Text = error ?? "";
            return;
        }
        AvatarHint.Text = "已更新";
        await ImageCache.FillAsync(AvatarBox, Api.Absolute(path));
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(MainPage));
    }
}
