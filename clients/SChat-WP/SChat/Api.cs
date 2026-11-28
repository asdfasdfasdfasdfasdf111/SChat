using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SChat;

/// <summary>
/// H+ 论坛的聊天接口。免费主机前面有一道 slowAES 挑战，但浏览器/HttpClient 只要开着 CookieContainer
/// 就会自动把 __test 带回去——这一点比 Android 那版省事得多。
/// </summary>
public static class Api
{
    public const string Base = "https://h-plus.gt.tc/";
    public static int MyId { get; set; }
    public static string MyName { get; set; } = "";

    static readonly CookieContainer Jar = new();
    static readonly HttpClient Http = new(new HttpClientHandler
    {
        CookieContainer = Jar,
        UseCookies = true,
        AutomaticDecompression = DecompressionMethods.All
    })
    { Timeout = TimeSpan.FromSeconds(30) };

    static Api()
    {
        // 服务端靠这个区分「聊天客户端」和「论坛网页」，验证码邮件是两套文案
        Http.DefaultRequestHeaders.Add("X-Client", "schat");
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("SChat/1.0 (Windows)");
    }

    /// <summary>touch.php 在站点根目录；论坛/头像那些在 backend/ 下。</summary>
    static string Url(string path) =>
        path.StartsWith("touch.php") ? Base + path : Base + "backend/" + path;

    // ---------------------------------------------------------------- 慢速 AES 挑战
    // 之前这里写着「CookieContainer 会自动把 __test 带回去」——那是错的：
    // __test 是页面里的 JS 算出来的，HttpClient 不会执行 JS。不自己解这道挑战，
    // 每个请求拿到的都是那段挑战页 HTML，JsonNode.Parse 全部失败。
    static string? Rx(string html, string pattern)
    {
        var m = System.Text.RegularExpressions.Regex.Match(html, pattern);
        return m.Success ? m.Groups[1].Value : null;
    }

    static byte[] HexToBytes(string hex)
    {
        var o = new byte[hex.Length / 2];
        for (var i = 0; i < o.Length; i++) o[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return o;
    }

    static string? SolveChallenge(string html)
    {
        var a = Rx(html, "var a=toNumbers\\(\"([0-9a-f]+)\"\\)");
        var b = Rx(html, "b=toNumbers\\(\"([0-9a-f]+)\"\\)");
        var c = Rx(html, "c=toNumbers\\(\"([0-9a-f]+)\"\\)");
        if (a is null || b is null || c is null) return null;
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Mode = System.Security.Cryptography.CipherMode.CBC;
        aes.Padding = System.Security.Cryptography.PaddingMode.None;
        aes.Key = HexToBytes(a);
        aes.IV = HexToBytes(b);
        var raw = HexToBytes(c);
        var plain = aes.CreateDecryptor().TransformFinalBlock(raw, 0, raw.Length);
        return Convert.ToHexString(plain).ToLowerInvariant();
    }

    static string WithI1(string url) =>
        url.Contains("i=1") ? url : url + (url.Contains('?') ? "&i=1" : "?i=1");

    /// <summary>所有请求都过这里：拿到挑战页就解一次、写回 cookie、带 ?i=1 重试。</summary>
    static async Task<string> SendText(HttpMethod method, string path, HttpContent? content = null)
    {
        var url = Url(path);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var req = new HttpRequestMessage(method, url);
            if (content is not null) req.Content = content;
            using var resp = await Http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            if (text.Contains("slowAES.decrypt") || text.Contains("var a=toNumbers"))
            {
                var cookie = SolveChallenge(text);
                if (cookie is null) return text;
                try { Jar.SetCookies(new Uri(Base), "__test=" + cookie); } catch { }
                url = WithI1(url);
                continue;
            }
            return text;
        }
        return "";
    }

    public static async Task<JsonNode?> Get(string path)
    {
        try
        {
            var txt = await SendText(HttpMethod.Get, path);
            return JsonNode.Parse(txt);
        }
        catch { return null; }
    }

    public static async Task<JsonNode?> PostJson(string path, object body)
    {
        try
        {
            var json = JsonSerializer.Serialize(body);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var txt = await SendText(HttpMethod.Post, path, content);
            return JsonNode.Parse(txt);
        }
        catch { return null; }
    }

