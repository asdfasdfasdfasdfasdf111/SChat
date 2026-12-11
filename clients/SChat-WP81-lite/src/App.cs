using System;
using System.Windows;
using Microsoft.Phone.Controls;
using System.Windows.Controls;
using System.IO;
using System.IO.IsolatedStorage;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Phone.Shell;

namespace SChat
{
    public class App : Application
    {
        public PhoneApplicationFrame RootFrame { get; private set; }

        static void Log(string msg)
        {
            try
            {
                using (var store = IsolatedStorageFile.GetUserStoreForApplication())
                using (var fs = new IsolatedStorageFileStream("crash.txt", FileMode.Append, store))
                using (var sw = new StreamWriter(fs))
                {
                    sw.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + msg);
                }
            }
            catch { }
        }

        PhoneApplicationPage _start;

        /// 当前显示的页面。锁屏/解锁后框架会再导航一次 /MainPage.xaml，
        /// 恢复时必须回到**当前页**，而不是启动时的登录页 —— 否则一解锁就退出登录。
        public static PhoneApplicationPage CurrentPage;

        public App()
        {
            Log("=== App ctor enter ===");
            try
            {
                RootFrame = new PhoneApplicationFrame();
                RootFrame.Background = Theme.Bg;
                Log("RootFrame created");
                RootVisual = RootFrame;
                Log("RootVisual set");

                // 全局样式：WP 默认 TextBox 是白底、Button 按下是主题紫框，
                // 都和我们这套深色 UI 冲突，用运行时 XAML 覆盖掉。
                ApplyGlobalStyles();

                // 关键：WMAppManifest 里必须写 NavigationPage，否则装不上；
                // 但我们的界面全是代码搭的，包里没有 MainPage.xaml，
                // 框架启动时会去加载它并抛 InvalidOperationException。
                // 这里把这次导航取消掉，RootFrame.Content 保持我们自己设的页面。
                RootFrame.Navigating += (s2, e2) =>
                {
                    try
                    {
                        var uri = e2.Uri == null ? "" : e2.Uri.OriginalString;
                        Log("Navigating: " + uri);
                        if (uri.IndexOf("MainPage.xaml", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            e2.Cancel = true;
                            Log("cancelled MainPage navigation");
                            RootFrame.Dispatcher.BeginInvoke(() =>
                            {
                                try
                                {
                                    var back = CurrentPage ?? _start;
                                    if (back != null) RootFrame.Content = back;
                                    Log("content restored after cancel -> " + (back == null ? "null" : back.GetType().Name));
                                }
                                catch (Exception ex3) { Log("restore failed: " + ex3.Message); }
                            });
                        }
                    }
                    catch (Exception ex2) { Log("Navigating handler threw: " + ex2.Message); }
                };

                Application.Current.UnhandledException += (s2, e2) =>
                {
                    var ex0 = e2.ExceptionObject as Exception;
                    Log("UNHANDLED: " + (ex0 == null ? "null" : ex0.ToString()));
                    e2.Handled = true;
                };

                // 内核+插件：先从隔离存储读回插件（离线也能用），
                // 再在后台向服务端要新版本，有就覆盖那一小段存储，不需要重装包。
                try { PluginHost.Load(); Log("plugins loaded from store: " + PluginHost.Pages.Count); }
                catch (Exception ep) { Log("plugins load failed: " + ep.Message); }

                Log("try restore cookies");
                bool restored = false;
                try { restored = Api.RestoreCookies(); } catch (Exception e1) { Log("RestoreCookies threw: " + e1); }
                Log("restored=" + restored);

                if (restored) { Log("building ChatsPage"); _start = new ChatsPage(); }
                else { Log("building LoginPageV2"); _start = new LoginPageV2(); }
                Log("page built: " + _start.GetType().Name);

                RootFrame.Content = _start;
                CurrentPage = _start;
                Log("content set OK");

                // 后台刷新插件；失败不影响使用（用的是存储里那份）
                try { PluginHost.Refresh(ok => Log("plugins refreshed: " + ok)); } catch { }

                // 每 5 秒把当前界面画成图片存进隔离存储（调试期用，方便桌面 ISETool 拉回来对 UI）
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                t.Tick += (s3, e3) => { try { CaptureScreen("screen.png"); } catch { } };
                t.Start();
            }
            catch (Exception ex)
            {
                Log("FATAL: " + ex);
                try { RootFrame.Content = ErrorPage(ex); } catch { }
            }
        }

        /// 运行时注入全局样式（Silverlight 可以用 XamlReader 解析字符串，不需要 XAML 编译）
        static void ApplyGlobalStyles()
        {
            const string xaml = @"<ResourceDictionary
                xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
              <!-- WP8.1 默认 TextBox 模板自带白底，改 Background 属性没用，必须换模板 -->
              <Style TargetType='TextBox'>
                <Setter Property='Background' Value='Transparent' />
                <Setter Property='BorderThickness' Value='0' />
                <Setter Property='Foreground' Value='#FFFFFFFF' />
                <Setter Property='SelectionForeground' Value='#FFFFFFFF' />
                <Setter Property='Template'>
                  <Setter.Value>
                    <ControlTemplate TargetType='TextBox'>
                      <Grid Background='Transparent'>
                        <ScrollViewer x:Name='ContentElement' BorderThickness='0'
                                      Background='Transparent'
                                      HorizontalScrollBarVisibility='Hidden'
                                      VerticalScrollBarVisibility='Hidden'
                                      Padding='{TemplateBinding Padding}' />
                        <!-- 少了这一行就没有输入光标 -->
                        <Rectangle x:Name='CursorElement' Fill='#FFFFFFFF' Width='2'
                                   HorizontalAlignment='Left' VerticalAlignment='Center'
                                   Height='26' IsHitTestVisible='False' Opacity='0' />
                      </Grid>
                    </ControlTemplate>
                  </Setter.Value>
                </Setter>
              </Style>
              <Style TargetType='PasswordBox'>
                <Setter Property='Background' Value='Transparent' />
                <Setter Property='BorderThickness' Value='0' />
                <Setter Property='Foreground' Value='#FFFFFFFF' />
                <Setter Property='Template'>
                  <Setter.Value>
                    <ControlTemplate TargetType='PasswordBox'>
                      <Grid Background='Transparent'>
                        <ScrollViewer x:Name='ContentElement' BorderThickness='0'
                                      Background='Transparent'
                                      HorizontalScrollBarVisibility='Hidden'
                                      VerticalScrollBarVisibility='Hidden'
                                      Padding='{TemplateBinding Padding}' />
                        <Rectangle x:Name='CursorElement' Fill='#FFFFFFFF' Width='2'
                                   HorizontalAlignment='Left' VerticalAlignment='Center'
                                   Height='26' IsHitTestVisible='False' Opacity='0' />
                      </Grid>
                    </ControlTemplate>
                  </Setter.Value>
                </Setter>
              </Style>
              <Style TargetType='Button'>
                <Setter Property='BorderThickness' Value='0' />
              </Style>
              <Style TargetType='ListBox'>
                <Setter Property='Background' Value='Transparent' />
                <Setter Property='BorderThickness' Value='0' />
              </Style>
            </ResourceDictionary>";
            try
            {
                var rd = (ResourceDictionary)System.Windows.Markup.XamlReader.Load(xaml);
                Application.Current.Resources.MergedDictionaries.Add(rd);
                Log("global styles applied");
            }
            catch (Exception ex) { Log("ApplyGlobalStyles failed: " + ex.Message); }
        }

        /// 把当前界面渲染成 JPEG 存进隔离存储（文件名 screen.png，内容是 JPEG）
        public static void CaptureScreen(string name)
        {
            try
            {
                var root = Application.Current.RootVisual as FrameworkElement;
                if (root == null) { Log("capture: RootVisual null"); return; }
                var bmp = new WriteableBitmap(root, null);
                using (var store = IsolatedStorageFile.GetUserStoreForApplication())
                using (var fs = new IsolatedStorageFileStream(name, FileMode.Create, store))
                    bmp.SaveJpeg(fs, bmp.PixelWidth, bmp.PixelHeight, 0, 80);
                Log("capture ok " + bmp.PixelWidth + "x" + bmp.PixelHeight + " -> " + name);
            }
            catch (Exception ex) { Log("capture failed: " + ex.Message); }
        }

        static PhoneApplicationPage ErrorPage(Exception ex)
        {
            var page = new PhoneApplicationPage();
            var tb = new TextBlock();
            tb.TextWrapping = TextWrapping.Wrap;
            tb.FontSize = 14;
            tb.Margin = new Thickness(12);
            tb.Text = "SChat 启动失败\n\n" + ex.GetType().FullName + "\n" + ex.Message;
            var sv = new ScrollViewer();
            sv.Content = tb;
            page.Content = sv;
            return page;
        }
    }
}
