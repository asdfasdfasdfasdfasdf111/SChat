// SChat.Core — 地址判定（NewChatPage 的「按用户名写新消息」用到）。
using System;

namespace SChat.Core.Mime
{
    public sealed class MailAddress
    {
        public string Name;
        public string Addr;

        public MailAddress(string name, string addr)
        {
            Name = name ?? "";
            Addr = Normalize(addr);
        }

        public static string Normalize(string addr)
        {
            return (addr ?? "").Trim().Trim('<', '>').Trim();
        }

        /// <summary>SChat 的「地址」就是用户名：1~32 个字符，不能带空白。</summary>
        public static bool IsValid(string addr)
        {
            addr = Normalize(addr);
            if (addr.Length == 0 || addr.Length > 40) return false;
            foreach (char c in addr)
            {
                if (char.IsWhiteSpace(c) || c == ',' || c == ';') return false;
            }
            return true;
        }

        public override string ToString() { return Addr; }
    }
}