    static string Chat(string action) => "touch.php?action=" + action;

    // ---- 会话 ----
    /// <summary>我的头像相对路径（action=me 带回来的）。</summary>
    public static async Task<string> MyAvatar()
    {
        var o = await Get(Chat("me"));
        return o?["avatar"]?.GetValue<string>() ?? "";
    }

    /// <summary>上传头像（multipart 到 auth.php?action=avatar）。返回 (路径, 错误)。</summary>
    public static async Task<(string? path, string? error)> UploadAvatar(byte[] jpeg)
    {
        try
        {
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(jpeg);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(file, "file", "avatar.jpg");
            var txt = await SendText(HttpMethod.Post, "auth.php?action=avatar", form);
            var o = JsonNode.Parse(txt);
            if (o is null) return (null, "服务器没回应");
            var err = o["error"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(err)) return (null, err);
            var path = o["avatar"]?.GetValue<string>();
            if (string.IsNullOrEmpty(path)) path = o["path"]?.GetValue<string>();
            return string.IsNullOrEmpty(path) ? (null, "没拿到头像地址") : (path, null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    public static async Task<(int id, string name)> Me()
    {
        var o = await Get(Chat("me"));
        return o is null ? (0, "") : (o["id"]?.GetValue<int>() ?? 0, o["username"]?.GetValue<string>() ?? "");
    }

    public static async Task<List<Conv>> Chats()
    {
        var o = await Get(Chat("chats"));
        return ConvList(o);
    }

    static List<Conv> ConvList(JsonNode? o)
    {
        var list = new List<Conv>();
        if (o?["chats"] is not JsonArray arr) return list;
        foreach (var c in arr)
        {
            if (c is null) continue;
            list.Add(ConvOf(c));
        }
        return list;
    }

    static Conv ConvOf(JsonNode c) => new(
        c["id"]?.GetValue<int>() ?? 0,
        c["kind"]?.GetValue<string>() ?? "direct",
        c["title"]?.GetValue<string>() ?? "",
        c["peer_name"]?.GetValue<string>() ?? "",
        c["peer_avatar"]?.GetValue<string>() ?? "",
        c["last_text"]?.GetValue<string>() ?? "",
        c["last_at"]?.GetValue<string>() ?? "",
        c["owner_id"]?.GetValue<int>().ToString() ?? "0",
        c["bg"]?.GetValue<string>() ?? "");

    /// <summary>
    /// 最近一次 sync 失败的原因；成功即清空。
    /// 存在的理由：服务端 500 和「这个会话真的没有消息」以前在界面上是同一句「还没有消息」——
    /// 于是后端一炸，所有人都以为对方没发过消息。空态必须能区分这两件事。
    /// </summary>
    public static string? LastSyncError { get; private set; }

    /// <summary>返回 null 表示「没拉到」（网络/登录态/服务端报错）；空列表表示服务端确实没有消息。</summary>
    public static async Task<List<Msg>?> Sync(long since)
    {
        var o = await Get(Chat("sync") + "&since=" + since);
        if (o is null)
        {
            LastSyncError = "请求失败（网络或登录态）";
            return null;
        }
        if (o["messages"] is not JsonArray arr)
        {
            var err = o["error"]?.GetValue<string>();
            var db = o["db"]?.GetValue<string>();
            LastSyncError = string.IsNullOrEmpty(err) ? "服务端返回异常" : (err + (string.IsNullOrEmpty(db) ? "" : "：" + db));
            return null;
        }
        LastSyncError = null;
        var list = new List<Msg>();
        foreach (var m in arr)
        {
            if (m is null) continue;
            list.Add(MsgOf(m));
        }
        return list;
    }

    /// <summary>往上翻：拿 id &lt; before 的更早一批（服务端 sync 支持 before 参数）。</summary>
    public static async Task<List<Msg>?> SyncBefore(long before)
    {
        var o = await Get(Chat("sync") + "&since=0&before=" + before);
        if (o is null || o["messages"] is not JsonArray arr) return null;
        var list = new List<Msg>();
        foreach (var m in arr)
            if (m is not null) list.Add(MsgOf(m));
        return list;
    }

    /// <summary>带登录态取一个二进制文件（语音条要自己下回来才能播，不能直接把 URL 丢给播放器）。</summary>
    public static async Task<byte[]?> DownloadBytes(string rel)
    {
        try
        {
            // 用 Absolute 而不是 Url：Url 会补 "backend/" 前缀，而服务端给的路径
            // （wpUrl、消息 file_path）已经带 backend/ 了，用 Url 会变成 backend/backend/…
            var url = Absolute(rel);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var resp = await Http.GetAsync(url);
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length > 600 && System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(400, bytes.Length))
                        .Contains("slowAES.decrypt"))
                {
                    var cookie = SolveChallenge(System.Text.Encoding.UTF8.GetString(bytes));
                    if (cookie is null) return null;
                    try { Jar.SetCookies(new Uri(Base), "__test=" + cookie); } catch { }
                    url = WithI1(url);
                    continue;
                }
                return bytes;
            }
            return null;
        }
        catch { return null; }
    }

