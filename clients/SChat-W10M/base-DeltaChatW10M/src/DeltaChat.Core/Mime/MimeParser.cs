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

// Parsing a message from its bytes (RFC 5322 framing, RFC 2046 multipart). It works on
// bytes throughout: header lines are ASCII by definition and are read as Latin-1 so that
// an 8-bit sender does no harm, and bodies stay bytes until their charset is known.
using System;
using System.Collections.Generic;
using System.Text;

namespace DeltaChat.Core.Mime
{
    public static class MimeParser
    {
        public static MimeEntity Parse(byte[] data)
        {
            return Parse(data, 0, data.Length, 0);
        }

        static MimeEntity Parse(byte[] d, int start, int end, int depth)
        {
            MimeEntity e = new MimeEntity();
            e.Source = Slice(d, start, end);
            int pos = start;
            ParseHeaders(d, ref pos, end, e.Headers);
            int bodyStart = pos;

            if (depth < 20 && e.IsMultipart && !string.IsNullOrEmpty(e.Boundary))
            {
                ParseMultipart(d, bodyStart, end, e, depth);
            }
            else if (depth < 20 && e.IsMessage)
            {
                e.RawBody = Slice(d, bodyStart, end);
                e.Parts.Add(Parse(d, bodyStart, end, depth + 1));
            }
            else
            {
                e.RawBody = Slice(d, bodyStart, end);
            }
            return e;
        }

        // Header block: lines up to the first empty line, continuation lines folded in.
        static void ParseHeaders(byte[] d, ref int pos, int end, List<MimeHeader> headers)
        {
            StringBuilder name = null, value = null;
            while (pos < end)
            {
                int lineEnd = FindLineEnd(d, pos, end);
                int contentEnd = lineEnd;
                if (contentEnd > pos && d[contentEnd - 1] == '\r') contentEnd--;
                int next = lineEnd < end ? lineEnd + 1 : end;

                if (contentEnd == pos)
                {
                    pos = next;                                     // the empty line: body follows
                    break;
                }
                byte first = d[pos];
                if ((first == ' ' || first == '\t') && name != null)
                {
                    // Folded continuation: RFC 5322 says the CRLF is removed and the
                    // whitespace kept.
                    value.Append(' ');
                    int s = pos;
                    while (s < contentEnd && (d[s] == ' ' || d[s] == '\t')) s++;
                    value.Append(Charsets.Latin1(d, s, contentEnd - s));
                }
                else
                {
                    if (name != null) headers.Add(new MimeHeader(name.ToString(), value.ToString()));
                    name = null;
                    int colon = -1;
                    for (int i = pos; i < contentEnd; i++) if (d[i] == ':') { colon = i; break; }
                    if (colon < 0)
                    {
                        // Not a header at all. Some broken messages have no blank line;
                        // treat this as the start of the body.
                        break;
                    }
                    name = new StringBuilder(Charsets.Latin1(d, pos, colon - pos).Trim());
                    int vs = colon + 1;
                    while (vs < contentEnd && (d[vs] == ' ' || d[vs] == '\t')) vs++;
                    value = new StringBuilder(Charsets.Latin1(d, vs, contentEnd - vs));
                }
                pos = next;
            }
            if (name != null) headers.Add(new MimeHeader(name.ToString(), value.ToString()));
        }

        static void ParseMultipart(byte[] d, int bodyStart, int end, MimeEntity e, int depth)
        {
            byte[] delimiter = Encoding.ASCII.GetBytes("--" + e.Boundary);
            int pos = bodyStart;
            int partStart = -1;
            while (pos < end)
            {
                int lineEnd = FindLineEnd(d, pos, end);
                if (StartsWith(d, pos, end, delimiter))
                {
                    int after = pos + delimiter.Length;
                    bool closing = after + 1 < end && d[after] == '-' && d[after + 1] == '-';
                    // Only a delimiter if the rest of the line is whitespace.
                    int check = closing ? after + 2 : after;
                    bool isDelimiter = true;
                    for (int i = check; i < lineEnd; i++) if (d[i] != ' ' && d[i] != '\t' && d[i] != '\r') { isDelimiter = false; break; }
                    if (isDelimiter)
                    {
                        if (partStart >= 0)
                        {
                            // The CRLF before the delimiter belongs to the boundary.
                            int partEnd = pos;
                            if (partEnd > partStart && d[partEnd - 1] == '\n') partEnd--;
                            if (partEnd > partStart && d[partEnd - 1] == '\r') partEnd--;
                            e.Parts.Add(Parse(d, partStart, partEnd, depth + 1));
                        }
                        if (closing) return;
                        partStart = lineEnd < end ? lineEnd + 1 : end;
                    }
                }
                pos = lineEnd < end ? lineEnd + 1 : end;
            }
            // No closing delimiter: take what there is.
            if (partStart >= 0 && partStart < end) e.Parts.Add(Parse(d, partStart, end, depth + 1));
        }

        static int FindLineEnd(byte[] d, int pos, int end)
        {
            for (int i = pos; i < end; i++) if (d[i] == '\n') return i;
            return end;
        }

        static bool StartsWith(byte[] d, int pos, int end, byte[] prefix)
        {
            if (pos + prefix.Length > end) return false;
            for (int i = 0; i < prefix.Length; i++) if (d[pos + i] != prefix[i]) return false;
            return true;
        }

        static byte[] Slice(byte[] d, int start, int end)
        {
            int n = Math.Max(0, end - start);
            byte[] r = new byte[n];
            Array.Copy(d, start, r, 0, n);
            return r;
        }
    }
}
