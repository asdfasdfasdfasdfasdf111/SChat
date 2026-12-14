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

// A MIME entity: headers, a body, and for multipart types the parts within. The same
// class describes what arrived (parsed from bytes by MimeParser) and what is about to be
// sent (assembled by MimeFactory and rendered by MimeWriter). Header names compare
// case-insensitively; header order is kept, because it is visible on the wire.
using System;
using System.Collections.Generic;
using System.Text;

namespace DeltaChat.Core.Mime
{
    public sealed class MimeHeader
    {
        public string Name;
        public string Value;              // unfolded, still RFC 2047 encoded

        public MimeHeader(string name, string value) { Name = name; Value = value; }

        public bool Is(string name) { return string.Equals(Name, name, StringComparison.OrdinalIgnoreCase); }
    }

    public sealed class MimeEntity
    {
        public List<MimeHeader> Headers = new List<MimeHeader>();
        public List<MimeEntity> Parts = new List<MimeEntity>();

        // The body as it stands in the message: still transfer-encoded when parsed, already
        // transfer-encoded when built for sending. Null for multipart entities.
        public byte[] RawBody;

        // The raw bytes of the whole entity, kept for the encrypted part of a message so the
        // ciphertext is handed to OpenPGP untouched.
        public byte[] Source;

        string contentType, contentSubtype;
        Dictionary<string, string> contentParams;
        string disposition;
        Dictionary<string, string> dispositionParams;

        // ---------------------------------------------------------- headers
        public string Header(string name)
        {
            foreach (MimeHeader h in Headers) if (h.Is(name)) return h.Value;
            return null;
        }

        public IEnumerable<string> AllHeaders(string name)
        {
            foreach (MimeHeader h in Headers) if (h.Is(name)) yield return h.Value;
        }

        public bool HasHeader(string name) { return Header(name) != null; }

        public string HeaderText(string name)
        {
            return MimeCodec.DecodeHeaderText(Header(name));
        }

        public void SetHeader(string name, string value)
        {
            for (int i = 0; i < Headers.Count; i++)
                if (Headers[i].Is(name)) { Headers[i].Value = value; return; }
            Headers.Add(new MimeHeader(name, value));
        }

        public void AddHeader(string name, string value)
        {
            Headers.Add(new MimeHeader(name, value));
        }

        public void RemoveHeader(string name)
        {
            Headers.RemoveAll(h => h.Is(name));
            InvalidateCache();
        }

        public void InvalidateCache()
        {
            contentType = null;
            disposition = null;
        }

        // ---------------------------------------------------- content type
        void EnsureContentType()
        {
            if (contentType != null) return;
            string main;
            contentParams = MimeCodec.ParseParameters(Header("Content-Type"), out main);
            int slash = main.IndexOf('/');
            if (slash > 0)
            {
                contentType = main.Substring(0, slash).Trim().ToLowerInvariant();
                contentSubtype = main.Substring(slash + 1).Trim().ToLowerInvariant();
            }
            else
            {
                // RFC 2045: no Content-Type means text/plain in US-ASCII.
                contentType = "text";
                contentSubtype = "plain";
            }
        }

        public string ContentType { get { EnsureContentType(); return contentType; } }
        public string ContentSubtype { get { EnsureContentType(); return contentSubtype; } }
        public string MediaType { get { return ContentType + "/" + ContentSubtype; } }

        public string ContentParam(string name)
        {
            EnsureContentType();
            string v;
            return contentParams.TryGetValue(name, out v) ? v : null;
        }

        public bool IsMultipart { get { return ContentType == "multipart"; } }
        public bool IsText { get { return ContentType == "text"; } }
        public bool IsMessage { get { return ContentType == "message" && ContentSubtype == "rfc822"; } }
        public string Boundary { get { return ContentParam("boundary"); } }
        public string Charset { get { return ContentParam("charset"); } }

        void EnsureDisposition()
        {
            if (disposition != null) return;
            string main;
            dispositionParams = MimeCodec.ParseParameters(Header("Content-Disposition"), out main);
            disposition = main.Trim().ToLowerInvariant();
        }

        public string Disposition { get { EnsureDisposition(); return disposition; } }

        public string DispositionParam(string name)
        {
            EnsureDisposition();
            string v;
            return dispositionParams.TryGetValue(name, out v) ? v : null;
        }

        public bool IsAttachment { get { return Disposition == "attachment"; } }

        // The file name from Content-Disposition, else the name= of Content-Type.
        public string FileName
        {
            get
            {
                string n = DispositionParam("filename");
                if (string.IsNullOrEmpty(n)) n = ContentParam("name");
                return string.IsNullOrEmpty(n) ? null : n.Trim();
            }
        }

        public string TransferEncoding
        {
            get
            {
                string e = Header("Content-Transfer-Encoding");
                return e == null ? "7bit" : e.Trim().ToLowerInvariant();
            }
        }

        // -------------------------------------------------------------- body
        byte[] decoded;

        public byte[] DecodedBody
        {
            get
            {
                if (decoded != null) return decoded;
                if (RawBody == null) return decoded = new byte[0];
                switch (TransferEncoding)
                {
                    case "base64":
                        decoded = MimeCodec.DecodeBase64(RawBody, 0, RawBody.Length);
                        break;
                    case "quoted-printable":
                        decoded = MimeCodec.DecodeQuotedPrintable(RawBody, 0, RawBody.Length);
                        break;
                    default:
                        decoded = RawBody;
                        break;
                }
                return decoded;
            }
        }

        // The body as text in its declared charset, with CRLF turned into LF.
        public string Text
        {
            get
            {
                byte[] b = DecodedBody;
                string s = Charsets.Decode(b, 0, b.Length, Charset);
                return s.Replace("\r\n", "\n");
            }
        }

        // ------------------------------------------------------------ search
        public IEnumerable<MimeEntity> Descendants()
        {
            foreach (MimeEntity p in Parts)
            {
                yield return p;
                foreach (MimeEntity d in p.Descendants()) yield return d;
            }
        }

        public MimeEntity FirstPart(string type, string subtype)
        {
            if (ContentType == type && (subtype == null || ContentSubtype == subtype)) return this;
            foreach (MimeEntity d in Descendants())
                if (d.ContentType == type && (subtype == null || d.ContentSubtype == subtype)) return d;
            return null;
        }
    }
}