    static Msg MsgOf(JsonNode m) => new(
        m["id"]?.GetValue<long>() ?? 0,
        m["conv_id"]?.GetValue<int>() ?? 0,
        m["user_id"]?.GetValue<int>() ?? 0,
        m["username"]?.GetValue<string>() ?? "",
        m["kind"]?.GetValue<string>() ?? "text",
        m["text"]?.GetValue<string>() ?? "",
        m["file_name"]?.GetValue<string>() ?? "",
        m["file_size"]?.GetValue<long>() ?? 0,
        m["file_path"]?.GetValue<string>() ?? "",
        m["created_at"]?.GetValue<string>() ?? "",
        m["quote_id"]?.GetValue<long>() ?? 0,
        m["quote_text"]?.GetValue<string>() ?? "",
        m["quote_who"]?.GetValue<string>() ?? "");

    /// <summary>
    /// 冷启动一次拿全：我 + 会话 + 历史消息 + 好友申请 + 好友 + 版本信息。
    ///
    /// 服务器每个请求固定要 1 秒多（TLS + PHP 进程 + MySQL 连接），端点里查几张表完全淹没在噪声里。
    /// 所以启动真正的优化是少发请求：原来是 me→chats→version 三个往返，现在一个。
    /// </summary>
    public record BootData(int MyId, string MyName, List<Conv> Chats, List<Msg> Messages,
        List<FriendRequest> Requests, List<Friend> Friends,
        int RelCode, string RelName, string RelUrl, long RelSize, string RelNotes);

    public static async Task<BootData?> Boot(long since)
    {
        var o = await Get(Chat("boot") + "&since=" + since);
        if (o is null) return null;

        var msgs = new List<Msg>();
        if (o["messages"] is JsonArray ma)
            foreach (var m in ma) { if (m is not null) msgs.Add(MsgOf(m)); }

        var reqs = new List<FriendRequest>();
        if (o["requests"] is JsonArray ra)
            foreach (var r in ra)
            {
                if (r is null) continue;
                reqs.Add(new FriendRequest(
                    r["id"]?.GetValue<int>() ?? 0,
                    r["from_id"]?.GetValue<int>() ?? 0,
                    r["username"]?.GetValue<string>() ?? "",
                    r["note"]?.GetValue<string>() ?? ""));
            }

        var friends = new List<Friend>();
        if (o["friends"] is JsonArray fa)
            foreach (var f in fa)
            {
                if (f is null) continue;
                friends.Add(new Friend(
                    f["id"]?.GetValue<int>() ?? 0,
                    f["username"]?.GetValue<string>() ?? "",
                    f["avatar"]?.GetValue<string>() ?? ""));
            }

        var rel = o["release"];
        return new BootData(
            o["me"]?["id"]?.GetValue<int>() ?? 0,
            o["me"]?["username"]?.GetValue<string>() ?? "",
            ConvList(o), msgs, reqs, friends,
            rel?["versionCode"]?.GetValue<int>() ?? 0,
            rel?["versionName"]?.GetValue<string>() ?? "",
            rel?["url"]?.GetValue<string>() ?? "",
            rel?["size"]?.GetValue<long>() ?? 0,
            rel?["notes"]?.GetValue<string>() ?? "");
    }

