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

// SMTP submission (RFC 5321, RFC 4954 AUTH): EHLO, STARTTLS where the port calls for it,
// AUTH PLAIN or LOGIN, and one message per MAIL FROM / RCPT TO / DATA exchange. A reply
// code in the 5xx range is a permanent failure and the message is not tried again; 4xx
// and connection trouble are retried by the sender loop.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Net;

namespace DeltaChat.Core.Smtp
{
    public sealed class SmtpException : Exception
    {
        public int Code;
        public bool Permanent { get { return Code >= 500 && Code < 600; } }
        public SmtpException(int code, string message) : base(message) { Code = code; }
    }

    public sealed class SmtpSession : IDisposable
    {
        const int TimeoutMs = 60000;

        readonly IConnectionFactory factory;
        IConnection conn;
        Stream input, output;
        readonly byte[] buf = new byte[8192];
        int have, taken;
        string extensions = "";

        public Action<string> Log;
        public bool Connected { get; private set; }

        public SmtpSession(IConnectionFactory factory) { this.factory = factory; }

        void Trace(string s) { if (Log != null) Log(s); }

        public async Task ConnectAsync(string host, int port, SocketSecurity security, string user, string password, CancellationToken ct)
        {
            bool tls = security == SocketSecurity.Ssl || (security == SocketSecurity.Automatic && port == 465);
            Trace("SMTP: connecting to " + host + ":" + port + (tls ? " (TLS)" : ""));
            conn = await factory.ConnectAsync(host, port, tls, TimeoutMs, ct).ConfigureAwait(false);
            input = conn.Input;
            output = conn.Output;
            Connected = true;

            Expect(await ReadReplyAsync().ConfigureAwait(false), 220);
            await EhloAsync(host).ConfigureAwait(false);

            if (!tls && security != SocketSecurity.Plain)
            {
                if (extensions.IndexOf("STARTTLS", StringComparison.OrdinalIgnoreCase) < 0 && security == SocketSecurity.StartTls)
                    throw new SmtpException(0, "The server does not offer STARTTLS.");
                if (extensions.IndexOf("STARTTLS", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Expect(await SendAsync("STARTTLS").ConfigureAwait(false), 220);
                    await conn.UpgradeToTlsAsync(host).ConfigureAwait(false);
                    input = conn.Input;
                    output = conn.Output;
                    have = taken = 0;
                    await EhloAsync(host).ConfigureAwait(false);
                }
            }

            if (!string.IsNullOrEmpty(user))
            {
                string up = extensions.ToUpperInvariant();
                if (up.Contains("PLAIN") || !up.Contains("LOGIN"))
                {
                    string token = Convert.ToBase64String(Encoding.UTF8.GetBytes("\0" + user + "\0" + password));
                    Expect(await SendAsync("AUTH PLAIN " + token, "AUTH PLAIN ****").ConfigureAwait(false), 235);
                }
                else
                {
                    Expect(await SendAsync("AUTH LOGIN").ConfigureAwait(false), 334);
                    Expect(await SendAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(user)), "****").ConfigureAwait(false), 334);
                    Expect(await SendAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(password)), "****").ConfigureAwait(false), 235);
                }
            }
        }

        async Task EhloAsync(string host)
        {
            Reply r = await SendAsync("EHLO [127.0.0.1]").ConfigureAwait(false);
            if (r.Code != 250)
            {
                r = await SendAsync("HELO [127.0.0.1]").ConfigureAwait(false);
                Expect(r, 250);
            }
            extensions = r.Text;
        }

        public async Task SendMessageAsync(string from, IList<string> recipients, byte[] message)
        {
            if (recipients.Count == 0) throw new SmtpException(550, "No recipients.");
            bool eightBit = extensions.IndexOf("8BITMIME", StringComparison.OrdinalIgnoreCase) >= 0;
            Expect(await SendAsync("MAIL FROM:<" + from + ">" + (eightBit ? " BODY=8BITMIME" : "")).ConfigureAwait(false), 250);
            int accepted = 0;
            SmtpException lastRcpt = null;
            foreach (string rcpt in recipients)
            {
                Reply r = await SendAsync("RCPT TO:<" + rcpt + ">").ConfigureAwait(false);
                if (r.Code == 250 || r.Code == 251) accepted++;
                else lastRcpt = new SmtpException(r.Code, "Recipient " + rcpt + " refused: " + r.Text);
            }
            if (accepted == 0)
            {
                await SendAsync("RSET").ConfigureAwait(false);
                throw lastRcpt ?? new SmtpException(550, "All recipients refused.");
            }
            Expect(await SendAsync("DATA").ConfigureAwait(false), 354);

            await WriteDataAsync(message).ConfigureAwait(false);
            Reply done = await ReadReplyAsync().ConfigureAwait(false);
            Expect(done, 250);
            Trace("SMTP: message accepted: " + done.Text);
        }

        // Dot-stuffing and the terminating line, RFC 5321 section 4.5.2.
        async Task WriteDataAsync(byte[] message)
        {
            MemoryStream ms = new MemoryStream(message.Length + 64);
            bool lineStart = true;
            for (int i = 0; i < message.Length; i++)
            {
                byte b = message[i];
                if (lineStart && b == (byte)'.') ms.WriteByte((byte)'.');
                ms.WriteByte(b);
                lineStart = b == (byte)'\n';
            }
            if (!lineStart) { ms.WriteByte((byte)'\r'); ms.WriteByte((byte)'\n'); }
            ms.WriteByte((byte)'.');
            ms.WriteByte((byte)'\r');
            ms.WriteByte((byte)'\n');
            byte[] data = ms.ToArray();
            await output.WriteAsync(data, 0, data.Length).ConfigureAwait(false);
            await output.FlushAsync().ConfigureAwait(false);
        }

        public async Task QuitAsync()
        {
            try { await SendAsync("QUIT").ConfigureAwait(false); } catch (Exception) { }
        }

        // ---------------------------------------------------------------- wire
        sealed class Reply
        {
            public int Code;
            public string Text = "";
        }

        static void Expect(Reply r, int code)
        {
            if (r.Code != code) throw new SmtpException(r.Code, r.Text);
        }

        Task<Reply> SendAsync(string line) { return SendAsync(line, line); }

        async Task<Reply> SendAsync(string line, string traceAs)
        {
            Trace("SMTP> " + traceAs);
            byte[] bytes = Encoding.UTF8.GetBytes(line + "\r\n");
            await output.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
            await output.FlushAsync().ConfigureAwait(false);
            return await ReadReplyAsync().ConfigureAwait(false);
        }

        async Task<Reply> ReadReplyAsync()
        {
            Reply r = new Reply();
            StringBuilder text = new StringBuilder();
            while (true)
            {
                string line = await ReadLineAsync().ConfigureAwait(false);
                if (line == null) { Connected = false; throw new SmtpException(0, "The server closed the connection."); }
                if (line.Length < 3) continue;
                int code;
                int.TryParse(line.Substring(0, 3), out code);
                r.Code = code;
                if (text.Length > 0) text.Append('\n');
                text.Append(line.Length > 4 ? line.Substring(4) : "");
                if (line.Length < 4 || line[3] != '-') break;
            }
            r.Text = text.ToString();
            if (r.Code >= 400) Trace("SMTP< " + r.Code + " " + r.Text);
            return r;
        }

        async Task<string> ReadLineAsync()
        {
            StringBuilder sb = new StringBuilder();
            while (true)
            {
                if (taken >= have)
                {
                    Task<int> read = input.ReadAsync(buf, 0, buf.Length);
                    if (await Task.WhenAny(read, Task.Delay(TimeoutMs)).ConfigureAwait(false) != read)
                        throw new SmtpException(0, "The SMTP server stopped answering.");
                    have = await read.ConfigureAwait(false);
                    taken = 0;
                    if (have <= 0) return sb.Length > 0 ? sb.ToString() : null;
                }
                byte b = buf[taken++];
                if (b == '\n')
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] == '\r') sb.Length--;
                    return sb.ToString();
                }
                sb.Append((char)b);
            }
        }

        public void Dispose()
        {
            Connected = false;
            try { if (conn != null) conn.Dispose(); } catch (Exception) { }
            conn = null;
        }
    }
}
