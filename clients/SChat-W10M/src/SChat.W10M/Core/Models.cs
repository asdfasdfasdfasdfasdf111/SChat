// SChat W10M — 数据模型（口径对齐网关 / 安卓 ChatApi.kt / 旧 SChatUwp.cs 的三级别名）。
using System;
using System.Collections.Generic;

namespace SChat.W10M
{
    public class User
    {
        public int id;
        public string username = "";
        public string avatar = "";
        public string bio = "";

        public static User FromJson(Dictionary<string, object> d)
        {
            if (d == null) return null;
            var u = new User();
            u.id = PickInt(d, "id", "user_id");
            u.username = PickStr(d, "username", "name");
            u.avatar = PickStr(d, "avatar");
            u.bio = PickStr(d, "bio");
            return u.id > 0 ? u : null;
        }

        internal static string PickStr(Dictionary<string, object> d, params string[] keys)
        {
            foreach (string k in keys)
            {
                string s = Json.Str(d, k);
                if (s != "") return s;
            }
            return "";
        }

        internal static int PickInt(Dictionary<string, object> d, params string[] keys)
        {
            foreach (string k in keys)
            {
                int n = Json.Int(d, k);
                if (n != 0) return n;
            }
            return 0;
        }

        internal static bool PickBool(Dictionary<string, object> d, params string[] keys)
        {
            foreach (string k in keys)
            {
                if (d.ContainsKey(k) && Json.Bool(d, k)) return true;
            }
            return false;
        }
    }

    public class ChatItem
    {
        public int conv_id;
        public string kind = "direct";
        public string title = "";
        public string avatar = "";
        public string last_text = "";
        public string last_kind = "text";
        public string last_at = "";
        public int unread;
        public int peer_id;
        public readonly List<int> memberIds = new List<int>();
        public readonly List<string> memberNames = new List<string>();
        public bool pinned;
        public bool muted;

        public string Initial()
        {
            string t = (title ?? "").Trim();
            return t.Length != 0 ? t.Substring(0, 1).ToUpperInvariant() : "?";
        }

        public static ChatItem FromJson(Dictionary<string, object> d)
        {
            var c = new ChatItem();
            c.conv_id = User.PickInt(d, "conv_id", "id");
            c.kind = User.PickStr(d, "kind", "type");
            if (c.kind == "") c.kind = "direct";
            c.title = User.PickStr(d, "title", "name");
            if (c.title == "")
            {
                string peerName = User.PickStr(d, "peer_name");
                c.title = peerName != "" ? peerName : ("会话 " + c.conv_id);
            }
            c.avatar = User.PickStr(d, "peer_avatar", "avatar");
            c.last_text = User.PickStr(d, "last_text", "last", "preview");
            c.last_kind = User.PickStr(d, "last_kind");
            if (c.last_kind == "") c.last_kind = "text";
            c.last_at = User.PickStr(d, "last_at", "last_time", "updated_at");
            c.unread = User.PickInt(d, "unread", "unread_count");
            c.peer_id = User.PickInt(d, "peer_id", "user_id");
            foreach (object mo in Json.Arr(d, "members"))
            {
                var md = mo as Dictionary<string, object>;
                if (md == null) continue;
                int mid = User.PickInt(md, "id", "user_id");
                if (mid > 0)
                {
                    c.memberIds.Add(mid);
                    c.memberNames.Add(User.PickStr(md, "username", "name", "nickname"));
                }
            }
            c.pinned = User.PickBool(d, "pinned", "is_pinned");
            c.muted = User.PickBool(d, "muted", "is_muted", "mute_all");
            return c;
        }
    }

    public class Msg
    {
        public int msg_id;
        public int conv_id;
        public int from_id;
        public string from_name = "";
        public string kind = "text";
        public string text = "";
        public string file_name = "";
        public string file_path = "";
        public long file_size;
        public string created_at = "";
        public int quote_id;
        public string quote_text = "";
        public string quote_who = "";
        public string p2p = "";

        public bool Mine()
        {
            return AppState.Me != null && from_id == AppState.Me.id;
        }

        public string DisplayText()
        {
            switch (kind)
            {
                case "text": return text;
                case "photo":
                case "image": return "[图片]";
                case "file": return "📎 " + (file_name != "" ? file_name : "文件");
                case "voice":
                case "audio": return "🎤 语音";
                case "system": return text;
                default: return text != "" ? text : ("[" + kind + "]");
            }
        }

