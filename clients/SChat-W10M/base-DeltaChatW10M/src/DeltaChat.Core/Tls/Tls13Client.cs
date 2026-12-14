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

// The TLS 1.3 client handshake (RFC 8446), independent of how the bytes travel: TlsStream
// feeds it from TCP records, QuicConnection from CRYPTO frames. It is the full 1-RTT
// handshake with X25519, the two AES-GCM suites, server certificate verification,
// optional client authentication (needed by iroh, which insists on mutual TLS), ALPN and
// the QUIC transport parameter extension. No PSK, no early data, no HelloRetryRequest.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using DeltaChat.Core.Pgp;
using Org.BouncyCastle.X509;

namespace DeltaChat.Core.Tls
{
    // Which keys protect a handshake message: plaintext (Initial for QUIC), handshake or
    // application traffic keys. Numbered like QUIC's packet number spaces, minus 0-RTT.
    public enum TlsEpoch { Initial = 0, Handshake = 2, Application = 3 }

    public sealed class TlsClientOptions
    {
        public string Host;
        public string[] Alpn;
        // Non-null turns on QUIC mode: no legacy session id, this is sent as the
        // quic_transport_parameters extension and the peer's is exposed.
        public byte[] QuicTransportParameters;
        public ICertificateVerifier PlatformVerifier;
        // When set, replaces the X.509 PKI check entirely (iroh's node-key certificates):
        // gets the chain and host, returns null to accept or a reason.
        public Func<IList<byte[]>, string, Task<string>> CustomServerVerifier;
        // Client authentication, sent when the server asks for it.
        public byte[] ClientCertificateDer;
        public ushort ClientSignatureScheme;
        public Func<byte[], byte[]> ClientSign;
    }

    public struct TlsOutput
    {
        public TlsEpoch Epoch;
        public byte[] Data;
    }

    public sealed class Tls13Client
    {
        const byte HtClientHello = 1, HtServerHello = 2, HtNewSessionTicket = 4, HtEncryptedExtensions = 8,
            HtCertificate = 11, HtCertificateRequest = 13, HtCertificateVerify = 15, HtFinished = 20, HtKeyUpdate = 24;
        const int ExtServerName = 0, ExtSupportedGroups = 10, ExtSignatureAlgorithms = 13, ExtAlpn = 16,
            ExtSupportedVersions = 43, ExtKeyShare = 51, ExtQuicTransportParameters = 0x39;
        const int GroupX25519 = 0x001d;
        static readonly byte[] HelloRetryRequestRandom = TlsCrypto.FromHex("cf21ad74e59a6111be1d8c021e65b891c2a211167abb8c5e079e09e2c8a8339c");

        enum State { Start, ExpectServerHello, ExpectEncryptedExtensions, ExpectCertificateOrRequest, ExpectCertificate, ExpectCertificateVerify, ExpectFinished, Complete, Failed }

        readonly TlsClientOptions options;
        readonly bool quic;
        State state = State.Start;
        readonly MemoryStream transcript = new MemoryStream();
        readonly List<TlsOutput> output = new List<TlsOutput>();
        readonly Dictionary<TlsEpoch, MemoryStream> pending = new Dictionary<TlsEpoch, MemoryStream>();

        byte[] x25519Secret, clientRandom, sessionId;
        byte[] handshakeSecret, masterSecret;
        byte[] certificateRequestContext;
        List<byte[]> peerCertificates;
        byte[] transcriptHashAtCertificate; // Hash(CH..Certificate) for CertificateVerify

        public CipherSuite Suite { get; private set; }
        public string NegotiatedAlpn { get; private set; }
        public byte[] PeerQuicTransportParameters { get; private set; }
        public IList<byte[]> PeerCertificates { get { return peerCertificates; } }
        public bool HandshakeComplete { get { return state == State.Complete; } }
        public byte[] ClientHandshakeSecret { get; private set; }
        public byte[] ServerHandshakeSecret { get; private set; }
        public byte[] ClientApplicationSecret { get; private set; }
        public byte[] ServerApplicationSecret { get; private set; }
        // Set when a post-handshake KeyUpdate arrived; the transport rotates its keys and
        // answers when this asks for it.
        public bool KeyUpdateRequested { get; set; }

