using System.Windows;

namespace SChat.Win7;

public partial class LoginWindow : Window
{
    public LoginWindow()
    {
        InitializeComponent();
        // 回填上次登录的账号，密码永远不存
        var last = Storage.LastAccount;
        if (last.Length > 0) { User.Text = last; Pass.Focus(); }
        else User.Focus();
    }

    private async void Go_Click(object sender, RoutedEventArgs e)
    {
        Err.Text = "";
        var login = User.Text.Trim();
        var pass = Pass.Password;
        if (login.Length == 0 || pass.Length == 0) { Err.Text = "请输入账号和密码"; return; }

        Go.IsEnabled = false;
        Go.Content = "登录中…";
        try
        {
            var r = await Api.PostJson("auth.php?action=login", new { login, password = pass });
            if (r?["error"] != null) { Err.Text = r["error"]!.GetValue<string>(); return; }

            var (id, name) = await Api.Me();
            if (id == 0) { Err.Text = "登录态无效，请重试"; return; }

            Api.MyId = id;
            Api.MyName = name;
            Storage.LastAccount = login;

            new MainWindow().Show();
            Close();
        }
        finally
        {
            Go.IsEnabled = true;
            Go.Content = "登录";
        }
    }
}
