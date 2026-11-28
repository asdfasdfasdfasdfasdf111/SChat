using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SChat.Win7;

/// <summary>
/// H+ 论坛的聊天接口。免费主机前面有一道 slowAES 挑战，但浏览器/HttpClient 只要开着 CookieContainer
/// 就会自动把 __test 带回去——这一点比 Android 那版省事得多。
/// </summary>
public static class Api
{
    public const string Base = "http://h-plus.gt.tc/";
    public static int MyId { get; set; }
    public static string MyName { get; set; } = "";

    static readonly CookieContainer Jar = new();
    static readonly HttpClient Http = new(new HttpClientHandler
    {
        CookieContainer = Jar,
        UseCookies = true,
        // net48 没有 DecompressionMethods.All，只能显式列
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    { Timeout = TimeSpan.FromSeconds(30) };

    static Api()
    {
        // 服务端靠这个区分「聊天客户端」和「论坛网页」，验证码邮件是两套文案
        Http.DefaultRequestHeaders.Add("X-Client", "schat");
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("SChat/1.0 (Windows)");
    }

    static string Url(string path) => Base + "backend/" + path;

    public static async Task<JsonNode?> Get(string path)
    {
        try
        {
            var txt = await Http.GetStringAsync(Url(path));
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
            var resp = await Http.PostAsync(Url(path), content);
            var txt = await resp.Content.ReadAsStringAsync();
            return JsonNode.Parse(txt);
        }
        catch { return null; }
    }

    static string Chat(string action) => "touch.php?action=" + action;

    // ---- 会话 ----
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
        m["created_at"]?.GetValue<string>() ?? "");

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
        string filePath = "", string fileName = "", long fileSize = 0, string p2p = "") =>
        PostJson(Chat("send"), new
        {
            conv_id = convId, kind, text,
            file_path = filePath, file_name = fileName, file_size = fileSize,
            p2p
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
    /// <summary>
    /// 上传附件。Win7 版没有 UWP 的 StorageFile，直接走本地路径 ——
    /// 这是与 WinUI 版唯一的签名差异，其余逻辑一字未改。
    /// </summary>
    public static async Task<(string path, long size, bool dedup)?> Upload(string localPath)
    {
        try
        {
            var file = new System.IO.FileInfo(localPath);
            using var form = new MultipartFormDataContent();
            var bytes = System.IO.File.ReadAllBytes(localPath);
            var part = new ByteArrayContent(bytes);
            part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(Mime(localPath));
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

    static string Mime(string path)
    {
        var e = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return e switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".m4a" => "audio/mp4",
            ".mp3" => "audio/mpeg",
            _ => "application/octet-stream",
        };
    }

    public static string Absolute(string rel) =>
        string.IsNullOrEmpty(rel) ? "" : (rel.StartsWith("http") ? rel : Base + rel.TrimStart('/'));
}
