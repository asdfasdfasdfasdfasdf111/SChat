// SChat W10M — App 入口。
using System;
using SChat.W10M.Views;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace SChat.W10M
{
    sealed partial class App : Application
    {
        public App()
        {
            try { InitializeComponent(); }
            catch (Exception ex) { Diag.Crash("InitializeComponent", ex); throw; }
            UnhandledException += (s, e) =>
            {
                Diag.Crash("Unhandled", e.Exception);
                // 真机上没调试器，日志先留好
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                Diag.Crash("UnobservedTask", e.Exception);
            };
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            AppState.Load();

            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                root.NavigationFailed += (s, a) => Diag.Err("NavigationFailed " + a.SourcePageType);
                Window.Current.Content = root;
                SystemNavigationManager.GetForCurrentView().BackRequested += OnBackRequested;
            }

            if (root.Content == null)
            {
                root.Navigate(AppState.HasToken ? typeof(MainPage) : typeof(LoginPage));
            }
            Window.Current.Activate();
        }

        private void OnBackRequested(object sender, BackRequestedEventArgs e)
        {
            Frame root = Window.Current.Content as Frame;
            if (root != null && root.CanGoBack)
            {
                e.Handled = true;
                root.GoBack();
            }
        }
    }
}
