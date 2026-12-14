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

// As much of QUIC (RFC 9000/9001) as a client needs to fetch one stream from one
// server: the handshake over Initial and Handshake packets, 1-RTT protection with header
// protection, ACKs, flow control credit for the bulk download, plain timer-based
// retransmission of the few frames we send, PATH_CHALLENGE answers, and the closing
// frames. There is exactly one stream, the client-initiated bidirectional stream 0;
// migration, 0-RTT, multiple streams, datagrams and Retry are not handled. Windows 10
// Mobile has no QUIC, hence all this; iroh, which carries Delta Chat's backup transfer,
// is QUIC underneath.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Tls;

namespace DeltaChat.Core.Transfer
{
    public class QuicException : IOException
    {
        public QuicException(string message) : base(message) { }
    }

    public sealed class QuicConnection : IDisposable
    {
        // Packet number spaces, in the order keys become available.
        const int SpaceInitial = 0, SpaceHandshake = 1, SpaceApp = 2;
        const int MinDatagram = 1200;
        const long ReceiveWindow = 256 * 1024;  // small: paces the sender to what we can absorb, grown as consumed
        static readonly byte[] InitialSaltV1 = TlsCrypto.FromHex("38762cf7f55934b34d179ae6a4c80cadccbb7f0a");

        sealed class SentPacket
        {
            public long Pn;
            public long SentAt;
            public bool AckEliciting;
            public List<byte[]> Retransmittable = new List<byte[]>();
        }

        sealed class Space
        {
            public RecordKeys Send, Receive;
            public long NextPn;
            public long LargestReceived = -1;
            public readonly List<long[]> ReceivedRanges = new List<long[]>(); // descending [start, end]
            public bool AckPending;
            public long LastAckElicitingReceivedAt;
            public readonly List<byte[]> Outgoing = new List<byte[]>();       // frames waiting for a packet
            public readonly List<SentPacket> Sent = new List<SentPacket>();
            public long CryptoSendOffset;
            public long CryptoReceiveOffset;
            public readonly SortedDictionary<long, byte[]> CryptoPending = new SortedDictionary<long, byte[]>();
            public bool Discarded;
        }

        // Sends one datagram to the peer; the owner of the socket also feeds Deliver.
        readonly Func<byte[], int, Task> send;
        readonly Action<string> log;
        readonly Tls13Client tls;
        readonly Space[] spaces = { new Space(), new Space(), new Space() };
        readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        readonly Queue<byte[]> inbox = new Queue<byte[]>();
        readonly SemaphoreSlim inboxSignal = new SemaphoreSlim(0);
        readonly List<byte[]> undecryptable = new List<byte[]>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly TaskCompletionSource<bool> handshakeDone = new TaskCompletionSource<bool>();

        byte[] sourceCid, destinationCid, originalDestinationCid;
        bool handshakeConfirmed, closed;
        string closeReason;
        long srttMs = 100, lastReceivedAt, lastSentAt, connectedAt;
        int keyPhase;
        long retransmits, acksSent, appPacketsIn, lastDiagAt, lastDiagBytes;
        bool ackImmediately;
        bool diagStalled;
        void Diagnose()
        {
            long now = Now;
            if (now - lastDiagAt < 2000) return;
            bool progressed = streamRecvNext != lastDiagBytes;
            if (!progressed && diagStalled) return;   // one line per stall, no per-second spam
            diagStalled = !progressed;
            lastDiagAt = now;
            Space a = spaces[SpaceApp];
            log("QUIC: recv " + streamRecvNext / 1024 + " KB" + (progressed ? " +" + (streamRecvNext - lastDiagBytes) / 1024 + " KB/2s" : " (stalled)") +
                ", pktsIn=" + appPacketsIn + " ranges=" + a.ReceivedRanges.Count + " acksSent=" + acksSent + " inFlight=" + a.Sent.Count + " rtt=" + srttMs);
            if (!progressed)
            {
                long pendKeyLo = -1, pendKeyHi = -1; long pendBytes = 0;
                foreach (var kv in streamPending) { if (pendKeyLo < 0) pendKeyLo = kv.Key; pendKeyHi = kv.Key; pendBytes += kv.Value.Length; }
                StringBuilder rr = new StringBuilder();
                for (int i = 0; i < a.ReceivedRanges.Count && i < 8; i++) rr.Append("[").Append(a.ReceivedRanges[i][0]).Append("-").Append(a.ReceivedRanges[i][1]).Append("]");
                log("QUIC stall: finalSize=" + streamFinalSize + " recvNext=" + streamRecvNext + " consumed=" + streamConsumed +
                    " pending=" + streamPending.Count + "(" + pendBytes + "B off " + pendKeyLo + ".." + pendKeyHi + ")" +
                    " connGrant=" + connMaxDataGranted + " strGrant=" + streamMaxDataGranted + " peerMaxData=" + peerMaxData +
                    " outQ=" + a.Outgoing.Count + " ackPending=" + a.AckPending + " pnRanges=" + rr);
            }
            lastDiagBytes = streamRecvNext;
        }
        RecordKeys nextAppReceive;
        // peer limits
        long peerMaxData = 0, peerMaxStreamData = 0, peerMaxIdleMs = 30000;
        // stream 0
        long streamSendOffset;
        long streamRecvNext, streamFinalSize = -1, streamMaxDataGranted = ReceiveWindow;
        readonly SortedDictionary<long, byte[]> streamPending = new SortedDictionary<long, byte[]>();
        readonly Queue<byte[]> readable = new Queue<byte[]>();
        int readablePos;
        long streamConsumed;
        readonly SemaphoreSlim readableSignal = new SemaphoreSlim(0);
        Task loop;

