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

// "Add as second device": fetching a backup from another Delta Chat over the local
// network, the receiving half of deltachat-core's imex/transfer.rs. The other device
// shows a DCBACKUP QR code with an auth token and its iroh node address; we ping it
// (Disco), open a QUIC connection with the node-key TLS (IrohIdentity), send the token,
// read an 8-byte size and then a tar of the database and blobs, and answer with one
// byte. The tar is unpacked while it streams. Only direct addresses are used: the phone
// and the other device are expected on the same Wi-Fi, and no relay is involved.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Net;
using DeltaChat.Core.Storage;
using DeltaChat.Core.Tls;

namespace DeltaChat.Core.Transfer
{
    public sealed class BackupTicket
    {
        public int Version;
        public string AuthToken;
        public byte[] NodeId;
        public readonly List<KeyValuePair<string, int>> Addresses = new List<KeyValuePair<string, int>>();

        // DCBACKUP<version>:<auth token>&<NodeAddr JSON>
        public static BackupTicket Parse(string qr)
        {
            if (qr == null) return null;
            qr = qr.Trim();
            if (!qr.StartsWith("DCBACKUP", StringComparison.OrdinalIgnoreCase)) return null;
            int colon = qr.IndexOf(':');
            if (colon < 0) return null;
            int version;
            if (!int.TryParse(qr.Substring(8, colon - 8), out version)) return null;
            int amp = qr.IndexOf('&', colon);
            if (amp < 0) return null;
            BackupTicket t = new BackupTicket { Version = version, AuthToken = qr.Substring(colon + 1, amp - colon - 1) };
            Dictionary<string, object> addr = Json.Parse(qr.Substring(amp + 1)) as Dictionary<string, object>;
            if (addr == null) return null;
            string nodeId = Json.Str(addr, "node_id");
            if (nodeId.Length != 64) return null;
            t.NodeId = TlsCrypto.FromHex(nodeId);
            foreach (object o in Json.List(addr, "direct_addresses"))
            {
                string s = o as string;
                if (s == null) continue;
                int p = s.LastIndexOf(':');
                if (p < 0) continue;
                string host = s.Substring(0, p).Trim('[', ']');
                int port;
                if (int.TryParse(s.Substring(p + 1), out port)) t.Addresses.Add(new KeyValuePair<string, int>(host, port));
            }
            // IPv4 first (the phone's Wi-Fi is IPv4), link-local IPv6 last.
            t.Addresses.Sort((a, b) => Rank(a.Key).CompareTo(Rank(b.Key)));
            return t;
        }

        // A phone's own Wi-Fi is normally 192.168.x; 10.x and 172.16-31 come next (172.x is
        // often a virtual adapter on a desktop, so it is not first); other IPv4 after that,
        // then IPv6 with link-local last. The first that answers a ping is used.
        static int Rank(string host)
        {
            if (host.IndexOf(':') >= 0) return host.StartsWith("fe80", StringComparison.OrdinalIgnoreCase) ? 6 : 5;
            if (host.StartsWith("192.168.")) return 0;
            if (host.StartsWith("10.")) return 1;
            if (host.StartsWith("172.")) return 2;
            return 3;
        }
    }

    public static class BackupReceiver
    {
        public const string Alpn = "/deltachat/backup";
        public const string DatabaseName = "dc_database_backup.sqlite";

