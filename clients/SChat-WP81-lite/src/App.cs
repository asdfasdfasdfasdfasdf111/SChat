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
            RootFrame = new PhoneApplicationFrame();
            RootFrame.Content = new LoginPage();
        }
    }
}
