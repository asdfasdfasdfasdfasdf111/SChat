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

// Turning a byte stream into logical IMAP response lines - carried over from the
// Gnotifier IMAP build, where the reasoning is written up at length. The short form:
//
//     * 12 FETCH (UID 4021 BODY[] {31}
//     <31 bytes of anything, including CRLF and quotes>
//     )
//
// The {31} means the next 31 bytes are data, whatever they contain, and the response
// continues after them. A character-oriented reader cannot count bytes, and a tokeniser
// that met those bytes in place would be derailed. So literals are read exactly, kept out
// of band as byte arrays (here a literal is usually a whole message), and a mark is left
// in the text where each was.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using DeltaChat.Core.Mime;

namespace DeltaChat.Core.Imap
{
    public sealed class ImapLine
    {
        public string Text = "";                              // literals replaced by marks
        public List<byte[]> Literals = new List<byte[]>();

        List<Tok> tokens;
        public List<Tok> Tokens
        {
            get
            {
                if (tokens == null) tokens = ImapParser.Parse(Text, Literals);
                return tokens;
            }
        }

        public bool Untagged { get { return Text.StartsWith("* ", StringComparison.Ordinal); } }
        public bool Continuation { get { return Text.StartsWith("+", StringComparison.Ordinal); } }

        // "* 12 FETCH (...)" -> "FETCH". The first token that is neither the star nor a
        // number, because the number can come before or after the name.
        public string Name
        {
            get
            {
                foreach (Tok t in Tokens)
                {
                    if (t.IsList || t.IsNil || t.Value == null) continue;
                    if (t.Value == "*") continue;
                    long n;
                    if (long.TryParse(t.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) continue;
                    return t.Value.ToUpperInvariant();
                }
                return "";
            }
        }

        public long Number
        {
            get
            {
                foreach (Tok t in Tokens)
                {
                    if (t.IsList || t.IsNil || t.Value == null || t.Value == "*") continue;
                    long n;
                    if (long.TryParse(t.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
                    return -1;
                }
                return -1;
            }
        }

        // The parenthesised data of a FETCH reply.
        public Tok FetchData
        {
            get
            {
                for (int i = Tokens.Count - 1; i >= 0; i--)
                    if (Tokens[i].IsList) return Tokens[i];
                return null;
            }
        }
    }

    public sealed class ImapResponse
    {
        public bool Ok;
        public bool No;
        public string Tagged = "";
        public List<ImapLine> Lines = new List<ImapLine>();

        public IEnumerable<ImapLine> Named(string name)
        {
            foreach (ImapLine line in Lines)
                if (line.Untagged && line.Name == name) yield return line;
        }

        // The human-readable part of the tagged reply, for error messages.
        public string TaggedText
        {
            get
            {
                int sp = Tagged.IndexOf(' ');
                return sp < 0 ? Tagged : Tagged.Substring(sp + 1);
            }
        }
    }

    public sealed class ImapReader
    {
        const int BufferSize = 32768;

        readonly Stream input;
        readonly byte[] buffer = new byte[BufferSize];
        int have, taken;

        public ImapReader(Stream stream) { input = stream; }

        public bool EndOfStream { get; private set; }

        // True when bytes are already in hand, so a burst of untagged replies can be
        // drained without risking a wait on the socket.
        public bool Buffered { get { return taken < have; } }

        // Assembles one logical line: a raw line, plus - for as long as it ends in {n} -
        // exactly n bytes of literal and the raw line that follows them.
        public async Task<ImapLine> ReadLineAsync(int timeoutMs)
        {
            ImapLine line = new ImapLine();
            StringBuilder text = new StringBuilder();

            while (true)
            {
                string raw = await ReadRawLineAsync(timeoutMs).ConfigureAwait(false);
                if (raw == null) return null;

                int length;
                if (!EndsWithLiteral(raw, out length))
                {
                    text.Append(raw);
                    line.Text = text.ToString();
                    return line;
                }

                // Drop the {n} and put a mark in its place.
                text.Append(raw.Substring(0, raw.LastIndexOf('{')));
                text.Append(ImapParser.LiteralMark);
                text.Append(line.Literals.Count.ToString(CultureInfo.InvariantCulture));
                text.Append(ImapParser.LiteralMark);
                line.Literals.Add(await ReadExactAsync(length, timeoutMs).ConfigureAwait(false));
            }
        }

        // A response literal is "{123}" at the very end of the line. "{123+}" is the
        // non-synchronising form, which servers use in commands but some send back too.
        public static bool EndsWithLiteral(string raw, out int length)
        {
            length = 0;
            if (raw.Length < 3 || raw[raw.Length - 1] != '}') return false;
            int open = raw.LastIndexOf('{');
            if (open < 0 || open == raw.Length - 2) return false;

            string inside = raw.Substring(open + 1, raw.Length - open - 2);
            if (inside.EndsWith("+", StringComparison.Ordinal))
                inside = inside.Substring(0, inside.Length - 1);
            if (inside.Length == 0) return false;
            foreach (char c in inside) if (c < '0' || c > '9') return false;
            return int.TryParse(inside, NumberStyles.Integer, CultureInfo.InvariantCulture, out length) && length >= 0;
        }

        async Task<string> ReadRawLineAsync(int timeoutMs)
        {
            StringBuilder sb = new StringBuilder(128);
            while (true)
            {
                int b = await ReadByteAsync(timeoutMs).ConfigureAwait(false);
                if (b < 0) return sb.Length > 0 ? sb.ToString() : null;
                if (b == '\n')
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] == '\r') sb.Length--;
                    return sb.ToString();
                }
                sb.Append((char)b);
                if (sb.Length > 1024 * 1024) return sb.ToString();   // never grow unbounded
            }
        }

