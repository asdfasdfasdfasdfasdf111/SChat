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

// One IMAP connection: connect (with STARTTLS where asked), LOGIN, the tagged command
// loop, SELECT, the fetch/flag/expunge commands a chat client needs, and IDLE. The wire
// handling is the Gnotifier build's, moved onto the host-provided connection so the same
// class runs on the phone and on the desktop test harness.
//
// Bytes travel as Latin-1 where they are text: 0-255 map to chars 0-255 losslessly, so
// nothing is decided about charset until the message headers say what the charset is.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Net;

namespace DeltaChat.Core.Imap
{
    public sealed class ImapFetched
    {
        public long Uid;
        public List<string> Flags = new List<string>();
        public long Size;
        public byte[] Body;                  // BODY[] or BODY[HEADER], whichever was asked for
    }

    public sealed class ImapSession : IDisposable
    {
        public const int DefaultTimeoutMs = 40000;

        readonly IConnectionFactory factory;
        IConnection conn;
        Stream output;
        ImapReader reader;
        int tag;
        readonly SemaphoreSlim writeLock = new SemaphoreSlim(1, 1);

        public bool Connected { get; private set; }
        public bool SupportsIdle { get; private set; }
        public bool SupportsUidPlus { get; private set; }
        public bool SupportsMove { get; private set; }
        public string SelectedMailbox { get; private set; }
        public long UidValidity { get; private set; }
        public long UidNext { get; private set; }
        public long Exists { get; private set; }
        public string Capabilities { get; private set; }
        public Action<string> Log;

        public ImapSession(IConnectionFactory factory)
        {
            this.factory = factory;
            Capabilities = "";
        }

        void Trace(string s) { if (Log != null) Log(s); }

        // ------------------------------------------------------------- connect
        // Returns null on success, or a message describing what went wrong.
        public async Task<string> ConnectAsync(string host, int port, SocketSecurity security, string user, string password, CancellationToken ct)
        {
            try
            {
                bool tls = security == SocketSecurity.Ssl || (security == SocketSecurity.Automatic && port != 143);
                Trace("IMAP: connecting to " + host + ":" + port + (tls ? " (TLS)" : ""));
                conn = await factory.ConnectAsync(host, port, tls, DefaultTimeoutMs, ct).ConfigureAwait(false);
                Attach();
                Connected = true;

                ImapLine greeting = await ReadLineAsync(DefaultTimeoutMs).ConfigureAwait(false);
                if (greeting == null) return "The server closed the connection immediately.";
                if (greeting.Text.StartsWith("* BYE", StringComparison.OrdinalIgnoreCase)) return "The server refused the connection: " + greeting.Text;
                NoteCapabilities(greeting.Text);

                if (!tls && security != SocketSecurity.Plain)
                {
                    ImapResponse st = await CommandAsync("STARTTLS").ConfigureAwait(false);
                    if (!st.Ok) return "The server does not offer STARTTLS.";
                    await conn.UpgradeToTlsAsync(host).ConfigureAwait(false);
                    Attach();
                    Capabilities = "";
                }

                if (Capabilities.Length == 0)
                {
                    ImapResponse caps = await CommandAsync("CAPABILITY").ConfigureAwait(false);
                    foreach (ImapLine line in caps.Lines) NoteCapabilities(line.Text);
                }

                ImapResponse login = await CommandAsync("LOGIN " + Quote(user) + " " + Quote(password)).ConfigureAwait(false);
                if (!login.Ok)
                    return "Sign-in refused by the IMAP server: " + login.TaggedText;
                NoteCapabilities(login.Tagged);

                // CAPABILITY may change after login; ask again so IDLE support is never assumed.
                ImapResponse caps2 = await CommandAsync("CAPABILITY").ConfigureAwait(false);
                foreach (ImapLine line in caps2.Lines) NoteCapabilities(line.Text);
                return null;
            }
            catch (OperationCanceledException) { Connected = false; return "Cancelled."; }
            catch (Exception ex)
            {
                Connected = false;
                return ex.Message;
            }
        }

        void Attach()
        {
            reader = new ImapReader(conn.Input);
            output = conn.Output;
        }