        public Tls13Client(TlsClientOptions o)
        {
            options = o;
            quic = o.QuicTransportParameters != null;
        }

        public List<TlsOutput> TakeOutput()
        {
            List<TlsOutput> r = new List<TlsOutput>(output);
            output.Clear();
            return r;
        }

        // ------------------------------------------------------------ ClientHello
        public byte[] Start()
        {
            if (state != State.Start) throw new InvalidOperationException();
            clientRandom = TlsCrypto.Random(32);
            x25519Secret = TlsCrypto.Random(32);
            sessionId = quic ? new byte[0] : TlsCrypto.Random(32);
            byte[] keyShare = PgpCrypto.X25519Public(x25519Secret);

            TlsWriter ext = new TlsWriter();
            if (options.Host != null && !IsIpAddress(options.Host))
            {
                TlsWriter sni = new TlsWriter();
                byte[] name = Encoding.ASCII.GetBytes(options.Host);
                sni.U16(name.Length + 3);
                sni.U8(0);
                sni.Vec16(name);
                Extension(ext, ExtServerName, sni.ToArray());
            }
            TlsWriter groups = new TlsWriter();
            groups.U16(2); groups.U16(GroupX25519);
            Extension(ext, ExtSupportedGroups, groups.ToArray());
            TlsWriter sigs = new TlsWriter();
            sigs.U16(TlsCrypto.SupportedSignatureSchemes.Length * 2);
            foreach (ushort s in TlsCrypto.SupportedSignatureSchemes) sigs.U16(s);
            Extension(ext, ExtSignatureAlgorithms, sigs.ToArray());
            TlsWriter versions = new TlsWriter();
            versions.U8(2); versions.U16(0x0304);
            Extension(ext, ExtSupportedVersions, versions.ToArray());
            TlsWriter ks = new TlsWriter();
            ks.U16(keyShare.Length + 4); ks.U16(GroupX25519); ks.Vec16(keyShare);
            Extension(ext, ExtKeyShare, ks.ToArray());
            if (options.Alpn != null && options.Alpn.Length > 0)
            {
                TlsWriter names = new TlsWriter();
                foreach (string a in options.Alpn) names.Vec8(Encoding.ASCII.GetBytes(a));
                TlsWriter alpn = new TlsWriter();
                alpn.Vec16(names.ToArray());
                Extension(ext, ExtAlpn, alpn.ToArray());
            }
            if (quic) Extension(ext, ExtQuicTransportParameters, options.QuicTransportParameters);

            TlsWriter body = new TlsWriter();
            body.U16(0x0303);
            body.Bytes(clientRandom);
            body.Vec8(sessionId);
            body.U16(CipherSuite.All.Length * 2);
            foreach (CipherSuite s in CipherSuite.All) body.U16(s.Id);
            body.U8(1); body.U8(0);
            body.Vec16(ext.ToArray());
            byte[] msg = Message(HtClientHello, body.ToArray());
            transcript.Write(msg, 0, msg.Length);
            state = State.ExpectServerHello;
            return msg;
        }

        static void Extension(TlsWriter w, int type, byte[] body) { w.U16(type); w.Vec16(body); }

        static byte[] Message(byte type, byte[] body)
        {
            TlsWriter w = new TlsWriter();
            w.U8(type);
            w.Vec24(body);
            return w.ToArray();
        }

        static bool IsIpAddress(string host)
        {
            if (host.IndexOf(':') >= 0) return true;
            foreach (char c in host) if (!(char.IsDigit(c) || c == '.')) return false;
            return true;
        }

