// SChat W10M — 更新检查 + 更新弹窗。
//
// 弹窗文案用的是「最早那版」的写法（9.8.7 的 DescribeChoice）：
// 先列更新内容，再写「发现新版本 X（约 N MB）」和「当前 old →」，下面两条操作说明。
// 中间几版把它压成一行「确定=应用内更新，取消=浏览器下载」，用户说那已经完全不像一个更新弹窗了。
using System;
using System.Threading.Tasks;
using SChat.Core;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace SChat.W10M.Platform
{
    public static class Updater
    {
        public sealed class Info
        {
            public int code;
            public string name = "";
            public string url = "";
            public long size;
            public string sha256 = "";
            public string notes = "";
            public string localVer = "";
        }

        public static Info LastInfo;
        static bool _prompted;

        public static int LocalCode
        {
            get
            {
                try
                {
                    PackageVersion v = Package.Current.Id.Version;
                    return v.Major * 10000 + v.Minor * 100 + v.Build;
                }
                catch (Exception) { return 0; }
            }
        }

        public static string AppVersionText()
        {
            try
            {
                PackageVersion v = Package.Current.Id.Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
            catch (Exception) { return "0.0.0"; }
        }

        public static async Task<Info> CheckAsync()
        {
            ScVersionInfo v = await ScApi.VersionAsync();
            if (v == null || v.Code <= 0) return null;
            var i = new Info
            {
                code = v.Code,
                name = v.Name,
                url = v.Url,
                size = v.Size,
                sha256 = v.Sha256,
                notes = v.Notes,
                localVer = AppVersionText()
            };
            LastInfo = i;
            return i;
        }

        public static bool IsNewer(Info info)
        {
            return info != null && info.code > LocalCode && !string.IsNullOrEmpty(info.url);
        }

        /// <summary>更新弹窗正文 —— 恢复 9.8.7 那版（用户说最早那个版本最好）。</summary>
        public static string DescribeChoice(Info info)
        {
            string ver = (info == null) ? "" : ((!(info.name == "")) ? info.name : info.code.ToString());
            string size = ((info == null || info.size <= 0) ? "" : ("（约 " + (info.size / 1024 / 1024 + 1) + " MB）"));
            string cur = (info == null) ? "" : ("当前 " + info.localVer + " → ");
            string body = "";
            if (info != null && !string.IsNullOrEmpty(info.notes))
            {
                body = info.notes.Trim() + "\n\n";
            }
            return body + "发现新版本 " + ver + size + "\n" + cur + "\n" +
                "「确定」→ 自动更新\n" +
                "  应用内直接下载并安装，装完自动重启。\n" +
                "  （若系统不允许应用自装，会弹出安装包让你手动点一下）\n\n" +
                "「取消」→ 手动下载\n" +
                "  浏览器下载 appx，在「下载」里点它即可安装。";
        }

        /// <summary>启动后检查一次；有新版本就弹更新弹窗。</summary>
        public static async void CheckAndPromptAsync()
        {
            if (_prompted) return;
            _prompted = true;
            try
            {
                Info info = await CheckAsync();
                if (info == null || !IsNewer(info)) return;
                await PromptAsync(info);
            }
            catch (Exception) { }
        }

        public static async Task PromptAsync(Info info)
        {
            var dialog = new ContentDialog
            {
                Title = "发现新版本",
                Content = new ScrollViewer
                {
                    Content = new TextBlock
                    {
                        Text = DescribeChoice(info),
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true
                    }
                },
                PrimaryButtonText = "确定",
                SecondaryButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            ContentDialogResult r;
            try { r = await dialog.ShowAsync(); }
            catch (Exception) { return; }
            if (r == ContentDialogResult.Primary) await DownloadAndInstallAsync(info);
            else await OpenInBrowserAsync(info);
        }

        public static string AbsoluteUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return url;
            if (!url.StartsWith("/")) url = "/" + url;
            if (url.IndexOf("sharecode=", StringComparison.OrdinalIgnoreCase) < 0)
                url = url + (url.IndexOf('?') >= 0 ? "&" : "?") + "sharecode=" + ScApi.ShareCode;
            return ScApi.BaseUrl + url;
        }

        public static async Task OpenInBrowserAsync(Info info)
        {
            try
            {
                string abs = AbsoluteUrl(info == null ? "" : info.url);
                if (abs.Length == 0) return;
                await Windows.System.Launcher.LaunchUriAsync(new Uri(abs));
            }
            catch (Exception) { }
        }

        public static async Task DownloadAndInstallAsync(Info info)
        {
            try
            {
                string url = AbsoluteUrl(info.url);
                var http = new System.Net.Http.HttpClient();
                byte[] bytes = await http.GetByteArrayAsync(new Uri(url));
                StorageFile f = await ApplicationData.Current.LocalFolder.CreateFileAsync(
                    "SChatUpdate.appx", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteBytesAsync(f, bytes);

                var pm = new Windows.Management.Deployment.PackageManager();
                await pm.AddPackageAsync(new Uri(f.Path), null,
                    Windows.Management.Deployment.DeploymentOptions.ForceApplicationShutdown);
            }
            catch (Exception ex)
            {
                try
                {
                    var d = new ContentDialog
                    {
                        Title = "需要手动安装",
                        Content = new TextBlock
                        {
                            Text = "自动安装没有成功：" + ex.Message + "\n\n" +
                                   "可以在浏览器里下载安装包，然后在「文件 → 下载」里点它安装。",
                            TextWrapping = TextWrapping.Wrap
                        },
                        PrimaryButtonText = "好"
                    };
                    await d.ShowAsync();
                }
                catch (Exception) { }
            }
        }
    }
}