        async Task<byte[]> ReadExactAsync(int count, int timeoutMs)
        {
            byte[] r = new byte[count];
            int done = 0;
            while (done < count)
            {
                if (taken >= have)
                {
                    if (!await FillAsync(timeoutMs).ConfigureAwait(false)) break;
                }
                int n = Math.Min(have - taken, count - done);
                Array.Copy(buffer, taken, r, done, n);
                taken += n;
                done += n;
            }
            if (done < count)
            {
                byte[] shorter = new byte[done];
                Array.Copy(r, shorter, done);
                return shorter;
            }
            return r;
        }

        async Task<int> ReadByteAsync(int timeoutMs)
        {
            if (taken >= have)
            {
                if (!await FillAsync(timeoutMs).ConfigureAwait(false)) return -1;
            }
            return buffer[taken++];
        }

        async Task<bool> FillAsync(int timeoutMs)
        {
            Task<int> read = input.ReadAsync(buffer, 0, buffer.Length);
            if (await Task.WhenAny(read, Task.Delay(timeoutMs)).ConfigureAwait(false) != read)
                throw new TimeoutException("The server stopped answering.");
            have = await read.ConfigureAwait(false);
            taken = 0;
            if (have <= 0) { EndOfStream = true; return false; }
            return true;
        }
    }

    // One token of a response: an atom, a string, NIL, or a list of tokens.
    public sealed class Tok
    {
        public bool IsList;
        public bool IsNil;
        public string Value;
        public byte[] Bytes;                // set when the token came from a literal
        public List<Tok> Items;

        public Tok Item(int i)
        {
            if (!IsList || Items == null || i < 0 || i >= Items.Count) return null;
            return Items[i];
        }

        public string Text(int i)
        {
            Tok t = Item(i);
            return t == null || t.IsNil || t.IsList ? null : t.Value;
        }

        public static string TextOf(Tok t)
        {
            return t == null || t.IsNil || t.IsList ? null : t.Value;
        }

        // The raw bytes of a string token: the literal itself, or the Latin-1 bytes of a
        // quoted string or atom.
        public byte[] RawBytes
        {
            get
            {
                if (Bytes != null) return Bytes;
                return Value == null ? new byte[0] : Charsets.Latin1Bytes(Value);
            }
        }
    }

    public static class ImapParser
    {
        // ImapReader writes each literal into the line as (char)1 <index> (char)1.
        public const char LiteralMark = (char)1;

        public static List<Tok> Parse(string text, List<byte[]> literals)
        {
            int pos = 0;
            List<Tok> tokens = new List<Tok>();
            while (true)
            {
                Tok t = ParseOne(text, literals, ref pos);
                if (t == null) break;
                tokens.Add(t);
            }
            return tokens;
        }

