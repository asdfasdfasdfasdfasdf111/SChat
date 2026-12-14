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

// ASCII armor, RFC 4880 section 6: the BEGIN/END lines, optional headers, base64 body in
// 64-character lines and the CRC-24 line. Delta Chat sends the encrypted part of a message
// armored, keys inside Autocrypt headers as bare base64, and an Autocrypt Setup Message
// armored with a Passphrase-Format header.
using System;
using System.Collections.Generic;
using System.Text;

namespace DeltaChat.Core.Pgp
{
    public static class Armor
    {
        public const string Message = "PGP MESSAGE";
        public const string PublicKey = "PGP PUBLIC KEY BLOCK";
        public const string PrivateKey = "PGP PRIVATE KEY BLOCK";
        public const string Signature = "PGP SIGNATURE";

        public static string Encode(string type, byte[] data)
        {
            return Encode(type, data, null);
        }

        public static string Encode(string type, byte[] data, IList<KeyValuePair<string, string>> headers)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("-----BEGIN ").Append(type).Append("-----\r\n");
            if (headers != null)
                foreach (KeyValuePair<string, string> h in headers)
                    sb.Append(h.Key).Append(": ").Append(h.Value).Append("\r\n");
            sb.Append("\r\n");
            string b64 = Convert.ToBase64String(data);
            for (int i = 0; i < b64.Length; i += 64)
                sb.Append(b64, i, Math.Min(64, b64.Length - i)).Append("\r\n");
            sb.Append('=').Append(Convert.ToBase64String(Crc24(data))).Append("\r\n");
            sb.Append("-----END ").Append(type).Append("-----\r\n");
            return sb.ToString();
        }

        public sealed class Block
        {
            public string Type;
            public List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();
            public byte[] Data;

            public string Header(string name)
            {
                foreach (KeyValuePair<string, string> h in Headers)
                    if (string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)) return h.Value;
                return null;
            }
        }

        // Finds the first armored block in the text. Lenient about what surrounds it and
        // about a missing checksum, strict about a wrong one.
        public static Block Decode(string text)
        {
            if (text == null) return null;
            int begin = text.IndexOf("-----BEGIN ", StringComparison.Ordinal);
            if (begin < 0) return null;
            int typeEnd = text.IndexOf("-----", begin + 11, StringComparison.Ordinal);
            if (typeEnd < 0) return null;
            Block b = new Block();
            b.Type = text.Substring(begin + 11, typeEnd - begin - 11).Trim();

            string[] lines = text.Substring(typeEnd + 5).Replace("\r", "").Split('\n');
            int i = 1;                                        // [0] is the rest of the BEGIN line
            // Headers run to the first empty line; a block may have none, in which case
            // the base64 starts straight away.
            while (i < lines.Length)
            {
                string t = lines[i].Trim();
                if (t.Length == 0) { i++; break; }
                int colon = t.IndexOf(": ", StringComparison.Ordinal);
                if (colon <= 0 || !LooksLikeHeader(t, colon)) break;
                b.Headers.Add(new KeyValuePair<string, string>(t.Substring(0, colon), t.Substring(colon + 2)));
                i++;
            }
            StringBuilder body = new StringBuilder();
            byte[] crc = null;
            for (; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("-----END", StringComparison.Ordinal)) break;
                if (t.Length == 0) continue;
                if (t[0] == '=' && t.Length >= 5 && t.Length <= 6 && crc == null)
                {
                    try { crc = Convert.FromBase64String(t.Substring(1)); } catch (FormatException) { }
                    continue;
                }
                body.Append(t);
            }

            try { b.Data = Convert.FromBase64String(body.ToString()); }
            catch (FormatException e) { throw new PgpException("Malformed armor.", e); }
            if (crc != null && !Bytes.Equal(crc, Crc24(b.Data))) throw new PgpException("Armor checksum mismatch.");
            return b;
        }

        static bool LooksLikeHeader(string t, int colon)
        {
            for (int i = 0; i < colon; i++)
            {
                char c = t[i];
                if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_')) return false;
            }
            return true;
        }

        public static byte[] Crc24(byte[] data)
        {
            int crc = 0xB704CE;
            foreach (byte b in data)
            {
                crc ^= b << 16;
                for (int i = 0; i < 8; i++)
                {
                    crc <<= 1;
                    if ((crc & 0x1000000) != 0) crc ^= 0x1864CFB;
                }
            }
            return new byte[] { (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc };
        }
    }
}