        // Receives the backup into directory: the database file and a "blobs" folder.
        // progress(done, total) counts payload bytes as the other side estimates them.
        public static async Task ReceiveAsync(BackupTicket ticket, IUdpSocketFactory udp, string directory,
            Action<long, long> progress, Action<string> log, CancellationToken ct)
        {
            if (ticket.Addresses.Count == 0) throw new IOException("The code contains no address to connect to; both devices must be on the same network.");
            // A test rig on one multi-homed machine can pin the loopback path that does not
            // drop packets (DCBACKUP_PIN_HOST); never set on a phone.
            string pin = Environment.GetEnvironmentVariable("DCBACKUP_PIN_HOST");
            if (!string.IsNullOrEmpty(pin)) ticket.Addresses.RemoveAll(a => a.Key != pin);
            IrohIdentity identity = new IrohIdentity();
            log("Transfer: our node " + identity.NodeIdHex.Substring(0, 10) + ", theirs " + TlsCrypto.Hex(ticket.NodeId).Substring(0, 10));
            // Each address gets its own attempt with a time budget; the first that carries
            // the whole backup wins. A path that connects but then stalls (a phone can have
            // several addresses in the code, only one reachable) is abandoned for the next.
            Exception last = null;
            bool anyConnected = false;
            foreach (KeyValuePair<string, int> a in ticket.Addresses)
            {
                ct.ThrowIfCancellationRequested();
                using (CancellationTokenSource attempt = CancellationTokenSource.CreateLinkedTokenSource(ct))
                using (IUdpSocket socket = udp.Create())
                {
                    attempt.CancelAfter(90000);
                    Session session = new Session(socket, identity, ticket, a.Key, a.Value, log);
                    try
                    {
                        await session.RunAsync(directory, progress, attempt.Token).ConfigureAwait(false);
                        return;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        last = ex;
                        anyConnected |= session.GotPastHandshake;
                        log("Transfer via " + a.Key + ":" + a.Value + " failed: " + ex.Message);
                    }
                }
            }
            if (anyConnected) throw new IOException("Connected to the other device, but the backup did not come through. Both devices should stay on the same Wi-Fi. (" + (last != null ? last.Message : "") + ")");
            throw new IOException("Could not reach the other device at " + Describe(ticket) + ". Both devices must be on the same Wi-Fi. " + (last != null ? last.Message : ""));
        }

        static string Describe(BackupTicket t)
        {
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, int> a in t.Addresses) { if (sb.Length > 0) sb.Append(", "); sb.Append(a.Key).Append(':').Append(a.Value); }
            return sb.ToString();
        }

        sealed class Session
        {
            readonly IUdpSocket socket;
            readonly IrohIdentity identity;
            readonly BackupTicket ticket;
            readonly string host;
            readonly int port;
            readonly Action<string> log;
            readonly TaskCompletionSource<bool> pong = new TaskCompletionSource<bool>();
            QuicConnection quic;
            public bool GotPastHandshake;

            // Where to send: starts at the ticket address, but follows the address the peer's
            // own packets arrive from. iroh can move the connection to a hole-punched path
            // with different ports once it is up; if we kept sending ACKs to the original
            // ticket port after that, they would go nowhere, the sender would stop getting our
            // ACKs and credit, and its stream write would time out ("connection lost").
            volatile string curHost;
            volatile int curPort;

            public Session(IUdpSocket s, IrohIdentity id, BackupTicket t, string h, int p, Action<string> l)
            {
                socket = s; identity = id; ticket = t; host = h; port = p; log = l;
                curHost = h; curPort = p;
            }

            Task SendAsync(byte[] d, int count) { return socket.SendAsync(d, count, curHost, curPort); }

            void FollowPeer(string fromHost, int fromPort)
            {
                if (fromPort == 0 || string.IsNullOrEmpty(fromHost)) return;
                if (fromHost == curHost && fromPort == curPort) return;
                log("Transfer: peer moved to " + fromHost + ":" + fromPort + " (was " + curHost + ":" + curPort + ")");
                curHost = fromHost; curPort = fromPort;
            }

