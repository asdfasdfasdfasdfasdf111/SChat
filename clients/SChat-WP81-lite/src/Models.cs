using System;
using System.Collections.Generic;

namespace SChat
{
    // 与 Android ChatApi.kt 的 JSON 契约一一对应（snake_case 由 SimpleJson 直接按名取值）
    public class User
    {
        public int user_id;
        public string username;
        public string nickname;
        public string avatar;
        public string last_seen;
    }

    public class Chat
    {
        public int conv_id;
        public string kind;          // single / group / bot
        public string title;
        public string avatar;
        public string last_text;
        public string last_kind;
        public string last_at;
        public int unread;
        public int peer_id;
    }

    public class Message
    {
        public int msg_id;
        public int conv_id;
        public int from_id;
        public string from_name;
        public string kind;          // text / image / file / system
        public string text;
        public string file_name;
        public long file_size;
        public string file_path;
        public int p2p;
        public int quote_id;
        public string quote_text;
        public string quote_who;
        public string created_at;
        public bool mine;
    }

    public class Session
    {
        public string token;
        public int user_id;
        public string nickname;
    }
}