    public static Task<JsonNode?> Send(int convId, string kind, string text,
        string filePath = "", string fileName = "", long fileSize = 0, string p2p = "",
        long quoteId = 0) =>
        PostJson(Chat("send"), new
        {
            conv_id = convId, kind, text,
            file_path = filePath, file_name = fileName, file_size = fileSize,
            p2p, quote_id = quoteId
        });

    public static Task<JsonNode?> StartDirect(int userId) =>
        PostJson(Chat("start"), new { user_id = userId });

    // ---- 好友 ----
    public static async Task<List<Friend>> Friends()
    {
        var o = await Get(Chat("friends"));
        var list = new List<Friend>();
        if (o?["friends"] is not JsonArray arr) return list;
        foreach (var f in arr)
        {
            if (f is null) continue;
            list.Add(new Friend(f["id"]?.GetValue<int>() ?? 0,
                                f["username"]?.GetValue<string>() ?? "",
                                f["avatar"]?.GetValue<string>() ?? ""));
        }
        return list;
    }

    public static async Task<List<FriendRequest>> Requests()
    {
        var o = await Get(Chat("requests"));
        var list = new List<FriendRequest>();
        if (o?["requests"] is not JsonArray arr) return list;
        foreach (var r in arr)
        {
            if (r is null) continue;
            list.Add(new FriendRequest(r["id"]?.GetValue<int>() ?? 0,
                                       r["from_id"]?.GetValue<int>() ?? 0,
                                       r["username"]?.GetValue<string>() ?? "",
                                       r["note"]?.GetValue<string>() ?? ""));
        }
        return list;
    }

    public static Task<JsonNode?> AddFriend(int toId) =>
        PostJson(Chat("request"), new { to_id = toId, note = "" });

    public static Task<JsonNode?> Accept(int id) => PostJson(Chat("accept"), new { id });
    public static Task<JsonNode?> Decline(int id) => PostJson(Chat("decline"), new { id });

    public static async Task<List<(Friend f, string relation)>> Find(string q)
    {
        var o = await Get(Chat("find") + "&q=" + Uri.EscapeDataString(q));
        var list = new List<(Friend, string)>();
        if (o?["users"] is not JsonArray arr) return list;
        foreach (var u in arr)
        {
            if (u is null) continue;
            list.Add((new Friend(u["id"]?.GetValue<int>() ?? 0,
                                 u["username"]?.GetValue<string>() ?? "",
                                 u["avatar"]?.GetValue<string>() ?? ""),
                      u["relation"]?.GetValue<string>() ?? "none"));
        }
        return list;
    }

    // ---- 动态 ----
    public static async Task<List<Post>> Posts()
    {
        var o = await Get(Chat("posts"));
        var list = new List<Post>();
        if (o?["posts"] is not JsonArray arr) return list;
        foreach (var p in arr)
        {
            if (p is null) continue;
            list.Add(new Post(
                p["id"]?.GetValue<int>() ?? 0,
                p["user_id"]?.GetValue<int>() ?? 0,
                p["username"]?.GetValue<string>() ?? "",
                p["avatar"]?.GetValue<string>() ?? "",
                p["text"]?.GetValue<string>() ?? "",
                p["image_path"]?.GetValue<string>() ?? "",
                p["created_at"]?.GetValue<string>() ?? "",
                p["likes"]?.GetValue<int>() ?? 0,
                p["liked"]?.GetValue<bool>() ?? false));
        }
        return list;
    }

    // ---------------- 会话详情 / 群管理 / 好友操作 ----------------

    public record Member(int Id, string Name, string Avatar, bool Admin);
    public record BlockedUser(int UserId, string Name);
    public record ConvDetail(int Id, string Title, int OwnerId, bool IsGroup,
                             string Announcement, List<Member> Members);

