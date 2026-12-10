using System;
using System.Windows;
using Microsoft.Phone.Controls;

namespace SChat
{
    public class App : Application
    {
        public PhoneApplicationFrame RootFrame { get; private set; }

        public App()
        {
            // 关键：Nav.To 靠 Application.Current.RootVisual 取框架，
            // 不把 RootFrame 赋给 RootVisual，所有页面跳转都会静默失效。
            RootFrame = new PhoneApplicationFrame();
            RootVisual = RootFrame;

            // 冷启动先试恢复登录态（cookie 六小时有效），失败才回登录页。
            // 免费主机前面那道 slowAES 挑战要两次往返，能复用 cookie 就省掉这一整轮。
            PhoneApplicationPage start;
            if (Api.RestoreCookies()) start = new ChatListPage();
            else start = new LoginPage();

            RootFrame.Content = start;
        }
    }
}