        // ----------------------------------------------------------- incoming
        // Handshake bytes as they arrive at one epoch; messages may be split across calls.
        public async Task ReceiveAsync(TlsEpoch epoch, byte[] data, int offset, int count)
        {
            MemoryStream buf;
            if (!pending.TryGetValue(epoch, out buf)) pending[epoch] = buf = new MemoryStream();
            buf.Write(data, offset, count);
            while (true)
            {
                byte[] all = buf.ToArray();
                if (all.Length < 4) return;
                int len = (all[1] << 16) | (all[2] << 8) | all[3];
                if (all.Length < 4 + len) return;
                byte[] msg = TlsCrypto.Slice(all, 0, 4 + len);
                buf.SetLength(0);
                buf.Write(all, 4 + len, all.Length - 4 - len);
                try { await HandleAsync(epoch, msg).ConfigureAwait(false); }
                catch (TlsException) { state = State.Failed; throw; }
                catch (Exception ex) { state = State.Failed; throw new TlsException("Handshake failed: " + ex.Message, ex); }
            }
        }

        async Task HandleAsync(TlsEpoch epoch, byte[] msg)
        {
            byte type = msg[0];
            TlsReader body = new TlsReader(msg, 4, msg.Length - 4);
            if (state == State.Complete)
            {
                if (type == HtNewSessionTicket) return;
                if (type == HtKeyUpdate)
                {
                    if (quic) throw new TlsException("KeyUpdate is not allowed in QUIC.", TlsAlert.UnexpectedMessage);
                    KeyUpdateRequested = body.U8() == 1;
                    return;
                }
                throw new TlsException("Unexpected post-handshake message " + type + ".", TlsAlert.UnexpectedMessage);
            }
            TlsEpoch want = state == State.ExpectServerHello ? TlsEpoch.Initial : TlsEpoch.Handshake;
            if (epoch != want) throw new TlsException("Handshake message " + type + " at the wrong protection level.", TlsAlert.UnexpectedMessage);

            switch (state)
            {
                case State.ExpectServerHello:
                    Expect(type, HtServerHello);
                    ServerHello(body, msg);
                    break;
                case State.ExpectEncryptedExtensions:
                    Expect(type, HtEncryptedExtensions);
                    transcript.Write(msg, 0, msg.Length);
                    EncryptedExtensions(body);
                    state = State.ExpectCertificateOrRequest;
                    break;
                case State.ExpectCertificateOrRequest:
                case State.ExpectCertificate:
                    if (type == HtCertificateRequest && state == State.ExpectCertificateOrRequest)
                    {
                        transcript.Write(msg, 0, msg.Length);
                        certificateRequestContext = body.Vec8();
                        body.Vec16(); // extensions: we sign with what we have, or send nothing
                        state = State.ExpectCertificate;
                        break;
                    }
                    Expect(type, HtCertificate);
                    transcript.Write(msg, 0, msg.Length);
                    await CertificateAsync(body).ConfigureAwait(false);
                    transcriptHashAtCertificate = TranscriptHash();
                    state = State.ExpectCertificateVerify;
                    break;
                case State.ExpectCertificateVerify:
                    Expect(type, HtCertificateVerify);
                    CertificateVerify(body);
                    transcript.Write(msg, 0, msg.Length);
                    state = State.ExpectFinished;
                    break;
                case State.ExpectFinished:
                    Expect(type, HtFinished);
                    ServerFinished(body);
                    transcript.Write(msg, 0, msg.Length);
                    ClientFlight();
                    state = State.Complete;
                    break;
                default:
                    throw new TlsException("Unexpected handshake message " + type + ".", TlsAlert.UnexpectedMessage);
            }
        }

        static void Expect(byte got, byte want)
        {
            if (got != want) throw new TlsException("Expected handshake message " + want + ", got " + got + ".", TlsAlert.UnexpectedMessage);
        }

        byte[] TranscriptHash() { return Suite.Hash.Digest(transcript.ToArray()); }