            void OnDatagram(byte[] d, string fromHost, int fromPort)
            {
                if (Disco.LooksLikeDisco(d, d.Length))
                {
                    byte[] sender;
                    byte[] msg = Disco.Open(d, d.Length, identity.Seed, out sender);
                    if (msg == null || msg.Length < 2 || !TlsCrypto.ConstantTimeEquals(sender, ticket.NodeId)) return;
                    if (msg[0] == Disco.Ping && msg.Length >= 2 + 12 + 32)
                    {
                        byte[] txId = TlsCrypto.Slice(msg, 2, 12);
                        byte[] reply = Disco.Seal(identity.Seed, identity.PublicKey, ticket.NodeId,
                            Disco.PongMessage(txId, ParseIp(fromHost), fromPort));
                        socket.SendAsync(reply, reply.Length, fromHost, fromPort).ContinueWith(t => { var _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    }
                    else if (msg[0] == Disco.Pong) pong.TrySetResult(true);
                    return;
                }
                // A QUIC packet: this is the live path. Send everything back to where it came from.
                if (quic != null) { FollowPeer(fromHost, fromPort); quic.Deliver(d); }
            }

            static byte[] ParseIp(string host)
            {
                string[] parts = host.Split('.');
                if (parts.Length == 4)
                {
                    byte[] r = new byte[4];
                    for (int i = 0; i < 4; i++) r[i] = byte.Parse(parts[i]);
                    return r;
                }
                return new byte[16];
            }

            public async Task RunAsync(string directory, Action<long, long> progress, CancellationToken ct)
            {
                await socket.BindAsync(OnDatagram).ConfigureAwait(false);
                // iroh drops QUIC from addresses it has not seen a ping from; ping until it
                // answers.
                bool answered = false;
                for (int attempt = 0; attempt < 4 && !answered; attempt++)
                {
                    byte[] ping = Disco.Seal(identity.Seed, identity.PublicKey, ticket.NodeId, Disco.PingMessage(TlsCrypto.Random(12), identity.PublicKey));
                    await SendAsync(ping, ping.Length).ConfigureAwait(false);
                    Task done = await Task.WhenAny(pong.Task, Task.Delay(700 * (attempt + 1), ct)).ConfigureAwait(false);
                    answered = done == pong.Task;
                }
                if (!answered) throw new IOException("no answer to the discovery ping");
                log("Transfer: " + host + ":" + port + " answered the ping, connecting");

                quic = new QuicConnection(SendAsync, identity.TlsOptionsFor(ticket.NodeId, Alpn, null), log);
                // iroh keeps a direct path open only while it keeps seeing disco pings from
                // it; one ping at the start is enough to connect, but if the pings then stop
                // iroh expires the path mid-transfer and silently drops our QUIC packets - the
                // sender stops getting our ACKs and credit, and the whole transfer deadlocks
                // until the idle timeout. So keep pinging in the background the entire time.
                using (CancellationTokenSource keepalive = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    Task pinger = PingLoopAsync(keepalive.Token);
                    try
                    {
                        await quic.ConnectAsync(15000, ct).ConfigureAwait(false);
                        GotPastHandshake = true;
                        await quic.SendAsync(Encoding.ASCII.GetBytes(ticket.AuthToken), false, ct).ConfigureAwait(false);
                        byte[] sizeBytes = await ReadExactAsync(8, ct).ConfigureAwait(false);
                        if (sizeBytes == null) throw new IOException("The other device closed the connection before sending anything; is the code still valid?");
                        long total = 0;
                        for (int i = 0; i < 8; i++) total = (total << 8) | sizeBytes[i];
                        log("Transfer: backup is about " + (total / 1024) + " KB");
                        progress(0, total);
                        await UnpackTarAsync(directory, total, progress, ct).ConfigureAwait(false);
                        await quic.SendAsync(new byte[] { (byte)'.' }, true, ct).ConfigureAwait(false);
                        log("Transfer: acknowledged");
                        // Give the acknowledgement a moment to be delivered and acked before closing.
                        await Task.Delay(400, ct).ConfigureAwait(false);
                        await quic.CloseAsync(0, "done").ConfigureAwait(false);
                    }
                    finally { keepalive.Cancel(); try { await pinger.ConfigureAwait(false); } catch (Exception) { } quic.Dispose(); }
                }
            }

            // Keeps iroh's direct path from expiring: a disco ping every couple of seconds
            // for the life of the transfer. Best-effort; failures are ignored.
            async Task PingLoopAsync(CancellationToken ct)
            {
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        await Task.Delay(2000, ct).ConfigureAwait(false);
                        byte[] ping = Disco.Seal(identity.Seed, identity.PublicKey, ticket.NodeId, Disco.PingMessage(TlsCrypto.Random(12), identity.PublicKey));
                        try { await SendAsync(ping, ping.Length).ConfigureAwait(false); } catch (Exception) { }
                    }
                }
                catch (OperationCanceledException) { }
            }

