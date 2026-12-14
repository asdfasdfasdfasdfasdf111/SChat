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

// A read-only SQLite 3 file reader (sqlite.org/fileformat2.html), enough to walk the
// rowid tables of a Delta Chat backup: page 1 header, sqlite_master, table b-trees
// (interior and leaf pages), record decoding and overflow chains. Column names come
// from the CREATE TABLE text. No WAL, no indexes, no WITHOUT ROWID tables, no SQL. It
// exists because there is no SQLite for the phone this app targets, and the backup
// another Delta Chat hands over is an SQLite database.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeltaChat.Core.Storage
{
    public sealed class SqliteReader : IDisposable
    {
        public sealed class Table
        {
            public string Name;
            public int RootPage;
            public string[] Columns;
            public int RowidColumn = -1;      // the INTEGER PRIMARY KEY column, if any
            public int Column(string name)
            {
                for (int i = 0; i < Columns.Length; i++) if (string.Equals(Columns[i], name, StringComparison.OrdinalIgnoreCase)) return i;
                return -1;
            }
        }

        // One row: values are long, double, string, byte[] or null, in Columns order.
        public sealed class Row
        {
            public Table Table;
            public long Rowid;
            public object[] Values;
            public object this[string column] { get { int i = Table.Column(column); return i < 0 || i >= Values.Length ? null : Values[i]; } }
            public long Int(string column, long def = 0) { object v = this[column]; return v is long ? (long)v : v is double ? (long)(double)v : def; }
            public string Str(string column) { object v = this[column]; return v == null ? "" : v is string ? (string)v : v is byte[] ? Encoding.UTF8.GetString((byte[])v) : v.ToString(); }
            public byte[] Blob(string column) { object v = this[column]; return v as byte[] ?? (v is string ? Encoding.UTF8.GetBytes((string)v) : null); }
        }

        readonly Stream stream;
        readonly int pageSize, usable;
        readonly Dictionary<int, byte[]> cache = new Dictionary<int, byte[]>();
        readonly Dictionary<string, Table> tables = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);

        public SqliteReader(Stream s)
        {
            stream = s;
            byte[] header = new byte[100];
            stream.Seek(0, SeekOrigin.Begin);
            if (ReadFully(header, 100) != 100 || Encoding.ASCII.GetString(header, 0, 15) != "SQLite format 3")
                throw new IOException("Not an SQLite database.");
            pageSize = (header[16] << 8) | header[17];
            if (pageSize == 1) pageSize = 65536;
            usable = pageSize - header[20];
            if (header[18] != 1 || header[19] != 1) throw new IOException("The database uses the WAL format, which cannot be read.");
            // sqlite_master: type, name, tbl_name, rootpage, sql
            Table master = new Table { Name = "sqlite_master", RootPage = 1, Columns = new[] { "type", "name", "tbl_name", "rootpage", "sql" } };
            foreach (Row r in Rows(master))
            {
                if (r.Str("type") != "table") continue;
                Table t = new Table { Name = r.Str("name"), RootPage = (int)r.Int("rootpage") };
                ParseColumns(t, r.Str("sql"));
                tables[t.Name] = t;
            }
        }

        public Table GetTable(string name)
        {
            Table t;
            return tables.TryGetValue(name, out t) ? t : null;
        }

        public IEnumerable<Row> Rows(string table)
        {
            Table t = GetTable(table);
            if (t == null) yield break;
            foreach (Row r in Rows(t)) yield return r;
        }

        // ------------------------------------------------------------ schema
        static void ParseColumns(Table t, string sql)
        {
            List<string> cols = new List<string>();
            // Strip -- comments, then take what is between the outermost parentheses.
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < sql.Length; i++)
            {
                if (sql[i] == '-' && i + 1 < sql.Length && sql[i + 1] == '-') { while (i < sql.Length && sql[i] != '\n') i++; sb.Append(' '); continue; }
                sb.Append(sql[i]);
            }
            string s = sb.ToString();
            int open = s.IndexOf('(');
            int close = s.LastIndexOf(')');
            if (open < 0 || close < open) { t.Columns = new string[0]; return; }
            s = s.Substring(open + 1, close - open - 1);
            int depth = 0, start = 0;
            char quote = '\0';
            for (int i = 0; i <= s.Length; i++)
            {
                char c = i < s.Length ? s[i] : ',';
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '\'' || c == '"' || c == '`') { quote = c; continue; }
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (c == ',' && depth == 0)
                {
                    string def = s.Substring(start, i - start).Trim();
                    start = i + 1;
                    if (def.Length == 0) continue;
                    string upper = def.ToUpperInvariant();
                    if (upper.StartsWith("PRIMARY ") || upper.StartsWith("UNIQUE") || upper.StartsWith("CHECK") || upper.StartsWith("FOREIGN ") || upper.StartsWith("CONSTRAINT ")) continue;
                    string name;
                    if (def[0] == '"' || def[0] == '`' || def[0] == '\'' || def[0] == '[')
                    {
                        char end = def[0] == '[' ? ']' : def[0];
                        int e = def.IndexOf(end, 1);
                        name = def.Substring(1, (e < 0 ? def.Length : e) - 1);
                    }
                    else
                    {
                        int e = 0;
                        while (e < def.Length && !char.IsWhiteSpace(def[e]) && def[e] != '(') e++;
                        name = def.Substring(0, e);
                    }
                    if (upper.Contains("INTEGER PRIMARY KEY")) t.RowidColumn = cols.Count;
                    cols.Add(name);
                }
            }
            t.Columns = cols.ToArray();
        }

        // ------------------------------------------------------------- b-tree
        IEnumerable<Row> Rows(Table t)
        {
            Stack<int> pages = new Stack<int>();
            pages.Push(t.RootPage);
            while (pages.Count > 0)
            {
                int pageNo = pages.Pop();
                byte[] page = Page(pageNo);
                int h = pageNo == 1 ? 100 : 0;
                int type = page[h];
                int cells = (page[h + 3] << 8) | page[h + 4];
                if (type == 0x05)
                {
                    // Interior: push children right to left so rows come out in order.
                    int right = Be32(page, h + 8);
                    List<int> children = new List<int>();
                    for (int i = 0; i < cells; i++)
                    {
                        int cell = (page[h + 12 + 2 * i] << 8) | page[h + 12 + 2 * i + 1];
                        children.Add(Be32(page, cell));
                    }
                    pages.Push(right);
                    for (int i = children.Count - 1; i >= 0; i--) pages.Push(children[i]);
                }
                else if (type == 0x0D)
                {
                    for (int i = 0; i < cells; i++)
                    {
                        int cell = (page[h + 8 + 2 * i] << 8) | page[h + 8 + 2 * i + 1];
                        int pos = cell;
                        long payloadSize = Varint(page, ref pos);
                        long rowid = Varint(page, ref pos);
                        byte[] payload = Payload(page, pos, payloadSize);
                        Row r = new Row { Table = t, Rowid = rowid, Values = Decode(payload, t.Columns.Length) };
                        if (t.RowidColumn >= 0 && t.RowidColumn < r.Values.Length) r.Values[t.RowidColumn] = rowid;
                        yield return r;
                    }
                }
                else if (type != 0x02 && type != 0x0A) throw new IOException("Unexpected page type " + type + " on page " + pageNo + ".");
            }
        }

        // The cell payload, following the overflow chain when it does not fit the page.
        byte[] Payload(byte[] page, int pos, long size)
        {
            int maxLocal = usable - 35;
            int minLocal = (usable - 12) * 32 / 255 - 23;
            int local;
            if (size <= maxLocal) local = (int)size;
            else
            {
                local = minLocal + (int)((size - minLocal) % (usable - 4));
                if (local > maxLocal) local = minLocal;
            }
            byte[] r = new byte[size];
            Buffer.BlockCopy(page, pos, r, 0, local);
            long done = local;
            if (done < size)
            {
                int next = Be32(page, pos + local);
                while (done < size && next != 0)
                {
                    byte[] op = Page(next);
                    next = Be32(op, 0);
                    int n = (int)Math.Min(usable - 4, size - done);
                    Buffer.BlockCopy(op, 4, r, (int)done, n);
                    done += n;
                }
                if (done < size) throw new IOException("Broken overflow chain.");
            }
            return r;
        }

        // ------------------------------------------------------------- records
        static object[] Decode(byte[] p, int columns)
        {
            int pos = 0;
            long headerSize = Varint(p, ref pos);
            List<long> types = new List<long>();
            while (pos < headerSize) types.Add(Varint(p, ref pos));
            object[] values = new object[Math.Max(columns, types.Count)];
            int data = (int)headerSize;
            for (int i = 0; i < types.Count; i++)
            {
                long t = types[i];
                object v;
                if (t == 0) v = null;
                else if (t >= 1 && t <= 6)
                {
                    int len = t == 5 ? 6 : t == 6 ? 8 : (int)t;
                    long n = p[data] >= 0x80 ? -1 : 0;
                    for (int k = 0; k < len; k++) n = (n << 8) | p[data + k];
                    v = n;
                    data += len;
                }
                else if (t == 7) { byte[] b = new byte[8]; for (int k = 0; k < 8; k++) b[k] = p[data + 7 - k]; v = BitConverter.ToDouble(b, 0); data += 8; }
                else if (t == 8) v = 0L;
                else if (t == 9) v = 1L;
                else if (t >= 12 && t % 2 == 0) { int len = (int)((t - 12) / 2); byte[] b = new byte[len]; Buffer.BlockCopy(p, data, b, 0, len); v = b; data += len; }
                else if (t >= 13) { int len = (int)((t - 13) / 2); v = Encoding.UTF8.GetString(p, data, len); data += len; }
                else v = null;
                values[i] = v;
            }
            return values;
        }

        static long Varint(byte[] d, ref int pos)
        {
            long v = 0;
            for (int i = 0; i < 8; i++)
            {
                byte b = d[pos++];
                v = (v << 7) | (uint)(b & 0x7f);
                if ((b & 0x80) == 0) return v;
            }
            return (v << 8) | d[pos++];
        }

        static int Be32(byte[] d, int o) { return (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]; }

        byte[] Page(int no)
        {
            byte[] p;
            if (cache.TryGetValue(no, out p)) return p;
            p = new byte[pageSize];
            stream.Seek((long)(no - 1) * pageSize, SeekOrigin.Begin);
            if (ReadFully(p, pageSize) != pageSize) throw new IOException("Truncated database (page " + no + ").");
            if (cache.Count > 64) cache.Clear();
            cache[no] = p;
            return p;
        }

        int ReadFully(byte[] buf, int count)
        {
            int pos = 0;
            while (pos < count)
            {
                int n = stream.Read(buf, pos, count - pos);
                if (n <= 0) break;
                pos += n;
            }
            return pos;
        }

        public void Dispose() { stream.Dispose(); }
    }
}
