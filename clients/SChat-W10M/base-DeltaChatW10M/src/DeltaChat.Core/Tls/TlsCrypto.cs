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

// The primitives TLS 1.3 (RFC 8446) is made of, on top of BouncyCastle: HKDF with the
// "tls13 " labels, AES-GCM record protection, X25519 key agreement and the signature
// schemes a server may use in CertificateVerify. Why this exists at all: chatmail
// relays speak TLS 1.3 only, and Windows 10 Mobile's Schannel stops at TLS 1.2, so the
// handshake is done here in managed code. The same engine runs inside QUIC for the
// second-device backup transfer.
using System;
using System.IO;
using System.Text;
using DeltaChat.Core.Pgp;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace DeltaChat.Core.Tls
{
    public class TlsException : IOException
    {
        // The alert we would send (or received) for this failure; 0 when none applies.
        public readonly byte Alert;
        public TlsException(string message, byte alert = TlsAlert.InternalError) : base(message) { Alert = alert; }
        public TlsException(string message, Exception inner) : base(message, inner) { Alert = TlsAlert.InternalError; }
    }

    public static class TlsAlert
    {
        public const byte CloseNotify = 0, UnexpectedMessage = 10, BadRecordMac = 20, RecordOverflow = 22,
            HandshakeFailure = 40, BadCertificate = 42, UnsupportedCertificate = 43, CertificateExpired = 45,
            CertificateUnknown = 46, IllegalParameter = 47, UnknownCa = 48, DecodeError = 50, DecryptError = 51,
            ProtocolVersion = 70, InternalError = 80, MissingExtension = 109, UnsupportedExtension = 110,
            UnrecognizedName = 112, CertificateRequired = 116, NoApplicationProtocol = 120;
    }

    // The hash a cipher suite is built on.
    public sealed class TlsHash
    {
        public readonly string Name;
        public readonly int Length;
        readonly Func<IDigest> factory;
        TlsHash(string name, int length, Func<IDigest> f) { Name = name; Length = length; factory = f; }

        public static readonly TlsHash Sha256 = new TlsHash("SHA-256", 32, () => new Sha256Digest());
        public static readonly TlsHash Sha384 = new TlsHash("SHA-384", 48, () => new Sha384Digest());

        public IDigest Create() { return factory(); }

        public byte[] Digest(byte[] data, int offset, int count)
        {
            IDigest d = factory();
            d.BlockUpdate(data, offset, count);
            byte[] r = new byte[d.GetDigestSize()];
            d.DoFinal(r, 0);
            return r;
        }

        public byte[] Digest(byte[] data) { return Digest(data, 0, data.Length); }

        public byte[] Hmac(byte[] key, byte[] data)
        {
            HMac m = new HMac(factory());
            m.Init(new KeyParameter(key));
            m.BlockUpdate(data, 0, data.Length);
            byte[] r = new byte[m.GetMacSize()];
            m.DoFinal(r, 0);
            return r;
        }

        // RFC 5869.
        public byte[] HkdfExtract(byte[] salt, byte[] ikm)
        {
            if (salt == null || salt.Length == 0) salt = new byte[Length];
            return Hmac(salt, ikm);
        }

        public byte[] HkdfExpand(byte[] prk, byte[] info, int length)
        {
            byte[] result = new byte[length];
            byte[] t = new byte[0];
            int pos = 0;
            for (byte i = 1; pos < length; i++)
            {
                byte[] input = new byte[t.Length + info.Length + 1];
                Buffer.BlockCopy(t, 0, input, 0, t.Length);
                Buffer.BlockCopy(info, 0, input, t.Length, info.Length);
                input[input.Length - 1] = i;
                t = Hmac(prk, input);
                int n = Math.Min(t.Length, length - pos);
                Buffer.BlockCopy(t, 0, result, pos, n);
                pos += n;
            }
            return result;
        }

        // HKDF-Expand-Label(Secret, Label, Context, Length) of RFC 8446 section 7.1.
        public byte[] ExpandLabel(byte[] secret, string label, byte[] context, int length)
        {
            byte[] l = Encoding.ASCII.GetBytes("tls13 " + label);
            byte[] info = new byte[2 + 1 + l.Length + 1 + context.Length];
            info[0] = (byte)(length >> 8);
            info[1] = (byte)length;
            info[2] = (byte)l.Length;
            Buffer.BlockCopy(l, 0, info, 3, l.Length);
            info[3 + l.Length] = (byte)context.Length;
            Buffer.BlockCopy(context, 0, info, 4 + l.Length, context.Length);
            return HkdfExpand(secret, info, length);
        }

        public byte[] DeriveSecret(byte[] secret, string label, byte[] transcriptHash)
        {
            return ExpandLabel(secret, label, transcriptHash, Length);
        }
    }

    public sealed class CipherSuite
    {
        public readonly ushort Id;
        public readonly string Name;
        public readonly TlsHash Hash;
        public readonly int KeyLength;
        CipherSuite(ushort id, string name, TlsHash h, int keyLength) { Id = id; Name = name; Hash = h; KeyLength = keyLength; }

        public static readonly CipherSuite Aes128GcmSha256 = new CipherSuite(0x1301, "TLS_AES_128_GCM_SHA256", TlsHash.Sha256, 16);
        public static readonly CipherSuite Aes256GcmSha384 = new CipherSuite(0x1302, "TLS_AES_256_GCM_SHA384", TlsHash.Sha384, 32);
        public static readonly CipherSuite[] All = { Aes128GcmSha256, Aes256GcmSha384 };

        public static CipherSuite ById(ushort id)
        {
            foreach (CipherSuite s in All) if (s.Id == id) return s;
            return null;
        }
    }

    // One direction's record protection: AES-GCM with the per-record nonce of RFC 8446
    // section 5.3 (iv XOR sequence number) and the header as additional data.
    public sealed class RecordKeys
    {
        public readonly byte[] Key, Iv;
        public readonly byte[] Secret;
        public readonly CipherSuite Suite;
        // Header protection key, only meaningful for QUIC (RFC 9001 section 5.4).
        public readonly byte[] Hp;
        public ulong Sequence;

        public RecordKeys(CipherSuite suite, byte[] secret, bool quic) : this(suite, secret, quic, null) { }

        // hpOverride keeps the header protection key across a QUIC key update: RFC 9001 6.1
        // rotates only the AEAD key and IV, never the header protection key.
        RecordKeys(CipherSuite suite, byte[] secret, bool quic, byte[] hpOverride)
        {
            Suite = suite;
            Secret = secret;
            TlsHash h = suite.Hash;
            Key = h.ExpandLabel(secret, quic ? "quic key" : "key", new byte[0], suite.KeyLength);
            Iv = h.ExpandLabel(secret, quic ? "quic iv" : "iv", new byte[0], 12);
            if (quic) Hp = hpOverride ?? h.ExpandLabel(secret, "quic hp", new byte[0], suite.KeyLength);
        }

        // The next generation of keys after a KeyUpdate (TLS) or key phase change (QUIC).
        public RecordKeys Next(bool quic)
        {
            byte[] next = Suite.Hash.ExpandLabel(Secret, quic ? "quic ku" : "traffic upd", new byte[0], Suite.Hash.Length);
            // On a QUIC key update the header protection key does not change (RFC 9001 6.1);
            // carry it over so the peer can still unmask our packet headers.
            return new RecordKeys(Suite, next, quic, quic ? Hp : null);
        }

        public byte[] Nonce(ulong seq)
        {
            byte[] n = (byte[])Iv.Clone();
            for (int i = 0; i < 8; i++) n[11 - i] ^= (byte)(seq >> (8 * i));
            return n;
        }

        public byte[] Seal(ulong seq, byte[] aad, byte[] plain, int offset, int count)
        {
            return TlsCrypto.AesGcm(true, Key, Nonce(seq), aad, plain, offset, count);
        }

        public byte[] Open(ulong seq, byte[] aad, byte[] cipher, int offset, int count)
        {
            return TlsCrypto.AesGcm(false, Key, Nonce(seq), aad, cipher, offset, count);
        }

        // AES-ECB of one block, for QUIC header protection.
        public byte[] HeaderMask(byte[] sample, int offset)
        {
            AesEngine aes = new AesEngine();
            aes.Init(true, new KeyParameter(Hp));
            byte[] mask = new byte[16];
            aes.ProcessBlock(sample, offset, mask, 0);
            return mask;
        }
    }

    public static class TlsCrypto
    {
        public static byte[] AesGcm(bool encrypt, byte[] key, byte[] nonce, byte[] aad, byte[] data, int offset, int count)
        {
            GcmBlockCipher gcm = new GcmBlockCipher(new AesEngine());
            gcm.Init(encrypt, new AeadParameters(new KeyParameter(key), 128, nonce, aad));
            byte[] outp = new byte[gcm.GetOutputSize(count)];
            int n = gcm.ProcessBytes(data, offset, count, outp, 0);
            try { n += gcm.DoFinal(outp, n); }
            catch (InvalidCipherTextException) { throw new TlsException("Record authentication failed.", TlsAlert.BadRecordMac); }
            if (n != outp.Length)
            {
                byte[] t = new byte[n];
                Buffer.BlockCopy(outp, 0, t, 0, n);
                return t;
            }
            return outp;
        }

        // ----------------------------------------------------- signature schemes
        public const ushort EcdsaSecp256r1Sha256 = 0x0403, EcdsaSecp384r1Sha384 = 0x0503, EcdsaSecp521r1Sha512 = 0x0603,
            RsaPssRsaeSha256 = 0x0804, RsaPssRsaeSha384 = 0x0805, RsaPssRsaeSha512 = 0x0806,
            Ed25519 = 0x0807, RsaPkcs1Sha256 = 0x0401, RsaPkcs1Sha384 = 0x0501, RsaPkcs1Sha512 = 0x0601,
            RsaPssPssSha256 = 0x0809, RsaPssPssSha384 = 0x080a, RsaPssPssSha512 = 0x080b;

        // What we announce in signature_algorithms, in order of preference. PKCS#1 v1.5
        // is only legal for certificate signatures in TLS 1.3, which is what it is for.
        public static readonly ushort[] SupportedSignatureSchemes =
        {
            EcdsaSecp256r1Sha256, EcdsaSecp384r1Sha384, EcdsaSecp521r1Sha512, Ed25519,
            RsaPssRsaeSha256, RsaPssRsaeSha384, RsaPssRsaeSha512,
            RsaPssPssSha256, RsaPssPssSha384, RsaPssPssSha512,
            RsaPkcs1Sha256, RsaPkcs1Sha384, RsaPkcs1Sha512,
        };

        static string SignerName(ushort scheme)
        {
            switch (scheme)
            {
                case EcdsaSecp256r1Sha256: return "SHA-256withECDSA";
                case EcdsaSecp384r1Sha384: return "SHA-384withECDSA";
                case EcdsaSecp521r1Sha512: return "SHA-512withECDSA";
                case RsaPssRsaeSha256: case RsaPssPssSha256: return "SHA-256withRSAandMGF1";
                case RsaPssRsaeSha384: case RsaPssPssSha384: return "SHA-384withRSAandMGF1";
                case RsaPssRsaeSha512: case RsaPssPssSha512: return "SHA-512withRSAandMGF1";
                case RsaPkcs1Sha256: return "SHA-256withRSA";
                case RsaPkcs1Sha384: return "SHA-384withRSA";
                case RsaPkcs1Sha512: return "SHA-512withRSA";
                case Ed25519: return "Ed25519";
            }
            return null;
        }

        // Verifies a CertificateVerify-style signature with the public key of a
        // SubjectPublicKeyInfo (DER).
        public static bool Verify(ushort scheme, byte[] spkiDer, byte[] message, byte[] signature)
        {
            string name = SignerName(scheme);
            if (name == null) return false;
            // Ed25519 SubjectPublicKeyInfo is a fixed 12-byte prefix and the raw key; done by
            // hand so as not to depend on this BouncyCastle knowing the EdDSA OIDs.
            if (scheme == Ed25519)
            {
                if (spkiDer.Length != 44 || !ConstantTimeEquals(Slice(spkiDer, 0, 12), Ed25519SpkiPrefix)) return false;
                return PgpCrypto.Ed25519Verify(Slice(spkiDer, 12, 32), message, signature);
            }
            try
            {
                AsymmetricKeyParameter key = PublicKeyFactory.CreateKey(spkiDer);
                if (key is RsaKeyParameters && !(scheme >= RsaPssRsaeSha256 && scheme <= RsaPssRsaeSha512) &&
                    !(scheme >= RsaPssPssSha256 && scheme <= RsaPssPssSha512) && !(scheme == RsaPkcs1Sha256 || scheme == RsaPkcs1Sha384 || scheme == RsaPkcs1Sha512)) return false;
                if (key is ECPublicKeyParameters && !(scheme == EcdsaSecp256r1Sha256 || scheme == EcdsaSecp384r1Sha384 || scheme == EcdsaSecp521r1Sha512)) return false;
                if (key is Ed25519PublicKeyParameters && scheme != Ed25519) return false;
                ISigner signer = SignerUtilities.GetSigner(name);
                signer.Init(false, key);
                signer.BlockUpdate(message, 0, message.Length);
                return signer.VerifySignature(signature);
            }
            catch (Exception) { return false; }
        }

        // The data a CertificateVerify signature covers (RFC 8446 section 4.4.3).
        public static byte[] CertificateVerifyContent(bool server, byte[] transcriptHash)
        {
            string label = server ? "TLS 1.3, server CertificateVerify" : "TLS 1.3, client CertificateVerify";
            byte[] l = Encoding.ASCII.GetBytes(label);
            byte[] r = new byte[64 + l.Length + 1 + transcriptHash.Length];
            for (int i = 0; i < 64; i++) r[i] = 0x20;
            Buffer.BlockCopy(l, 0, r, 64, l.Length);
            r[64 + l.Length] = 0;
            Buffer.BlockCopy(transcriptHash, 0, r, 65 + l.Length, transcriptHash.Length);
            return r;
        }

        public static readonly byte[] Ed25519SpkiPrefix = { 0x30, 0x2a, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x03, 0x21, 0x00 };

        public static byte[] Ed25519Spki(byte[] publicKey) { return Concat(Ed25519SpkiPrefix, publicKey); }

        // ---------------------------------------------------------------- misc
        public static byte[] Random(int n) { return PgpCrypto.Random(n); }

        public static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        public static byte[] Concat(params byte[][] parts)
        {
            int n = 0;
            foreach (byte[] p in parts) n += p.Length;
            byte[] r = new byte[n];
            int pos = 0;
            foreach (byte[] p in parts) { Buffer.BlockCopy(p, 0, r, pos, p.Length); pos += p.Length; }
            return r;
        }

        public static byte[] Slice(byte[] d, int offset, int count)
        {
            byte[] r = new byte[count];
            Buffer.BlockCopy(d, offset, r, 0, count);
            return r;
        }

        public static string Hex(byte[] d)
        {
            StringBuilder sb = new StringBuilder(d.Length * 2);
            foreach (byte b in d) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static byte[] FromHex(string s)
        {
            byte[] r = new byte[s.Length / 2];
            for (int i = 0; i < r.Length; i++) r[i] = Convert.ToByte(s.Substring(2 * i, 2), 16);
            return r;
        }
    }

    // Big-endian writer for handshake messages and extensions.
    public sealed class TlsWriter
    {
        readonly MemoryStream ms = new MemoryStream();
        public int Length { get { return (int)ms.Length; } }
        public void U8(int v) { ms.WriteByte((byte)v); }
        public void U16(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
        public void U24(int v) { ms.WriteByte((byte)(v >> 16)); ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
        public void U32(uint v) { U16((int)(v >> 16)); U16((int)(v & 0xffff)); }
        public void Bytes(byte[] b) { ms.Write(b, 0, b.Length); }
        public void Bytes(byte[] b, int offset, int count) { ms.Write(b, offset, count); }
        public void Vec8(byte[] b) { U8(b.Length); Bytes(b); }
        public void Vec16(byte[] b) { U16(b.Length); Bytes(b); }
        public void Vec24(byte[] b) { U24(b.Length); Bytes(b); }
        public byte[] ToArray() { return ms.ToArray(); }
    }

    public sealed class TlsReader
    {
        readonly byte[] d;
        public int Pos;
        public readonly int End;
        public TlsReader(byte[] data) : this(data, 0, data.Length) { }
        public TlsReader(byte[] data, int offset, int count) { d = data; Pos = offset; End = offset + count; }
        public int Remaining { get { return End - Pos; } }
        void Need(int n) { if (Pos + n > End) throw new TlsException("Truncated message.", TlsAlert.DecodeError); }
        public int U8() { Need(1); return d[Pos++]; }
        public int U16() { Need(2); int v = (d[Pos] << 8) | d[Pos + 1]; Pos += 2; return v; }
        public int U24() { Need(3); int v = (d[Pos] << 16) | (d[Pos + 1] << 8) | d[Pos + 2]; Pos += 3; return v; }
        public uint U32() { Need(4); uint v = ((uint)d[Pos] << 24) | ((uint)d[Pos + 1] << 16) | ((uint)d[Pos + 2] << 8) | d[Pos + 3]; Pos += 4; return v; }
        public byte[] Bytes(int n) { Need(n); byte[] r = new byte[n]; Buffer.BlockCopy(d, Pos, r, 0, n); Pos += n; return r; }
        public byte[] Vec8() { return Bytes(U8()); }
        public byte[] Vec16() { return Bytes(U16()); }
        public byte[] Vec24() { return Bytes(U24()); }
        public TlsReader Sub(int n) { Need(n); TlsReader r = new TlsReader(d, Pos, n); Pos += n; return r; }
        public void Skip(int n) { Need(n); Pos += n; }
    }
}