            async Task<byte[]> ReadExactAsync(int count, CancellationToken ct)
            {
                byte[] buf = new byte[count];
                int pos = 0;
                while (pos < count)
                {
                    int n = await quic.ReadAsync(buf, pos, count - pos, ct).ConfigureAwait(false);
                    if (n <= 0) return null;
                    pos += n;
                }
                return buf;
            }

            // A ustar/GNU tar as tokio-tar writes it: 512-byte headers, data padded to 512,
            // two zero blocks at the end, 'L' entries for long names.
            async Task UnpackTarAsync(string directory, long total, Action<long, long> progress, CancellationToken ct)
            {
                Directory.CreateDirectory(directory);
                Directory.CreateDirectory(Path.Combine(directory, "blobs"));
                long payloadDone = 0;
                string longName = null;
                byte[] copy = new byte[64 * 1024];
                while (true)
                {
                    byte[] header = await ReadExactAsync(512, ct).ConfigureAwait(false);
                    if (header == null) throw new IOException("The transfer ended in the middle of the archive.");
                    bool zero = true;
                    foreach (byte b in header) if (b != 0) { zero = false; break; }
                    if (zero) break;
                    string name = Field(header, 0, 100);
                    long size = Octal(header, 124, 12);
                    char type = (char)header[156];
                    string prefix = Field(header, 345, 155);
                    if (prefix.Length > 0) name = prefix + "/" + name;
                    if (longName != null) { name = longName; longName = null; }
                    long padded = (size + 511) / 512 * 512;
                    if (type == 'L')
                    {
                        byte[] n = await ReadExactAsync((int)padded, ct).ConfigureAwait(false);
                        if (n == null) throw new IOException("The transfer ended in the middle of the archive.");
                        longName = Encoding.UTF8.GetString(n, 0, (int)size).TrimEnd('\0');
                        continue;
                    }
                    string target = null;
                    if (type == '0' || type == '\0')
                    {
                        string file = name.Replace('\\', '/');
                        string leaf = file.Substring(file.LastIndexOf('/') + 1);
                        if (leaf.Length == 0 || leaf == "." || leaf == "..") target = null;
                        else if (leaf == DatabaseName) target = Path.Combine(directory, DatabaseName);
                        else target = Path.Combine(directory, "blobs", leaf);
                    }
                    long remaining = size;
                    using (Stream outp = target != null ? (Stream)new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None) : Stream.Null)
                    {
                        while (remaining > 0)
                        {
                            int n = await quic.ReadAsync(copy, 0, (int)Math.Min(copy.Length, remaining), ct).ConfigureAwait(false);
                            if (n <= 0) throw new IOException("The transfer ended in the middle of a file.");
                            outp.Write(copy, 0, n);
                            remaining -= n;
                            payloadDone += n;
                            progress(payloadDone, total);
                            if ((payloadDone >> 17) != ((payloadDone - n) >> 17)) log("Transfer: " + payloadDone / 1024 + " KB");
                        }
                    }
                    long pad = padded - size;
                    if (pad > 0 && await ReadExactAsync((int)pad, ct).ConfigureAwait(false) == null) throw new IOException("The transfer ended in the middle of the archive.");
                }
                if (!File.Exists(Path.Combine(directory, DatabaseName))) throw new IOException("The archive holds no database.");
            }

            static string Field(byte[] h, int offset, int length)
            {
                int end = offset;
                while (end < offset + length && h[end] != 0) end++;
                return Encoding.UTF8.GetString(h, offset, end - offset);
            }

            static long Octal(byte[] h, int offset, int length)
            {
                // GNU base-256 for sizes that do not fit.
                if ((h[offset] & 0x80) != 0)
                {
                    long v = 0;
                    for (int i = 1; i < length; i++) v = (v << 8) | h[offset + i];
                    return v;
                }
                long r = 0;
                for (int i = offset; i < offset + length; i++)
                {
                    byte b = h[i];
                    if (b == 0 || b == ' ') { if (r > 0) break; continue; }
                    r = r * 8 + (b - '0');
                }
                return r;
            }
        }
    }
}
