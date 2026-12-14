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

// The packet framing of RFC 4880 section 4: a one-byte tag, a length in one of two header
// styles, and a body. Everything else in this namespace works on bodies; this file is the
// only place that knows how they are delimited.
//
// Reading accepts both the old (bits 7,6 = 10) and the new (11) header formats, and the
// new format's partial body lengths, which GnuPG produces for anything it streams. Writing
// always uses the new format with definite lengths, which every implementation Delta Chat
// talks to reads.
using System;
using System.Collections.Generic;
using System.IO;

namespace DeltaChat.Core.Pgp
{
    public sealed class PgpPacket
    {
        public PacketTag Tag;
        public byte[] Body;

        public PgpPacket() { }
        public PgpPacket(PacketTag tag, byte[] body) { Tag = tag; Body = body; }
    }

    public static class PacketReader
    {
        public static List<PgpPacket> ReadAll(byte[] data)
        {
            return ReadAll(data, 0, data.Length);
        }

        public static List<PgpPacket> ReadAll(byte[] data, int offset, int count)
        {
            List<PgpPacket> list = new List<PgpPacket>();
            int pos = offset, end = offset + count;
            while (pos < end)
            {
                PgpPacket p = ReadOne(data, ref pos, end);
                if (p == null) break;
                list.Add(p);
            }
            return list;
        }

        static PgpPacket ReadOne(byte[] d, ref int pos, int end)
        {
            int ctb = d[pos++];
            if ((ctb & 0x80) == 0)
                throw new PgpException("Not an OpenPGP packet header.");

            if ((ctb & 0x40) != 0)
            {
                // New format. The body may arrive as a chain of partial lengths, each a
                // power of two, ended by one definite length.
                int tag = ctb & 0x3F;
                MemoryStream body = new MemoryStream();
                while (true)
                {
                    if (pos >= end) throw new PgpException("Truncated packet.");
                    int first = d[pos++];
                    int len;
                    bool partial = false;
                    if (first < 192) len = first;
                    else if (first < 224)
                    {
                        if (pos >= end) throw new PgpException("Truncated packet.");
                        len = ((first - 192) << 8) + d[pos++] + 192;
                    }
                    else if (first == 255)
                    {
                        if (pos + 4 > end) throw new PgpException("Truncated packet.");
                        len = ReadInt32(d, pos);
                        pos += 4;
                    }
                    else
                    {
                        len = 1 << (first & 0x1F);
                        partial = true;
                    }
                    if (len < 0 || pos + len > end) throw new PgpException("Packet length exceeds data.");
                    body.Write(d, pos, len);
                    pos += len;
                    if (!partial) break;
                }
                return new PgpPacket((PacketTag)tag, body.ToArray());
            }
            else
            {
                int tag = (ctb & 0x3C) >> 2;
                int lengthType = ctb & 0x03;
                int len;
                switch (lengthType)
                {
                    case 0:
                        if (pos >= end) throw new PgpException("Truncated packet.");
                        len = d[pos++];
                        break;
                    case 1:
                        if (pos + 2 > end) throw new PgpException("Truncated packet.");
                        len = (d[pos] << 8) | d[pos + 1];
                        pos += 2;
                        break;
                    case 2:
                        if (pos + 4 > end) throw new PgpException("Truncated packet.");
                        len = ReadInt32(d, pos);
                        pos += 4;
                        break;
                    default:
                        len = end - pos;       // indeterminate: runs to the end of the data
                        break;
                }
                if (len < 0 || pos + len > end) throw new PgpException("Packet length exceeds data.");
                byte[] body = new byte[len];
                Array.Copy(d, pos, body, 0, len);
                pos += len;
                return new PgpPacket((PacketTag)tag, body);
            }
        }

        public static int ReadInt32(byte[] d, int pos)
        {
            return (d[pos] << 24) | (d[pos + 1] << 16) | (d[pos + 2] << 8) | d[pos + 3];
        }

        public static uint ReadUInt32(byte[] d, int pos)
        {
            return ((uint)d[pos] << 24) | ((uint)d[pos + 1] << 16) | ((uint)d[pos + 2] << 8) | d[pos + 3];
        }
    }

    public static class PacketWriter
    {
        public static void Write(Stream s, PacketTag tag, byte[] body)
        {
            Write(s, tag, body, 0, body.Length);
        }

        public static void Write(Stream s, PacketTag tag, byte[] body, int offset, int count)
        {
            s.WriteByte((byte)(0xC0 | (int)tag));
            WriteNewLength(s, count);
            s.Write(body, offset, count);
        }

