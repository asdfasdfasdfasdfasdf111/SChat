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

// The encodings mail travels in: quoted-printable and base64 for bodies (RFC 2045),
// encoded words for header text (RFC 2047), and the parameter continuation and charset
// form of RFC 2231 that file names arrive in. Plus RFC 5322 dates, which are parsed by
// hand because senders are creative with them.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DeltaChat.Core.Mime
{
    public static class MimeCodec
    {
        // ---------------------------------------------------------- bodies
        public static byte[] DecodeQuotedPrintable(byte[] d, int offset, int count)
        {
            MemoryStream ms = new MemoryStream(count);
            int end = offset + count;
            for (int i = offset; i < end; i++)
            {
                byte b = d[i];
                if (b == (byte)'=')
                {
                    // Soft line break: "=" followed by optional whitespace and a newline.
                    int j = i + 1;
                    while (j < end && (d[j] == ' ' || d[j] == '\t')) j++;
                    if (j < end && d[j] == '\r') { i = j + 1 < end && d[j + 1] == '\n' ? j + 1 : j; continue; }
                    if (j < end && d[j] == '\n') { i = j; continue; }
                    if (j >= end) { i = end; continue; }
                    int h1 = Hex(d[i + 1 < end ? i + 1 : i]), h2 = i + 2 < end ? Hex(d[i + 2]) : -1;
                    if (i + 2 < end && h1 >= 0 && h2 >= 0)
                    {
                        ms.WriteByte((byte)((h1 << 4) | h2));
                        i += 2;
                    }
                    else ms.WriteByte(b);                      // malformed: keep literally
                }
                else if (b == ' ' || b == '\t')
                {
                    // Trailing whitespace before a line break is padding, not content.
                    int j = i;
                    while (j < end && (d[j] == ' ' || d[j] == '\t')) j++;
                    if (j < end && (d[j] == '\r' || d[j] == '\n')) { i = j - 1; continue; }
                    ms.Write(d, i, j - i);
                    i = j - 1;
                }
                else ms.WriteByte(b);
            }
            return ms.ToArray();
        }

        static int Hex(byte b)
        {
            if (b >= '0' && b <= '9') return b - '0';
            if (b >= 'A' && b <= 'F') return b - 'A' + 10;
            if (b >= 'a' && b <= 'f') return b - 'a' + 10;
            return -1;
        }

        public static byte[] DecodeBase64(byte[] d, int offset, int count)
        {
            // Strip everything that is not base64 (line breaks, stray whitespace) and
            // tolerate missing padding.
            StringBuilder sb = new StringBuilder(count);
            int end = offset + count;
            for (int i = offset; i < end; i++)
            {
                char c = (char)d[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/') sb.Append(c);
                else if (c == '=') break;
            }
            while (sb.Length % 4 != 0) sb.Append('=');
            try { return Convert.FromBase64String(sb.ToString()); }
            catch (FormatException) { return new byte[0]; }
        }

        public static byte[] DecodeBase64(string s)
        {
            byte[] b = Encoding.ASCII.GetBytes(s);
            return DecodeBase64(b, 0, b.Length);
        }

        // Quoted-printable encoding of UTF-8 text for a text/plain body, soft-wrapped at 76.
        public static string EncodeQuotedPrintable(byte[] data)
        {
            StringBuilder sb = new StringBuilder(data.Length * 5 / 4 + 16);
            int lineLen = 0;
            const string hex = "0123456789ABCDEF";
            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];
                if (b == '\r' && i + 1 < data.Length && data[i + 1] == '\n') continue;
                if (b == '\n')
                {
                    // A space or tab must not end a line; encode it if it does.
                    if (sb.Length > 0 && (sb[sb.Length - 1] == ' ' || sb[sb.Length - 1] == '\t'))
                    {
                        char last = sb[sb.Length - 1];
                        sb.Length--;
                        sb.Append('=').Append(hex[last >> 4]).Append(hex[last & 15]);
                    }
                    sb.Append("\r\n");
                    lineLen = 0;
                    continue;
                }
                bool literal = (b >= 33 && b <= 126 && b != '=') || b == ' ' || b == '\t';
                // "From " at the start of a line and a lone "." line are mangled by some
                // transports; a leading dot is escaped by SMTP itself, but be careful anyway.
                if (literal && b == '.' && lineLen == 0 && (i + 1 >= data.Length || data[i + 1] == '\r' || data[i + 1] == '\n')) literal = false;
                int need = literal ? 1 : 3;
                if (lineLen + need > 75)
                {
                    sb.Append("=\r\n");
                    lineLen = 0;
                }
                if (literal) sb.Append((char)b);
                else sb.Append('=').Append(hex[b >> 4]).Append(hex[b & 15]);
                lineLen += need;
            }
            return sb.ToString();
        }

        public static string EncodeBase64Lines(byte[] data)
        {
            string b64 = Convert.ToBase64String(data);
            StringBuilder sb = new StringBuilder(b64.Length + b64.Length / 76 * 2 + 4);
            for (int i = 0; i < b64.Length; i += 76)
                sb.Append(b64, i, Math.Min(76, b64.Length - i)).Append("\r\n");
            return sb.ToString();
        }

        // --------------------------------------------------------- headers
        // RFC 2047 encoded words: =?charset?B|Q?text?=. Adjacent words separated only by
        // whitespace are joined without the whitespace, as the RFC requires.
        public static string DecodeHeaderText(string s)
        {
            if (s == null || s.IndexOf("=?", StringComparison.Ordinal) < 0) return s;
            StringBuilder outp = new StringBuilder();
            int pos = 0;
            bool lastWasWord = false;
            while (pos < s.Length)
            {
                int start = s.IndexOf("=?", pos, StringComparison.Ordinal);
                if (start < 0)
                {
                    outp.Append(s, pos, s.Length - pos);
                    break;
                }
                int q1 = s.IndexOf('?', start + 2);
                int q2 = q1 < 0 ? -1 : s.IndexOf('?', q1 + 1);
                int end = q2 < 0 ? -1 : s.IndexOf("?=", q2 + 1, StringComparison.Ordinal);
                if (q1 < 0 || q2 < 0 || end < 0 || q2 != q1 + 2)
                {
                    outp.Append(s, pos, start + 2 - pos);
                    pos = start + 2;
                    lastWasWord = false;
                    continue;
                }
                string between = s.Substring(pos, start - pos);
                if (!(lastWasWord && between.Trim().Length == 0)) outp.Append(between);

                string charset = s.Substring(start + 2, q1 - start - 2);
                int star = charset.IndexOf('*');                  // RFC 2231 language tag
                if (star >= 0) charset = charset.Substring(0, star);
                char enc = char.ToUpperInvariant(s[q1 + 1]);
                string text = s.Substring(q2 + 1, end - q2 - 1);
                byte[] bytes;
                if (enc == 'B') bytes = DecodeBase64(text);
                else
                {
                    byte[] raw = Encoding.ASCII.GetBytes(text.Replace('_', ' '));
                    bytes = DecodeQuotedPrintable(raw, 0, raw.Length);
                }
                outp.Append(Charsets.Decode(bytes, charset));
                pos = end + 2;
                lastWasWord = true;
            }
            return outp.ToString();
        }

        // Encodes header text as UTF-8 "B" words when it contains anything outside ASCII,
        // each word short enough to keep a folded line under 76 characters.
        public static string EncodeHeaderText(string s)
        {
            if (s == null) return "";
            bool ascii = true;
            foreach (char c in s) if (c > 126 || c < 32 && c != '\t') { ascii = false; break; }
            if (ascii) return s;
            byte[] bytes = Encoding.UTF8.GetBytes(s);
            StringBuilder sb = new StringBuilder();
            int pos = 0;
            while (pos < bytes.Length)
            {
                // Up to 45 bytes per word, and never split inside a UTF-8 sequence.
                int n = Math.Min(45, bytes.Length - pos);
                while (n > 1 && pos + n < bytes.Length && (bytes[pos + n] & 0xC0) == 0x80) n--;
                if (sb.Length > 0) sb.Append("\r\n ");
                sb.Append("=?utf-8?B?").Append(Convert.ToBase64String(bytes, pos, n)).Append("?=");
                pos += n;
            }
            return sb.ToString();
        }

        // The display name half of an address header: quoted when it needs quoting,
        // encoded when it is not ASCII.
        public static string EncodePhrase(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            bool ascii = true;
            foreach (char c in name) if (c > 126 || c < 32) { ascii = false; break; }
            if (!ascii) return EncodeHeaderText(name);
            bool needsQuote = false;
            foreach (char c in name)
                if ("()<>[]:;@\\,.\"".IndexOf(c) >= 0) { needsQuote = true; break; }
            if (!needsQuote) return name;
            return "\"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        // ------------------------------------------------------- parameters
        // Reads the parameters of a structured header ("text/plain; charset=utf-8"), joining
        // RFC 2231 continuations (name*0=, name*1=) and decoding its charset'lang'%xx form.
        public static Dictionary<string, string> ParseParameters(string value, out string mainValue)
        {
            Dictionary<string, string> p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            mainValue = "";
            if (value == null) return p;
            List<string> parts = SplitUnquoted(value, ';');
            if (parts.Count == 0) return p;
            mainValue = parts[0].Trim();

            SortedDictionary<int, string> segs = null;
            Dictionary<string, SortedDictionary<int, string>> continued = new Dictionary<string, SortedDictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, bool> extended = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            for (int i = 1; i < parts.Count; i++)
            {
                string part = parts[i].Trim();
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string name = part.Substring(0, eq).Trim();
                string val = part.Substring(eq + 1).Trim();
                bool ext = false;
                int section = -1;
                if (name.EndsWith("*", StringComparison.Ordinal)) { ext = true; name = name.Substring(0, name.Length - 1); }
                int star = name.IndexOf('*');
                if (star > 0)
                {
                    int.TryParse(name.Substring(star + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out section);
                    name = name.Substring(0, star);
                }
                if (val.Length >= 2 && val[0] == '"' && val[val.Length - 1] == '"')
                    val = Unquote(val);
                if (section >= 0)
                {
                    if (!continued.TryGetValue(name, out segs)) continued[name] = segs = new SortedDictionary<int, string>();
                    segs[section] = val;
                    if (ext && section == 0) extended[name] = true;
                    else if (ext) segs[section] = PercentDecodeRaw(val);   // later sections carry no charset prefix
                }
                else
                {
                    p[name] = ext ? DecodeExtended(val) : DecodeHeaderText(val);
                }
            }
            foreach (KeyValuePair<string, SortedDictionary<int, string>> kv in continued)
            {
                StringBuilder sb = new StringBuilder();
                foreach (string s in kv.Value.Values) sb.Append(s);
                bool ext;
                p[kv.Key] = extended.TryGetValue(kv.Key, out ext) && ext ? DecodeExtended(sb.ToString()) : DecodeHeaderText(sb.ToString());
            }
            return p;
        }

        // charset'language'%E2%80%A6 : the encoded form of RFC 2231.
        static string DecodeExtended(string v)
        {
            int a = v.IndexOf('\''), b = a < 0 ? -1 : v.IndexOf('\'', a + 1);
            string charset = "utf-8";
            string data = v;
            if (a >= 0 && b > a)
            {
                charset = v.Substring(0, a);
                data = v.Substring(b + 1);
            }
            MemoryStream ms = new MemoryStream();
            for (int i = 0; i < data.Length; i++)
            {
                if (data[i] == '%' && i + 2 < data.Length)
                {
                    int h1 = Hex((byte)data[i + 1]), h2 = Hex((byte)data[i + 2]);
                    if (h1 >= 0 && h2 >= 0) { ms.WriteByte((byte)((h1 << 4) | h2)); i += 2; continue; }
                }
                ms.WriteByte((byte)data[i]);
            }
            return Charsets.Decode(ms.ToArray(), charset);
        }

        static string PercentDecodeRaw(string v)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i] == '%' && i + 2 < v.Length)
                {
                    int h1 = Hex((byte)v[i + 1]), h2 = Hex((byte)v[i + 2]);
                    if (h1 >= 0 && h2 >= 0) { sb.Append((char)((h1 << 4) | h2)); i += 2; continue; }
                }
                sb.Append(v[i]);
            }
            return sb.ToString();
        }

        public static string Unquote(string v)
        {
            if (v.Length < 2 || v[0] != '"') return v;
            StringBuilder sb = new StringBuilder();
            for (int i = 1; i < v.Length - 1; i++)
            {
                if (v[i] == '\\' && i + 1 < v.Length - 1) i++;
                sb.Append(v[i]);
            }
            return sb.ToString();
        }

        // Splits on a separator that is outside quotes, comments and angle brackets.
        public static List<string> SplitUnquoted(string s, char sep)
        {
            List<string> list = new List<string>();
            if (s == null) return list;
            StringBuilder cur = new StringBuilder();
            bool inQuote = false;
            int comment = 0, angle = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (inQuote)
                {
                    cur.Append(c);
                    if (c == '\\' && i + 1 < s.Length) cur.Append(s[++i]);
                    else if (c == '"') inQuote = false;
                    continue;
                }
                if (c == '"') { inQuote = true; cur.Append(c); continue; }
                if (c == '(') comment++;
                else if (c == ')' && comment > 0) comment--;
                else if (c == '<') angle++;
                else if (c == '>' && angle > 0) angle--;
                if (c == sep && comment == 0 && angle == 0)
                {
                    list.Add(cur.ToString());
                    cur.Length = 0;
                    continue;
                }
                cur.Append(c);
            }
            if (cur.Length > 0 || list.Count > 0) list.Add(cur.ToString());
            return list;
        }

        // ------------------------------------------------------------ dates
        static readonly string[] Months = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

        public static string FormatDate(DateTime t)
        {
            return t.ToUniversalTime().ToString("ddd, dd MMM yyyy HH:mm:ss +0000", CultureInfo.InvariantCulture);
        }

        // "Tue, 5 Mar 2024 10:22:03 +0100 (CET)" and the variations of it in the wild.
        public static bool TryParseDate(string s, out DateTime utc)
        {
            utc = DateTime.MinValue;
            if (string.IsNullOrEmpty(s)) return false;
            // Strip comments.
            int paren;
            while ((paren = s.IndexOf('(')) >= 0)
            {
                int close = s.IndexOf(')', paren);
                s = close < 0 ? s.Substring(0, paren) : s.Remove(paren, close - paren + 1);
            }
            string[] tok = s.Replace(",", " ").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            int i = 0;
            if (tok.Length == 0) return false;
            // Optional weekday.
            int day;
            if (!int.TryParse(tok[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out day)) i++;
            if (i + 3 >= tok.Length + 0 && tok.Length < i + 4) return false;
            if (tok.Length < i + 4) return false;
            if (!int.TryParse(tok[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out day)) return false;
            int month = Array.IndexOf(Months, tok[i + 1].ToLowerInvariant().Substring(0, Math.Min(3, tok[i + 1].Length)));
            if (month < 0) return false;
            int year;
            if (!int.TryParse(tok[i + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out year)) return false;
            if (year < 100) year += year < 50 ? 2000 : 1900;
            string[] hms = tok[i + 3].Split(':');
            int h = 0, m = 0, sec = 0;
            if (hms.Length < 2 || !int.TryParse(hms[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out h) ||
                !int.TryParse(hms[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out m)) return false;
            if (hms.Length > 2) int.TryParse(hms[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out sec);
            int offsetMinutes = 0;
            if (i + 4 < tok.Length)
            {
                string z = tok[i + 4];
                if ((z[0] == '+' || z[0] == '-') && z.Length >= 5)
                {
                    int hh, mm;
                    if (int.TryParse(z.Substring(1, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out hh) &&
                        int.TryParse(z.Substring(3, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out mm))
                        offsetMinutes = (hh * 60 + mm) * (z[0] == '-' ? -1 : 1);
                }
                else
                {
                    switch (z.ToUpperInvariant())
                    {
                        case "EST": offsetMinutes = -300; break;
                        case "EDT": offsetMinutes = -240; break;
                        case "CST": offsetMinutes = -360; break;
                        case "CDT": offsetMinutes = -300; break;
                        case "MST": offsetMinutes = -420; break;
                        case "MDT": offsetMinutes = -360; break;
                        case "PST": offsetMinutes = -480; break;
                        case "PDT": offsetMinutes = -420; break;
                        case "CET": offsetMinutes = 60; break;
                        case "CEST": offsetMinutes = 120; break;
                        case "MSK": offsetMinutes = 180; break;
                    }
                }
            }
            try
            {
                DateTime local = new DateTime(year, month + 1, day, h, m, Math.Min(sec, 59), DateTimeKind.Utc);
                utc = local.AddMinutes(-offsetMinutes);
                return true;
            }
            catch (ArgumentOutOfRangeException) { return false; }
        }
    }
}
