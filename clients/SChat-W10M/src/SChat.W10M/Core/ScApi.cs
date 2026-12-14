// SChat W10M — 网关客户端（touch.php 的 action 接口 + /backend/auth.php 的登录）。
//
// 口径照旧 SChatUwp.cs 的 Api（线上跑过 9.x 全系列）和安卓 ChatApi.kt：
//   GET  touch.php?action=xxx&sharecode=XCKN4N4XCB&token=...
//   POST touch.php?action=xxx&sharecode=...（JSON body，写操作）
//   登录 POST /backend/auth.php?action=login  {"login":"…","password":"…"}
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace SChat.W10M
{
    public class LoginResult
    {
        public bool Ok;
        public string Error = "";
        public User User;
        public string Token = "";
    }

    public class SendResult
    {
        public bool Ok;
        public int MsgId;
        public string Error = "";
    }

    public static class ScApi
    {
        public const string Base = "https://schat.app.workbuddy.host";
        public const string ShareCode = "XCKN4N4XCB";

        private static readonly HttpClient Http = CreateHttp();

        private static HttpClient CreateHttp()
        {
            var h = new HttpClient();
            try { h.Timeout = TimeSpan.FromSeconds(15); } catch { }
            return h;
        }

        private static string TouchUrl(string action, string extra = null)
        {
            var sb = new StringBuilder();
            sb.Append(Base).Append("/touch.php?action=").Append(action).Append("&sharecode=").Append(ShareCode);
            if (!string.IsNullOrEmpty(AppState.Token)) sb.Append("&token=").Append(Uri.EscapeDataString(AppState.Token));
            if (!string.IsNullOrEmpty(extra)) sb.Append('&').Append(extra);
            return sb.ToString();
        }

        private static string Shorten(string s)
        {
            if (s == null) return "";
            return s.Length > 300 ? s.Substring(0, 300) : s;
        }

        /// <summary>GET 一个 action，返回原始响应文本；网络失败返回 null。</summary>
        public static async Task<string> Get(string action, string extra = null)
        {
            try
            {
                Diag.Log("HTTP GET " + action + (string.IsNullOrEmpty(extra) ? "" : "&" + extra));
                using (var r = await Http.GetAsync(TouchUrl(action, extra)))
                {
                    string body = await r.Content.ReadAsStringAsync();
                    Diag.Log("RESP " + action + " " + Shorten(body));
                    return body;
                }
            }
            catch (Exception ex)
            {
                Diag.Err("GET " + action + " 失败: " + ex.Message);
                return null;
            }
        }

        /// <summary>POST 一个写 action（JSON body）。返回原始响应文本；网络失败返回 null。</summary>
        public static async Task<string> Post(string action, Dictionary<string, object> body)
        {
            try
            {
                string json = Json.Stringify(body ?? new Dictionary<string, object>());
                Diag.Log("HTTP POST " + action + " " + Shorten(json));
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var r = await Http.PostAsync(TouchUrl(action), content))
                {
                    string text = await r.Content.ReadAsStringAsync();
                    Diag.Log("RESP " + action + " " + Shorten(text));
                    return text;
                }
            }
            catch (Exception ex)
            {
                Diag.Err("POST " + action + " 失败: " + ex.Message);
                return null;
            }
        }

        /// <summary>响应里带 error 就返回它，否则空串。</summary>
        public static string ErrorOf(string body)
        {
            if (string.IsNullOrEmpty(body)) return "网络错误";
            try
            {
                var d = Json.ParseObject(body);
                return Json.Str(d, "error");
            }
            catch { return ""; }
        }

        // ── 登录 ──────────────────────────────────────────────
        public static async Task<LoginResult> Login(string user, string pass)
        {
            var res = new LoginResult();
            try
            {
                string json = Json.Stringify(new Dictionary<string, object>
                {
                    { "login", user },
                    { "password", pass }
                });
                string url = Base + "/backend/auth.php?action=login&sharecode=" + ShareCode;
                Diag.Log("HTTP POST login");
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var r = await Http.PostAsync(url, content))
                {
                    string body = await r.Content.ReadAsStringAsync();
                    Diag.Log("RESP login " + Shorten(body));
                    var d = Json.ParseObject(body);
                    string err = Json.Str(d, "error");
                    if (err != "") { res.Error = err; return res; }
                    res.User = User.FromJson(d.ContainsKey("user") ? d["user"] as Dictionary<string, object> : d);
                    res.Token = Json.Str(d, "token");
                    res.Ok = res.Token != "" && res.User != null;
                    if (!res.Ok) res.Error = "登录响应不完整";
                }
            }
            catch (Exception ex)
            {
                res.Error = FriendlyNetError(ex);
            }
            return res;
        }

        public static string FriendlyNetError(Exception ex)
        {
            string m = ex == null ? "" : (ex.Message ?? "");
            string low = m.ToLowerInvariant();
            if (low.Contains("timeout") || low.Contains("timed out") || low.Contains("超时")) return "网络超时，请检查网络后重试";
            if (low.Contains("name resolution") || low.Contains("dns")) return "无法解析服务器地址，请检查网络";
            if (low.Contains("connect") || low.Contains("network") || low.Contains("unreachable")) return "连不上服务器，请检查网络";
            return "网络错误：" + (m.Length > 80 ? m.Substring(0, 80) : m);
        }

        // ── 读：boot / poll ──────────────────────────────────
        public static async Task<BootData> Boot(long since)
        {
            string body = await Get("boot", "since=" + since);
            if (string.IsNullOrEmpty(body)) return null;
            try
            {
                var d = Json.ParseObject(body);
                if (Json.Str(d, "error") != "") { Diag.Err("boot: " + Json.Str(d, "error")); return null; }
                var b = new BootData();
                b.Me = User.FromJson(d.ContainsKey("me") ? d["me"] as Dictionary<string, object> : null);
                foreach (object o in Json.Arr(d, "chats"))
                {
                    var cd = o as Dictionary<string, object>;
                    if (cd != null) b.Chats.Add(ChatItem.FromJson(cd));
                }
                foreach (object o in Json.Arr(d, "messages"))
                {
                    var md = o as Dictionary<string, object>;
                    if (md != null) b.Messages.Add(Msg.FromJson(md));
                }
                foreach (object o in Json.Arr(d, "requests"))
                {
                    var rd = o as Dictionary<string, object>;
                    if (rd != null) b.Requests.Add(FriendRequest.FromJson(rd));
                }
                foreach (object o in Json.Arr(d, "friends"))
                {
                    var fd = o as Dictionary<string, object>;
                    if (fd != null) b.Friends.Add(Friend.FromJson(fd));
                }
                var remarks = d.ContainsKey("remarks") ? d["remarks"] as Dictionary<string, object> : null;
                if (remarks != null)
                {
                    foreach (var kv in remarks)
                    {
                        int uid;
                        if (int.TryParse(kv.Key, out uid) && uid > 0) b.Remarks[uid] = kv.Value == null ? "" : kv.Value.ToString();
                    }
                }
                foreach (object o in Json.Arr(d, "blocks"))
                {
                    if (o == null) continue;
                    double n;
                    if (double.TryParse(o.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out n) && n > 0)
                        b.Blocks.Add((int)n);
                }
                var rel = d.ContainsKey("release") ? d["release"] as Dictionary<string, object> : null;
                if (rel != null)
                {
                    var u = new UpdateInfo();
                    u.code = Json.Int(rel, "versionCode");
                    u.name = Json.Str(rel, "versionName");
                    u.url = Json.Str(rel, "url");
                    u.size = Json.Long(rel, "size");
                    u.notes = Json.Str(rel, "notes");
                    if (u.code > 0) b.Release = u;
                }
                return b;
            }
            catch (Exception ex)
            {
                Diag.Err("boot parse: " + ex.Message);
                return null;
            }
        }

        public static async Task<PollData> Poll(long since, int conv = 0)
        {
            string extra = "since=" + since + (conv > 0 ? "&conv=" + conv : "");
            string body = await Get("poll", extra);
            if (string.IsNullOrEmpty(body)) return null;
            try
            {
                var d = Json.ParseObject(body);
                if (Json.Str(d, "error") != "") { Diag.Err("poll: " + Json.Str(d, "error")); return null; }
                var p = new PollData();
                foreach (object o in Json.Arr(d, "messages"))
                {
                    var md = o as Dictionary<string, object>;
                    if (md != null) p.Messages.Add(Msg.FromJson(md));
                }
                foreach (object o in Json.Arr(d, "recalled"))
                {
                    if (o == null) continue;
                    double n;
                    if (double.TryParse(o.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out n) && n > 0)
                        p.Recalled.Add((int)n);
                }
                if (d.ContainsKey("chats"))
                {
                    p.Chats = new List<ChatItem>();
                    foreach (object o in Json.Arr(d, "chats"))
                    {
                        var cd = o as Dictionary<string, object>;
                        if (cd != null) p.Chats.Add(ChatItem.FromJson(cd));
                    }
                }
                return p;
            }
            catch (Exception ex)
            {
                Diag.Err("poll parse: " + ex.Message);
                return null;
            }
        }

        // ── 写 ────────────────────────────────────────────────
        public static async Task<SendResult> Send(int convId, string text, int quoteId = 0)
        {
            var r = new SendResult();
            var body = new Dictionary<string, object>
            {
                { "conv_id", convId },
                { "kind", "text" },
                { "text", text },
                { "file_name", "" },
                { "file_size", 0 },
                { "file_hash", "" },
                { "client_id", "w10m-" + DateTime.Now.Ticks },
                { "file_path", "" }
            };
            if (quoteId > 0) body["quote_id"] = quoteId;
            string resp = await Post("send", body);
            if (string.IsNullOrEmpty(resp)) { r.Error = "网络错误"; return r; }
            try
            {
                var d = Json.ParseObject(resp);
                string err = Json.Str(d, "error");
                if (err != "") { r.Error = err; return r; }
                var m = d.ContainsKey("message") ? d["message"] as Dictionary<string, object> : null;
                r.MsgId = m != null ? Json.Int(m, "id") : Json.Int(d, "id");
                r.Ok = r.MsgId > 0;
                if (!r.Ok) r.Error = "发送响应不完整";
            }
            catch (Exception ex) { r.Error = ex.Message; }
            return r;
        }

        public static async Task<bool> SimplePost(string action, Dictionary<string, object> body)
        {
            string resp = await Post(action, body);
            if (string.IsNullOrEmpty(resp)) return false;
            return ErrorOf(resp) == "";
        }

        public static Task<bool> Start(int userId)
        {
            return SimplePost("start", new Dictionary<string, object> { { "user_id", userId } });
        }

        public static Task<bool> Read(int convId)
        {
            return SimplePost("read", new Dictionary<string, object> { { "conv_id", convId } });
        }

        public static Task<bool> Pin(int convId, bool on)
        {
            return SimplePost("pin", new Dictionary<string, object> { { "conv_id", convId }, { "on", on } });
        }

        public static Task<bool> Mute(int convId, bool on)
        {
            return SimplePost("mute", new Dictionary<string, object> { { "conv_id", convId }, { "on", on } });
        }

        public static Task<bool> DeleteChat(int convId)
        {
            return SimplePost("deletechat", new Dictionary<string, object> { { "conv_id", convId } });
        }

        public static Task<bool> Accept(int requestId)
        {
            return SimplePost("accept", new Dictionary<string, object> { { "id", requestId } });
        }

        public static Task<bool> Decline(int requestId)
        {
            return SimplePost("decline", new Dictionary<string, object> { { "id", requestId } });
        }

        // ── 版本 ──────────────────────────────────────────────
        public static async Task<UpdateInfo> Version()
        {
            string body = await Get("version");
            if (string.IsNullOrEmpty(body)) return null;
            try
            {
                var d = Json.ParseObject(body);
                var u = new UpdateInfo();
                u.code = Json.Int(d, "uwpCode");
                u.name = Json.Str(d, "uwpName");
                u.url = Json.Str(d, "uwpUrl");
                u.size = Json.Long(d, "uwpSize");
                u.sha256 = Json.Str(d, "uwpSha256");
                u.notes = Json.Str(d, "uwpNotes");
                return u;
            }
            catch { return null; }
        }
    }
}
