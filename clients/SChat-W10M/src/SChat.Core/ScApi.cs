// SChat.Core — SChat 网关 HTTP 客户端（touch.php?action=… 与 /backend/auth.php）。
//
// 这是「壳」里换掉的那一层：原来 DeltaChat.Core 用 IMAP/SMTP，现在换成 SChat 的 HTTP 接口，
// 对上层（Views / ViewModels）仍然暴露 DcContext 那一套。
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace SChat.Core
{
    public sealed class ScUser
    {
        public int Id;
        public string Username = "";
        public string Avatar = "";
        public string Relation = "";   // find 才有：friend / requested / incoming / ""
    }

    public sealed class ScFriendReq
    {
        public int Id;
        public int FromId;
        public string Username = "";
        public string Avatar = "";
        public string Note = "";
    }

    public sealed class ScChatInfo
    {
        public int Id;
        public string Kind = "direct";
        public string Title = "";
        public int PeerId;
        public string PeerName = "";
        public string PeerAvatar = "";
        public int Unread;
        public bool Pinned;
        public bool Muted;
        public string LastAt = "";
        public string LastText = "";
        public readonly List<int> MemberIds = new List<int>();
        public readonly List<string> MemberNames = new List<string>();
    }

    public sealed class ScMsgInfo
    {
        public int Id;
        public int ConvId;
        public int FromId;
        public string FromName = "";
        public string Kind = "text";
        public string Text = "";
        public string FileName = "";
        public string FilePath = "";
        public long FileSize;
        public string CreatedAt = "";
        public int QuoteId;
        public string QuoteText = "";
        public string QuoteWho = "";
    }

    public sealed class ScLoginResult
    {
        public bool Ok;
        public string Error = "";
        public ScUser User;
    }

    public sealed class ScRegResult
    {
        public bool Ok;
        public string Error = "";
        public string Message = "";
        public string Token = "";
        public ScUser User;
    }

    public sealed class ScSendResult
    {
        public bool Ok;
        public int MsgId;
        public string Error = "";
    }

    public sealed class ScBootResult
    {
        public ScUser Me;
        public readonly List<ScChatInfo> Chats = new List<ScChatInfo>();
        public readonly List<ScMsgInfo> Messages = new List<ScMsgInfo>();
        public readonly List<ScUser> Friends = new List<ScUser>();
        public readonly Dictionary<int, string> Remarks = new Dictionary<int, string>();
        public readonly List<int> Blocks = new List<int>();
        public string ChatsError = "";
        public string MessagesError = "";
        public string ExtraError = "";
    }

    public sealed class ScHotItem
    {
        public int Id;
        public string Title = "";
        public string Subtitle = "";
        public int Heat;
    }

    public sealed class ScPostComment
    {
        public int Id;
        public string Text = "";
        public string Username = "";
        public string CreatedAt = "";
    }

    public sealed class ScPostItem
    {
        public int Id;
        public int UserId;
        public string Author = "";
        public string Text = "";
        public string Image = "";
        public string CreatedAt = "";
        public int Likes;
        public int Comments;
        public bool Liked;
    }

    public sealed class ScUploadResult
    {
        public bool Ok;
        public string Path = "";
        public long Size;
        public string Error = "";
    }

    public sealed class ScVersionInfo
    {
        public int Code;
        public string Name = "";
        public string Url = "";
        public long Size;
        public string Sha256 = "";
        public string Notes = "";
    }

    public sealed class ScPollResult
    {
        public readonly List<ScMsgInfo> Messages = new List<ScMsgInfo>();
        public readonly List<int> Recalled = new List<int>();
        public List<ScChatInfo> Chats;
        public string Error = "";
    }

    public static class ScApi
    {
        public const string BaseUrl = "https://schat.app.workbuddy.host";
        public const string ShareCode = "XCKN4N4XCB";

        /// <summary>当前登录 token（成功登录后由 DcContext 设置）。</summary>
        public static string Token = "";

        /// <summary>日志钩子（DcContext 里接到本地 diag.txt / 局域网日志）。</summary>
        public static Action<string> Log;

        private static readonly HttpClient Http = CreateHttp();

        // 上传单独走一个长超时的客户端：手机上一张 3~5MB 的图 15 秒根本传不完，
        // 之前就是被那个 15s 的 Timeout 掐掉 → 界面上就是「上传失败」。
        private static readonly HttpClient UploadHttp = CreateUploadHttp();

        private static HttpClient CreateUploadHttp()
        {
            var h = new HttpClient();
            try { h.Timeout = TimeSpan.FromMinutes(3); } catch { }
            return h;
        }

        private static HttpClient CreateHttp()
        {
            var h = new HttpClient();
            try { h.Timeout = TimeSpan.FromSeconds(15); } catch { }
            return h;
        }

        private static void Note(string s) { var l = Log; if (l != null) l(s); }

        private static string Shorten(string s)
        {
            if (s == null) return "";
            return s.Length > 300 ? s.Substring(0, 300) : s;
        }

        private static string TouchUrl(string action, string extra = null)
        {
            var sb = new StringBuilder();
            sb.Append(BaseUrl).Append("/touch.php?action=").Append(action).Append("&sharecode=").Append(ShareCode);
            if (!string.IsNullOrEmpty(Token)) sb.Append("&token=").Append(Uri.EscapeDataString(Token));
            if (!string.IsNullOrEmpty(extra)) sb.Append('&').Append(extra);
            return sb.ToString();
        }

        /// <summary>GET 一个 action，返回原始响应；网络失败返回 null。</summary>
        public static async Task<string> GetRaw(string action, string extra = null)
        {
            try
            {
                Note("HTTP GET " + action + (string.IsNullOrEmpty(extra) ? "" : "&" + extra));
                using (var r = await Http.GetAsync(TouchUrl(action, extra)).ConfigureAwait(false))
                {
                    string body = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Note("RESP " + action + " " + Shorten(body));
                    return body;
                }
            }
            catch (Exception ex)
            {
                Note("GET " + action + " failed: " + ex.Message);
                return null;
            }
        }

        /// <summary>POST 一个写 action（JSON body），返回原始响应；网络失败返回 null。</summary>
        public static async Task<string> PostRaw(string action, Dictionary<string, object> body)
        {
            try
            {
                string json = Json.Stringify(body ?? new Dictionary<string, object>());
                Note("HTTP POST " + action + " " + Shorten(json));
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var r = await Http.PostAsync(TouchUrl(action), content).ConfigureAwait(false))
                {
                    string text = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Note("RESP " + action + " " + Shorten(text));
                    return text;
                }
            }
            catch (Exception ex)
            {
                Note("POST " + action + " failed: " + ex.Message);
                return null;
            }
        }

        private static string ErrorOf(string body)
        {
            if (string.IsNullOrEmpty(body)) return "";
            try
            {
                var d = Json.ParseObject(body);
                return Json.Str(d, "error");
            }
            catch { return ""; }
        }

        // ── 登录 ─────────────────────────────────────────────
        public static async Task<ScLoginResult> LoginAsync(string username, string password)
        {
            var res = new ScLoginResult();
            try
            {
                string json = Json.Stringify(new Dictionary<string, object>
                {
                    { "login", username },
                    { "password", password }
                });
                string url = BaseUrl + "/backend/auth.php?action=login&sharecode=" + ShareCode;
                Note("HTTP POST auth login " + username);
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var r = await Http.PostAsync(url, content).ConfigureAwait(false))
                {
                    string body = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Note("RESP login " + Shorten(body));
                    var d = Json.ParseObject(body);
                    string err = Json.Str(d, "error");
                    if (err != "") { res.Error = err; return res; }
                    Token = Json.Str(d, "token");
                    var u = d.ContainsKey("user") ? d["user"] as Dictionary<string, object> : d;
                    res.User = UserFrom(u);
                    res.Ok = Token != "" && res.User != null;
                    if (!res.Ok) res.Error = "登录响应不完整";
                }
            }
            catch (Exception ex)
            {
                res.Error = ex.Message;
            }
            return res;
        }

        /// <summary>发注册验证码：POST /backend/auth.php?action=sendcode {email} → {message, dev_code}</summary>
        public static async Task<ScRegResult> SendCodeAsync(string email)
        {
            var res = new ScRegResult();
            try
            {
                string url = BaseUrl + "/backend/auth.php?action=sendcode&sharecode=" + ShareCode;
                var content = new StringContent(
                    Json.Stringify(new Dictionary<string, object> { { "email", email ?? "" } }),
                    Encoding.UTF8, "application/json");
                using (var r = await Http.PostAsync(url, content).ConfigureAwait(false))
                {
                    string body = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Note("RESP sendcode " + Shorten(body));
                    var d = Json.ParseObject(body);
                    string err = Json.Str(d, "error");
                    if (err != "") { res.Error = err; return res; }
                    res.Ok = true;
                    res.Message = Json.Str(d, "message");
                    res.Token = Json.Str(d, "dev_code");   // 开发服务器才回验证码；正式环境是空串
                }
            }
            catch (Exception ex) { res.Error = ex.Message; }
            return res;
        }

        /// <summary>注册并登录：POST /backend/auth.php?action=register {username,email,password,code}</summary>
        public static async Task<ScRegResult> RegisterAsync(string username, string email, string password, string code)
        {
            var res = new ScRegResult();
            try
            {
                string url = BaseUrl + "/backend/auth.php?action=register&sharecode=" + ShareCode;
                var content = new StringContent(Json.Stringify(new Dictionary<string, object>
                {
                    { "username", username ?? "" }, { "email", email ?? "" },
                    { "password", password ?? "" }, { "code", code ?? "" }
                }), Encoding.UTF8, "application/json");
                using (var r = await Http.PostAsync(url, content).ConfigureAwait(false))
                {
                    string body = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Note("RESP register " + Shorten(body));
                    var d = Json.ParseObject(body);
                    string err = Json.Str(d, "error");
                    if (err != "") { res.Error = err; return res; }
                    res.Token = Json.Str(d, "token");
                    var u = d.ContainsKey("user") ? d["user"] as Dictionary<string, object> : d;
                    res.User = UserFrom(u);
                    res.Ok = res.Token != "" && res.User != null;
                    if (!res.Ok) res.Error = "注册响应不完整";
                }
            }
            catch (Exception ex) { res.Error = ex.Message; }
            return res;
        }

        private static ScUser UserFrom(Dictionary<string, object> d)
        {
            if (d == null) return null;
            var u = new ScUser();
            u.Id = Json.Int(d, "id");
            u.Username = Json.Str(d, "username");
            u.Avatar = Json.Str(d, "avatar");
            return u.Id > 0 ? u : null;
        }

        private static ScMsgInfo MsgFrom(Dictionary<string, object> d)
        {
            var m = new ScMsgInfo();
            m.Id = Json.Int(d, "id");
            if (m.Id == 0) m.Id = Json.Int(d, "msg_id");
            m.ConvId = Json.Int(d, "conv_id");
            m.FromId = Json.Int(d, "user_id");
            if (m.FromId == 0) m.FromId = Json.Int(d, "from_id");
            m.FromName = Json.Str(d, "username");
            if (m.FromName == "") m.FromName = Json.Str(d, "from_name");
            m.Kind = Json.Str(d, "kind");
            if (m.Kind == "") m.Kind = "text";
            m.Text = Json.Str(d, "text");
            m.FileName = Json.Str(d, "file_name");
            m.FilePath = Json.Str(d, "file_path");
            m.FileSize = Json.Long(d, "file_size");
            m.CreatedAt = Json.Str(d, "created_at");
            m.QuoteId = Json.Int(d, "quote_id");
            m.QuoteText = Json.Str(d, "quote_text");
            m.QuoteWho = Json.Str(d, "quote_who");
            return m;
        }

        private static ScChatInfo ChatFrom(Dictionary<string, object> d)
        {
            var c = new ScChatInfo();
            c.Id = Json.Int(d, "id");
            c.Kind = Json.Str(d, "kind");
            if (c.Kind == "") c.Kind = "direct";
            c.Title = Json.Str(d, "title");
            c.PeerId = Json.Int(d, "peer_id");
            c.PeerName = Json.Str(d, "peer_name");
            c.PeerAvatar = Json.Str(d, "peer_avatar");
            if (c.PeerAvatar == "") c.PeerAvatar = Json.Str(d, "avatar");
            c.Unread = Json.Int(d, "unread");
            c.Pinned = Json.Bool(d, "pinned") || Json.Bool(d, "is_pinned");
            c.Muted = Json.Bool(d, "mute_all") || Json.Bool(d, "muted");
            c.LastAt = Json.Str(d, "last_at");
            c.LastText = Json.Str(d, "last_text");
            foreach (object o in Json.Arr(d, "members"))
            {
                var md = o as Dictionary<string, object>;
                if (md == null) continue;
                int id = Json.Int(md, "id");
                if (id > 0) { c.MemberIds.Add(id); c.MemberNames.Add(Json.Str(md, "username")); }
            }
            return c;
        }

        // ── 读 ───────────────────────────────────────────────
        public static async Task<ScBootResult> BootAsync(long since)
        {
            string body = await GetRaw("boot", "since=" + since).ConfigureAwait(false);
            if (string.IsNullOrEmpty(body)) return null;
            try
            {
                var d = Json.ParseObject(body);
                if (Json.Str(d, "error") != "") { Note("boot error: " + Json.Str(d, "error")); return null; }
                var b = new ScBootResult();
                b.ChatsError = Json.Str(d, "chats_error");
                b.MessagesError = Json.Str(d, "messages_error");
                b.ExtraError = Json.Str(d, "extra_error");
                if (b.MessagesError != "") Note("boot messages_error: " + b.MessagesError);
                b.Me = UserFrom(d.ContainsKey("me") ? d["me"] as Dictionary<string, object> : null);
                foreach (object o in Json.Arr(d, "chats"))
                {
                    var cd = o as Dictionary<string, object>;
                    if (cd != null) b.Chats.Add(ChatFrom(cd));
                }
                foreach (object o in Json.Arr(d, "messages"))
                {
                    var md = o as Dictionary<string, object>;
                    if (md != null) b.Messages.Add(MsgFrom(md));
                }
                foreach (object o in Json.Arr(d, "friends"))
                {
                    var fd = o as Dictionary<string, object>;
                    if (fd != null) { var u = UserFrom(fd); if (u != null) b.Friends.Add(u); }
                }
                var remarks = d.ContainsKey("remarks") ? d["remarks"] as Dictionary<string, object> : null;
                if (remarks != null)
                {
                    foreach (var kv in remarks)
                    {
                        int uid;
                        if (int.TryParse(kv.Key, out uid) && uid > 0)
                            b.Remarks[uid] = kv.Value == null ? "" : kv.Value.ToString();
                    }
                }
                foreach (object o in Json.Arr(d, "blocks"))
                {
                    if (o == null) continue;
                    double n;
                    if (double.TryParse(o.ToString(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out n) && n > 0)
                        b.Blocks.Add((int)n);
                }
                return b;
            }
            catch (Exception ex)
            {
                Note("boot parse: " + ex.Message);
                return null;
            }
        }

        public static async Task<ScPollResult> PollAsync(long since)
        {
            string body = await GetRaw("poll", "since=" + since).ConfigureAwait(false);
            if (string.IsNullOrEmpty(body)) return null;
            var p = new ScPollResult();
            try
            {
                var d = Json.ParseObject(body);
                string err = Json.Str(d, "error");
                if (err != "") { p.Error = err; Note("poll error: " + err); return p; }
                foreach (object o in Json.Arr(d, "messages"))
                {
                    var md = o as Dictionary<string, object>;
                    if (md != null) p.Messages.Add(MsgFrom(md));
                }
                foreach (object o in Json.Arr(d, "recalled"))
                {
                    if (o == null) continue;
                    double n;
                    if (double.TryParse(o.ToString(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out n) && n > 0)
                        p.Recalled.Add((int)n);
                }
                if (d.ContainsKey("chats"))
                {
                    p.Chats = new List<ScChatInfo>();
                    foreach (object o in Json.Arr(d, "chats"))
                    {
                        var cd = o as Dictionary<string, object>;
                        if (cd != null) p.Chats.Add(ChatFrom(cd));
                    }
                }
                return p;
            }
            catch (Exception ex)
            {
                Note("poll parse: " + ex.Message);
                return null;
            }
        }

        public static async Task<List<ScChatInfo>> ChatsAsync()
        {
            string body = await GetRaw("chats").ConfigureAwait(false);
            if (string.IsNullOrEmpty(body)) return null;
            try
            {
                var d = Json.ParseObject(body);
                if (Json.Str(d, "error") != "") return null;
                var list = new List<ScChatInfo>();
                foreach (object o in Json.Arr(d, "chats"))
                {
                    var cd = o as Dictionary<string, object>;
                    if (cd != null) list.Add(ChatFrom(cd));
                }
                return list;
            }
            catch { return null; }
        }

        // ── 写 ───────────────────────────────────────────────
        public static async Task<ScSendResult> SendAsync(int convId, string kind, string text, string filePath, string fileName, long fileSize, int quoteId)
        {
            var r = new ScSendResult();
            var body = new Dictionary<string, object>
            {
                { "conv_id", convId },
                { "kind", kind },
                { "text", text ?? "" },
                { "file_name", fileName ?? "" },
                { "file_size", fileSize },
                { "file_hash", "" },
                { "client_id", "w10m-" + DateTime.Now.Ticks },
                { "file_path", filePath ?? "" }
            };
            if (quoteId > 0) body["quote_id"] = quoteId;
            string resp = await PostRaw("send", body).ConfigureAwait(false);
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

        public static async Task<bool> PostActionAsync(string action, Dictionary<string, object> body)
        {
            string resp = await PostRaw(action, body).ConfigureAwait(false);
            if (string.IsNullOrEmpty(resp)) return false;
            return ErrorOf(resp) == "";
        }

        public static async Task<int> StartAsync(int userId)
        {
            string resp = await PostRaw("start", new Dictionary<string, object> { { "user_id", userId } }).ConfigureAwait(false);
            if (string.IsNullOrEmpty(resp)) return 0;
            try
            {
                var d = Json.ParseObject(resp);
                int id = Json.Int(d, "conv_id");
                if (id == 0) id = Json.Int(d, "id");
                return id;
            }
            catch { return 0; }
        }

        public static async Task<int> GroupCreateAsync(string title, string membersCsv)
        {
            string resp = await PostRaw("group", new Dictionary<string, object>
            {
                { "title", title ?? "" },
                { "members", membersCsv ?? "" }
            }).ConfigureAwait(false);
            if (string.IsNullOrEmpty(resp)) return 0;
            try
            {
                var d = Json.ParseObject(resp);
                int id = Json.Int(d, "conv_id");
                if (id == 0) id = Json.Int(d, "id");
                return id;
            }
            catch { return 0; }
        }

        static string FirstStr(Dictionary<string, object> d, params string[] keys)
        {
            foreach (string k in keys)
            {
                string s = Json.Str(d, k);
                if (s != "") return s;
            }
            return "";
        }

        static int FirstInt(Dictionary<string, object> d, params string[] keys)
        {
            foreach (string k in keys)
            {
                int n = Json.Int(d, k);
                if (n != 0) return n;
            }
            return 0;
        }

        // ── 公共频道 / 动态 ────────────────────────────────────
        public static async Task<List<ScHotItem>> HotAsync()
        {
            var list = new List<ScHotItem>();
            string body = await GetRaw("hot").ConfigureAwait(false);
            if (string.IsNullOrEmpty(body)) return list;
            try
            {
                var d = Json.ParseObject(body);
                var arr = Json.Arr(d, "hot");
                if (arr.Count == 0) arr = Json.Arr(d, "posts");
                foreach (object o in arr)
                {
                    var od = o as Dictionary<string, object>;
                    if (od == null) continue;
                    var h = new ScHotItem();
                    h.Id = FirstInt(od, "id", "post_id", "channel_id");
                    h.Title = FirstStr(od, "title", "name");
                    if (h.Title == "") h.Title = FirstStr(od, "text", "content", "body");
                    h.Subtitle = FirstStr(od, "subtitle", "desc", "description");
                    if (h.Subtitle == "") h.Subtitle = FirstStr(od, "author", "username", "nickname", "name");
                    h.Heat = FirstInt(od, "heat", "hot", "count", "members", "likes");
                    if (h.Title.Length > 100) h.Title = h.Title.Substring(0, 100);
                    list.Add(h);
                }
            }
            catch { }
            return list;
        }

        public static async Task<List<ScPostItem>> PostsAsync()
        {
            var list = new List<ScPostItem>();
            string body = await GetRaw("posts").ConfigureAwait(false);
            if (string.IsNullOrEmpty(body)) return list;
            try
            {
                var d = Json.ParseObject(body);
                foreach (object o in Json.Arr(d, "posts"))
                {
                    var od = o as Dictionary<string, object>;
                    if (od == null) continue;
                    var p = new ScPostItem();
                    p.Id = FirstInt(od, "post_id", "id");
                    p.UserId = FirstInt(od, "user_id", "author_id");
                    p.Author = FirstStr(od, "author", "username", "nickname", "name");
                    p.Text = FirstStr(od, "text", "content", "body");
                    p.Image = FirstStr(od, "image");
                    p.CreatedAt = FirstStr(od, "created_at", "time", "at");
                    p.Likes = FirstInt(od, "likes", "like_count");
                    p.Comments = FirstInt(od, "comments", "comment_count");
                    p.Liked = Json.Bool(od, "liked") || Json.Bool(od, "is_liked");
                    list.Add(p);
                }
            }
            catch { }
            return list;
        }

        public static Task<bool> PostSendAsync(string text)
        {
            return PostActionAsync("post", new Dictionary<string, object> { { "text", text ?? "" } });
        }

        /// <summary>点赞（服务端字段是 post_id；顺手也带个 id 兼容老写法）。</summary>
        public static async Task<bool> LikeAsync(int postId)
        {
            if (postId <= 0) return false;
            string body = await PostRaw("like", new Dictionary<string, object>
            {
                { "post_id", postId }, { "id", postId }
            }).ConfigureAwait(false);
            return _NoError(body);
        }

        /// <summary>某条动态的评论。</summary>
        public static async Task<List<ScPostComment>> CommentsAsync(int postId)
        {
            var list = new List<ScPostComment>();
            if (postId <= 0) return list;
            string body = await GetRaw("comments", "post_id=" + postId).ConfigureAwait(false);
            if (string.IsNullOrEmpty(body)) return list;
            try
            {
                var d = Json.ParseObject(body);
                foreach (object o in Json.Arr(d, "comments"))
                {
                    var od = o as Dictionary<string, object>;
                    if (od == null) continue;
                    list.Add(new ScPostComment
                    {
                        Id = Json.Int(od, "id"),
                        Text = Json.Str(od, "text"),
                        Username = Json.Str(od, "username"),
                        CreatedAt = Json.Str(od, "created_at")
                    });
                }
            }
            catch { }
            return list;
        }

        /// <summary>发评论 / 回复。</summary>
        public static async Task<bool> CommentAsync(int postId, string text)
        {
            if (postId <= 0 || string.IsNullOrEmpty(text)) return false;
            string body = await PostRaw("comment", new Dictionary<string, object>
            {
                { "post_id", postId }, { "id", postId }, { "text", text }
            }).ConfigureAwait(false);
            return _NoError(body);
        }

        /// <summary>图片/文件的绝对地址（/dl/blob/N → 带 sharecode 的 URL）。</summary>
        public static string BlobUrl(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string u = path;
            if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (!u.StartsWith("/")) u = "/" + u;
                u = BaseUrl + u;
            }
            if (u.IndexOf("sharecode=", StringComparison.OrdinalIgnoreCase) < 0)
                u = u + (u.IndexOf('?') >= 0 ? "&" : "?") + "sharecode=" + ShareCode;
            return u;
        }

        // ── 附件上传：POST multipart 到 /backend/api.php?r=upload-attachment ──
        public static async Task<ScUploadResult> UploadAttachmentAsync(byte[] data, string fileName)
        {
            var res = new ScUploadResult();
            try
            {
                string boundary = "----SChat" + DateTime.UtcNow.Ticks;
                string name = string.IsNullOrEmpty(fileName) ? "file" : fileName.Replace("\"", "").Replace("/", "_");
                string head = "--" + boundary + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"" + name +
                              "\"\r\nContent-Type: application/octet-stream\r\n\r\n";
                string tail = "\r\n--" + boundary + "--\r\n";
                byte[] hb = Encoding.UTF8.GetBytes(head);
                byte[] tb = Encoding.UTF8.GetBytes(tail);
                byte[] body = new byte[hb.Length + data.Length + tb.Length];
                Buffer.BlockCopy(hb, 0, body, 0, hb.Length);
                Buffer.BlockCopy(data, 0, body, hb.Length, data.Length);
                Buffer.BlockCopy(tb, 0, body, hb.Length + data.Length, tb.Length);

                string url = BaseUrl + "/backend/api.php?r=upload-attachment&sharecode=" + ShareCode +
                             (string.IsNullOrEmpty(Token) ? "" : "&token=" + Uri.EscapeDataString(Token));
                var content = new ByteArrayContent(body);
                content.Headers.TryAddWithoutValidation("Content-Type", "multipart/form-data; boundary=" + boundary);
                Note("HTTP upload " + name + " " + data.Length + "B");
                using (var r = await UploadHttp.PostAsync(url, content).ConfigureAwait(false))
                {
                    string text = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Note("RESP upload " + Shorten(text));
                    var d = Json.ParseObject(text);
                    string err = Json.Str(d, "error");
                    if (err != "") { res.Error = err; return res; }
                    res.Path = Json.Str(d, "path");
                    if (res.Path == "") res.Path = Json.Str(d, "file_path");
                    res.Size = Json.Long(d, "size");
                    if (res.Size == 0) res.Size = data.Length;
                    res.Ok = res.Path != "";
                    if (!res.Ok) res.Error = "HTTP " + (int)r.StatusCode + " " + Shorten(text).Trim();
                }
            }
            catch (Exception ex) { res.Error = ex.Message; }
            return res;
        }

        // ── 改资料（auth.php?action=profile）──
        public static async Task<bool> SetProfileAsync(string bio, string avatar)
        {
            try
            {
                var body = new Dictionary<string, object> { { "token", Token } };
                if (bio != null) body["bio"] = bio;
                if (avatar != null) body["avatar"] = avatar;
                string json = Json.Stringify(body);
                string url = BaseUrl + "/backend/auth.php?action=profile&sharecode=" + ShareCode;
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var r = await Http.PostAsync(url, content).ConfigureAwait(false))
                {
                    string text = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Note("RESP profile " + Shorten(text));
                    return Json.Str(Json.ParseObject(text), "error") == "";
                }
            }
            catch { return false; }
        }

        // ── 版本（更新弹窗）────────────────────────────────────
        public static async Task<ScVersionInfo> VersionAsync()
        {
            string body = await GetRaw("version").ConfigureAwait(false);
            if (string.IsNullOrEmpty(body)) return null;
            try
            {
                var d = Json.ParseObject(body);
                var v = new ScVersionInfo();
                v.Code = Json.Int(d, "uwpCode");
                v.Name = Json.Str(d, "uwpName");
                v.Url = Json.Str(d, "uwpUrl");
                v.Size = Json.Long(d, "uwpSize");
                v.Sha256 = Json.Str(d, "uwpSha256");
                v.Notes = Json.Str(d, "uwpNotes");
                return v;
            }
            catch { return null; }
        }

        public static async Task<List<ScUser>> FindAsync(string q)
        {
            string body = await GetRaw("find", "q=" + Uri.EscapeDataString(q ?? "")).ConfigureAwait(false);
            var list = new List<ScUser>();
            if (string.IsNullOrEmpty(body)) return list;
            try
            {
                var d = Json.ParseObject(body);
                foreach (object o in Json.Arr(d, "users"))
                {
                    var ud = o as Dictionary<string, object>;
                    if (ud == null) continue;
                    var u = UserFrom(ud);
                    if (u != null) { u.Relation = Json.Str(ud, "relation"); list.Add(u); }
                }
            }
            catch { }
            return list;
        }

        // ── 好友申请：列表 / 发起 / 接受 / 拒绝 ──────────────────
        public static async Task<List<ScFriendReq>> RequestsAsync()
        {
            var list = new List<ScFriendReq>();
            string body = await GetRaw("requests").ConfigureAwait(false);
            if (string.IsNullOrEmpty(body)) return list;
            try
            {
                var d = Json.ParseObject(body);
                foreach (object o in Json.Arr(d, "requests"))
                {
                    var rd = o as Dictionary<string, object>;
                    if (rd == null) continue;
                    list.Add(new ScFriendReq
                    {
                        Id = Json.Int(rd, "id"),
                        FromId = Json.Int(rd, "from_id"),
                        Username = Json.Str(rd, "username"),
                        Avatar = Json.Str(rd, "avatar"),
                        Note = Json.Str(rd, "note")
                    });
                }
            }
            catch { }
            return list;
        }

        public static async Task<bool> RequestFriendAsync(int toId, string note = "")
        {
            if (toId <= 0) return false;
            string body = await PostRaw("request", new Dictionary<string, object>
            {
                { "to_id", toId }, { "note", note ?? "" }
            }).ConfigureAwait(false);
            return _NoError(body);
        }

        public static async Task<bool> AnswerRequestAsync(int id, bool accept)
        {
            if (id <= 0) return false;
            string body = await PostRaw(accept ? "accept" : "decline",
                new Dictionary<string, object> { { "id", id } }).ConfigureAwait(false);
            return _NoError(body);
        }

        static bool _NoError(string body)
        {
            if (string.IsNullOrEmpty(body)) return false;
            try { return Json.Str(Json.ParseObject(body), "error") == ""; }
            catch { return false; }
        }
    }
}