    /// <summary>拿一个会话的完整信息（成员/群主/公告）。数据来自同一个 chats 接口。</summary>
    public static async Task<ConvDetail?> ConvInfo(int convId)
    {
        var o = await Get(Chat("chats"));
        if (o?["chats"] is not JsonArray arr) return null;
        foreach (var c in arr)
        {
            if (c is null) continue;
            if ((c["id"]?.GetValue<int>() ?? 0) != convId) continue;

            var members = new List<Member>();
            if (c["members"] is JsonArray ms)
                foreach (var m in ms)
                {
                    if (m is null) continue;
                    members.Add(new Member(
                        m["id"]?.GetValue<int>() ?? 0,
                        m["username"]?.GetValue<string>() ?? "",
                        m["avatar"]?.GetValue<string>() ?? "",
                        (m["admin"]?.GetValue<int>() ?? 0) != 0));
                }

            return new ConvDetail(
                convId,
                c["title"]?.GetValue<string>() ?? "",
                c["owner_id"]?.GetValue<int>() ?? 0,
                (c["kind"]?.GetValue<string>() ?? "") == "group",
                c["announcement"]?.GetValue<string>() ?? "",
                members);
        }
        return null;
    }

    public static Task<JsonNode?> RenameConv(int convId, string title) =>
        PostJson(Chat("rename"), new { conv_id = convId, title });
    public static Task<JsonNode?> Announce(int convId, string text) =>
        PostJson(Chat("announce"), new { conv_id = convId, text });
    public static Task<JsonNode?> AddMembers(int convId, IEnumerable<int> ids) =>
        PostJson(Chat("addmembers"), new { conv_id = convId, members = string.Join(",", ids) });
    public static Task<JsonNode?> Kick(int convId, int userId) =>
        PostJson(Chat("kick"), new { conv_id = convId, user_id = userId });
    public static Task<JsonNode?> LeaveGroup(int convId) =>
        PostJson(Chat("leave"), new { conv_id = convId });
    public static Task<JsonNode?> TransferOwner(int convId, int userId) =>
        PostJson(Chat("transfer"), new { conv_id = convId, user_id = userId });
    public static Task<JsonNode?> Dissolve(int convId) =>
        PostJson(Chat("dissolve"), new { conv_id = convId });
    public static Task<JsonNode?> SetAdmin(int convId, int userId, bool on) =>
        PostJson(Chat("setadmin"), new { conv_id = convId, user_id = userId, on });

    public static Task<JsonNode?> Block(int userId, bool on) =>
        PostJson(Chat("block"), new { user_id = userId, on });
    public static Task<JsonNode?> Unfriend(int userId) =>
        PostJson(Chat("unfriend"), new { user_id = userId });
    public static Task<JsonNode?> SetRemark(int userId, string text) =>
        PostJson(Chat("remark"), new { target = userId, text });
    public static Task<JsonNode?> Report(string kind, string target, string reason) =>
        PostJson(Chat("report"), new { kind, target, reason });

    public static Task<JsonNode?> MuteAll(int convId, bool on) =>
        PostJson(Chat("muteall"), new { conv_id = convId, on });

    /// <summary>诊断日志上传（对齐 Android 的 uploadlog）。</summary>
    public static Task<JsonNode?> UploadLog(string text, string note) =>
        PostJson(Chat("uploadlog"), new { text, note });

    /// <summary>新版本安装包的相对地址（version 接口带回来的 url 字段）。</summary>
    public static async Task<string> UpdateUrl()
    {
        var o = await Get(Chat("version"));
        return o?["url"]?.GetValue<string>() ?? "";
    }

    public record DirUser(int Id, string Name, string Avatar);

    /// <summary>全量用户目录（只列在 App 里登录过的人），用于「新建聊天」。</summary>
    public static async Task<List<DirUser>> Users(string q = "")
    {
        var list = new List<DirUser>();
        var o = await Get(Chat("users") + (q.Length > 0 ? "&q=" + Uri.EscapeDataString(q) : ""));
        if (o?["users"] is JsonArray arr)
            foreach (var u in arr)
            {
                if (u is null) continue;
                list.Add(new DirUser(
                    u["id"]?.GetValue<int>() ?? 0,
                    u["username"]?.GetValue<string>() ?? "",
                    u["avatar"]?.GetValue<string>() ?? ""));
            }
        return list;
    }

    public static async Task<List<BlockedUser>> Blocks()
    {
        var list = new List<BlockedUser>();
        var o = await Get(Chat("blocks"));
        if (o?["blocks"] is JsonArray arr)
            foreach (var b in arr)
            {
                if (b is null) continue;
                list.Add(new BlockedUser(
                    b["user_id"]?.GetValue<int>() ?? 0,
                    b["username"]?.GetValue<string>() ?? ""));
            }
        return list;
    }