        public static Msg FromJson(Dictionary<string, object> d)
        {
            var m = new Msg();
            m.msg_id = User.PickInt(d, "msg_id", "id");
            m.conv_id = User.PickInt(d, "conv_id");
            m.from_id = User.PickInt(d, "from_id", "user_id", "sender_id");
            m.from_name = User.PickStr(d, "from_name", "sender", "username", "nickname");
            m.kind = User.PickStr(d, "kind", "type");
            if (m.kind == "") m.kind = "text";
            m.text = User.PickStr(d, "text", "content", "body");
            m.file_name = User.PickStr(d, "file_name", "filename");
            m.file_path = User.PickStr(d, "file_path", "path", "url");
            m.file_size = Json.Long(d, "file_size");
            m.created_at = User.PickStr(d, "created_at", "time", "at");
            m.quote_id = User.PickInt(d, "quote_id");
            m.quote_text = User.PickStr(d, "quote_text");
            m.quote_who = User.PickStr(d, "quote_who");
            m.p2p = User.PickStr(d, "p2p");
            return m;
        }
    }

    public class Friend
    {
        public int user_id;
        public string username = "";
        public string nickname = "";
        public string avatar = "";
        public string bio = "";
        public string remark = "";

        public string DisplayName()
        {
            if (remark != "") return remark;
            if (nickname != "") return nickname;
            string r;
            if (AppState.Remarks.TryGetValue(user_id, out r) && !string.IsNullOrEmpty(r)) return r;
            return username != "" ? username : ("用户" + user_id);
        }

        public string Initial()
        {
            string t = DisplayName().Trim();
            return t.Length != 0 ? t.Substring(0, 1).ToUpperInvariant() : "?";
        }

        public static Friend FromJson(Dictionary<string, object> d)
        {
            var f = new Friend();
            f.user_id = User.PickInt(d, "user_id", "id", "friend_id");
            f.username = User.PickStr(d, "username", "name");
            f.nickname = User.PickStr(d, "nickname", "display_name");
            f.avatar = User.PickStr(d, "avatar", "peer_avatar");
            f.bio = User.PickStr(d, "bio", "signature");
            f.remark = User.PickStr(d, "remark", "alias");
            return f;
        }
    }

    public class FriendRequest
    {
        public int id;
        public int from_id;
        public string from_name = "";
        public string note = "";

        public static FriendRequest FromJson(Dictionary<string, object> d)
        {
            var r = new FriendRequest();
            r.id = User.PickInt(d, "id", "request_id", "req_id");
            r.from_id = User.PickInt(d, "from_id", "user_id");
            r.from_name = User.PickStr(d, "from_name", "username", "nickname", "name");
            r.note = User.PickStr(d, "note", "message", "hello");
            return r;
        }
    }

    public class Post
    {
        public int post_id;
        public int user_id;
        public string author = "";
        public string text = "";
        public string image = "";
        public string created_at = "";
        public int likes;
        public int comments;
        public bool liked;

        public static Post FromJson(Dictionary<string, object> d)
        {
            var p = new Post();
            p.post_id = User.PickInt(d, "post_id", "id");
            p.user_id = User.PickInt(d, "user_id", "author_id");
            p.author = User.PickStr(d, "author", "username", "nickname", "name");
            p.text = User.PickStr(d, "text", "content", "body");
            p.image = User.PickStr(d, "image");
            p.created_at = User.PickStr(d, "created_at", "time", "at");
            p.likes = User.PickInt(d, "likes", "like_count");
            p.comments = User.PickInt(d, "comments", "comment_count");
            p.liked = User.PickBool(d, "liked", "is_liked");
            return p;
        }
    }

    public class HotItem
    {
        public int id;
        public string title = "";
        public string subtitle = "";
        public int heat;

        public static HotItem FromJson(Dictionary<string, object> d)
        {
            var h = new HotItem();
            h.id = User.PickInt(d, "id", "post_id", "channel_id");
            h.title = User.PickStr(d, "title", "name");
            h.subtitle = User.PickStr(d, "subtitle", "desc", "description");
            h.heat = User.PickInt(d, "heat", "hot", "count", "members");
            return h;
        }
    }

    public class UpdateInfo
    {
        public int code;
        public string name = "";
        public string url = "";
        public long size;
        public string sha256 = "";
        public string notes = "";
    }

    public class BootData
    {
        public User Me;
        public readonly List<ChatItem> Chats = new List<ChatItem>();
        public readonly List<Msg> Messages = new List<Msg>();
        public readonly List<FriendRequest> Requests = new List<FriendRequest>();
        public readonly Dictionary<int, string> Remarks = new Dictionary<int, string>();
        public readonly List<int> Blocks = new List<int>();
        public readonly List<Friend> Friends = new List<Friend>();
        public UpdateInfo Release;
    }

    public class PollData
    {
        public readonly List<Msg> Messages = new List<Msg>();
        public readonly List<int> Recalled = new List<int>();
        public List<ChatItem> Chats;   // null = 响应里没有 chats 字段
    }
}
