using System;
using System.Collections.Generic;
using System.IO.IsolatedStorage;
using Microsoft.Phone.Tasks;

namespace SChat
{
    /// <summary>
    /// WP8.1 自动更新。
    ///
    /// 与安卓的差别（不可绕过的平台事实）：Silverlight 没有 PackageManager，
    /// .xap 不能在程序里安装，所以只能做到「查版本 → 比对 → 提示 → 打开浏览器下载」，
    /// 最后一步装包必须用户手动点。这比「什么都不提示」有用，但不要声称能自动安装。
    ///
    /// 版本来源：老站 action=version 里的 wp81* 字段（缺省 wp81Code=0 表示这一版没发 WP8.1 包）。
    /// 客户端自报版本用 WMAppManifest 的 Version（4.7.0.0）→ 这里用常量，发版时与清单一起改。
    /// </summary>
    public static class Updater
    {
        /// 本机版本号。与 WMAppManifest.xml 的 Version="4.8.0.0" 保持一致，发版时两处同改。
        public const int LocalCode = 6200;
        public const string LocalName = "Beta 6.2";

        private const string PREF_SKIP = "updater_skip_code";

        public class Info
        {
            public int code;
            public string name = "";
            public string url = "";
            public long size;
            public string sha256 = "";
        }

        /// 查线上版本。失败回调给原因，不抛异常。
        public static void Check(Action<Info> ok, Action<string> fail)
        {
            Api.Action("version", body =>
            {
                try
                {
                    var d = Json.ParseObject(body);
                    var info = new Info
                    {
                        code = Json.Int(d, "wp81Code"),
                        name = Json.Str(d, "wp81Name"),
                        url = Json.Str(d, "wp81Url"),
                        size = Json.Long(d, "wp81Size"),
                        sha256 = Json.Str(d, "wp81Sha256")
                    };
                    if (ok != null) ok(info);
                }
                catch (Exception ex) { if (fail != null) fail(ex.Message); }
            }, fail);
        }

        public static bool IsNewer(Info info)
        {
            return info != null && info.code > LocalCode && !string.IsNullOrEmpty(info.url);
        }

        private static int SkippedCode()
        {
            try
            {
                int v;
                return IsolatedStorageSettings.ApplicationSettings.TryGetValue(PREF_SKIP, out v) ? v : 0;
            }
            catch { return 0; }
        }

        public static void Skip(Info info)
        {
            try
            {
                IsolatedStorageSettings.ApplicationSettings[PREF_SKIP] = info.code;
                IsolatedStorageSettings.ApplicationSettings.Save();
            }
            catch { }
        }

        /// 这次启动要不要提示。用户主动跳过的那一版不再骚扰。
        public static bool ShouldPrompt(Info info)
        {
            return IsNewer(info) && info.code != SkippedCode();
        }

        /// 打开浏览器下载。XAP 无法程序内安装，这是最后一步能做到的事。
        /// 服务端返回的 wp81Url 是相对路径（/dl/SChat.xap），
        /// 直接 new Uri(url, UriKind.Absolute) 会抛 UriFormatException，
        /// 表现就是「点了更新没反应」。这里统一补成绝对地址。
        public static string AbsoluteUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return url;
            if (!url.StartsWith("/")) url = "/" + url;
            return Api.BASE + url;
        }

        public static void OpenDownload(Info info)
        {
            string abs = AbsoluteUrl(info == null ? "" : info.url);
            if (string.IsNullOrEmpty(abs)) return;
            var task = new WebBrowserTask();
            task.Uri = new Uri(abs, UriKind.Absolute);
            task.Show();
        }

        public static string Describe(Info info)
        {
            if (info == null) return "";
            string size = info.size > 0 ? "（" + (info.size / 1024 / 1024) + " MB）" : "";
            return "新版本 " + (info.name == "" ? info.code.ToString() : info.name) + size +
                   "\n下载后需要手动点安装。";
        }
    }
}
