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

// Rendering an entity to bytes for SMTP, and the small constructors the message factory
// builds parts from: a UTF-8 text part in quoted-printable, a binary attachment in
// base64, a multipart container with a fresh boundary. Header lines are folded to stay
// under the 78 characters RFC 5322 recommends and the 998 SMTP enforces; an Autocrypt
// header with its key data is the one that needs it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeltaChat.Core.Mime
{
    public static class MimeWriter
    {
        public static byte[] Render(MimeEntity e)
        {
            MemoryStream ms = new MemoryStream();
            Write(ms, e);
            return ms.ToArray();
        }

        public static void Write(Stream s, MimeEntity e)
        {
            byte[] head = Encoding.ASCII.GetBytes(RenderHeaders(e.Headers));
            s.Write(head, 0, head.Length);
            s.WriteByte((byte)'\r');
            s.WriteByte((byte)'\n');
            if (e.IsMultipart && e.Parts.Count > 0)
            {
                string boundary = e.Boundary;
                byte[] delim = Encoding.ASCII.GetBytes("--" + boundary + "\r\n");
                foreach (MimeEntity part in e.Parts)
                {
                    s.Write(delim, 0, delim.Length);
                    Write(s, part);
                    s.WriteByte((byte)'\r');
                    s.WriteByte((byte)'\n');
                }
                byte[] close = Encoding.ASCII.GetBytes("--" + boundary + "--\r\n");
                s.Write(close, 0, close.Length);
            }
            else if (e.RawBody != null)
            {
                s.Write(e.RawBody, 0, e.RawBody.Length);
            }
        }

        public static string RenderHeaders(IList<MimeHeader> headers)
        {
            StringBuilder sb = new StringBuilder();
            foreach (MimeHeader h in headers)
                sb.Append(h.Name).Append(": ").Append(Fold(h.Name.Length + 2, h.Value)).Append("\r\n");
            return sb.ToString();
        }

        // Folds at whitespace where a line would exceed 76 characters. A value that carries
        // its own folding (from EncodeHeaderText) is left alone; one with no whitespace at
        // all - a long token such as base64 key data - is broken every 76 characters, which
        // the receiving side's unfolding removes again.
        public static string Fold(int firstLineUsed, string value)
        {
            if (value == null) return "";
            if (value.IndexOf("\r\n", StringComparison.Ordinal) >= 0) return value;
            if (firstLineUsed + value.Length <= 76) return value;

            StringBuilder sb = new StringBuilder();
            int lineLen = firstLineUsed;
            string[] words = value.Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                if (w.Length > 76)
                {
                    // Break a long token in fixed-width pieces.
                    for (int j = 0; j < w.Length; j += 76)
                    {
                        if (sb.Length > 0 || lineLen > firstLineUsed) sb.Append("\r\n ");
                        sb.Append(w, j, Math.Min(76, w.Length - j));
                        lineLen = 1 + Math.Min(76, w.Length - j);
                    }
                    continue;
                }
                if (i > 0)
                {
                    if (lineLen + 1 + w.Length > 76)
                    {
                        sb.Append("\r\n ");
                        lineLen = 1;
                    }
                    else
                    {
                        sb.Append(' ');
                        lineLen++;
                    }
                }
                sb.Append(w);
                lineLen += w.Length;
            }
            return sb.ToString();
        }

        // ----------------------------------------------------- constructors
        public static MimeEntity TextPart(string text)
        {
            MimeEntity e = new MimeEntity();
            e.AddHeader("Content-Type", "text/plain; charset=utf-8");
            e.AddHeader("Content-Transfer-Encoding", "quoted-printable");
            e.RawBody = Encoding.ASCII.GetBytes(MimeCodec.EncodeQuotedPrintable(Encoding.UTF8.GetBytes(text ?? "")));
            return e;
        }

        public static MimeEntity BinaryPart(byte[] data, string mediaType, string fileName, string disposition)
        {
            MimeEntity e = new MimeEntity();
            string name = fileName == null ? null : SafeParam(fileName);
            e.AddHeader("Content-Type", name != null ? mediaType + "; name=\"" + name + "\"" : mediaType);
            if (disposition != null)
                e.AddHeader("Content-Disposition", name != null ? disposition + "; filename=\"" + name + "\"" : disposition);
            e.AddHeader("Content-Transfer-Encoding", "base64");
            e.RawBody = Encoding.ASCII.GetBytes(MimeCodec.EncodeBase64Lines(data));
            return e;
        }

        // A file name inside a quoted parameter: no quotes, no line breaks, ASCII where
        // possible (RFC 2047 in a parameter is what many clients actually accept).
        static string SafeParam(string name)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in name)
            {
                if (c == '"' || c == '\\' || c == '\r' || c == '\n') continue;
                sb.Append(c);
            }
            string s = sb.ToString();
            bool ascii = true;
            foreach (char c in s) if (c > 126) { ascii = false; break; }
            return ascii ? s : MimeCodec.EncodeHeaderText(s).Replace("\r\n ", " ");
        }

        public static MimeEntity Multipart(string subtype, params MimeEntity[] parts)
        {
            return Multipart(subtype, null, parts);
        }

        public static MimeEntity Multipart(string subtype, string extraParams, params MimeEntity[] parts)
        {
            MimeEntity e = new MimeEntity();
            string boundary = "=_" + Guid.NewGuid().ToString("N");
            string ct = "multipart/" + subtype + "; boundary=\"" + boundary + "\"";
            if (!string.IsNullOrEmpty(extraParams)) ct += "; " + extraParams;
            e.AddHeader("Content-Type", ct);
            foreach (MimeEntity p in parts) if (p != null) e.Parts.Add(p);
            return e;
        }
    }
}
