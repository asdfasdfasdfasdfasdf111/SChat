using System;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Phone.Controls;

namespace SChat
{
    public class App : Application
    {
        public PhoneApplicationFrame RootFrame { get; private set; }

        /// 当前显示的页面。锁屏/解锁后框架会再导航一次 /MainPage.xaml，
        /// 恢复时必须回到**当前页**而不是启动页 —— 否则一解锁就退回登录页。
        public static PhoneApplicationPage CurrentPage;

        private PhoneApplicationPage _start;

        public App()
        {
            // 关键：Nav.To 靠 Application.Current.RootVisual 取框架，
            // 不把 RootFrame 赋给 RootVisual，所有页面跳转都会静默失效。
            RootFrame = new PhoneApplicationFrame();
            RootVisual = RootFrame;

            // WMAppManifest 必须写 NavigationPage（不写装不上），但我们是纯代码搭 UI，
            // 包里没有 MainPage.xaml。框架启动时会去导航它并抛
            // "No XAML was found at the location '/MainPage.xaml'"，
            // 所以要把这次导航取消掉，再把自己的页面塞回去。
            RootFrame.Navigating += (s, e) =>
            {
                if (e.Uri == null) return;
                if (e.Uri.OriginalString.IndexOf("MainPage.xaml", StringComparison.OrdinalIgnoreCase) < 0) return;
                e.Cancel = true;
                RootFrame.Dispatcher.BeginInvoke(() =>
                {
                    var back = CurrentPage ?? _start;
                    if (back != null) RootFrame.Content = back;
                });
            };

            ApplyGlobalStyles();

            // 冷启动先试恢复登录态，失败才回登录页。
            if (Api.RestoreCookies()) _start = new ChatListPage();
            else _start = new LoginPage();

            RootFrame.Content = _start;
            CurrentPage = _start;
        }

        /// <summary>
        /// WP8.1 的两个硬伤，只能靠替换控件模板解决：
        ///
        /// 1. TextBox / PasswordBox 默认模板**自己画白底**，设 Background 属性没用。
        ///    我们的界面是深色，白框极其刺眼，所以整个换掉。
        ///
        /// 2. 换模板时如果把 CursorElement 漏掉，**输入时就看不到光标**（踩过）。
        ///    模板里必须有：
        ///       ScrollViewer x:Name="ContentElement"  → 文字显示
        ///       Rectangle    x:Name="CursorElement"    → 光标
        ///    这两个名字是控件的约定，不能改。
        ///
        /// 另外：字典里只要有一个 TargetType 解析不了（比如 Pivot 要额外的
        /// xmlns），**整个字典会加载失败**，所有样式一起不生效。所以这里只放
        /// 确定能解析的四个类型。
        /// </summary>
        private void ApplyGlobalStyles()
        {
            const string ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                              "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

            // 输入框模板：透明底 + ScrollViewer + 光标
            const string fieldTemplate =
                "<ControlTemplate TargetType='{0}'>" +
                  "<Grid Background='Transparent'>" +
                    "<ScrollViewer x:Name='ContentElement' BorderThickness='0' " +
                                  "Background='Transparent' " +
                                  "HorizontalScrollBarVisibility='Hidden' " +
                                  "VerticalScrollBarVisibility='Hidden' " +
                                  "Padding='{TemplateBinding Padding}' />" +
                    "<Rectangle x:Name='CursorElement' Fill='#FFFFFFFF' Width='2' " +
                               "HorizontalAlignment='Left' VerticalAlignment='Center' " +
                               "Height='28' IsHitTestVisible='False' Opacity='0' />" +
                  "</Grid>" +
                "</ControlTemplate>";

            string xaml =
                "<ResourceDictionary " + ns + ">" +
                  "<Style TargetType='TextBox'>" +
                    "<Setter Property='Background' Value='Transparent' />" +
                    "<Setter Property='BorderThickness' Value='0' />" +
                    "<Setter Property='Foreground' Value='#FFFFFFFF' />" +
                    "<Setter Property='Padding' Value='0' />" +
                    "<Setter Property='Template'><Setter.Value>" +
                      string.Format(fieldTemplate, "TextBox") +
                    "</Setter.Value></Setter>" +
                  "</Style>" +
                  "<Style TargetType='PasswordBox'>" +
                    "<Setter Property='Background' Value='Transparent' />" +
                    "<Setter Property='BorderThickness' Value='0' />" +
                    "<Setter Property='Foreground' Value='#FFFFFFFF' />" +
                    "<Setter Property='Padding' Value='0' />" +
                    "<Setter Property='Template'><Setter.Value>" +
                      string.Format(fieldTemplate, "PasswordBox") +
                    "</Setter.Value></Setter>" +
                  "</Style>" +
                  "<Style TargetType='Button'>" +
                    "<Setter Property='Background' Value='#1BA1E2' />" +
                    "<Setter Property='Foreground' Value='#FFFFFFFF' />" +
                    "<Setter Property='BorderThickness' Value='0' />" +
                    "<Setter Property='FontSize' Value='25' />" +
                  "</Style>" +
                  "<Style TargetType='ListBox'>" +
                    "<Setter Property='Background' Value='Transparent' />" +
                    "<Setter Property='BorderThickness' Value='0' />" +
                  "</Style>" +
                "</ResourceDictionary>";

            try
            {
                var dict = (ResourceDictionary)XamlReader.Load(xaml);
                Resources.MergedDictionaries.Add(dict);
            }
            catch (Exception ex)
            {
                // 样式没装上不该让程序起不来：界面会难看（白框、无光标），但能用。
                Diag("ApplyGlobalStyles failed: " + ex.Message);
            }
        }

        private static void Diag(string msg)
        {
            try
            {
                using (var store = System.IO.IsolatedStorage.IsolatedStorageFile.GetUserStoreForApplication())
                using (var fs = new System.IO.IsolatedStorage.IsolatedStorageFileStream(
                           "crash.txt", System.IO.FileMode.Append,
                           System.IO.FileAccess.Write, store))
                using (var w = new System.IO.StreamWriter(fs))
                {
                    w.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + msg);
                }
            }
            catch { }
        }
    }
}
