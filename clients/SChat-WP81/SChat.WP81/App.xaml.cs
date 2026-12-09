using System;
using System.Windows;
using Microsoft.Phone.Controls;

namespace SChat.WP81
{
    public partial class App : Application
    {
        public PhoneApplicationFrame RootFrame { get; private set; }

        public App()
        {
            InitializeComponent();
        }

        private void InitializePhoneApplication()
        {
            if (PhoneApplicationService.Current != null) return;
            RootFrame = new PhoneApplicationFrame();
            RootFrame.Navigated += (s, e) => { };
            RootFrame.NavigationFailed += (s, e) => { };
            RootFrame.Navigate(new Uri("/MainPage.xaml", UriKind.Relative));
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            base.OnLaunched(args);
            InitializePhoneApplication();
        }
    }
}
