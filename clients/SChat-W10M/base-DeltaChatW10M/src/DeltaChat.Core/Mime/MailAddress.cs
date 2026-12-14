// DeltaChat for Windows 10 Mobile - a Delta Chat client built on the Miranda NG DeltaChat protocol.
// Copyright (C) 2026
//
// This program is free software; you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation; either version 2 of the License, or (at your option) any later
// version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program; see the LICENSE file. If not, see <https://www.gnu.org/licenses/>.

// Address headers: "Display Name" <user@host>, bare addresses, comma lists, and the group
// syntax, read leniently. Addresses are normalised to lower case for comparison, as
// deltachat-core's addr_normalize does, because the same person arrives spelled several
// ways over a long conversation.
using System;
using System.Collections.Generic;
using System.Text;

namespace DeltaChat.Core.Mime
{
    public sealed class MailAddress
    {
        public string Name;               // decoded display name, may be empty
        public string Addr;               // normalised address

        public MailAddress(string name, string addr)
        {
            Name = name ?? "";
            Addr = Normalize(addr);
        }

        public static string Normalize(string addr)
        {
            return (addr ?? "").Trim().Trim('<', '>').Trim().ToLowerInvariant();
        }

        public static bool IsValid(string addr)
        {
            addr = Normalize(addr);
            int at = addr.IndexOf('@');
            if (at <= 0 || at != addr.LastIndexOf('@') || at == addr.Length - 1) return false;
            foreach (char c in addr) if (c <= ' ' || c == ',' || c == ';' || c == '"' || c == '(' || c == ')') return false;
            return addr.IndexOf('.', at) > at || addr.EndsWith("localhost", StringComparison.Ordinal);
        }

        public string Domain
        {
            get
            {
                int at = Addr.IndexOf('@');
                return at < 0 ? "" : Addr.Substring(at + 1);
            }
        }

        public override string ToString()
        {
            return string.IsNullOrEmpty(Name) ? Addr : MimeCodec.EncodePhrase(Name) + " <" + Addr + ">";
        }

        public static string FormatList(IList<MailAddress> list)
        {
            StringBuilder sb = new StringBuilder();
            foreach (MailAddress a in list)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(a.ToString());
            }
            return sb.ToString();
        }

        public static MailAddress ParseOne(string s)
        {
            List<MailAddress> l = ParseList(s);
            return l.Count > 0 ? l[0] : null;
        }

        public static List<MailAddress> ParseList(string header)
        {
            List<MailAddress> list = new List<MailAddress>();
            if (string.IsNullOrEmpty(header)) return list;

            // Group syntax "name: a, b;" - drop the group name, keep the members.
            foreach (string rawItem in MimeCodec.SplitUnquoted(header, ','))
            {
                string item = rawItem.Trim();
                if (item.Length == 0) continue;
                int colon = IndexOfUnquoted(item, ':');
                if (colon >= 0 && IndexOfUnquoted(item, '<') > colon || colon >= 0 && item.IndexOf('@') > colon)
                    item = item.Substring(colon + 1).Trim();
                if (item.EndsWith(";", StringComparison.Ordinal)) item = item.Substring(0, item.Length - 1).Trim();
                if (item.Length == 0) continue;

                MailAddress a = ParseMailbox(item);
                if (a != null && a.Addr.IndexOf('@') > 0) list.Add(a);
            }
            return list;
        }

        static MailAddress ParseMailbox(string item)
        {
            int lt = IndexOfUnquoted(item, '<');
            if (lt >= 0)
            {
                int gt = item.IndexOf('>', lt);
                string addr = gt > lt ? item.Substring(lt + 1, gt - lt - 1) : item.Substring(lt + 1);
                string name = item.Substring(0, lt).Trim();
                // Route addresses "<@a,@b:user@host>" - keep the mailbox.
                int routeColon = addr.LastIndexOf(':');
                if (addr.StartsWith("@", StringComparison.Ordinal) && routeColon > 0) addr = addr.Substring(routeColon + 1);
                name = StripComments(name);
                if (name.Length >= 2 && name[0] == '"') name = MimeCodec.Unquote(name);
                return new MailAddress(MimeCodec.DecodeHeaderText(name).Trim(), addr);
            }
            // "user@host (Name)" or bare.
            string comment = "";
            int paren = item.IndexOf('(');
            if (paren >= 0)
            {
                int close = item.IndexOf(')', paren);
                comment = close > paren ? item.Substring(paren + 1, close - paren - 1) : "";
                item = item.Remove(paren, (close > paren ? close : item.Length - 1) - paren + 1).Trim();
            }
            return new MailAddress(MimeCodec.DecodeHeaderText(comment).Trim(), item.Trim().Trim('"'));
        }

        static string StripComments(string s)
        {
            StringBuilder sb = new StringBuilder();
            int depth = 0;
            bool quoted = false;
            foreach (char c in s)
            {
                if (quoted) { sb.Append(c); if (c == '"') quoted = false; continue; }
                if (c == '"') { quoted = true; sb.Append(c); continue; }
                if (c == '(') { depth++; continue; }
                if (c == ')') { if (depth > 0) depth--; continue; }
                if (depth == 0) sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        static int IndexOfUnquoted(string s, char ch)
        {
            bool quoted = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (quoted)
                {
                    if (c == '\\') i++;
                    else if (c == '"') quoted = false;
                    continue;
                }
                if (c == '"') quoted = true;
                else if (c == ch) return i;
            }
            return -1;
        }
    }
}