        public QuicConnection(Func<byte[], int, Task> send, TlsClientOptions tlsOptions, Action<string> log)
        {
            this.send = send;
            this.log = log ?? delegate { };
            tlsOptions.QuicTransportParameters = BuildTransportParameters();
            tls = new Tls13Client(tlsOptions);
        }

        public string NegotiatedAlpn { get { return tls.NegotiatedAlpn; } }

        // -------------------------------------------------------------- setup
        byte[] BuildTransportParameters()
        {
            sourceCid = TlsCrypto.Random(8);
            MemoryStream ms = new MemoryStream();
            Param(ms, 0x01, 60000);                 // max_idle_timeout
            // Advertise the QUIC minimum (1200): the peer must not send us UDP payloads
            // larger than this, so bulk data survives any path that carries QUIC at all.
            // A larger value (e.g. 1452) invites full-size packets that a reduced-MTU path
            // (VPN, PPPoE, some routers) silently drops - the handshake's small packets get
            // through so it "connects", then every bulk packet is lost and the sender's
            // write times out. 1200 trades a little throughput for reaching more networks.
            Param(ms, 0x03, 1200);                  // max_udp_payload_size
            Param(ms, 0x04, ReceiveWindow * 2);     // initial_max_data (>= the stream limit)
            Param(ms, 0x05, ReceiveWindow);         // initial_max_stream_data_bidi_local
            Param(ms, 0x06, ReceiveWindow);         // initial_max_stream_data_bidi_remote
            Param(ms, 0x07, ReceiveWindow);         // initial_max_stream_data_uni
            Param(ms, 0x08, 4);                     // initial_max_streams_bidi
            Param(ms, 0x09, 4);                     // initial_max_streams_uni
            Param(ms, 0x0a, 3);                     // ack_delay_exponent
            Param(ms, 0x0b, 25);                    // max_ack_delay
            Param(ms, 0x0e, 4);                     // active_connection_id_limit
            WriteVarint(ms, 0x0f); WriteVarint(ms, sourceCid.Length); ms.Write(sourceCid, 0, sourceCid.Length); // initial_source_connection_id
            return ms.ToArray();
        }

        static void Param(MemoryStream ms, long id, long value)
        {
            WriteVarint(ms, id);
            byte[] v = Varint(value);
            WriteVarint(ms, v.Length);
            ms.Write(v, 0, v.Length);
        }

        void ParsePeerTransportParameters(byte[] d)
        {
            int pos = 0;
            byte[] initialScid = null, odcid = null;
            while (pos < d.Length)
            {
                long id = ReadVarint(d, ref pos);
                int len = (int)ReadVarint(d, ref pos);
                int end = pos + len;
                if (id == 0x00) odcid = TlsCrypto.Slice(d, pos, len);
                else if (id == 0x01) peerMaxIdleMs = ReadVarint(d, ref pos);
                else if (id == 0x04) peerMaxData = ReadVarint(d, ref pos);
                else if (id == 0x06) peerMaxStreamData = ReadVarint(d, ref pos);
                else if (id == 0x0f) initialScid = TlsCrypto.Slice(d, pos, len);
                pos = end;
            }
            if (initialScid == null || !TlsCrypto.ConstantTimeEquals(initialScid, destinationCid))
                throw new QuicException("The server's initial_source_connection_id does not match.");
            if (odcid == null || !TlsCrypto.ConstantTimeEquals(odcid, originalDestinationCid))
                throw new QuicException("The server's original_destination_connection_id does not match.");
            if (peerMaxIdleMs == 0) peerMaxIdleMs = 60000;
        }

        // ----------------------------------------------------------- connect
        public async Task ConnectAsync(int timeoutMs, CancellationToken ct)
        {
            destinationCid = originalDestinationCid = TlsCrypto.Random(8);
            InstallInitialKeys();
            loop = Task.Run(() => RunLoopAsync());
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                byte[] hello = tls.Start();
                QueueCrypto(SpaceInitial, hello);
                await FlushAsync().ConfigureAwait(false);
            }
            finally { gate.Release(); }

            Task done = handshakeDone.Task;
            Task finished = await Task.WhenAny(done, Task.Delay(timeoutMs, ct)).ConfigureAwait(false);
            if (finished != done)
            {
                if (closeReason != null) throw new QuicException(closeReason);
                throw new QuicException("No QUIC handshake with the other device within " + timeoutMs / 1000 + " s.");
            }
            await done.ConfigureAwait(false);
            connectedAt = Now;
        }

        void InstallInitialKeys()
        {
            TlsHash h = TlsHash.Sha256;
            byte[] initialSecret = h.HkdfExtract(InitialSaltV1, destinationCid);
            byte[] client = h.ExpandLabel(initialSecret, "client in", new byte[0], 32);
            byte[] server = h.ExpandLabel(initialSecret, "server in", new byte[0], 32);
            spaces[SpaceInitial].Send = new RecordKeys(CipherSuite.Aes128GcmSha256, client, true);
            spaces[SpaceInitial].Receive = new RecordKeys(CipherSuite.Aes128GcmSha256, server, true);
        }

        long Now { get { return clock.ElapsedMilliseconds; } }

