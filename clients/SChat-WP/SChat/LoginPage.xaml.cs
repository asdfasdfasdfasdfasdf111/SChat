using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SChat;

public sealed partial class LoginPage : Page
{
    public LoginPage() { InitializeComponent(); }

    private async void Go_Click(object sender, RoutedEventArgs e)
    {
        Err.Text = "";
        var login = User.Text.Trim();
        var pass = Pass.Password;
        if (login.Length == 0 || pass.Length == 0) { Err.Text = "请输入账号和密码"; return; }

        Go.IsEnabled = false;
        var r = await Api.PostJson("auth.php?action=login", new { login, password = pass });
        Go.IsEnabled = true;

        if (r?["error"] != null) { Err.Text = r["error"]!.GetValue<string>(); return; }
        var (id, name) = await Api.Me();
        if (id == 0) { Err.Text = "登录态无效"; return; }
        Api.MyId = id; Api.MyName = name;
        Frame.Navigate(typeof(MainPage));
    }
}