        static Tok ParseOne(string s, List<byte[]> literals, ref int pos)
        {
            while (pos < s.Length && (s[pos] == ' ' || s[pos] == '\t')) pos++;
            if (pos >= s.Length) return null;

            char c = s[pos];

            if (c == ')') { pos++; return null; }

            if (c == '(')
            {
                pos++;
                Tok list = new Tok();
                list.IsList = true;
                list.Items = new List<Tok>();
                while (true)
                {
                    int before = pos;
                    Tok child = ParseOne(s, literals, ref pos);
                    if (child == null) break;              // hit ')' or end
                    list.Items.Add(child);
                    if (pos == before) { pos++; break; }   // paranoia: never spin
                }
                return list;
            }

            if (c == '"')
            {
                pos++;
                StringBuilder sb = new StringBuilder();
                while (pos < s.Length && s[pos] != '"')
                {
                    if (s[pos] == '\\' && pos + 1 < s.Length) pos++;
                    sb.Append(s[pos++]);
                }
                if (pos < s.Length) pos++;                 // closing quote
                Tok t = new Tok();
                t.Value = sb.ToString();
                return t;
            }

            if (c == LiteralMark)
            {
                int end = s.IndexOf(LiteralMark, pos + 1);
                Tok t = new Tok();
                if (end < 0) { pos = s.Length; t.Value = ""; return t; }
                int index;
                int.TryParse(s.Substring(pos + 1, end - pos - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out index);
                pos = end + 1;
                if (literals != null && index >= 0 && index < literals.Count)
                {
                    t.Bytes = literals[index];
                    // Small literals are header text; a whole message is only wanted as
                    // bytes, so its string form is made lazily by whoever asks.
                    t.Value = t.Bytes.Length <= 65536 ? Charsets.Latin1(t.Bytes, 0, t.Bytes.Length) : "";
                }
                else t.Value = "";
                return t;
            }

            // An atom runs to the next delimiter. Square brackets are kept together so
            // response codes like BODY[HEADER] survive as one token.
            int start = pos;
            int depth = 0;
            while (pos < s.Length)
            {
                char a = s[pos];
                if (a == '[') depth++;
                else if (a == ']') depth--;
                else if (depth == 0 && (a == ' ' || a == '(' || a == ')' || a == LiteralMark)) break;
                pos++;
            }
            string atom = s.Substring(start, pos - start);
            Tok result = new Tok();
            if (string.Equals(atom, "NIL", StringComparison.OrdinalIgnoreCase)) result.IsNil = true;
            else result.Value = atom;
            return result;
        }

        // Finds the value that follows a named item in a FETCH's parenthesised data:
        //   (UID 12 FLAGS (\Seen) BODY[] {..})
        // BODY[...] items are matched by their prefix, because the section spelling the
        // server echoes back can differ from the one sent.
        public static Tok NamedValue(Tok fetchData, string name)
        {
            if (fetchData == null || !fetchData.IsList || fetchData.Items == null) return null;
            bool prefix = name.EndsWith("[", StringComparison.Ordinal);
            for (int i = 0; i + 1 < fetchData.Items.Count; i++)
            {
                Tok key = fetchData.Items[i];
                if (key.IsList || key.IsNil || key.Value == null) continue;
                if (prefix ? key.Value.StartsWith(name, StringComparison.OrdinalIgnoreCase)
                           : string.Equals(key.Value, name, StringComparison.OrdinalIgnoreCase))
                    return fetchData.Items[i + 1];
            }
            return null;
        }

        public static string NamedText(Tok fetchData, string name)
        {
            return Tok.TextOf(NamedValue(fetchData, name));
        }

        public static long NamedNumber(Tok fetchData, string name)
        {
            long n;
            string s = NamedText(fetchData, name);
            return s != null && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : -1;
        }

        public static List<string> Flags(Tok fetchData)
        {
            List<string> flags = new List<string>();
            Tok f = NamedValue(fetchData, "FLAGS");
            if (f != null && f.IsList)
                foreach (Tok t in f.Items) if (t.Value != null) flags.Add(t.Value);
            return flags;
        }
    }
}