        // --------------------------------------------------------------- loop
        // A datagram from the peer, from whatever thread the socket uses.
        public void Deliver(byte[] data)
        {
            lock (inbox) inbox.Enqueue(data);
            inboxSignal.Release();
        }

        async Task RunLoopAsync()
        {
            while (!stop.IsCancellationRequested)
            {
                Task signal = inboxSignal.WaitAsync(stop.Token);
                await Task.WhenAny(signal, Task.Delay(40, stop.Token)).ConfigureAwait(false);
                if (stop.IsCancellationRequested) break;
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    int drained = 0;
                    while (true)
                    {
                        byte[] d;
                        lock (inbox) { if (inbox.Count == 0) break; d = inbox.Dequeue(); }
                        try { await ProcessDatagramAsync(d).ConfigureAwait(false); }
                        catch (Exception ex) { Fail("QUIC: " + ex.Message); }
                        // Acknowledge frequently (QUIC wants an ACK about every other packet);
                        // otherwise the sender's congestion window fills and it stalls. Flush
                        // whenever an ACK is due and every few datagrams regardless.
                        if (spaces[SpaceApp].AckPending && (ackImmediately || (++drained & 1) == 0))
                        {
                            ackImmediately = false;
                            await FlushAsync().ConfigureAwait(false);
                        }
                    }
                    Timers();
                    await FlushAsync().ConfigureAwait(false);
                    Diagnose();
                }
                catch (Exception ex) { Fail("QUIC: " + ex.Message); }
                finally { gate.Release(); }
            }
        }

        void Fail(string reason)
        {
            if (closed) return;
            closed = true;
            closeReason = reason;
            log(reason);
            handshakeDone.TrySetException(new QuicException(reason));
            readableSignal.Release();
        }

        void Timers()
        {
            if (closed) return;
            long now = Now;
            // Retransmit what has waited longer than the probe timeout.
            long pto = Math.Max(250, 3 * srttMs);
            for (int i = 0; i < spaces.Length; i++)
            {
                Space s = spaces[i];
                if (s.Discarded) continue;
                for (int j = 0; j < s.Sent.Count; j++)
                {
                    SentPacket p = s.Sent[j];
                    if (now - p.SentAt < pto) continue;
                    s.Sent.RemoveAt(j--);
                    if (p.Retransmittable.Count > 0)
                    {
                        s.Outgoing.AddRange(p.Retransmittable);
                        if (++retransmits % 20 == 1) log("QUIC: retransmitting (" + retransmits + " so far)");
                    }
                    else if (p.AckEliciting && s.Sent.Count == 0) s.Outgoing.Add(new byte[] { 0x01 }); // PING to probe
                }
            }
            // Mid-transfer and nothing has arrived for a while: the sender may be waiting on
            // an ACK or a flow-control grant of ours that was lost, while we only ACK when a
            // packet arrives - a deadlock that ends in the idle timeout. Break it by
            // re-announcing our state: force a fresh ACK and re-send the current credit, so
            // the sender always relearns where we are and resumes. This is what turns the
            // occasional loss during the opening burst from a failed transfer into a hiccup.
            if (handshakeConfirmed && streamFinalSize < 0 && spaces[SpaceApp].Send != null
                && lastReceivedAt > 0 && now - lastReceivedAt > 1000 && now - lastKeepAckAt > 1000)
            {
                lastKeepAckAt = now;
                if (spaces[SpaceApp].ReceivedRanges.Count > 0) spaces[SpaceApp].AckPending = true;
                ResendCredit();
            }
            // Keep the connection alive while we are busy (importing) and nothing flows.
            if (handshakeConfirmed && now - lastSentAt > Math.Min(peerMaxIdleMs / 3, 5000) && now - lastReceivedAt > 2000)
                spaces[SpaceApp].Outgoing.Add(new byte[] { 0x01 });
            long idle = now - Math.Max(lastReceivedAt, connectedAt);
            if (lastReceivedAt > 0 && idle > 20000) Fail("The connection to the other device went idle for " + idle / 1000 + " s.");
        }

        // ------------------------------------------------------------ receive
        async Task ProcessDatagramAsync(byte[] d)
        {
            if (closed) return;
            if (Disco.LooksLikeDisco(d, d.Length)) return; // not ours to handle here
            lastReceivedAt = Now;
            int pos = 0;
            while (pos < d.Length)
            {
                int first = d[pos];
                if ((first & 0x80) != 0)
                {
                    // Long header.
                    if (pos + 5 > d.Length) return;
                    uint version = ((uint)d[pos + 1] << 24) | ((uint)d[pos + 2] << 16) | ((uint)d[pos + 3] << 8) | d[pos + 4];
                    if (version == 0) throw new QuicException("The server does not support QUIC version 1.");
                    int p = pos + 5;
                    int dcidLen = d[p++]; byte[] dcid = TlsCrypto.Slice(d, p, dcidLen); p += dcidLen;
                    int scidLen = d[p++]; byte[] scid = TlsCrypto.Slice(d, p, scidLen); p += scidLen;
                    int type = (first >> 4) & 3;
                    if (type == 3) throw new QuicException("The server sent a Retry packet, which is not supported.");
                    if (type == 0) { int tokenLen = (int)ReadVarint(d, ref p); p += tokenLen; }
                    int length = (int)ReadVarint(d, ref p);
                    int packetEnd = p + length;
                    if (packetEnd > d.Length) return;
                    int space = type == 0 ? SpaceInitial : type == 2 ? SpaceHandshake : -1;
                    if (space >= 0 && TlsCrypto.ConstantTimeEquals(dcid, sourceCid))
                    {
                        if (space == SpaceInitial && spaces[SpaceInitial].Receive != null && destinationCid == originalDestinationCid)
                            destinationCid = scid; // the server's chosen connection id
                        await ProcessPacketAsync(space, d, pos, p, packetEnd).ConfigureAwait(false);
                    }
                    pos = packetEnd;
                }
                else
                {
                    // Short header: the rest of the datagram.
                    int p = pos + 1 + sourceCid.Length;
                    if (p > d.Length) return;
                    await ProcessPacketAsync(SpaceApp, d, pos, p, d.Length).ConfigureAwait(false);
                    pos = d.Length;
                }
            }
        }

        // start: first byte of the packet; pnOffset: where the packet number begins; end: end of payload.
        async Task ProcessPacketAsync(int space, byte[] d, int start, int pnOffset, int end)
        {
            Space s = spaces[space];
            if (s.Discarded) return;
            if (s.Receive == null)
            {
                if (undecryptable.Count < 8) undecryptable.Add(TlsCrypto.Slice(d, start, end - start));
                return;
            }
            if (end - pnOffset < 4 + 16) return;
            byte[] mask = s.Receive.HeaderMask(d, pnOffset + 4);
            byte[] header = TlsCrypto.Slice(d, start, pnOffset - start + 4);
            bool longHeader = (header[0] & 0x80) != 0;
            header[0] ^= (byte)(mask[0] & (longHeader ? 0x0f : 0x1f));
            int pnLen = (header[0] & 3) + 1;
            long truncated = 0;
            for (int i = 0; i < pnLen; i++)
            {
                header[pnOffset - start + i] ^= mask[1 + i];
                truncated = (truncated << 8) | header[pnOffset - start + i];
            }
            byte[] aad = TlsCrypto.Slice(header, 0, pnOffset - start + pnLen);
            long pn = DecodePacketNumber(s.LargestReceived, truncated, pnLen * 8);
            int payloadStart = pnOffset + pnLen;
            RecordKeys keys = s.Receive;
            if (space == SpaceApp)
            {
                int phase = (header[0] >> 2) & 1;
                if (phase != keyPhase)
                {
                    if (nextAppReceive == null) nextAppReceive = s.Receive.Next(true);
                    keys = nextAppReceive;
                }
            }
            byte[] plain;
            try { plain = keys.Open((ulong)pn, aad, d, payloadStart, end - payloadStart); }
            catch (TlsException) { return; } // not for us, or garbage: drop silently
            if (space == SpaceApp && keys == nextAppReceive)
            {
                // The peer updated its keys; follow suit for both directions.
                s.Receive = nextAppReceive;
                nextAppReceive = null;
                s.Send = s.Send.Next(true);
                keyPhase ^= 1;
                log("QUIC: KEY UPDATE followed, keyPhase now " + keyPhase);
            }
            if (space == SpaceApp) appPacketsIn++;
            bool gap = pn != s.LargestReceived + 1;   // reordering or loss: ACK immediately (RFC 9000 13.2.1)
            if (pn > s.LargestReceived) s.LargestReceived = pn;
            RecordReceived(s, pn);
            if (space == SpaceApp && gap) ackImmediately = true;
            bool ackEliciting = await ProcessFramesAsync(space, plain).ConfigureAwait(false);
            if (ackEliciting) { s.AckPending = true; s.LastAckElicitingReceivedAt = Now; }
            // A Handshake packet from the server proves it has our address; Initial keys go.
            if (space == SpaceHandshake && !spaces[SpaceInitial].Discarded) DiscardSpace(SpaceInitial);
        }

        static long DecodePacketNumber(long largest, long truncated, int bits)
        {
            long expected = largest + 1;
            long win = 1L << bits, hwin = win / 2, mask = win - 1;
            long candidate = (expected & ~mask) | truncated;
            if (candidate <= expected - hwin && candidate < (1L << 62) - win) return candidate + win;
            if (candidate > expected + hwin && candidate >= win) return candidate - win;
            return candidate;
        }

        static void RecordReceived(Space s, long pn)
        {
            List<long[]> r = s.ReceivedRanges;
            for (int i = 0; i < r.Count; i++)
            {
                if (pn >= r[i][0] && pn <= r[i][1]) return;
                if (pn == r[i][1] + 1) { r[i][1] = pn; if (i > 0 && r[i - 1][0] == pn + 1) { r[i][1] = r[i - 1][1]; r.RemoveAt(i - 1); } return; }
                if (pn == r[i][0] - 1) { r[i][0] = pn; if (i + 1 < r.Count && r[i + 1][1] == pn - 1) { r[i][0] = r[i + 1][0]; r.RemoveAt(i + 1); } return; }
                if (pn > r[i][1]) { r.Insert(i, new[] { pn, pn }); goto trim; }
            }
            r.Add(new[] { pn, pn });
        trim:
            while (r.Count > 32) r.RemoveAt(r.Count - 1);
        }

        void DiscardSpace(int space)
        {
            Space s = spaces[space];
            s.Discarded = true;
            s.Sent.Clear();
            s.Outgoing.Clear();
            s.AckPending = false;
        }

        // Returns whether the packet was ack-eliciting.
        async Task<bool> ProcessFramesAsync(int space, byte[] f)
        {
            int pos = 0;
            bool eliciting = false;
            Space s = spaces[space];
            while (pos < f.Length)
            {
                long type = ReadVarint(f, ref pos);
                if (type == 0x00) continue; // PADDING
                if (type == 0x02 || type == 0x03) { ProcessAck(s, f, ref pos, type == 0x03); continue; }
                if (type == 0x1c || type == 0x1d)
                {
                    long code = ReadVarint(f, ref pos);
                    if (type == 0x1c) ReadVarint(f, ref pos); // frame type
                    int len = (int)ReadVarint(f, ref pos);
                    string reason = Encoding.UTF8.GetString(f, pos, len);
                    pos += len;
                    Fail("The other device closed the connection (" + (type == 0x1c ? "transport" : "application") + " error " + code + (reason.Length > 0 ? ": " + reason : "") + ").");
                    return false;
                }
                eliciting = true;
                switch (type)
                {
                    case 0x01: break; // PING
                    case 0x04: { ReadVarint(f, ref pos); long code = ReadVarint(f, ref pos); ReadVarint(f, ref pos); Fail("The other device reset the stream (error " + code + ")."); return false; }
                    case 0x05: ReadVarint(f, ref pos); ReadVarint(f, ref pos); break; // STOP_SENDING
                    case 0x06:
                        {
                            long offset = ReadVarint(f, ref pos);
                            int len = (int)ReadVarint(f, ref pos);
                            await ProcessCryptoAsync(space, offset, TlsCrypto.Slice(f, pos, len)).ConfigureAwait(false);
                            pos += len;
                            break;
                        }
                    case 0x07: { int len = (int)ReadVarint(f, ref pos); pos += len; break; } // NEW_TOKEN
                    case 0x10: peerMaxData = Math.Max(peerMaxData, ReadVarint(f, ref pos)); break;
                    case 0x11: { long sid = ReadVarint(f, ref pos); long max = ReadVarint(f, ref pos); if (sid == 0) peerMaxStreamData = Math.Max(peerMaxStreamData, max); break; }
                    case 0x12: case 0x13: ReadVarint(f, ref pos); break;
                    case 0x14: ReadVarint(f, ref pos); break;
                    case 0x15: ReadVarint(f, ref pos); ReadVarint(f, ref pos); break;
                    case 0x16: case 0x17: ReadVarint(f, ref pos); break;
                    case 0x18: { ReadVarint(f, ref pos); ReadVarint(f, ref pos); int len = f[pos++]; pos += len + 16; break; } // NEW_CONNECTION_ID
                    case 0x19: ReadVarint(f, ref pos); break;
                    case 0x1a: { byte[] data = TlsCrypto.Slice(f, pos, 8); pos += 8; spaces[SpaceApp].Outgoing.Add(TlsCrypto.Concat(new byte[] { 0x1b }, data)); break; }
                    case 0x1b: pos += 8; break;
                    case 0x1e: HandshakeDone(); break;
                    case 0x30: pos = f.Length; break;
                    case 0x31: { int len = (int)ReadVarint(f, ref pos); pos += len; break; }
                    default:
                        if (type >= 0x08 && type <= 0x0f)
                        {
                            long sid = ReadVarint(f, ref pos);
                            long offset = (type & 0x04) != 0 ? ReadVarint(f, ref pos) : 0;
                            int len = (type & 0x02) != 0 ? (int)ReadVarint(f, ref pos) : f.Length - pos;
                            bool fin = (type & 0x01) != 0;
                            if (sid == 0) StreamData(offset, TlsCrypto.Slice(f, pos, len), fin);
                            pos += len;
                            break;
                        }
                        throw new QuicException("Unknown frame type 0x" + type.ToString("x") + ".");
                }
            }
            return eliciting;
        }

        void ProcessAck(Space s, byte[] f, ref int pos, bool ecn)
        {
            long largest = ReadVarint(f, ref pos);
            ReadVarint(f, ref pos); // delay
            long count = ReadVarint(f, ref pos);
            long first = ReadVarint(f, ref pos);
            long rangeEnd = largest, rangeStart = largest - first;
            long now = Now;
            for (long i = 0; ; i++)
            {
                for (int j = 0; j < s.Sent.Count; j++)
                {
                    SentPacket p = s.Sent[j];
                    if (p.Pn < rangeStart || p.Pn > rangeEnd) continue;
                    if (p.Pn == largest && p.AckEliciting)
                    {
                        long sample = now - p.SentAt;
                        srttMs = srttMs == 100 && connectedAt == 0 ? sample : (srttMs * 7 + sample) / 8;
                    }
                    s.Sent.RemoveAt(j--);
                }
                if (i >= count) break;
                long gap = ReadVarint(f, ref pos);
                long len = ReadVarint(f, ref pos);
                rangeEnd = rangeStart - gap - 2;
                rangeStart = rangeEnd - len;
            }
            if (ecn) { ReadVarint(f, ref pos); ReadVarint(f, ref pos); ReadVarint(f, ref pos); }
        }

        async Task ProcessCryptoAsync(int space, long offset, byte[] data)
        {
            Space s = spaces[space];
            if (offset + data.Length <= s.CryptoReceiveOffset) return;
            if (offset > s.CryptoReceiveOffset) { if (!s.CryptoPending.ContainsKey(offset)) s.CryptoPending[offset] = data; return; }
            int skip = (int)(s.CryptoReceiveOffset - offset);
            await FeedTlsAsync(space, data, skip, data.Length - skip).ConfigureAwait(false);
            s.CryptoReceiveOffset = offset + data.Length;
            while (s.CryptoPending.Count > 0)
            {
                long first = -1;
                foreach (long k in s.CryptoPending.Keys) { first = k; break; }
                byte[] chunk = s.CryptoPending[first];
                if (first > s.CryptoReceiveOffset) break;
                s.CryptoPending.Remove(first);
                if (first + chunk.Length <= s.CryptoReceiveOffset) continue;
                int sk = (int)(s.CryptoReceiveOffset - first);
                await FeedTlsAsync(space, chunk, sk, chunk.Length - sk).ConfigureAwait(false);
                s.CryptoReceiveOffset = first + chunk.Length;
            }
        }

        async Task FeedTlsAsync(int space, byte[] data, int offset, int count)
        {
            TlsEpoch epoch = space == SpaceInitial ? TlsEpoch.Initial : space == SpaceHandshake ? TlsEpoch.Handshake : TlsEpoch.Application;
            bool hadHandshakeKeys = spaces[SpaceHandshake].Receive != null;
            bool wasComplete = tls.HandshakeComplete;
            await tls.ReceiveAsync(epoch, data, offset, count).ConfigureAwait(false);
            if (!hadHandshakeKeys && tls.ServerHandshakeSecret != null)
            {
                spaces[SpaceHandshake].Send = new RecordKeys(tls.Suite, tls.ClientHandshakeSecret, true);
                spaces[SpaceHandshake].Receive = new RecordKeys(tls.Suite, tls.ServerHandshakeSecret, true);
                await RetryUndecryptableAsync().ConfigureAwait(false);
            }
            foreach (TlsOutput o in tls.TakeOutput())
                QueueCrypto(o.Epoch == TlsEpoch.Initial ? SpaceInitial : o.Epoch == TlsEpoch.Handshake ? SpaceHandshake : SpaceApp, o.Data);
            if (!wasComplete && tls.HandshakeComplete)
            {
                ParsePeerTransportParameters(tls.PeerQuicTransportParameters);
                spaces[SpaceApp].Send = new RecordKeys(tls.Suite, tls.ClientApplicationSecret, true);
                spaces[SpaceApp].Receive = new RecordKeys(tls.Suite, tls.ServerApplicationSecret, true);
                log("QUIC: handshake complete (" + tls.Suite.Name + ", ALPN " + tls.NegotiatedAlpn + ")");
                handshakeDone.TrySetResult(true);
                await RetryUndecryptableAsync().ConfigureAwait(false);
            }
        }

        async Task RetryUndecryptableAsync()
        {
            if (undecryptable.Count == 0) return;
            List<byte[]> again = new List<byte[]>(undecryptable);
            undecryptable.Clear();
            foreach (byte[] d in again) await ProcessDatagramAsync(d).ConfigureAwait(false);
        }

        void HandshakeDone()
        {
            if (handshakeConfirmed) return;
            handshakeConfirmed = true;
            if (!spaces[SpaceHandshake].Discarded) DiscardSpace(SpaceHandshake);
        }

        // --------------------------------------------------------- stream 0 in
        void StreamData(long offset, byte[] data, bool fin)
        {
            if (fin) streamFinalSize = offset + data.Length;
            if (data.Length > 0 && offset + data.Length > streamRecvNext)
            {
                if (offset < streamRecvNext)
                {
                    int skip = (int)(streamRecvNext - offset);
                    data = TlsCrypto.Slice(data, skip, data.Length - skip);
                    offset = streamRecvNext;
                }
                byte[] existing;
                if (!streamPending.TryGetValue(offset, out existing) || existing.Length < data.Length) streamPending[offset] = data;
            }
            // Deliver whatever is now contiguous.
            bool delivered = false;
            while (streamPending.Count > 0)
            {
                long first = -1;
                foreach (long k in streamPending.Keys) { first = k; break; }
                if (first > streamRecvNext) break;
                byte[] chunk = streamPending[first];
                streamPending.Remove(first);
                if (first + chunk.Length <= streamRecvNext) continue;
                int skip = (int)(streamRecvNext - first);
                byte[] piece = skip == 0 ? chunk : TlsCrypto.Slice(chunk, skip, chunk.Length - skip);
                lock (readable) readable.Enqueue(piece);
                streamRecvNext += piece.Length;
                delivered = true;
            }
            if (delivered || (fin && streamRecvNext == streamFinalSize)) readableSignal.Release();
        }

        // Reads from stream 0; 0 at the end of the stream.
        public async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            while (true)
            {
                lock (readable)
                {
                    if (readable.Count > 0)
                    {
                        byte[] head = readable.Peek();
                        int n = Math.Min(count, head.Length - readablePos);
                        Buffer.BlockCopy(head, readablePos, buffer, offset, n);
                        readablePos += n;
                        if (readablePos == head.Length) { readable.Dequeue(); readablePos = 0; }
                        streamConsumed += n;
                        inboxSignal.Release();  // let the loop grant more credit promptly
                        return n;
                    }
                }
                if (streamFinalSize >= 0 && streamRecvNext == streamFinalSize) return 0;
                if (closed) throw new QuicException(closeReason ?? "The connection is closed.");
                await readableSignal.WaitAsync(ct).ConfigureAwait(false);
            }
        }

        // -------------------------------------------------------------- send
        void QueueCrypto(int space, byte[] data)
        {
            Space s = spaces[space];
            int pos = 0;
            while (pos < data.Length)
            {
                int n = Math.Min(data.Length - pos, 1000);
                MemoryStream ms = new MemoryStream();
                WriteVarint(ms, 0x06);
                WriteVarint(ms, s.CryptoSendOffset);
                WriteVarint(ms, n);
                ms.Write(data, pos, n);
                s.Outgoing.Add(ms.ToArray());
                s.CryptoSendOffset += n;
                pos += n;
            }
        }

        public async Task SendAsync(byte[] data, bool fin, CancellationToken ct)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (closed) throw new QuicException(closeReason ?? "The connection is closed.");
                int pos = 0;
                do
                {
                    int n = Math.Min(data.Length - pos, 1000);
                    bool last = pos + n == data.Length;
                    MemoryStream ms = new MemoryStream();
                    WriteVarint(ms, 0x08 | 0x04 | 0x02 | (fin && last ? 0x01 : 0));
                    WriteVarint(ms, 0);
                    WriteVarint(ms, streamSendOffset);
                    WriteVarint(ms, n);
                    ms.Write(data, pos, n);
                    spaces[SpaceApp].Outgoing.Add(ms.ToArray());
                    streamSendOffset += n;
                    pos += n;
                } while (pos < data.Length);
                await FlushAsync().ConfigureAwait(false);
            }
            finally { gate.Release(); }
        }

        public async Task CloseAsync(long applicationError, string reason)
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!closed && spaces[SpaceApp].Send != null)
                {
                    MemoryStream ms = new MemoryStream();
                    WriteVarint(ms, 0x1d);
                    WriteVarint(ms, applicationError);
                    byte[] r = Encoding.UTF8.GetBytes(reason ?? "");
                    WriteVarint(ms, r.Length);
                    ms.Write(r, 0, r.Length);
                    spaces[SpaceApp].Outgoing.Add(ms.ToArray());
                    await FlushAsync().ConfigureAwait(false);
                }
                closed = true;
                closeReason = closeReason ?? "closed";
            }
            finally { gate.Release(); }
        }

        // Flow-control credit for the peer: kept one window ahead of what has been consumed
        // (read out), never granting the whole backup at once. This paces the sender so a
        // burst never overruns the receiver's UDP buffer - the difference between a clean
        // transfer and heavy loss on a constrained link.
        long connMaxDataGranted = ReceiveWindow * 2;   // matches the advertised initial_max_data
        long lastKeepAckAt;

        // Re-send the current flow-control credit (idempotent: the peer keeps the maximum),
        // so a MAX_STREAM_DATA/MAX_DATA lost during a burst cannot leave the sender blocked.
        void ResendCredit()
        {
            if (spaces[SpaceApp].Send == null || streamFinalSize >= 0) return;
            MemoryStream a = new MemoryStream();
            WriteVarint(a, 0x11); WriteVarint(a, 0); WriteVarint(a, streamMaxDataGranted);
            spaces[SpaceApp].Outgoing.Add(a.ToArray());
            MemoryStream b = new MemoryStream();
            WriteVarint(b, 0x10); WriteVarint(b, connMaxDataGranted);
            spaces[SpaceApp].Outgoing.Add(b.ToArray());
        }

        void MaybeGrantCredit()
        {
            if (spaces[SpaceApp].Send == null || streamFinalSize >= 0) return;
            long consumed = streamConsumed;
            if (streamMaxDataGranted - consumed < ReceiveWindow / 2)
            {
                streamMaxDataGranted = consumed + ReceiveWindow;
                MemoryStream a = new MemoryStream();
                WriteVarint(a, 0x11); WriteVarint(a, 0); WriteVarint(a, streamMaxDataGranted);
                spaces[SpaceApp].Outgoing.Add(a.ToArray());
            }
            if (connMaxDataGranted - consumed < ReceiveWindow / 2)
            {
                connMaxDataGranted = consumed + ReceiveWindow * 2;
                MemoryStream b = new MemoryStream();
                WriteVarint(b, 0x10); WriteVarint(b, connMaxDataGranted);
                spaces[SpaceApp].Outgoing.Add(b.ToArray());
            }
        }

        // Everything pending, as one datagram per round (coalesced), padded to 1200 bytes
        // when it holds an Initial packet.
        async Task FlushAsync()
        {
            if (spaces[SpaceApp].Send != null) MaybeGrantCredit();
            while (true)
            {
                MemoryStream datagram = new MemoryStream();
                // Handshake and 1-RTT first, so the Initial padding can fill what is left.
                for (int space = SpaceHandshake; space <= SpaceApp; space++)
                {
                    byte[] p = BuildPacket(space, MinDatagram - (int)datagram.Length, 0);
                    if (p != null) datagram.Write(p, 0, p.Length);
                }
                int room = MinDatagram - (int)datagram.Length;
                byte[] initial = BuildPacket(SpaceInitial, room, room);
                if (initial != null) datagram.Write(initial, 0, initial.Length);
                if (datagram.Length == 0) return;
                byte[] bytes = datagram.ToArray();
                await send(bytes, bytes.Length).ConfigureAwait(false);
                lastSentAt = Now;
                if (!Pending()) return;
            }
        }

        bool Pending()
        {
            foreach (Space s in spaces) if (!s.Discarded && s.Send != null && (s.Outgoing.Count > 0 || s.AckPending)) return true;
            return false;
        }

        // One packet of a space with as many pending frames as fit in maxSize; null when
        // nothing is pending. With padTo > 0 the packet is padded to exactly that size.
        byte[] BuildPacket(int space, int maxSize, int padTo)
        {
            Space s = spaces[space];
            if (s.Discarded || s.Send == null) return null;
            if (s.Outgoing.Count == 0 && !s.AckPending) return null;
            int headerSize = space == SpaceApp ? 1 + destinationCid.Length + 4 : 1 + 4 + 1 + destinationCid.Length + 1 + sourceCid.Length + (space == SpaceInitial ? 1 : 0) + 2 + 4;
            int budget = maxSize - headerSize - 16;
            if (budget < 40) return null;
            MemoryStream payload = new MemoryStream();
            SentPacket record = new SentPacket { Pn = s.NextPn, SentAt = Now };
            if (s.AckPending && s.ReceivedRanges.Count > 0)
            {
                byte[] ack = BuildAck(s);
                payload.Write(ack, 0, ack.Length);
                s.AckPending = false;
                if (space == SpaceApp) acksSent++;
            }
            while (s.Outgoing.Count > 0 && payload.Length + s.Outgoing[0].Length <= budget)
            {
                byte[] f = s.Outgoing[0];
                s.Outgoing.RemoveAt(0);
                payload.Write(f, 0, f.Length);
                record.AckEliciting = true;
                int t = f[0];
                if (t == 0x06 || (t >= 0x08 && t <= 0x0f) || t == 0x10 || t == 0x11) record.Retransmittable.Add(f);
            }
            if (payload.Length == 0) return null;
            while (padTo > 0 && headerSize + payload.Length + 16 < padTo) payload.WriteByte(0);
            byte[] plain = payload.ToArray();
            long pn = s.NextPn++;
            s.Sent.Add(record);

            MemoryStream header = new MemoryStream();
            if (space == SpaceApp)
            {
                header.WriteByte((byte)(0x40 | (keyPhase << 2) | 3));
                header.Write(destinationCid, 0, destinationCid.Length);
            }
            else
            {
                header.WriteByte((byte)(0xC0 | ((space == SpaceInitial ? 0 : 2) << 4) | 3));
                header.Write(new byte[] { 0, 0, 0, 1 }, 0, 4);
                header.WriteByte((byte)destinationCid.Length); header.Write(destinationCid, 0, destinationCid.Length);
                header.WriteByte((byte)sourceCid.Length); header.Write(sourceCid, 0, sourceCid.Length);
                if (space == SpaceInitial) WriteVarint(header, 0); // token
                // Always a 2-byte Length, so the header size is predictable.
                int length = 4 + plain.Length + 16;
                header.WriteByte((byte)(0x40 | (length >> 8)));
                header.WriteByte((byte)length);
            }
            int pnOffset = (int)header.Length;
            header.WriteByte((byte)(pn >> 24)); header.WriteByte((byte)(pn >> 16)); header.WriteByte((byte)(pn >> 8)); header.WriteByte((byte)pn);
            byte[] aad = header.ToArray();
            byte[] cipher = s.Send.Seal((ulong)pn, aad, plain, 0, plain.Length);
            byte[] packet = TlsCrypto.Concat(aad, cipher);
            byte[] mask = s.Send.HeaderMask(packet, pnOffset + 4);
            packet[0] ^= (byte)(mask[0] & (space == SpaceApp ? 0x1f : 0x0f));
            for (int i = 0; i < 4; i++) packet[pnOffset + i] ^= mask[1 + i];
            return packet;
        }

        static byte[] BuildAck(Space s)
        {
            MemoryStream ms = new MemoryStream();
            WriteVarint(ms, 0x02);
            List<long[]> r = s.ReceivedRanges;
            WriteVarint(ms, r[0][1]);
            WriteVarint(ms, 0);
            WriteVarint(ms, r.Count - 1);
            WriteVarint(ms, r[0][1] - r[0][0]);
            for (int i = 1; i < r.Count; i++)
            {
                WriteVarint(ms, r[i - 1][0] - r[i][1] - 2);
                WriteVarint(ms, r[i][1] - r[i][0]);
            }
            return ms.ToArray();
        }

        // ------------------------------------------------------------- varint
        public static byte[] Varint(long v)
        {
            if (v < 64) return new[] { (byte)v };
            if (v < 16384) return new[] { (byte)(0x40 | (v >> 8)), (byte)v };
            if (v < 1073741824) return new[] { (byte)(0x80 | (v >> 24)), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
            return new[] { (byte)(0xC0 | (v >> 56)), (byte)(v >> 48), (byte)(v >> 40), (byte)(v >> 32), (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        }

        static void WriteVarint(MemoryStream ms, long v)
        {
            byte[] b = Varint(v);
            ms.Write(b, 0, b.Length);
        }

        public static long ReadVarint(byte[] d, ref int pos)
        {
            if (pos >= d.Length) throw new QuicException("Truncated frame.");
            int first = d[pos];
            int len = 1 << (first >> 6);
            if (pos + len > d.Length) throw new QuicException("Truncated frame.");
            long v = first & 0x3f;
            for (int i = 1; i < len; i++) v = (v << 8) | d[pos + i];
            pos += len;
            return v;
        }

        public void Dispose()
        {
            stop.Cancel();
            closed = true;
            readableSignal.Release();
        }
    }
}
