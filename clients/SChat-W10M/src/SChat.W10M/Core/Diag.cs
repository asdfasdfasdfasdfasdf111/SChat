// SChat W10M — 诊断日志。
//
// 和旧 SChatUwp 一样的两条通道：
//   1) 手机本机 LocalFolder\diag.txt（出问题可以「我」页面里看/上传）
//   2) 局域网日志接收端 http://192.168.1.27:8099/log（Mac 上 tools/logrecv/server.py 在听，
//      写进 tools/logrecv/schatlog.txt）——真机调试就靠这条
using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace SChat.W10M
{
    public static class Diag
    {
        /// <summary>总开关。开发期默认开；正式发版前可以关掉（「我」页面里也能切）。</summary>
        public static bool Verbose = true;

        private static readonly object _lock = new object();
        private static readonly StringBuilder _tail = new StringBuilder();
        private static DateTime _lastPush = DateTime.MinValue;
        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        private const string Receiver = "http://192.168.1.27:8099/log";

        public static void Log(string msg)
        {
            if (!Verbose) return;
            Append(msg);
            Push();
        }

        /// <summary>错误：不受 Verbose 影响，必须留证。</summary>
        public static void Err(string msg)
        {
            Append("!! " + msg);
            Push();
        }

        private static void Append(string msg)
        {
            lock (_lock)
            {
                _tail.Append(DateTime.Now.ToString("HH:mm:ss")).Append(' ').Append(msg).Append('\n');
                if (_tail.Length > 8000) _tail.Remove(0, _tail.Length - 8000);
            }
            try
            {
                string path = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "diag.txt");
                System.IO.File.AppendAllText(path, DateTime.Now.ToString("s") + " " + msg + Environment.NewLine);
            }
            catch { }
        }

        private static async void Push()
        {
            try
            {
                string text;
                lock (_lock)
                {
                    if ((DateTime.Now - _lastPush).TotalMilliseconds < 1200) return;
                    _lastPush = DateTime.Now;
                    text = _tail.ToString();
                }
                if (string.IsNullOrEmpty(text)) return;
                await _http.PostAsync(Receiver, new StringContent(text, Encoding.UTF8, "text/plain"));
            }
            catch { }
        }

        public static void Crash(string where, Exception ex)
        {
            Err(where + ": " + (ex == null ? "(null)" : ex.ToString()));
        }
    }
}