        void ServerHello(TlsReader r, byte[] msg)
        {
            if (r.U16() != 0x0303) throw new TlsException("Bad legacy version in ServerHello.", TlsAlert.IllegalParameter);
            byte[] random = r.Bytes(32);
            if (TlsCrypto.ConstantTimeEquals(random, HelloRetryRequestRandom))
                throw new TlsException("The server asked for a HelloRetryRequest (it does not accept X25519), which is not supported.", TlsAlert.HandshakeFailure);
            byte[] sid = r.Vec8();
            if (!TlsCrypto.ConstantTimeEquals(sid, sessionId)) throw new TlsException("Session id mismatch.", TlsAlert.IllegalParameter);
            ushort suiteId = (ushort)r.U16();
            Suite = CipherSuite.ById(suiteId);
            if (Suite == null) throw new TlsException("The server chose an unknown cipher suite " + suiteId.ToString("x4") + ".", TlsAlert.IllegalParameter);
            if (r.U8() != 0) throw new TlsException("Compression in TLS 1.3.", TlsAlert.IllegalParameter);
            bool version13 = false;
            byte[] peerShare = null;
            TlsReader exts = r.Sub(r.U16());
            while (exts.Remaining > 0)
            {
                int type = exts.U16();
                TlsReader e = exts.Sub(exts.U16());
                if (type == ExtSupportedVersions) version13 = e.U16() == 0x0304;
                else if (type == ExtKeyShare)
                {
                    if (e.U16() != GroupX25519) throw new TlsException("Unexpected key share group.", TlsAlert.IllegalParameter);
                    peerShare = e.Vec16();
                }
            }
            if (!version13) throw new TlsException("The server does not speak TLS 1.3.", TlsAlert.ProtocolVersion);
            if (peerShare == null || peerShare.Length != 32) throw new TlsException("No usable key share from the server.", TlsAlert.MissingExtension);

            transcript.Write(msg, 0, msg.Length);
            TlsHash h = Suite.Hash;
            byte[] shared = PgpCrypto.X25519Agree(x25519Secret, peerShare);
            bool allZero = true;
            foreach (byte b in shared) if (b != 0) allZero = false;
            if (allZero) throw new TlsException("Degenerate key share.", TlsAlert.IllegalParameter);

            byte[] zeros = new byte[h.Length];
            byte[] earlySecret = h.HkdfExtract(new byte[h.Length], zeros);
            byte[] emptyHash = h.Digest(new byte[0]);
            byte[] derived = h.DeriveSecret(earlySecret, "derived", emptyHash);
            handshakeSecret = h.HkdfExtract(derived, shared);
            byte[] th = TranscriptHash();
            ClientHandshakeSecret = h.DeriveSecret(handshakeSecret, "c hs traffic", th);
            ServerHandshakeSecret = h.DeriveSecret(handshakeSecret, "s hs traffic", th);
            byte[] derived2 = h.DeriveSecret(handshakeSecret, "derived", emptyHash);
            masterSecret = h.HkdfExtract(derived2, zeros);
            state = State.ExpectEncryptedExtensions;
        }

        void EncryptedExtensions(TlsReader r)
        {
            TlsReader exts = r.Sub(r.U16());
            while (exts.Remaining > 0)
            {
                int type = exts.U16();
                TlsReader e = exts.Sub(exts.U16());
                if (type == ExtAlpn)
                {
                    TlsReader list = e.Sub(e.U16());
                    NegotiatedAlpn = Encoding.ASCII.GetString(list.Vec8());
                }
                else if (type == ExtQuicTransportParameters) PeerQuicTransportParameters = e.Bytes(e.Remaining);
            }
            if (options.Alpn != null && options.Alpn.Length > 0 && NegotiatedAlpn == null)
                throw new TlsException("The server did not accept any of the offered application protocols.", TlsAlert.NoApplicationProtocol);
            if (quic && PeerQuicTransportParameters == null)
                throw new TlsException("No QUIC transport parameters from the server.", TlsAlert.MissingExtension);
        }

        async Task CertificateAsync(TlsReader r)
        {
            byte[] context = r.Vec8();
            if (context.Length != 0) throw new TlsException("Unexpected certificate request context.", TlsAlert.IllegalParameter);
            peerCertificates = new List<byte[]>();
            TlsReader list = r.Sub(r.U24());
            while (list.Remaining > 0)
            {
                peerCertificates.Add(list.Vec24());
                list.Vec16(); // per-certificate extensions
            }
            if (peerCertificates.Count == 0) throw new TlsException("The server sent no certificate.", TlsAlert.CertificateRequired);
            string problem = options.CustomServerVerifier != null
                ? await options.CustomServerVerifier(peerCertificates, options.Host).ConfigureAwait(false)
                : await Certificates.VerifyServerAsync(peerCertificates, options.Host, options.PlatformVerifier).ConfigureAwait(false);
            if (problem != null) throw new TlsException(problem, TlsAlert.BadCertificate);
        }