    // ---------------- 搜索 / 撤回清单（对齐 Android 的 SearchScreen、applyRecalls）----------------

    public record SearchHit(long MsgId, int ConvId, string Name, string Preview, string Time);

    /// <summary>服务端搜消息：只搜自己参与的会话，最多 50 条。</summary>
    public static async Task<List<SearchHit>> SearchMessages(string q)
    {
        var list = new List<SearchHit>();
        var o = await PostJson(Chat("search"), new { q });
        if (o?["hits"] is not JsonArray arr) return list;
        foreach (var h in arr)
        {
            if (h is null) continue;
            var kind = h["kind"]?.GetValue<string>() ?? "text";
            var body = h["body"]?.GetValue<string>() ?? "";
            if (kind != "text") body = kind == "photo" ? "[图片]" : "[" + kind + "]";
            var ts = h["ts"]?.GetValue<string>() ?? "";
            list.Add(new SearchHit(
                (long)(h["msg_id"]?.GetValue<int>() ?? 0),
                h["conv"]?.GetValue<int>() ?? 0,
                h["name"]?.GetValue<string>() ?? "",
                body,
                ts.Length >= 16 ? ts.Substring(11, 5) : ""));
        }
        return list;
    }

    /// <summary>这个会话里被撤回的消息 id（sync 会过滤掉 deleted 的行，所以只能靠这个清单）。</summary>
    public static async Task<List<long>> Recalls(int convId)
    {
        var list = new List<long>();
        var o = await Get(Chat("recalls") + "&conv=" + convId);
        if (o?["recalled"] is JsonArray arr)
            foreach (var x in arr) list.Add((long)(x?.GetValue<int>() ?? 0));
        return list;
    }

    public static Task<JsonNode?> CreatePost(string text, string imagePath) =>
        PostJson(Chat("post"), new { text, image_path = imagePath });

    public static Task<JsonNode?> SetBg(int convId, string bg) =>
        PostJson(Chat("setbg"), new { conv_id = convId, bg });

    /// <summary>公共频道：论坛热门帖子，不分板块。</summary>
    // ---------------- 论坛（backend/api.php，和 Android 侧走同一套接口）----------------
    // 以前「公共频道」只是列几条热门，点了什么都不做。这里补上完整的论坛读写。

    public record ForumPost(int Id, string Title, string Body, string Author,
                            string Board, int Comments, int Votes, long CreatedAt);

    public record ForumComment(int Id, string Author, string Body, long CreatedAt);

    static long LongOf(JsonNode? n) =>
        n is null ? 0 : (n.GetValueKind() == System.Text.Json.JsonValueKind.Number
            ? n.GetValue<long>() : (long.TryParse(n.ToString(), out var v) ? v : 0));

    public static async Task<List<ForumPost>> ForumPosts(string sort = "hot")
    {
        var list = new List<ForumPost>();
        var o = await Get("api.php/posts?sort=" + sort + "&board=all&page=1");
        if (o?["data"] is not JsonArray arr) return list;
        foreach (var p in arr)
        {
            if (p is null) continue;
            list.Add(new ForumPost(
                p["id"]?.GetValue<int>() ?? 0,
                p["title"]?.ToString() ?? "",
                p["body"]?.ToString() ?? "",
                p["author"]?.ToString() ?? "",
                p["board_name"]?.ToString() ?? "",
                p["comment_count"]?.GetValue<int>() ?? 0,
                p["votes"]?.GetValue<int>() ?? 0,
                LongOf(p["created_at"])));
        }
        return list;
    }

    public static async Task<List<ForumComment>> ForumComments(int postId)
    {
        var list = new List<ForumComment>();
        if (postId <= 0) return list;
        var o = await Get("api.php/posts/" + postId + "/comments");
        var arr = o?["data"] as JsonArray ?? o?["comments"] as JsonArray;
        if (arr is null) return list;
        foreach (var c in arr)
        {
            if (c is null) continue;
            list.Add(new ForumComment(
                c["id"]?.GetValue<int>() ?? 0,
                c["author"]?.ToString() ?? "",
                c["body"]?.ToString() ?? "",
                LongOf(c["created_at"])));
        }
        return list;
    }

