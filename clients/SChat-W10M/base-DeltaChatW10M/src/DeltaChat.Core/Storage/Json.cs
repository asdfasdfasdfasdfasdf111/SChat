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

// A small JSON reader and writer, and explicit mappings for the store's records. No
// reflection: the UWP runtime below 16299 trips over the static fields of the usual
// libraries in debug builds, and .NET Native needs directives for anything reached by
// reflection. Spelling each field out once is cheaper than either.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DeltaChat.Core.Model;

namespace DeltaChat.Core.Storage
{
    // A parsed value is string, double, bool, null, List<object> or Dictionary<string, object>.
    public static class Json
    {
        // ---------------------------------------------------------------- write
        public static void Write(StringBuilder sb, object v)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { WriteString(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is int) { sb.Append(((int)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is uint) { sb.Append(((uint)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is long) { sb.Append(((long)v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is double) { sb.Append(((double)v).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (v is DateTime) { WriteString(sb, ((DateTime)v).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)); return; }
            if (v is byte[]) { WriteString(sb, Convert.ToBase64String((byte[])v)); return; }
            if (v is Enum) { sb.Append(Convert.ToInt64(v).ToString(CultureInfo.InvariantCulture)); return; }
            Dictionary<string, object> obj = v as Dictionary<string, object>;
            if (obj != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in obj)
                {
                    if (kv.Value == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    WriteString(sb, kv.Key);
                    sb.Append(':');
                    Write(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }
            System.Collections.IEnumerable list = v as System.Collections.IEnumerable;
            if (list != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, item);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, v.ToString());
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public static string Serialize(object v)
        {
            StringBuilder sb = new StringBuilder();
            Write(sb, v);
            return sb.ToString();
        }

        // ----------------------------------------------------------------- read
        public static object Parse(string s)
        {
            int pos = 0;
            object v = ParseValue(s, ref pos);
            return v;
        }

        static void SkipWs(string s, ref int pos)
        {
            while (pos < s.Length && (s[pos] == ' ' || s[pos] == '\t' || s[pos] == '\r' || s[pos] == '\n' || s[pos] == '﻿')) pos++;
        }

        static object ParseValue(string s, ref int pos)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length) throw new FormatException("Unexpected end of JSON.");
            char c = s[pos];
            if (c == '{')
            {
                pos++;
                Dictionary<string, object> obj = new Dictionary<string, object>();
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == '}') { pos++; return obj; }
                while (true)
                {
                    SkipWs(s, ref pos);
                    string key = ParseString(s, ref pos);
                    SkipWs(s, ref pos);
                    if (s[pos] != ':') throw new FormatException("Expected ':' in JSON.");
                    pos++;
                    obj[key] = ParseValue(s, ref pos);
                    SkipWs(s, ref pos);
                    if (s[pos] == ',') { pos++; continue; }
                    if (s[pos] == '}') { pos++; return obj; }
                    throw new FormatException("Expected ',' or '}' in JSON.");
                }
            }
            if (c == '[')
            {
                pos++;
                List<object> list = new List<object>();
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == ']') { pos++; return list; }
                while (true)
                {
                    list.Add(ParseValue(s, ref pos));
                    SkipWs(s, ref pos);
                    if (s[pos] == ',') { pos++; continue; }
                    if (s[pos] == ']') { pos++; return list; }
                    throw new FormatException("Expected ',' or ']' in JSON.");
                }
            }
            if (c == '"') return ParseString(s, ref pos);
            if (s.Length - pos >= 4 && string.CompareOrdinal(s, pos, "true", 0, 4) == 0) { pos += 4; return true; }
            if (s.Length - pos >= 5 && string.CompareOrdinal(s, pos, "false", 0, 5) == 0) { pos += 5; return false; }
            if (s.Length - pos >= 4 && string.CompareOrdinal(s, pos, "null", 0, 4) == 0) { pos += 4; return null; }
            int start = pos;
            while (pos < s.Length && "+-0123456789.eE".IndexOf(s[pos]) >= 0) pos++;
            if (pos == start) throw new FormatException("Unexpected character in JSON.");
            return double.Parse(s.Substring(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string ParseString(string s, ref int pos)
        {
            if (s[pos] != '"') throw new FormatException("Expected string in JSON.");
            pos++;
            StringBuilder sb = new StringBuilder();
            while (pos < s.Length)
            {
                char c = s[pos++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[pos++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        sb.Append((char)int.Parse(s.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        pos += 4;
                        break;
                    default: sb.Append(e); break;
                }
            }
            throw new FormatException("Unterminated string in JSON.");
        }

        // --------------------------------------------------------------- access
        public static string Str(Dictionary<string, object> o, string key, string def = "")
        {
            object v;
            if (!o.TryGetValue(key, out v) || v == null) return def;
            return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static long Num(Dictionary<string, object> o, string key, long def = 0)
        {
            object v;
            if (!o.TryGetValue(key, out v) || v == null) return def;
            if (v is double) return (long)(double)v;
            if (v is bool) return (bool)v ? 1 : 0;
            long n;
            return long.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : def;
        }

        public static bool Bool(Dictionary<string, object> o, string key, bool def = false)
        {
            object v;
            if (!o.TryGetValue(key, out v) || v == null) return def;
            if (v is bool) return (bool)v;
            return Num(o, key, def ? 1 : 0) != 0;
        }

        public static DateTime Time(Dictionary<string, object> o, string key)
        {
            string s = Str(o, key, null);
            DateTime t;
            if (s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t))
                return DateTime.SpecifyKind(t, DateTimeKind.Utc);
            return DateTime.MinValue;
        }

        public static byte[] Bytes(Dictionary<string, object> o, string key)
        {
            string s = Str(o, key, null);
            if (string.IsNullOrEmpty(s)) return null;
            try { return Convert.FromBase64String(s); } catch (FormatException) { return null; }
        }

        public static List<object> List(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) ? v as List<object> ?? new List<object>() : new List<object>();
        }

        public static Dictionary<string, object> Obj(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        public static List<uint> UIntList(Dictionary<string, object> o, string key)
        {
            List<uint> r = new List<uint>();
            foreach (object item in List(o, key)) if (item is double) r.Add((uint)(double)item);
            return r;
        }

        // Nulls and defaults are left out to keep the files small.
        static void Put(Dictionary<string, object> o, string key, object v)
        {
            if (v == null) return;
            if (v is string && ((string)v).Length == 0) return;
            if (v is bool && !(bool)v) return;
            if (v is int && (int)v == 0) return;
            if (v is uint && (uint)v == 0) return;
            if (v is long && (long)v == 0) return;
            if (v is DateTime && (DateTime)v == DateTime.MinValue) return;
            o[key] = v;
        }
    }

    // The records, each way.
    public static class JsonModel
    {
        public static Dictionary<string, object> Of(Contact c)
        {
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["Id"] = c.Id;
            o["Addr"] = c.Addr;
            Set(o, "Name", c.Name); Set(o, "AuthName", c.AuthName); Set(o, "Origin", (int)c.Origin); Set(o, "Blocked", c.Blocked);
            Set(o, "Avatar", c.Avatar); Set(o, "Status", c.Status); Set(o, "LastSeen", c.LastSeen); Set(o, "IsVerified", c.IsVerified);
            return o;
        }

        public static Contact Contact(Dictionary<string, object> o)
        {
            return new Contact
            {
                Id = (uint)Json.Num(o, "Id"), Addr = Json.Str(o, "Addr"), Name = Json.Str(o, "Name"), AuthName = Json.Str(o, "AuthName"),
                Origin = (ContactOrigin)Json.Num(o, "Origin"), Blocked = Json.Bool(o, "Blocked"), Avatar = Json.Str(o, "Avatar", null),
                Status = Json.Str(o, "Status"), LastSeen = Json.Time(o, "LastSeen"), IsVerified = Json.Bool(o, "IsVerified"),
            };
        }

        public static Dictionary<string, object> Of(Chat c)
        {
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["Id"] = c.Id;
            o["Type"] = (int)c.Type;
            Set(o, "Name", c.Name); Set(o, "GrpId", c.GrpId); o["Members"] = c.Members; Set(o, "Visibility", (int)c.Visibility);
            Set(o, "Blocked", (int)c.Blocked); Set(o, "IsProtected", c.IsProtected); Set(o, "Avatar", c.Avatar); Set(o, "Created", c.Created);
            Set(o, "Draft", c.Draft); Set(o, "IsMuted", c.IsMuted); Set(o, "LastSubject", c.LastSubject);
            return o;
        }

        public static Chat Chat(Dictionary<string, object> o)
        {
            return new Chat
            {
                Id = (uint)Json.Num(o, "Id"), Type = (ChatType)Json.Num(o, "Type"), Name = Json.Str(o, "Name"), GrpId = Json.Str(o, "GrpId"),
                Members = Json.UIntList(o, "Members"), Visibility = (ChatVisibility)Json.Num(o, "Visibility"), Blocked = (Blocked)Json.Num(o, "Blocked"),
                IsProtected = Json.Bool(o, "IsProtected"), Avatar = Json.Str(o, "Avatar", null), Created = Json.Time(o, "Created"),
                Draft = Json.Str(o, "Draft"), IsMuted = Json.Bool(o, "IsMuted"), LastSubject = Json.Str(o, "LastSubject"),
            };
        }

        public static Dictionary<string, object> Of(Msg m)
        {
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["Id"] = m.Id;
            o["ChatId"] = m.ChatId;
            o["FromId"] = m.FromId;
            Set(o, "Timestamp", m.Timestamp); Set(o, "TimestampRcvd", m.TimestampRcvd); Set(o, "SortTime", m.SortTime);
            o["State"] = (int)m.State;
            Set(o, "ViewType", (int)m.ViewType); Set(o, "Text", m.Text); Set(o, "Subject", m.Subject); Set(o, "RfcMsgId", m.RfcMsgId);
            Set(o, "InReplyTo", m.InReplyTo); Set(o, "File", m.File); Set(o, "FileName", m.FileName); Set(o, "FileMime", m.FileMime);
            Set(o, "FileBytes", m.FileBytes); Set(o, "Duration", m.Duration); Set(o, "IsEncrypted", m.IsEncrypted); Set(o, "IsSigned", m.IsSigned);
            Set(o, "IsForwarded", m.IsForwarded); Set(o, "IsInfo", m.IsInfo); Set(o, "IsSetupMessage", m.IsSetupMessage); Set(o, "Hidden", m.Hidden);
            Set(o, "IsBot", m.IsBot); Set(o, "QuoteText", m.QuoteText); Set(o, "QuoteMsgId", m.QuoteMsgId); Set(o, "Error", m.Error);
            Set(o, "MdnRequested", m.MdnRequested); Set(o, "MdnSent", m.MdnSent); Set(o, "ServerUid", m.ServerUid); Set(o, "ServerFolder", m.ServerFolder);
            Set(o, "OriginalSender", m.OriginalSender);
            if (m.Reactions != null && m.Reactions.Count > 0)
            {
                Dictionary<string, object> r = new Dictionary<string, object>();
                foreach (KeyValuePair<uint, string> kv in m.Reactions) r[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
                o["Reactions"] = r;
            }
            return o;
        }

        public static Msg Msg(Dictionary<string, object> o)
        {
            Msg m = new Msg
            {
                Id = (uint)Json.Num(o, "Id"), ChatId = (uint)Json.Num(o, "ChatId"), FromId = (uint)Json.Num(o, "FromId"),
                Timestamp = Json.Time(o, "Timestamp"), TimestampRcvd = Json.Time(o, "TimestampRcvd"), SortTime = Json.Time(o, "SortTime"),
                State = (MsgState)Json.Num(o, "State"), ViewType = (ViewType)Json.Num(o, "ViewType", (int)ViewType.Text),
                Text = Json.Str(o, "Text"), Subject = Json.Str(o, "Subject"), RfcMsgId = Json.Str(o, "RfcMsgId"), InReplyTo = Json.Str(o, "InReplyTo"),
                File = Json.Str(o, "File", null), FileName = Json.Str(o, "FileName", null), FileMime = Json.Str(o, "FileMime", null),
                FileBytes = Json.Num(o, "FileBytes"), Duration = (int)Json.Num(o, "Duration"), IsEncrypted = Json.Bool(o, "IsEncrypted"),
                IsSigned = Json.Bool(o, "IsSigned"), IsForwarded = Json.Bool(o, "IsForwarded"), IsInfo = Json.Bool(o, "IsInfo"),
                IsSetupMessage = Json.Bool(o, "IsSetupMessage"), Hidden = Json.Bool(o, "Hidden"), IsBot = Json.Bool(o, "IsBot"),
                QuoteText = Json.Str(o, "QuoteText", null), QuoteMsgId = (uint)Json.Num(o, "QuoteMsgId"), Error = Json.Str(o, "Error", null),
                MdnRequested = Json.Bool(o, "MdnRequested"), MdnSent = Json.Bool(o, "MdnSent"), ServerUid = Json.Num(o, "ServerUid"),
                ServerFolder = Json.Str(o, "ServerFolder", null), OriginalSender = Json.Str(o, "OriginalSender", null),
            };
            Dictionary<string, object> r = Json.Obj(o, "Reactions");
            if (r != null)
                foreach (KeyValuePair<string, object> kv in r)
                {
                    uint id;
                    if (uint.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && kv.Value is string) m.Reactions[id] = (string)kv.Value;
                }
            return m;
        }

        public static Dictionary<string, object> Of(Peerstate p)
        {
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["Addr"] = p.Addr;
            Set(o, "LastSeen", p.LastSeen); Set(o, "LastSeenAutocrypt", p.LastSeenAutocrypt); Set(o, "Prefer", (int)p.Prefer);
            Set(o, "PublicKey", p.PublicKey); Set(o, "PublicKeyFingerprint", p.PublicKeyFingerprint); Set(o, "GossipKey", p.GossipKey);
            Set(o, "GossipTimestamp", p.GossipTimestamp); Set(o, "GossipKeyFingerprint", p.GossipKeyFingerprint); Set(o, "VerifiedKey", p.VerifiedKey);
            Set(o, "VerifiedKeyFingerprint", p.VerifiedKeyFingerprint); Set(o, "Verifier", p.Verifier); Set(o, "BackwardVerified", p.BackwardVerified);
            return o;
        }

        public static Peerstate Peerstate(Dictionary<string, object> o)
        {
            return new Peerstate
            {
                Addr = Json.Str(o, "Addr"), LastSeen = Json.Time(o, "LastSeen"), LastSeenAutocrypt = Json.Time(o, "LastSeenAutocrypt"),
                Prefer = (PreferEncrypt)Json.Num(o, "Prefer"), PublicKey = Json.Bytes(o, "PublicKey"), PublicKeyFingerprint = Json.Str(o, "PublicKeyFingerprint", null),
                GossipKey = Json.Bytes(o, "GossipKey"), GossipTimestamp = Json.Time(o, "GossipTimestamp"), GossipKeyFingerprint = Json.Str(o, "GossipKeyFingerprint", null),
                VerifiedKey = Json.Bytes(o, "VerifiedKey"), VerifiedKeyFingerprint = Json.Str(o, "VerifiedKeyFingerprint", null),
                Verifier = Json.Str(o, "Verifier"), BackwardVerified = Json.Bool(o, "BackwardVerified"),
            };
        }

        public static Dictionary<string, object> Of(Token t)
        {
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["Namespace"] = t.Namespace; Set(o, "ChatId", t.ChatId); o["Value"] = t.Value; Set(o, "Created", t.Created);
            return o;
        }

        public static Token Token(Dictionary<string, object> o)
        {
            return new Token { Namespace = Json.Str(o, "Namespace"), ChatId = (uint)Json.Num(o, "ChatId"), Value = Json.Str(o, "Value"), Created = Json.Time(o, "Created") };
        }

        public static Dictionary<string, object> Of(SmtpJob j)
        {
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["Id"] = j.Id; Set(o, "MsgId", j.MsgId); o["From"] = j.From; o["Recipients"] = j.Recipients; o["BodyBlob"] = j.BodyBlob;
            Set(o, "Attempts", j.Attempts); Set(o, "NextTry", j.NextTry); Set(o, "Kind", j.Kind); Set(o, "LastError", j.LastError);
            return o;
        }

        public static SmtpJob SmtpJob(Dictionary<string, object> o)
        {
            SmtpJob j = new SmtpJob
            {
                Id = (uint)Json.Num(o, "Id"), MsgId = (uint)Json.Num(o, "MsgId"), From = Json.Str(o, "From"), BodyBlob = Json.Str(o, "BodyBlob"),
                Attempts = (int)Json.Num(o, "Attempts"), NextTry = Json.Time(o, "NextTry"), Kind = Json.Str(o, "Kind", "msg"), LastError = Json.Str(o, "LastError", null),
            };
            foreach (object r in Json.List(o, "Recipients")) if (r is string) j.Recipients.Add((string)r);
            return j;
        }

        static void Set(Dictionary<string, object> o, string key, object v)
        {
            if (v == null) return;
            if (v is string && ((string)v).Length == 0) return;
            if (v is bool && !(bool)v) return;
            if (v is int && (int)v == 0) return;
            if (v is uint && (uint)v == 0) return;
            if (v is long && (long)v == 0) return;
            if (v is DateTime && (DateTime)v == DateTime.MinValue) return;
            o[key] = v;
        }
    }
}
