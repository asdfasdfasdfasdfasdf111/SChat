using System;
using System.Collections.Generic;

namespace SChat
{
    // ---------- 领域模型：与 Android / 后端 touch.php 契约一致（snake_case JSON 按名取值） ----------
    // 各 action 返回键在不同版本可能略有差异，解析时做了多键兼容；缺的字段给默认值。

    // 会话（action=chats / sync）
    public class ChatItem
    {
        public int conv_id;
        public string kind = "single";   // single / group / channel
        public string title = "";
        public string last_text = "";
        public string last_kind = "text";
        public string last_at = "";
        public int unread;
        public int peer_id;
        public bool pinned;
        public bool muted;

        public string Initial()
        {
            if (string.IsNullOrEmpty(title)) return "?";
            var t = title.Trim();
            return t.Length == 0 ? "?" : t.Substring(0, 1).ToUpperInvariant();
        }

        public static ChatItem FromJson(Dictionary<string, object> d)
        {
            var c = new ChatItem();
            c.conv_id = PickInt(d, "conv_id", "id");
            c.kind = PickStr(d, "kind", "type"); if (c.kind == "") c.kind = "single";
            c.title = PickStr(d, "title", "name");
            c.last_text = PickStr(d, "last_text", "last", "preview");
            c.last_kind = PickStr(d, "last_kind"); if (c.last_kind == "") c.last_kind = "text";
            c.last_at = PickStr(d, "last_at", "last_time", "updated_at");
            c.unread = PickInt(d, "unread", "unread_count");
            c.peer_id = PickInt(d, "peer_id", "user_id");
            c.pinned = PickBool(d, "pinned", "is_pinned");
            c.muted = PickBool(d, "muted", "is_muted");
            return c;
        }

        internal static string PickStr(Dictionary<string, object> d, params string[] keys)
        {
            foreach (var k in keys) { var s = Json.Str(d, k); if (s != "") return s; }
            return "";
        }
        internal static int PickInt(Dictionary<string, object> d, params string[] keys)
        {
            foreach (var k in keys) { int v = Json.Int(d, k); if (v != 0) return v; }
            return 0;
        }
        internal static bool PickBool(Dictionary<string, object> d, params string[] keys)
        {
            foreach (var k in keys) { if (d.ContainsKey(k) && Json.Bool(d, k)) return true; }
            return false;
        }
    }

    // 消息（action=sync&since=N）
    public class Msg
    {
        public int msg_id;
        public int conv_id;
        public int from_id;
        public string from_name = "";
        public string kind = "text";     // text / photo / file / voice / system
        public string text = "";
        public string file_name = "";
        public long file_size;
        public string created_at = "";

        public bool Mine() { return Api.Me != null && from_id == Api.Me.id; }

        // 气泡正文：text 完整显示；photo/file/voice/system 降级为占位标签（WP8.1 端不做图片加载/文件下载/语音播放）
        public string DisplayText()
        {
            switch (kind)
            {
                case "text": return text;
                case "photo": return "[图片]";
                case "image": return "[图片]";
                case "file": return "📎 " + (file_name != "" ? file_name : "文件");
                case "voice": return "🎤 语音";
                case "audio": return "🎤 语音";
                case "system": return text;
                default: return text != "" ? text : "[" + kind + "]";
            }
        }

        public static Msg FromJson(Dictionary<string, object> d)
        {
            var m = new Msg();
            m.msg_id = ChatItem.PickInt(d, "msg_id", "id");
            m.conv_id = ChatItem.PickInt(d, "conv_id");
            m.from_id = ChatItem.PickInt(d, "from_id", "user_id", "sender_id");
            m.from_name = ChatItem.PickStr(d, "from_name", "sender", "username", "nickname");
            m.kind = ChatItem.PickStr(d, "kind", "type"); if (m.kind == "") m.kind = "text";
            m.text = ChatItem.PickStr(d, "text", "content", "body");
            m.file_name = ChatItem.PickStr(d, "file_name", "filename");
            m.file_size = Json.Long(d, "file_size");
            m.created_at = ChatItem.PickStr(d, "created_at", "time", "at");
            return m;
        }
    }

    // 联系人/好友（action=friends / find）
    public class Friend
    {
        public int user_id;
        public string username = "";
        public string nickname = "";
        public string bio = "";
        public string remark = "";

        public string DisplayName()
        {
            if (remark != "") return remark;
            if (nickname != "") return nickname;
            if (Api.Remarks.ContainsKey(user_id) && !string.IsNullOrEmpty(Api.Remarks[user_id])) return Api.Remarks[user_id];
            return username != "" ? username : ("用户" + user_id);
        }

        public string Initial()
        {
            var n = DisplayName().Trim();
            return n.Length == 0 ? "?" : n.Substring(0, 1).ToUpperInvariant();
        }

        public static Friend FromJson(Dictionary<string, object> d)
        {
            var f = new Friend();
            f.user_id = ChatItem.PickInt(d, "user_id", "id", "friend_id");
            f.username = ChatItem.PickStr(d, "username", "name");
            f.nickname = ChatItem.PickStr(d, "nickname", "display_name");
            f.bio = ChatItem.PickStr(d, "bio", "signature");
            f.remark = ChatItem.PickStr(d, "remark", "alias");
            return f;
        }
    }

    // 好友申请（action=requests）
    public class FriendRequest
    {
        public int id;
        public int from_id;
        public string from_name = "";
        public string note = "";

        public static FriendRequest FromJson(Dictionary<string, object> d)
        {
            var r = new FriendRequest();
            r.id = ChatItem.PickInt(d, "id", "request_id", "req_id");
            r.from_id = ChatItem.PickInt(d, "from_id", "user_id");
            r.from_name = ChatItem.PickStr(d, "from_name", "username", "nickname", "name");
            r.note = ChatItem.PickStr(d, "note", "message", "hello");
            return r;
        }
    }

    // 公共频道条目（action=hot）
    public class HotItem
    {
        public int id;
        public string title = "";
        public string subtitle = "";
        public int heat;

        public static HotItem FromJson(Dictionary<string, object> d)
        {
            var h = new HotItem();
            h.id = ChatItem.PickInt(d, "id", "post_id", "channel_id");
            h.title = ChatItem.PickStr(d, "title", "name");
            h.subtitle = ChatItem.PickStr(d, "subtitle", "desc", "description");
            h.heat = ChatItem.PickInt(d, "heat", "hot", "count", "members");
            return h;
        }
    }

    // 动态（action=posts）
    public class Post
    {
        public int post_id;
        public int user_id;
        public string author = "";
        public string text = "";
        public string created_at = "";
        public int likes;
        public int comments;
        public bool liked;

        public static Post FromJson(Dictionary<string, object> d)
        {
            var p = new Post();
            p.post_id = ChatItem.PickInt(d, "post_id", "id");
            p.user_id = ChatItem.PickInt(d, "user_id", "author_id");
            p.author = ChatItem.PickStr(d, "author", "username", "nickname", "name");
            p.text = ChatItem.PickStr(d, "text", "content", "body");
            p.created_at = ChatItem.PickStr(d, "created_at", "time", "at");
            p.likes = ChatItem.PickInt(d, "likes", "like_count");
            p.comments = ChatItem.PickInt(d, "comments", "comment_count");
            p.liked = ChatItem.PickBool(d, "liked", "is_liked");
            return p;
        }
    }
}
