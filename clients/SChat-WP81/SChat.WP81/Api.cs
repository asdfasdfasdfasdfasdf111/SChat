using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace SChat.WP81
{
    /// <summary>
    /// WP8.1 Silverlight 兼容的极简 HTTP 层（不用 HttpClient，避免额外 NuGet）。
    /// 后端和安卓/Windows 版是同一个，换域名只改 Base。
    /// </summary>
    public static class Api
    {
        public const string Base = "https://h-plus.gt.tc/";

        public static Task<string> GetAsync(string path)
        {
            var tcs = new TaskCompletionSource<string>();
            var req = (HttpWebRequest)WebRequest.Create(Base + path);
            req.Method = "GET";
            req.UserAgent = "SChat-WP81/4.7";
            req.BeginGetResponse(ar =>
            {
                try
                {
                    using (var resp = (HttpWebResponse)req.EndGetResponse(ar))
                    using (var sr = new StreamReader(resp.GetResponseStream()))
                        tcs.TrySetResult(sr.ReadToEnd());
                }
                catch (WebException we) { tcs.TrySetResult(ReadErr(we)); }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }, null);
            return tcs.Task;
        }

        public static Task<string> PostJsonAsync(string path, string json)
        {
            var tcs = new TaskCompletionSource<string>();
            var req = (HttpWebRequest)WebRequest.Create(Base + path);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.UserAgent = "SChat-WP81/4.7";
            var bytes = Encoding.UTF8.GetBytes(json);
            req.BeginGetRequestStream(ar1 =>
            {
                try
                {
                    using (var s = req.EndGetRequestStream(ar1)) s.Write(bytes, 0, bytes.Length);
                    req.BeginGetResponse(ar2 =>
                    {
                        try
                        {
                            using (var resp = (HttpWebResponse)req.EndGetResponse(ar2))
                            using (var sr = new StreamReader(resp.GetResponseStream()))
                                tcs.TrySetResult(sr.ReadToEnd());
                        }
                        catch (WebException we) { tcs.TrySetResult(ReadErr(we)); }
                        catch (Exception ex) { tcs.TrySetException(ex); }
                    }, null);
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }, null);
            return tcs.Task;
        }

        private static string ReadErr(WebException we)
        {
            try
            {
                if (we.Response == null) return null;
                using (var sr = new StreamReader(we.Response.GetResponseStream())) return sr.ReadToEnd();
            }
            catch { return null; }
        }

        public static string Escape(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
