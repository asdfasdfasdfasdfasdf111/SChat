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

// Charset decoding without System.Text.Encoding.CodePages, which .NET Native on the phone
// handles badly. Chat messages are UTF-8; the tables here cover the single-byte charsets a
// classic mail client in this app's likely audience still sends.
using System;
using System.Text;

namespace DeltaChat.Core.Mime
{
    public static class Charsets
    {
        // Windows-1251, the Cyrillic code page, 0x80-0xFF.
        static readonly char[] Cp1251 = (
            "ЂЃ‚ѓ„…†‡€‰Љ‹ЊЌЋЏ" +
            "ђ‘’“”•–—�™љ›њќћџ" +
            " ЎўЈ¤Ґ¦§Ё©Є«¬­®Ї" +
            "°±Ііґµ¶·ё№є»јЅѕї" +
            "АБВГДЕЖЗИЙКЛМНОП" +
            "РСТУФХЦЧШЩЪЫЬЭЮЯ" +
            "абвгдежзийклмноп" +
            "рстуфхцчшщъыьэюя").ToCharArray();

        // Windows-1252 differs from Latin-1 only in 0x80-0x9F.
        static readonly char[] Cp1252High = (
            "€�‚ƒ„…†‡ˆ‰Š‹Œ�Ž�" +
            "�‘’“”•–—˜™š›œ�žŸ").ToCharArray();

        // KOI8-R, 0x80-0xFF.
        static readonly char[] Koi8R = (
            "─│┌┐└┘├┤┬┴┼▀▄█▌▐" +
            "░▒▓⌠■∙√≈≤≥ ⌡°²·÷" +
            "═║╒ё╓╔╕╖╗╘╙╚╛╜╝╞" +
            "╟╠╡Ё╢╣╤╥╦╧╨╩╪╫╬©" +
            "юабцдефгхийклмно" +
            "пярстужвьызшэщчъ" +
            "ЮАБЦДЕФГХИЙКЛМНО" +
            "ПЯРСТУЖВЬЫЗШЭЩЧЪ").ToCharArray();

        public static string Decode(byte[] data, string charset)
        {
            return Decode(data, 0, data.Length, charset);
        }

        public static string Decode(byte[] data, int offset, int count, string charset)
        {
            string cs = (charset ?? "").Trim().Trim('"').ToLowerInvariant();
            switch (cs)
            {
                case "":
                case "utf-8":
                case "utf8":
                case "us-ascii":
                case "ascii":
                    return DecodeUtf8Lenient(data, offset, count);
                case "iso-8859-1":
                case "latin1":
                case "iso8859-1":
                case "iso-8859-15":
                    return Latin1(data, offset, count);
                case "windows-1252":
                case "cp1252":
                    return Table(data, offset, count, Cp1252High, true);
                case "windows-1251":
                case "cp1251":
                    return Table(data, offset, count, Cp1251, false);
                case "koi8-r":
                case "koi8-u":
                    return Table(data, offset, count, Koi8R, false);
                case "utf-16":
                case "utf-16le":
                    return Encoding.Unicode.GetString(data, offset, count);
                case "utf-16be":
                    return Encoding.BigEndianUnicode.GetString(data, offset, count);
                default:
                    return DecodeUtf8Lenient(data, offset, count);
            }
        }

        // UTF-8 if it is valid UTF-8, otherwise Latin-1: a wrong charset label is common,
        // and mojibake beats replacement characters.
        public static string DecodeUtf8Lenient(byte[] data, int offset, int count)
        {
            try
            {
                return new UTF8Encoding(false, true).GetString(data, offset, count);
            }
            catch (DecoderFallbackException)
            {
                return Latin1(data, offset, count);
            }
        }

        public static string Latin1(byte[] data, int offset, int count)
        {
            char[] c = new char[count];
            for (int i = 0; i < count; i++) c[i] = (char)data[offset + i];
            return new string(c);
        }

        public static byte[] Latin1Bytes(string s)
        {
            byte[] b = new byte[s.Length];
            for (int i = 0; i < s.Length; i++) b[i] = (byte)(s[i] & 0xFF);
            return b;
        }

        static string Table(byte[] data, int offset, int count, char[] table, bool highOnly)
        {
            char[] c = new char[count];
            for (int i = 0; i < count; i++)
            {
                byte b = data[offset + i];
                if (b < 0x80) c[i] = (char)b;
                else if (highOnly) c[i] = b < 0xA0 ? table[b - 0x80] : (char)b;
                else c[i] = table[b - 0x80];
            }
            return new string(c);
        }
    }
}
