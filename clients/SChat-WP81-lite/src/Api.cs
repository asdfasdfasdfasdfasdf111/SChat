using System;
using System.Collections.Generic;
using System.IO;
using System.IO.IsolatedStorage;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace SChat
{
    // 极简 JSON：与 Android 契约一致的 snake_case 动态解析，不引第三方库。
    public static class Json
    {
        public static Dictionary<string, object> ParseObject(string s)
        {
            int i = 0;
            return (Dictionary<string, object>)ParseValue(s, ref i);
        }

        public static List<object> ParseArray(string s)
        {
            int i = 0;
            return (List<object>)ParseValue(s, ref i);
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseObj(s, ref i);
            if (c == '[') return ParseArr(s, ref i);
            if (c == '"') return ParseStr(s, ref i);
            if (c == 't') { i += 4; return true; }
            if (c == 'f') { i += 5; return false; }
            if (c == 'n') { i += 4; return null; }
            return ParseNum(s, ref i);
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static Dictionary<string, object> ParseObj(string s, ref int i)
        {
            var d = new Dictionary<string, object>();
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return d; }
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                string k = ParseStr(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ':') i++;
                d[k] = ParseValue(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; break; }
                break;
            }
            return d;
        }

        private static List<object> ParseArr(string s, ref int i)
        {
            var l = new List<object>();
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return l; }
            while (i < s.Length)
            {
                l.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; break; }
                break;
            }
            return l;
        }

        private static string ParseStr(string s, ref int i)
        {
            if (i < s.Length && s[i] == '"')
            {
                i++;
                var sb = new StringBuilder();
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        i++;
                        char e = s[i];
                        switch (e)
                        {
                            case 'n': sb.Append('\n'); break;
                            case 't': sb.Append('\t'); break;
                            case 'r': sb.Append('\r'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'u':
                                if (i + 4 < s.Length)
                                {
                                    int code = Convert.ToInt32(s.Substring(i + 1, 4), 16);
                                    sb.Append((char)code);
                                    i += 4;
                                }
                                break;
                            default: sb.Append(e); break;
                        }
                        i++;
                    }
                    else sb.Append(s[i++]);
                }
                i++;
                return sb.ToString();
            }
            int start = i;
            while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']') i++;
            return s.Substring(start, i - start).Trim();
        }

        private static object ParseNum(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            string t = s.Substring(start, i - start);
            double d;
            if (double.TryParse(t, out d)) return d;
            return 0d;
        }

        public static string Esc(string v)
        {
            if (v == null) return "";
            var sb = new StringBuilder();
            foreach (char c in v)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u" + ((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? v.ToString() : "";
        }

        public static int Int(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return 0;
            double dd;
            return double.TryParse(v.ToString(), out dd) ? (int)dd : 0;
        }

        public static long Long(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return 0;
            double dd;
            return double.TryParse(v.ToString(), out dd) ? (long)dd : 0;
        }

        public static bool Bool(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return false;
            if (v is bool) return (bool)v;
            var s = v.ToString();
            return s == "true" || s == "1";
        }

        public static List<object> Arr(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v is List<object> ? (List<object>)v : new List<object>();
        }
    }

    // H+ 论坛自己的 API：PHP + MySQL，前置 slowAES JS 挑战。
    // 这里复刻 Android HPlus.kt 的那条链：AES-128-CBC 解挑战 → __test cookie → 带 &i=1 重发。
    public static class Api
    {
        // 已迁移到 WorkBuddy 新站（老站只保留论坛与一个更新中继）。
        // 网关把 /touch.php 当 /api 处理，/backend/auth.php 是它给老客户端留的兼容口，
        // 所以这里只换域名，路径一律不动。
        public const string BASE = "https://schat.app.workbuddy.host";
        public const string TOUCH = BASE + "/touch.php";
        public const string AUTH = BASE + "/backend/auth.php";

        // 平台强制：不带 sharecode 一律 403（不是网关拦的，是它前面的边缘层）。
        // 所有请求都从这里拼，避免漏加。
        public const string SHARECODE = "XCKN4N4XCB";

        private static string Q(string action)
        {
            return "?action=" + action + "&sharecode=" + SHARECODE;
        }

        /// 诊断日志：写隔离存储 crash.txt，桌面用 ISETool 拉回来看。
        public static void Diag(string msg)
        {
            try
            {
                using (var store = IsolatedStorageFile.GetUserStoreForApplication())
                using (var fs = new IsolatedStorageFileStream("crash.txt", FileMode.Append, store))
                using (var sw = new StreamWriter(fs))
                    sw.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + msg);
            }
            catch { }
        }

        private static readonly Dictionary<string, string> _cookies = new Dictionary<string, string>();
        private static readonly object _lock = new object();
        private const string PREF_COOKIE = "schat_cookies";

        /// 会话 token：登录接口在 JSON 里直接给（服务端也认 cookie，但 Silverlight 下
        /// cookie 不可靠），每个请求带 X-SChat-Token 头最稳。curl 实测两种都通。
        public static string SessionToken = "";
        private const string PREF_TOKEN = "schat_token";

        public static void SaveToken()
        {
            try
            {
                IsolatedStorageSettings.ApplicationSettings[PREF_TOKEN] = SessionToken;
                IsolatedStorageSettings.ApplicationSettings.Save();
            }
            catch { }
        }

        private static void LoadToken()
        {
            try
            {
                string t;
                if (IsolatedStorageSettings.ApplicationSettings.TryGetValue(PREF_TOKEN, out t)) SessionToken = t ?? "";
            }
            catch { }
        }

        public static HUser Me;

        /// 备注映射 uid → 备注名（安卓 ChatApi.remarks() → action=remarks）
        public static readonly Dictionary<int, string> Remarks = new Dictionary<int, string>();

        public static void LoadRemarks()
        {
            Action("remarks", body =>
            {
                try
                {
                    var d = Json.ParseObject(body);
                    object raw;
                    if (!d.TryGetValue("remarks", out raw)) return;
                    var obj = raw as Dictionary<string, object>;
                    if (obj == null) return;
                    lock (Remarks)
                    {
                        Remarks.Clear();
                        foreach (var kv in obj)
                        {
                            int uid;
                            if (int.TryParse(kv.Key, out uid) && kv.Value != null)
                                Remarks[uid] = Convert.ToString(kv.Value);
                        }
                    }
                }
                catch { }
            }, null);
        }

        // ---------- cookie ----------
        /// 存单个 cookie（服务端一次会下发多个，必须逐个存，不能只取第一个）
        private static void StorePair(string name, string value)
        {
            if (string.IsNullOrEmpty(name)) return;
            lock (_lock) { _cookies[name] = value ?? ""; }
        }

        /// 兜底：解析 Set-Cookie 头（可能被逗号合并成多个）
        private static void StoreCookieHeader(string header)
        {
            if (string.IsNullOrEmpty(header)) return;
            foreach (var part in header.Split(','))
            {
                var pair = part.Split(';')[0].Trim();
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                StorePair(pair.Substring(0, eq).Trim(), pair.Substring(eq + 1).Trim());
            }
        }

        private static string CookieHeader()
        {
            lock (_lock)
            {
                var sb = new StringBuilder();
                foreach (var kv in _cookies) { if (sb.Length > 0) sb.Append("; "); sb.Append(kv.Key).Append('=').Append(kv.Value); }
                return sb.ToString();
            }
        }

        public static void PersistCookies()
        {
            try
            {
                var sb = new StringBuilder();
                lock (_lock) foreach (var kv in _cookies) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
                IsolatedStorageSettings.ApplicationSettings[PREF_COOKIE] = sb.ToString();
                IsolatedStorageSettings.ApplicationSettings.Save();
            }
            catch { }
        }

        public static bool RestoreCookies()
        {
            LoadToken();
            Diag("restore token len=" + (SessionToken == null ? 0 : SessionToken.Length));
            if (!string.IsNullOrEmpty(SessionToken)) return true;
            try
            {
                string raw;
                if (!IsolatedStorageSettings.ApplicationSettings.TryGetValue(PREF_COOKIE, out raw) || string.IsNullOrEmpty(raw)) return false;
                lock (_lock)
                {
                    _cookies.Clear();
                    foreach (var line in raw.Split('\n'))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) _cookies[line.Substring(0, i)] = line.Substring(i + 1);
                    }
                    return _cookies.Count > 0;
                }
            }
            catch { return false; }
        }

        public static void ClearCookies()
        {
            lock (_lock) { _cookies.Clear(); }
            try
            {
                IsolatedStorageSettings.ApplicationSettings.Remove(PREF_COOKIE);
                IsolatedStorageSettings.ApplicationSettings.Save();
            }
            catch { }
        }

        // ---------- slowAES 挑战 ----------
        private static string Grab(string html, string marker)
        {
            int p = html.IndexOf(marker, StringComparison.Ordinal);
            if (p < 0) return null;
            p = html.IndexOf('"', p);
            if (p < 0) return null;
            int q = html.IndexOf('"', p + 1);
            return q < 0 ? null : html.Substring(p + 1, q - p - 1);
        }

        private static byte[] Hex(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++)
                b[i] = (byte)((Convert.ToInt32(s[i * 2].ToString(), 16) << 4) + Convert.ToInt32(s[i * 2 + 1].ToString(), 16));
            return b;
        }

        // slowAES.decrypt(c,2,a,b) = AES-128-CBC / NoPadding。
        // 用自带的纯 C# AES（Aes128.cs，已用 FIPS-197 与线上真实挑战向量双验证）：
        // WP8.1 的 AesManaged 没有 Padding/Mode 属性，框架强制 PKCS7 去填充，
        // 随机明文几乎必然抛异常 → 挑战永远解不开。所以不走框架 crypto。
        private static bool SolveChallenge(string html)
        {
            try
            {
                string a = Grab(html, "var a=toNumbers");
                string b = Grab(html, "b=toNumbers");
                string c = Grab(html, "c=toNumbers");
                if (a == null || b == null || c == null) return false;
                var plain = Aes128.DecryptCbc(Hex(a), Hex(b), Hex(c));
                var sb = new StringBuilder();
                foreach (var x in plain) sb.Append(x.ToString("x2"));
                lock (_lock) { _cookies["__test"] = sb.ToString(); }
                return true;
            }
            catch { return false; }
        }

        // ---------- 底层 HTTP ----------
        private static void Http(string method, string url, string json, Action<string> ok, Action<string> fail)
        {
            int attempt = 0;
            string retryUrl = url;
            Action loop = null;
            loop = () =>
            {
                attempt++;
                try
                {
                    Diag("HTTP " + method + " " + retryUrl);
                    var req = (HttpWebRequest)WebRequest.Create(retryUrl);
                    req.Method = method;
                    req.Accept = "application/json";
                    req.UserAgent = "SChat/1.0 (WP81)";
                    req.Headers["X-Client"] = "schat";
                    if (!string.IsNullOrEmpty(SessionToken)) req.Headers["X-SChat-Token"] = SessionToken;

                    // 会话 cookie 走 CookieContainer：Silverlight 下手写 Cookie 头会被忽略，
                    // 而且服务端登录时一次下发 __wb_rsc + schat_token 两个，必须都带上。
                    var jar = new CookieContainer();
                    var reqUri = new Uri(retryUrl);
                    lock (_lock)
                    {
                        foreach (var kv in _cookies)
                        {
                            try { jar.Add(reqUri, new Cookie(kv.Key, kv.Value, "/", reqUri.Host)); }
                            catch { }
                        }
                    }
                    req.CookieContainer = jar;

                    Action send = () =>
                    {
                        req.BeginGetResponse(ar =>
                        {
                            string body = "";
                            try
                            {
                                using (var resp = (HttpWebResponse)req.EndGetResponse(ar))
                                {
                                    try
                                    {
                                        foreach (Cookie c in resp.Cookies) StorePair(c.Name, c.Value);
                                    }
                                    catch { }
                                    StoreCookieHeader(resp.Headers["Set-Cookie"]);
                                    using (var sr = new StreamReader(resp.GetResponseStream())) body = sr.ReadToEnd();
                                }
                            }
                            catch (WebException we)
                            {
                                var resp = we.Response as HttpWebResponse;
                                if (resp != null)
                                {
                                    try { using (var sr = new StreamReader(resp.GetResponseStream())) body = sr.ReadToEnd(); } catch { }
                                }
                            }
                            catch (Exception ex) { Diag("HTTP EX " + ex.GetType().Name + ": " + ex.Message); if (fail != null) fail(ex.Message); return; }

                            Diag("RESP " + (body.Length > 300 ? body.Substring(0, 300) : body));

                            if (body.Contains("slowAES.decrypt") && attempt < 3 && SolveChallenge(body))
                            {
                                retryUrl = retryUrl.Contains("i=1") ? retryUrl : retryUrl + (retryUrl.Contains("?") ? "&" : "?") + "i=1";
                                loop();
                                return;
                            }
                            if (ok != null) ok(body);
                        }, null);
                    };

                    if (json != null)
                    {
                        req.ContentType = "application/json";
                        var bytes = Encoding.UTF8.GetBytes(json);
                        req.BeginGetRequestStream(ar =>
                        {
                            try { using (var st = req.EndGetRequestStream(ar)) st.Write(bytes, 0, bytes.Length); }
                            catch (Exception ex) { if (fail != null) fail(ex.Message); return; }
                            send();
                        }, null);
                    }
                    else send();
                }
                catch (Exception ex) { Diag("HTTP THROW " + ex.GetType().Name + ": " + ex.Message); if (fail != null) fail(ex.Message); }
            };
            loop();
        }

        // ---------- 业务封装 ----------
        public static void Action(string name, Action<string> ok, Action<string> fail)
        {
            Http("GET", TOUCH + Q(name), null, ok, fail);
        }

        /// 撤回列表（安卓 ChatApi.recalls → action=recalls&conv=N → {recalled:[ids]}）
        public static void Recalls(int convId, Action<List<long>> ok, Action<string> fail)
        {
            if (convId <= 0) { if (ok != null) ok(new List<long>()); return; }
            Action("recalls&conv=" + convId, body =>
            {
                var ids = new List<long>();
                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "recalled"))
                    {
                        long v;
                        if (long.TryParse(Convert.ToString(o), out v)) ids.Add(v);
                    }
                }
                catch { }
                if (ok != null) ok(ids);
            }, fail);
        }

        /// 增量同步（安卓 ChatApi.sync → action=sync&since=N[&before=M]）
        public static void Sync(long since, Action<List<Msg>> ok, Action<string> fail)
        {
            Action("sync&since=" + since, body =>
            {
                var list = new List<Msg>();
                try
                {
                    var d = Json.ParseObject(body);
                    var arr = Json.Arr(d, "messages");
                    if (arr.Count == 0) arr = Json.Arr(d, "msgs");
                    foreach (var o in arr) { var m = o as Dictionary<string, object>; if (m != null) list.Add(Msg.FromJson(m)); }
                }
                catch { }
                if (ok != null) ok(list);
            }, fail);
        }

        /// 上传附件（对应安卓 ChatApi.upload）：
        /// multipart/form-data POST 到 /backend/api.php?r=upload-attachment
        /// 返回 JSON {path|file_path, size}，失败返回 null。
        public static void UploadAttachment(byte[] data, string fileName, Action<string, long> ok, Action<string> fail)
        {
            string boundary = "----SChat" + DateTime.UtcNow.Ticks;
            string safe = string.IsNullOrEmpty(fileName) ? "file" : fileName.Replace("\"", "").Replace("/", "_");
            string head = "--" + boundary + "\r\n"
                + "Content-Disposition: form-data; name=\"file\"; filename=\"" + safe + "\"\r\n"
                + "Content-Type: application/octet-stream\r\n\r\n";
            string tail = "\r\n--" + boundary + "--\r\n";
            byte[] hb = Encoding.UTF8.GetBytes(head);
            byte[] tb = Encoding.UTF8.GetBytes(tail);
            byte[] body = new byte[hb.Length + data.Length + tb.Length];
            Buffer.BlockCopy(hb, 0, body, 0, hb.Length);
            Buffer.BlockCopy(data, 0, body, hb.Length, data.Length);
            Buffer.BlockCopy(tb, 0, body, hb.Length + data.Length, tb.Length);

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    // 和 Action/AuthPost 一样必须带 sharecode：不带的话边缘层直接 403，
                // 而 403 返回的是 HTML，解析不出 path，上传会静默失败。
                var req = (HttpWebRequest)WebRequest.Create(BASE + "/backend/api.php?r=upload-attachment&sharecode=" + SHARECODE);
                    req.Method = "POST";
                    req.ContentType = "multipart/form-data; boundary=" + boundary;
                    req.UserAgent = "SChat/1.0 (WP8.1)";
                    req.Headers["X-Client"] = "schat";
                    if (!string.IsNullOrEmpty(SessionToken)) req.Headers["X-SChat-Token"] = SessionToken;
                    req.ContentLength = body.Length;
                    string ck = CookieHeader();
                    if (!string.IsNullOrEmpty(ck)) req.Headers["Cookie"] = ck;

                    // WP8.1 Silverlight 只有 Begin/End 异步 API，没有同步 GetRequestStream/GetResponse
                    req.BeginGetRequestStream(ar1 =>
                    {
                        try { using (var st = req.EndGetRequestStream(ar1)) st.Write(body, 0, body.Length); }
                        catch (Exception ex) { if (fail != null) fail(ex.Message); return; }

                        req.BeginGetResponse(ar2 =>
                        {
                            try
                            {
                                using (var resp = (HttpWebResponse)req.EndGetResponse(ar2))
                                using (var sr = new StreamReader(resp.GetResponseStream()))
                                {
                                    string text = sr.ReadToEnd();
                                    try { foreach (Cookie c in resp.Cookies) StorePair(c.Name, c.Value); } catch { }
                                    foreach (string h in resp.Headers.AllKeys)
                                        if (h.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)) StoreCookieHeader(resp.Headers[h]);
                                    string path = null; long size = 0;
                                    try
                                    {
                                        var d = Json.ParseObject(text);
                                        if (Json.Str(d, "error") == "")
                                        {
                                            path = Json.Str(d, "path");
                                            if (path == "") path = Json.Str(d, "file_path");
                                            size = Json.Long(d, "size");
                                        }
                                    }
                                    catch { }
                                    if (ok != null) ok(path, size);
                                }
                            }
                            catch (Exception ex) { if (fail != null) fail(ex.Message); }
                        }, null);
                    }, null);
                }
                catch (Exception ex) { if (fail != null) fail(ex.Message); }
            });
        }

        /// 发媒体消息（对应安卓 ChatApi.send 的 photo/file 分支）
        public static void SendMedia(int convId, string kind, string filePath, string fileName, long fileSize, Action<string> ok, Action<string> fail)
        {
            ActionPost("send", new Dictionary<string, object>
            {
                { "conv_id", convId },
                { "kind", kind },
                { "text", "" },
                { "file_path", filePath },
                { "file_name", fileName },
                { "file_size", fileSize },
                { "client_id", Guid.NewGuid().ToString() }
            }, ok, fail);
        }

        public static void ActionPost(string name, Dictionary<string, object> fields, Action<string> ok, Action<string> fail)
        {
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var kv in fields)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(kv.Key).Append("\":");
                if (kv.Value == null) sb.Append("null");
                else if (kv.Value is bool) sb.Append((bool)kv.Value ? "true" : "false");
                else if (kv.Value is int || kv.Value is long || kv.Value is double) sb.Append(kv.Value);
                else sb.Append('"').Append(Json.Esc(kv.Value.ToString())).Append('"');
            }
            sb.Append('}');
            Http("POST", TOUCH + Q(name), sb.ToString(), ok, fail);
        }

        public static void AuthPost(string name, Dictionary<string, object> fields, Action<string> ok, Action<string> fail)
        {
            var sb = new StringBuilder("{");
            bool first = true;
            foreach (var kv in fields)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(kv.Key).Append("\":");
                if (kv.Value == null) sb.Append("null");
                else if (kv.Value is bool) sb.Append((bool)kv.Value ? "true" : "false");
                else if (kv.Value is int || kv.Value is long || kv.Value is double) sb.Append(kv.Value);
                else sb.Append('"').Append(Json.Esc(kv.Value.ToString())).Append('"');
            }
            sb.Append('}');
            Http("POST", AUTH + Q(name), sb.ToString(), ok, fail);
        }

        // 登出：清空内存与本地持久化的 cookie，并丢掉当前用户
        public static void Logout()
        {
            try
            {
                lock (_lock) { _cookies.Clear(); }
                if (IsolatedStorageSettings.ApplicationSettings.Contains(PREF_COOKIE))
                    IsolatedStorageSettings.ApplicationSettings.Remove(PREF_COOKIE);
                IsolatedStorageSettings.ApplicationSettings.Save();
            }
            catch { }
            Me = null;
            SessionToken = "";
            try { IsolatedStorageSettings.ApplicationSettings.Remove(PREF_TOKEN); IsolatedStorageSettings.ApplicationSettings.Save(); } catch { }
        }

        // 登录：走 auth.php，session cookie 制
        public static void Login(string user, string pass, Action<HUser> ok, Action<string> fail)
        {
            AuthPost("login", new Dictionary<string, object> { { "login", user }, { "password", pass } }, body =>
            {
                try
                {
                    var d = Json.ParseObject(body);
                    if (Json.Str(d, "error") != "") { if (fail != null) fail(Json.Str(d, "error")); return; }
                    var u = UserFrom(d);
                    var tk = Json.Str(d, "token");
                    if (!string.IsNullOrEmpty(tk)) { SessionToken = tk; SaveToken(); Diag("token saved " + tk.Substring(0, Math.Min(8, tk.Length))); }
                    if (u != null) { Me = u; PersistCookies(); if (ok != null) ok(u); }
                    else if (fail != null) fail("返回里没人");
                }
                catch (Exception ex) { if (fail != null) fail(ex.Message); }
            }, fail);
        }

        private static HUser UserFrom(Dictionary<string, object> d)
        {
            object uo;
            Dictionary<string, object> u = null;
            if (d.TryGetValue("user", out uo) && uo is Dictionary<string, object>) u = (Dictionary<string, object>)uo;
            else if (d.ContainsKey("id")) u = d;
            if (u == null) return null;
            return new HUser
            {
                id = Json.Int(u, "id"),
                username = Json.Str(u, "username"),
                avatar = Json.Str(u, "avatar"),
                bio = Json.Str(u, "bio")
            };
        }

        public static void Boot(long since, Action<Dictionary<string, object>> ok, Action<string> fail)
        {
            Action("boot&since=" + since, body =>
            {
                try { var d = Json.ParseObject(body); if (ok != null) ok(d); }
                catch (Exception ex) { if (fail != null) fail(ex.Message); }
            }, fail);
        }
    }

    public class HUser
    {
        public int id;
        public string username = "";
        public string avatar = "";
        public string bio = "";
    }

}
