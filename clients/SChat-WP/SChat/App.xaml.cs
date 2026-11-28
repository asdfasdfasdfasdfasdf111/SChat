using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace SChat;

public partial class App : Application
{
    public static Window? MainWindow { get; private set; }
    /// <summary>全局导航。WP 的页面切换都靠它。</summary>
    public static Frame? Root { get; private set; }

    public App()
    {
        InitializeComponent();
        MessageStore.Init();       // 本地消息库：起不来也要能用，Init 内部吞异常
        Notifier.Init();           // 系统通知，注册失败就静默降级
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        MainWindow = new Window { Title = "SChat" };
        Root = new Frame();
        // WP 的纯黑底：整页铺满，不留系统灰
        Root.Background = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
        MainWindow.Content = Root;
        MainWindow.AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        MainWindow.AppWindow.TitleBar.ButtonBackgroundColor = Color.FromArgb(0, 0, 0, 0);
        MainWindow.AppWindow.TitleBar.ButtonForegroundColor = Colors.White;
        Root.Navigate(typeof(MainPage));
        MainWindow.Activate();
    }
}
