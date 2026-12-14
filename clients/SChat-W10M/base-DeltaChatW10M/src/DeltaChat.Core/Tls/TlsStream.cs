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

// TLS 1.3 over a pair of plain TCP streams: the record layer of RFC 8446 section 5
// around Tls13Client. IMAP and SMTP read and write it like any other stream. Used when
// the host's own TLS cannot reach 1.3, which is every chatmail relay from a Windows 10
// Mobile phone.
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DeltaChat.Core.Tls
{
    public sealed class TlsStream : Stream
    {
        const int MaxPlaintext = 16384;
        const byte CtChangeCipherSpec = 20, CtAlert = 21, CtHandshake = 22, CtApplicationData = 23;

        readonly Stream input, output;
        readonly Tls13Client client;
        RecordKeys readKeys, writeKeys;
        byte[] plain = new byte[0];
        int plainPos;
        bool eof, closed;
        readonly byte[] header = new byte[5];
        readonly SemaphoreSlim writeLock = new SemaphoreSlim(1, 1);

        TlsStream(Stream i, Stream o, Tls13Client c) { input = i; output = o; client = c; }

        public string NegotiatedAlpn { get { return client.NegotiatedAlpn; } }
        public CipherSuite Suite { get { return client.Suite; } }

        public static async Task<TlsStream> ConnectAsync(Stream input, Stream output, TlsClientOptions options, CancellationToken ct)
        {
            Tls13Client c = new Tls13Client(options);
            TlsStream s = new TlsStream(input, output, c);
            await s.HandshakeAsync(ct).ConfigureAwait(false);
            return s;
        }

        async Task HandshakeAsync(CancellationToken ct)
        {
            byte[] hello = client.Start();
            await WriteRecordAsync(CtHandshake, hello, 0, hello.Length, ct).ConfigureAwait(false);
            // Middlebox compatibility: one ChangeCipherSpec before the first encrypted record.
            await output.WriteAsync(new byte[] { CtChangeCipherSpec, 3, 3, 0, 1, 1 }, 0, 6, ct).ConfigureAwait(false);
            await output.FlushAsync(ct).ConfigureAwait(false);

            while (!client.HandshakeComplete)
            {
                byte type;
                byte[] body = await ReadRecordAsync(ct).ConfigureAwait(false);
                if (body == null) throw new TlsException("The server closed the connection during the TLS handshake.", 0);
                type = header[0];
                if (readKeys != null)
                {
                    if (type == CtChangeCipherSpec) continue;
                    if (type != CtApplicationData) throw new TlsException("Unencrypted record " + type + " after the handshake started.", TlsAlert.UnexpectedMessage);
                    body = Unprotect(body, out type);
                }
                if (type == CtChangeCipherSpec) continue;
                if (type == CtAlert) throw AlertException(body);
                if (type != CtHandshake) throw new TlsException("Unexpected record type " + type + " during the handshake.", TlsAlert.UnexpectedMessage);
                await client.ReceiveAsync(readKeys == null ? TlsEpoch.Initial : TlsEpoch.Handshake, body, 0, body.Length).ConfigureAwait(false);
                if (readKeys == null && client.ServerHandshakeSecret != null)
                    readKeys = new RecordKeys(client.Suite, client.ServerHandshakeSecret, false);
                foreach (TlsOutput o in client.TakeOutput())
                {
                    if (writeKeys == null) writeKeys = new RecordKeys(client.Suite, client.ClientHandshakeSecret, false);
                    await WriteRecordAsync(CtHandshake, o.Data, 0, o.Data.Length, ct).ConfigureAwait(false);
                }
                if (client.HandshakeComplete)
                {
                    readKeys = new RecordKeys(client.Suite, client.ServerApplicationSecret, false);
                    writeKeys = new RecordKeys(client.Suite, client.ClientApplicationSecret, false);
                }
            }
            await output.FlushAsync(ct).ConfigureAwait(false);
        }

        static TlsException AlertException(byte[] body)
        {
            int level = body.Length > 0 ? body[0] : 0, desc = body.Length > 1 ? body[1] : 0;
            if (desc == TlsAlert.CloseNotify) return new TlsException("The server closed the TLS connection.", 0);
            string name;
            switch (desc)
            {
                case TlsAlert.HandshakeFailure: name = "handshake_failure"; break;
                case TlsAlert.ProtocolVersion: name = "protocol_version"; break;
                case TlsAlert.BadCertificate: name = "bad_certificate"; break;
                case TlsAlert.CertificateRequired: name = "certificate_required"; break;
                case TlsAlert.UnrecognizedName: name = "unrecognized_name"; break;
                case TlsAlert.NoApplicationProtocol: name = "no_application_protocol"; break;
                case TlsAlert.IllegalParameter: name = "illegal_parameter"; break;
                case TlsAlert.DecryptError: name = "decrypt_error"; break;
                case TlsAlert.BadRecordMac: name = "bad_record_mac"; break;
                case TlsAlert.InternalError: name = "internal_error"; break;
                default: name = desc.ToString(); break;
            }
            return new TlsException("The server sent a TLS alert: " + name + (level == 1 ? " (warning)." : "."), 0);
        }

        // ------------------------------------------------------------- records
        async Task<byte[]> ReadRecordAsync(CancellationToken ct)
        {
            if (!await ReadExactAsync(header, 5, ct).ConfigureAwait(false)) return null;
            int len = (header[3] << 8) | header[4];
            if (len > MaxPlaintext + 256) throw new TlsException("Oversized TLS record.", TlsAlert.RecordOverflow);
            byte[] body = new byte[len];
            if (!await ReadExactAsync(body, len, ct).ConfigureAwait(false)) throw new TlsException("The connection ended inside a TLS record.", 0);
            return body;
        }

        async Task<bool> ReadExactAsync(byte[] buf, int count, CancellationToken ct)
        {
            int pos = 0;
            while (pos < count)
            {
                int n = await input.ReadAsync(buf, pos, count - pos, ct).ConfigureAwait(false);
                if (n <= 0) return pos == 0 ? false : throw new TlsException("The connection ended inside a TLS record.", 0);
                pos += n;
            }
            return true;
        }

        byte[] Unprotect(byte[] body, out byte type)
        {
            byte[] aad = { CtApplicationData, 3, 3, (byte)(body.Length >> 8), (byte)body.Length };
            byte[] inner = readKeys.Open(readKeys.Sequence++, aad, body, 0, body.Length);
            int end = inner.Length - 1;
            while (end >= 0 && inner[end] == 0) end--;
            if (end < 0) throw new TlsException("Record without content type.", TlsAlert.UnexpectedMessage);
            type = inner[end];
            return TlsCrypto.Slice(inner, 0, end);
        }

        async Task WriteRecordAsync(byte type, byte[] data, int offset, int count, CancellationToken ct)
        {
            byte[] record;
            if (writeKeys == null)
            {
                record = new byte[5 + count];
                record[0] = type; record[1] = 3; record[2] = 3; record[3] = (byte)(count >> 8); record[4] = (byte)count;
                Buffer.BlockCopy(data, offset, record, 5, count);
            }
            else
            {
                byte[] inner = new byte[count + 1];
                Buffer.BlockCopy(data, offset, inner, 0, count);
                inner[count] = type;
                int clen = inner.Length + 16;
                byte[] aad = { CtApplicationData, 3, 3, (byte)(clen >> 8), (byte)clen };
                byte[] sealed_ = writeKeys.Seal(writeKeys.Sequence++, aad, inner, 0, inner.Length);
                record = new byte[5 + sealed_.Length];
                Buffer.BlockCopy(aad, 0, record, 0, 5);
                Buffer.BlockCopy(sealed_, 0, record, 5, sealed_.Length);
            }
            await output.WriteAsync(record, 0, record.Length, ct).ConfigureAwait(false);
        }

        // ------------------------------------------------------------- Stream
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            while (plainPos >= plain.Length)
            {
                if (eof) return 0;
                byte[] body = await ReadRecordAsync(ct).ConfigureAwait(false);
                if (body == null) { eof = true; return 0; }
                byte type = header[0];
                if (type == CtChangeCipherSpec) continue;
                if (type != CtApplicationData) throw new TlsException("Unencrypted record " + type + " on an established connection.", TlsAlert.UnexpectedMessage);
                body = Unprotect(body, out type);
                if (type == CtApplicationData) { plain = body; plainPos = 0; }
                else if (type == CtHandshake)
                {
                    await client.ReceiveAsync(TlsEpoch.Application, body, 0, body.Length).ConfigureAwait(false);
                    if (client.KeyUpdateRequested)
                    {
                        client.KeyUpdateRequested = false;
                        await writeLock.WaitAsync(ct).ConfigureAwait(false);
                        try
                        {
                            byte[] ku = Tls13Client.KeyUpdateMessage();
                            await WriteRecordAsync(CtHandshake, ku, 0, ku.Length, ct).ConfigureAwait(false);
                            await output.FlushAsync(ct).ConfigureAwait(false);
                            writeKeys = writeKeys.Next(false);
                        }
                        finally { writeLock.Release(); }
                    }
                    if (body.Length > 0 && body[0] == 24) readKeys = readKeys.Next(false);
                }
                else if (type == CtAlert)
                {
                    eof = true;
                    if (body.Length > 1 && body[1] == TlsAlert.CloseNotify) return 0;
                    throw AlertException(body);
                }
                else throw new TlsException("Unexpected inner record type " + type + ".", TlsAlert.UnexpectedMessage);
            }
            int n = Math.Min(count, plain.Length - plainPos);
            Buffer.BlockCopy(plain, plainPos, buffer, offset, n);
            plainPos += n;
            return n;
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            await writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                while (count > 0)
                {
                    int n = Math.Min(count, MaxPlaintext);
                    await WriteRecordAsync(CtApplicationData, buffer, offset, n, ct).ConfigureAwait(false);
                    offset += n;
                    count -= n;
                }
            }
            finally { writeLock.Release(); }
        }

        public override Task FlushAsync(CancellationToken ct) { return output.FlushAsync(ct); }

        public override int Read(byte[] buffer, int offset, int count) { return ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult(); }
        public override void Write(byte[] buffer, int offset, int count) { WriteAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult(); }
        public override void Flush() { output.Flush(); }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return true; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closed)
            {
                closed = true;
                try
                {
                    if (writeKeys != null)
                    {
                        WriteRecordAsync(CtAlert, new byte[] { 1, TlsAlert.CloseNotify }, 0, 2, CancellationToken.None).GetAwaiter().GetResult();
                        output.Flush();
                    }
                }
                catch (Exception) { }
            }
            base.Dispose(disposing);
        }
    }
}
