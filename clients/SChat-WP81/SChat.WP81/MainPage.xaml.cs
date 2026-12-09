using System;
using System.Windows;
using Microsoft.Phone.Controls;

namespace SChat.WP81
{
    public partial class MainPage : PhoneApplicationPage
    {
        public MainPage()
        {
            InitializeComponent();
            Loaded += async (s, e) => await PingAsync();
        }

        private async System.Threading.Tasks.Task PingAsync()
        {
            StatusText.Text = "连接后端…";
            try
            {
                var body = await Api.GetAsync("touch.php?action=version");
                StatusText.Text = string.IsNullOrEmpty(body) ? "后端无响应" : "已连接后端";
            }
            catch (Exception ex)
            {
                StatusText.Text = "连不上后端：" + ex.Message;
            }
        }

        private async void OnLogin(object sender, RoutedEventArgs e)
        {
            var u = (UserBox.Text ?? "").Trim();
            var p = PassBox.Password ?? "";
            if (u.Length == 0 || p.Length == 0) { StatusText.Text = "账号和密码都要填"; return; }
            StatusText.Text = "登录中…";
            try
            {
                var json = "{\"login\":\"" + Api.Escape(u) + "\",\"password\":\"" + Api.Escape(p) + "\"}";
                var resp = await Api.PostJsonAsync("backend/auth.php?action=login", json);
                StatusText.Text = resp == null ? "登录失败" : "登录成功（下一步接会话）";
            }
            catch (Exception ex) { StatusText.Text = "登录出错：" + ex.Message; }
        }
    }
}
