using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace SChat.Uwp;

public sealed partial class App : Application
{
    public App() { InitializeComponent(); }

    protected override void OnLaunched(LaunchActivatedEventArgs e)
    {
        var root = Window.Current.Content as Frame ?? new Frame();
        Window.Current.Content = root;
        if (root.Content == null) root.Navigate(typeof(MainPage));
        Window.Current.Activate();
    }
}