    public static async Task<string> ForumCreatePost(string title, string body)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body)) return "标题和内容都不能为空";
        var o = await PostJson("api.php/posts", new { title, body, board = "all" });
        if (o is null) return "网络不可用";
        var err = o["error"]?.ToString();
        return string.IsNullOrEmpty(err) ? "" : err;
    }

    public static async Task<List<Post>> Hot()
    {
        var o = await Get(Chat("hot"));
        var list = new List<Post>();
        if (o?["posts"] is not JsonArray arr) return list;
        foreach (var p in arr)
        {
            if (p is null) continue;
            list.Add(new Post(
                p["id"]?.GetValue<int>() ?? 0,
                p["user_id"]?.GetValue<int>() ?? 0,
                p["author"]?.GetValue<string>() ?? "",
                p["author_avatar"]?.GetValue<string>() ?? "",
                p["title"]?.GetValue<string>() ?? "",
                p["attachment"]?.GetValue<string>() ?? "",
                p["created_at"]?.GetValue<string>() ?? "",
                p["votes"]?.GetValue<int>() ?? 0,
                false));
        }
        return list;
    }

    // ---- 撤回 / 群管理 / 建群 ----
    /// <summary>查服务端最新版本。版本号和 Android 版同源（UiSpec.VersionCode）。</summary>
    public static async Task<(int code, string name, string notes)?> CheckUpdateAsync()
    {
        var o = await Get(Chat("version"));
        if (o?["versionCode"] is null) return null;
        return (o["versionCode"]!.GetValue<int>(),
                o["versionName"]?.GetValue<string>() ?? "",
                o["notes"]?.GetValue<string>() ?? "");
    }

    public static Task<JsonNode?> Recall(long id) => PostJson(Chat("recall"), new { id });

    /// <summary>rename / announce / addmembers / kick / leave / transfer 共用。</summary>
    public static Task<JsonNode?> Group(string action, int convId, Dictionary<string, object>? extra = null)
    {
        var dict = new Dictionary<string, object> { ["conv_id"] = convId };
        if (extra != null) foreach (var kv in extra) dict[kv.Key] = kv.Value;
        return PostJson(Chat(action), dict);
    }

    public static Task<JsonNode?> CreateGroup(string title, IEnumerable<int> members) =>
        PostJson(Chat("group"), new { title, members = string.Join(",", members) });

    /// <summary>会话详情（成员、群主、公告），群管理页要用。</summary>
    public static async Task<JsonNode?> Conversations()
    {
        var o = await Get(Chat("chats"));
        return o;
    }

    public static Task<JsonNode?> Like(int id) => PostJson(Chat("like"), new { id });
    public static Task<JsonNode?> Comment(int id, string text) => PostJson(Chat("comment"), new { id, text });

    // ---- 文件 ----
    public static async Task<(string path, long size, bool dedup)?> Upload(Windows.Storage.StorageFile file)
    {
        try
        {
            using var form = new MultipartFormDataContent();
            using var stream = await file.OpenStreamForReadAsync();
            var bytes = new byte[stream.Length];
            await stream.ReadAsync(bytes);
            var part = new ByteArrayContent(bytes);
            part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(file.ContentType);
            form.Add(part, "file", file.Name);
            var resp = await Http.PostAsync(Url(Chat("upload")), form);
            var o = JsonNode.Parse(await resp.Content.ReadAsStringAsync());
            if (o?["path"] is null) return null;
            return (o["path"]!.GetValue<string>(), o["size"]?.GetValue<long>() ?? 0,
                    o["dedup"]?.GetValue<bool>() ?? false);
        }
        catch { return null; }
    }

    /// <summary>
    /// 同一局域网直连发送方（对方在本机开的小服务）。
    /// 连不上就返回 null，调用方回退到服务器地址——用户不该感觉到差别。
    /// </summary>
    public static async Task<byte[]?> FetchPeerAsync(string addr)
    {
        if (string.IsNullOrWhiteSpace(addr)) return null;
        try
        {
            using var quick = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1500) };
            return await quick.GetByteArrayAsync("http://" + addr);
        }
        catch { return null; }
    }

    public static string Absolute(string rel) =>
        string.IsNullOrEmpty(rel) ? "" : (rel.StartsWith("http") ? rel : Base + rel.TrimStart('/'));
}