        public static byte[] Encode(PacketTag tag, byte[] body)
        {
            MemoryStream ms = new MemoryStream();
            Write(ms, tag, body);
            return ms.ToArray();
        }

        public static void WriteNewLength(Stream s, int len)
        {
            if (len < 192) s.WriteByte((byte)len);
            else if (len < 8384)
            {
                len -= 192;
                s.WriteByte((byte)((len >> 8) + 192));
                s.WriteByte((byte)(len & 0xFF));
            }
            else
            {
                s.WriteByte(255);
                WriteInt32(s, len);
            }
        }

        public static void WriteInt32(Stream s, int v)
        {
            s.WriteByte((byte)(v >> 24));
            s.WriteByte((byte)(v >> 16));
            s.WriteByte((byte)(v >> 8));
            s.WriteByte((byte)v);
        }

        public static void WriteInt16(Stream s, int v)
        {
            s.WriteByte((byte)(v >> 8));
            s.WriteByte((byte)v);
        }

        public static void WriteTime(Stream s, DateTime t)
        {
            WriteInt32(s, (int)ToUnix(t));
        }

        public static long ToUnix(DateTime t)
        {
            return (long)(t.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        public static DateTime FromUnix(long seconds)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);
        }
    }

    // Multiprecision integers: a two-byte bit count followed by the big-endian magnitude
    // with no leading zero octets.
    public static class Mpi
    {
        public static byte[] Read(byte[] d, ref int pos)
        {
            if (pos + 2 > d.Length) throw new PgpException("Truncated MPI.");
            int bits = (d[pos] << 8) | d[pos + 1];
            pos += 2;
            int len = (bits + 7) / 8;
            if (pos + len > d.Length) throw new PgpException("Truncated MPI.");
            byte[] v = new byte[len];
            Array.Copy(d, pos, v, 0, len);
            pos += len;
            return v;
        }

        public static void Write(Stream s, byte[] magnitude)
        {
            int start = 0;
            while (start < magnitude.Length - 1 && magnitude[start] == 0) start++;
            int len = magnitude.Length - start;
            int bits = 0;
            if (len > 0)
            {
                bits = (len - 1) * 8;
                int top = magnitude[start];
                while (top != 0) { bits++; top >>= 1; }
            }
            PacketWriter.WriteInt16(s, bits);
            s.Write(magnitude, start, len);
        }

        public static byte[] Encode(byte[] magnitude)
        {
            MemoryStream ms = new MemoryStream();
            Write(ms, magnitude);
            return ms.ToArray();
        }

        // Left-pads (or trims leading zeros of) a magnitude to a fixed width, for the raw
        // 32-byte forms the 25519 primitives take.
        public static byte[] ToFixed(byte[] v, int width)
        {
            if (v.Length == width) return v;
            byte[] r = new byte[width];
            if (v.Length > width)
            {
                int extra = v.Length - width;
                for (int i = 0; i < extra; i++)
                    if (v[i] != 0) throw new PgpException("Integer too large for its field.");
                Array.Copy(v, extra, r, 0, width);
            }
            else Array.Copy(v, 0, r, width - v.Length, v.Length);
            return r;
        }
    }

    static class Bytes
    {
        public static byte[] Concat(params byte[][] parts)
        {
            int n = 0;
            foreach (byte[] p in parts) n += p.Length;
            byte[] r = new byte[n];
            int o = 0;
            foreach (byte[] p in parts) { Array.Copy(p, 0, r, o, p.Length); o += p.Length; }
            return r;
        }

        public static byte[] Slice(byte[] d, int offset, int count)
        {
            byte[] r = new byte[count];
            Array.Copy(d, offset, r, 0, count);
            return r;
        }

        public static bool Equal(byte[] a, byte[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static string ToHex(byte[] d)
        {
            if (d == null) return "";
            char[] c = new char[d.Length * 2];
            const string hex = "0123456789ABCDEF";
            for (int i = 0; i < d.Length; i++)
            {
                c[i * 2] = hex[d[i] >> 4];
                c[i * 2 + 1] = hex[d[i] & 15];
            }
            return new string(c);
        }

        public static byte[] FromHex(string s)
        {
            if (s == null) return new byte[0];
            s = s.Replace(" ", "").Replace(":", "");
            byte[] r = new byte[s.Length / 2];
            for (int i = 0; i < r.Length; i++)
                r[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return r;
        }

        public static byte[] Reverse(byte[] d)
        {
            byte[] r = new byte[d.Length];
            for (int i = 0; i < d.Length; i++) r[i] = d[d.Length - 1 - i];
            return r;
        }
    }
}