        void CertificateVerify(TlsReader r)
        {
            ushort scheme = (ushort)r.U16();
            byte[] signature = r.Vec16();
            byte[] spki;
            try { spki = new X509CertificateParser().ReadCertificate(peerCertificates[0]).CertificateStructure.SubjectPublicKeyInfo.GetDerEncoded(); }
            catch (Exception ex) { throw new TlsException("Unreadable server certificate: " + ex.Message, TlsAlert.BadCertificate); }
            byte[] content = TlsCrypto.CertificateVerifyContent(true, transcriptHashAtCertificate);
            if (!TlsCrypto.Verify(scheme, spki, content, signature))
                throw new TlsException("The server's CertificateVerify signature (scheme " + scheme.ToString("x4") + ") does not check out.", TlsAlert.DecryptError);
        }

        void ServerFinished(TlsReader r)
        {
            TlsHash h = Suite.Hash;
            byte[] verify = r.Bytes(h.Length);
            byte[] finishedKey = h.ExpandLabel(ServerHandshakeSecret, "finished", new byte[0], h.Length);
            byte[] expected = h.Hmac(finishedKey, TranscriptHash());
            if (!TlsCrypto.ConstantTimeEquals(verify, expected)) throw new TlsException("The server's Finished MAC is wrong.", TlsAlert.DecryptError);
        }

        // Everything the client sends after the server's Finished: certificate (if asked),
        // its signature and Finished, all under handshake keys. Application secrets are
        // derived from the transcript up to and including the server's Finished.
        void ClientFlight()
        {
            TlsHash h = Suite.Hash;
            byte[] th = TranscriptHash();
            ClientApplicationSecret = h.DeriveSecret(masterSecret, "c ap traffic", th);
            ServerApplicationSecret = h.DeriveSecret(masterSecret, "s ap traffic", th);

            MemoryStream flight = new MemoryStream();
            if (certificateRequestContext != null)
            {
                TlsWriter cert = new TlsWriter();
                cert.Vec8(certificateRequestContext);
                if (options.ClientCertificateDer != null)
                {
                    TlsWriter entry = new TlsWriter();
                    entry.Vec24(options.ClientCertificateDer);
                    entry.U16(0);
                    cert.Vec24(entry.ToArray());
                }
                else cert.U24(0);
                byte[] certMsg = Message(HtCertificate, cert.ToArray());
                transcript.Write(certMsg, 0, certMsg.Length);
                flight.Write(certMsg, 0, certMsg.Length);
                if (options.ClientCertificateDer != null)
                {
                    byte[] content = TlsCrypto.CertificateVerifyContent(false, TranscriptHash());
                    byte[] sig = options.ClientSign(content);
                    TlsWriter cv = new TlsWriter();
                    cv.U16(options.ClientSignatureScheme);
                    cv.Vec16(sig);
                    byte[] cvMsg = Message(HtCertificateVerify, cv.ToArray());
                    transcript.Write(cvMsg, 0, cvMsg.Length);
                    flight.Write(cvMsg, 0, cvMsg.Length);
                }
            }
            byte[] finishedKey = h.ExpandLabel(ClientHandshakeSecret, "finished", new byte[0], h.Length);
            byte[] finMsg = Message(HtFinished, h.Hmac(finishedKey, TranscriptHash()));
            transcript.Write(finMsg, 0, finMsg.Length);
            flight.Write(finMsg, 0, finMsg.Length);
            output.Add(new TlsOutput { Epoch = TlsEpoch.Handshake, Data = flight.ToArray() });
        }

        // A KeyUpdate message to send (update_requested = 0).
        public static byte[] KeyUpdateMessage() { return Message(HtKeyUpdate, new byte[] { 0 }); }
    }
}