        void NoteCapabilities(string text)
        {
            int at = text.IndexOf("CAPABILITY", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return;
            string caps = text.Substring(at + 10);
            int close = caps.IndexOf(']');
            if (close >= 0) caps = caps.Substring(0, close);
            Capabilities = (Capabilities + " " + caps).Trim();
            string upper = Capabilities.ToUpperInvariant();
            SupportsIdle = upper.Contains(" IDLE") || upper.StartsWith("IDLE", StringComparison.Ordinal);
            SupportsUidPlus = upper.Contains("UIDPLUS");
            SupportsMove = upper.Contains(" MOVE") || upper.StartsWith("MOVE", StringComparison.Ordinal);
        }

        public async Task<string> SelectAsync(string mailbox)
        {
            ImapResponse r = await CommandAsync("SELECT " + Quote(mailbox)).ConfigureAwait(false);
            if (!r.Ok) return "Could not open " + mailbox + ": " + r.TaggedText;

            SelectedMailbox = mailbox;
            UidValidity = UidNext = Exists = 0;
            foreach (ImapLine line in r.Lines)
            {
                if (line.Name == "EXISTS") Exists = line.Number;
                long v;
                if (TryReadCode(line.Text, "UIDVALIDITY", out v)) UidValidity = v;
                if (TryReadCode(line.Text, "UIDNEXT", out v)) UidNext = v;
            }
            return null;
        }

        // "* OK [UIDVALIDITY 12345] ..."
        static bool TryReadCode(string text, string name, out long value)
        {
            value = 0;
            int at = text.IndexOf("[" + name + " ", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return false;
            int i = at + name.Length + 2;
            int start = i;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9') i++;
            if (i == start) return false;
            return long.TryParse(text.Substring(start, i - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        // ------------------------------------------------------------ commands
        public Task<ImapResponse> CommandAsync(string command)
        {
            return CommandAsync(command, DefaultTimeoutMs);
        }

        public async Task<ImapResponse> CommandAsync(string command, int timeoutMs)
        {
            tag++;
            string label = "d" + tag.ToString(CultureInfo.InvariantCulture);
            ImapResponse response = new ImapResponse();

            Trace("IMAP> " + (command.StartsWith("LOGIN", StringComparison.OrdinalIgnoreCase) ? "LOGIN ****" : command));
            await WriteAsync(label + " " + command + "\r\n").ConfigureAwait(false);

            while (true)
            {
                ImapLine line = await ReadLineAsync(timeoutMs).ConfigureAwait(false);
                if (line == null) { Connected = false; return response; }

                if (line.Text.StartsWith(label + " ", StringComparison.Ordinal))
                {
                    response.Tagged = line.Text;
                    response.Ok = line.Text.StartsWith(label + " OK", StringComparison.OrdinalIgnoreCase);
                    response.No = line.Text.StartsWith(label + " NO", StringComparison.OrdinalIgnoreCase);
                    if (!response.Ok) Trace("IMAP< " + line.Text);
                    return response;
                }
                response.Lines.Add(line);
                NoteUnsolicited(line);
            }
        }

        // EXISTS and EXPUNGE can turn up in the middle of any reply, not only during IDLE.
        void NoteUnsolicited(ImapLine line)
        {
            if (!line.Untagged) return;
            if (line.Name == "EXISTS") Exists = line.Number;
            else if (line.Name == "EXPUNGE" && Exists > 0) Exists--;
        }

        // ------------------------------------------------------------- fetching
        // UIDs and sizes of everything at or above a UID, cheapest possible query.
        public async Task<List<ImapFetched>> FetchSummaryAsync(long fromUid)
        {
            List<ImapFetched> list = new List<ImapFetched>();
            ImapResponse r = await CommandAsync("UID FETCH " + fromUid.ToString(CultureInfo.InvariantCulture) + ":* (UID FLAGS RFC822.SIZE)", 120000).ConfigureAwait(false);
            foreach (ImapLine line in r.Named("FETCH"))
            {
                Tok data = line.FetchData;
                long uid = ImapParser.NamedNumber(data, "UID");
                if (uid < fromUid) continue;                      // "n:*" also returns the last message
                ImapFetched f = new ImapFetched();
                f.Uid = uid;
                f.Flags = ImapParser.Flags(data);
                f.Size = ImapParser.NamedNumber(data, "RFC822.SIZE");
                list.Add(f);
            }
            return list;
        }

        // Headers only, for deciding what to download in full.
        public Task<List<ImapFetched>> FetchHeadersAsync(IList<long> uids)
        {
            return FetchAsync(uids, "BODY.PEEK[HEADER]", 120000);
        }

        public Task<List<ImapFetched>> FetchFullAsync(IList<long> uids)
        {
            return FetchAsync(uids, "BODY.PEEK[]", 300000);
        }

        async Task<List<ImapFetched>> FetchAsync(IList<long> uids, string item, int timeoutMs)
        {
            List<ImapFetched> list = new List<ImapFetched>();
            if (uids.Count == 0) return list;
            ImapResponse r = await CommandAsync("UID FETCH " + Set(uids) + " (UID FLAGS RFC822.SIZE " + item + ")", timeoutMs).ConfigureAwait(false);
            foreach (ImapLine line in r.Named("FETCH"))
            {
                Tok data = line.FetchData;
                ImapFetched f = new ImapFetched();
                f.Uid = ImapParser.NamedNumber(data, "UID");
                f.Flags = ImapParser.Flags(data);
                f.Size = ImapParser.NamedNumber(data, "RFC822.SIZE");
                Tok body = ImapParser.NamedValue(data, "BODY[");
                f.Body = body == null || body.IsNil ? new byte[0] : body.RawBytes;
                if (f.Uid > 0) list.Add(f);
            }
            return list;
        }

        public static string Set(IList<long> uids)
        {
            StringBuilder sb = new StringBuilder();
            foreach (long u in uids)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(u.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- flags
        public async Task<bool> StoreFlagsAsync(IList<long> uids, bool add, string flags)
        {
            if (uids.Count == 0) return true;
            ImapResponse r = await CommandAsync("UID STORE " + Set(uids) + " " + (add ? "+" : "-") + "FLAGS.SILENT (" + flags + ")").ConfigureAwait(false);
            return r.Ok;
        }

        public async Task<bool> DeleteAsync(IList<long> uids)
        {
            if (uids.Count == 0) return true;
            if (!await StoreFlagsAsync(uids, true, "\\Deleted").ConfigureAwait(false)) return false;
            ImapResponse r = await CommandAsync(SupportsUidPlus ? "UID EXPUNGE " + Set(uids) : "EXPUNGE").ConfigureAwait(false);
            return r.Ok;
        }

        // The folder the server marks \Junk (RFC 6154), or a well-known spam name; null if none.
        public async Task<string> FindJunkFolderAsync()
        {
            ImapResponse r = await CommandAsync("LIST \"\" \"*\"").ConfigureAwait(false);
            string byName = null;
            foreach (ImapLine line in r.Named("LIST"))
            {
                // * LIST (\HasNoChildren \Junk) "/" "[Gmail]/Spam"
                List<Tok> t = line.Tokens;
                if (t.Count < 5) continue;
                Tok flags = t[2];
                string name = Tok.TextOf(t[t.Count - 1]);
                if (name == null) continue;
                if (flags.IsList && flags.Items != null)
                    foreach (Tok fl in flags.Items)
                        if (fl.Value != null && fl.Value.Equals("\\Junk", StringComparison.OrdinalIgnoreCase)) return name;
                string lower = name.ToLowerInvariant();
                if (byName == null && (lower == "spam" || lower == "junk" || lower.EndsWith("/spam") || lower.EndsWith("/junk") || lower == "junk e-mail"))
                    byName = name;
            }
            return byName;
        }

        // Moves messages to another folder: UID MOVE where the server has it, else copy and delete.
        public async Task<bool> MoveAsync(IList<long> uids, string toFolder)
        {
            if (uids.Count == 0) return true;
            if (SupportsMove)
            {
                ImapResponse r = await CommandAsync("UID MOVE " + Set(uids) + " " + Quote(toFolder)).ConfigureAwait(false);
                return r.Ok;
            }
            ImapResponse c = await CommandAsync("UID COPY " + Set(uids) + " " + Quote(toFolder)).ConfigureAwait(false);
            if (!c.Ok) return false;
            return await DeleteAsync(uids).ConfigureAwait(false);
        }

        public async Task<bool> NoopAsync()
        {
            ImapResponse r = await CommandAsync("NOOP").ConfigureAwait(false);
            return r.Ok;
        }

        // ---------------------------------------------------------------- idle
        // RFC 2177. The server answers "+ idling" and then says nothing until something
        // happens in the mailbox: no polling, no timer, the phone's radio stays asleep.
        string idleTag;
        public bool Idling { get { return idleTag != null; } }

        public async Task<bool> BeginIdleAsync()
        {
            if (!SupportsIdle) return false;
            tag++;
            string label = "d" + tag.ToString(CultureInfo.InvariantCulture);
            await WriteAsync(label + " IDLE\r\n").ConfigureAwait(false);

            ImapLine line = await ReadLineAsync(DefaultTimeoutMs).ConfigureAwait(false);
            if (line == null) { Connected = false; return false; }
            if (line.Continuation) { idleTag = label; return true; }
            // Refused; the tagged reply was that line. The connection stays usable.
            return false;
        }

        // Waits for the server to say something. Returns the untagged lines it sent, an
        // empty list if the wait simply expired (time to renew the IDLE), or null if the
        // connection died - which on a phone is normal and frequent.
        public async Task<List<ImapLine>> WaitForIdleEventAsync(int timeoutMs)
        {
            List<ImapLine> events = new List<ImapLine>();
            ImapLine line;
            try { line = await ReadLineAsync(timeoutMs).ConfigureAwait(false); }
            catch (TimeoutException) { return events; }

            if (line == null) { Connected = false; return null; }
            if (idleTag != null && line.Text.StartsWith(idleTag + " ", StringComparison.Ordinal))
            {
                // DONE was sent from elsewhere (Interrupt) and this is its completion.
                idleTag = null;
                return events;
            }
            events.Add(line);
            NoteUnsolicited(line);

            // Drain anything else already in the buffer, so a burst of five messages is
            // handled as one wake-up rather than five.
            while (reader != null && reader.Buffered)
            {
                ImapLine more;
                try { more = await ReadLineAsync(2000).ConfigureAwait(false); }
                catch (TimeoutException) { break; }
                if (more == null) { Connected = false; break; }
                if (idleTag != null && more.Text.StartsWith(idleTag + " ", StringComparison.Ordinal)) { idleTag = null; break; }
                events.Add(more);
                NoteUnsolicited(more);
            }
            return events;
        }

        public async Task EndIdleAsync()
        {
            if (idleTag == null) return;
            string label = idleTag;
            try
            {
                await WriteAsync("DONE\r\n").ConfigureAwait(false);
                while (idleTag != null)
                {
                    ImapLine line = await ReadLineAsync(DefaultTimeoutMs).ConfigureAwait(false);
                    if (line == null) { Connected = false; break; }
                    if (line.Text.StartsWith(label + " ", StringComparison.Ordinal)) break;
                    NoteUnsolicited(line);
                }
            }
            catch (Exception) { Connected = false; }
            idleTag = null;
        }

        // Sends DONE without waiting, from another thread, so that a wait in
        // WaitForIdleEventAsync returns promptly. The waiting side sees the tagged reply.
        public void Interrupt()
        {
            if (idleTag == null || output == null) return;
            try
            {
                byte[] bytes = Encoding.ASCII.GetBytes("DONE\r\n");
                writeLock.Wait();
                try
                {
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush();
                }
                finally { writeLock.Release(); }
            }
            catch (Exception) { }
        }

        public async Task LogoutAsync()
        {
            try { await CommandAsync("LOGOUT", 5000).ConfigureAwait(false); } catch (Exception) { }
        }

        // --------------------------------------------------------------- wire
        async Task WriteAsync(string text)
        {
            byte[] bytes = Charsets.Latin1Bytes(text);
            await writeLock.WaitAsync().ConfigureAwait(false);
            try
            {
                await output.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                await output.FlushAsync().ConfigureAwait(false);
            }
            finally { writeLock.Release(); }
        }

        async Task<ImapLine> ReadLineAsync(int timeoutMs)
        {
            if (reader == null) return null;
            ImapLine line = await reader.ReadLineAsync(timeoutMs).ConfigureAwait(false);
            if (line == null) Connected = false;
            return line;
        }

        public static string Quote(string s)
        {
            return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        public void Dispose()
        {
            Connected = false;
            idleTag = null;
            try { if (conn != null) conn.Dispose(); } catch (Exception) { }
            conn = null;
            reader = null;
            output = null;
        }
    }
}
