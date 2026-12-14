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

// Whole messages: the encrypt-and-sign a chat message needs on the way out and the
// decrypt-and-verify on the way in, the passphrase form used by Autocrypt Setup Messages,
// and the ECDH session key wrapping of RFC 6637 that ties them to Cv25519 keys.
//
// The layout produced is the one every current OpenPGP implementation expects:
//
//     PKESK (one per recipient key)
//     SEIPD {
//         one-pass signature, literal data, signature
//         MDC
//     }
//
// with the plaintext uncompressed, the session cipher AES-128 and the signature SHA-256
// over Ed25519 or RSA - the same choices Delta Chat's own core makes.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DeltaChat.Core.Pgp
{
    public sealed class DecryptResult
    {
        public byte[] Plaintext;
        public bool WasEncrypted;
        public bool WasSigned;
        public bool SignatureValid;
        public PgpKeyRing Signer;                 // the ring whose key verified the signature
        public string LiteralName;
        public DateTime LiteralTime;
        public List<byte[]> SignerKeyIds = new List<byte[]>();
        internal List<PgpSignature> Signatures = new List<PgpSignature>();

        // Verifies the signatures again with a key learned after decryption - the
        // Autocrypt header that current Delta Chat carries only inside the encrypted part.
        public bool TryVerify(PgpKeyRing ring)
        {
            if (SignatureValid || ring == null || Plaintext == null) return SignatureValid;
            foreach (PgpSignature sig in Signatures)
            {
                byte[] issuer = sig.IssuerKeyId;
                PgpPublicKey key = issuer != null ? ring.FindByKeyId(issuer) : ring.Primary;
                if (key == null || !key.CanSign) continue;
                byte[] material = sig.Type == SignatureType.Text ? PgpSignature.CanonicalText(Plaintext) : Plaintext;
                if (sig.Verify(key, material))
                {
                    SignatureValid = true;
                    Signer = ring;
                    return true;
                }
            }
            return false;
        }
    }

    public static class PgpMessage
    {
        static readonly byte[] AnonymousSender = Encoding.ASCII.GetBytes("Anonymous Sender    ");

        // ------------------------------------------------------------ encrypt
        // Encrypts to the encryption key of each ring and signs, naming every ring's
        // primary fingerprint as an intended recipient in the signature (RFC 9580
        // section 5.2.3.36), as Delta Chat does, so a message cannot be re-encrypted to
        // someone else while keeping its signature.
        public static byte[] EncryptAndSign(byte[] plaintext, IList<PgpKeyRing> recipients, PgpSecretKey signer)
        {
            return EncryptAndSign(plaintext, recipients, signer, SymmetricAlgorithm.Aes128, DateTime.UtcNow);
        }

        public static byte[] EncryptAndSign(byte[] plaintext, IList<PgpKeyRing> recipients, PgpSecretKey signer,
            SymmetricAlgorithm cipher, DateTime time)
        {
            if (recipients == null || recipients.Count == 0) throw new PgpException("No recipients.");
            byte[] sessionKey = PgpCrypto.Random(PgpCrypto.KeySize(cipher));

            MemoryStream outp = new MemoryStream();
            List<Subpacket> intended = new List<Subpacket>();
            foreach (PgpKeyRing ring in recipients)
            {
                PgpPublicKey k = ring.GetEncryptionKey();
                if (k == null) throw new PgpException("Ring " + ring.FingerprintHex + " has no encryption key.");
                PacketWriter.Write(outp, PacketTag.PublicKeyEncryptedSessionKey, EncryptSessionKey(k, cipher, sessionKey));
                intended.Add(new Subpacket(SubpacketType.IntendedRecipient, Bytes.Concat(new byte[] { 4 }, ring.Fingerprint)));
            }

            byte[] inner = SignedLiteral(plaintext, signer, time, intended);
            PacketWriter.Write(outp, PacketTag.SymEncryptedIntegrityProtected, Seipd(cipher, sessionKey, inner));
            return outp.ToArray();
        }

        // Only symmetric: an Autocrypt Setup Message, whose payload is itself armored text.
        public static byte[] EncryptWithPassphrase(byte[] plaintext, string passphrase)
        {
            SymmetricAlgorithm cipher = SymmetricAlgorithm.Aes256;
            PgpCrypto.S2K s2k = PgpCrypto.S2K.IteratedSalted(HashAlgorithm.Sha256, 4194304);
            byte[] key = s2k.DeriveKey(Encoding.UTF8.GetBytes(passphrase), PgpCrypto.KeySize(cipher));

            MemoryStream esk = new MemoryStream();
            esk.WriteByte(4);
            esk.WriteByte((byte)cipher);
            s2k.Write(esk);

            MemoryStream outp = new MemoryStream();
            PacketWriter.Write(outp, PacketTag.SymmetricKeyEncryptedSessionKey, esk.ToArray());
            byte[] inner = PacketWriter.Encode(PacketTag.LiteralData, Literal(plaintext, DateTime.UtcNow, "u"));
            PacketWriter.Write(outp, PacketTag.SymEncryptedIntegrityProtected, Seipd(cipher, key, inner));
            return outp.ToArray();
        }

        // Encrypts + signs a message symmetrically as current Delta Chat does for SecureJoin
        // v3 (RFC 9580): a version-6 SKESK carrying an OCB-wrapped session key, then a
        // version-2 SEIPD (AES-128/OCB, one 8 KiB chunk is plenty for a handshake message).
        // Reproduces pgp::symm_encrypt_message so genuine Delta Chat accepts the vc-pubkey.
        public static byte[] EncryptSymmetricV2(byte[] plaintext, string passphrase, PgpSecretKey signer)
        {
            const SymmetricAlgorithm cipher = SymmetricAlgorithm.Aes128;   // rPGP SYMMETRIC_KEY_ALGORITHM
            const int aead = 2;                                            // OCB
            const int chunkByte = 7;                                       // 2^(6+7) = 8 KiB
            int keySize = PgpCrypto.KeySize(cipher);                       // 16
            int nonceLen = PgpCrypto.AeadNonceSize(aead);                  // 15

            byte[] sessionKey = PgpCrypto.Random(keySize);
            byte[] inner = signer != null
                ? SignedLiteral(plaintext, signer, DateTime.UtcNow, null)
                : PacketWriter.Encode(PacketTag.LiteralData, Literal(plaintext, DateTime.UtcNow, "u"));

            MemoryStream outp = new MemoryStream();
            PacketWriter.Write(outp, PacketTag.SymmetricKeyEncryptedSessionKey, BuildSkeskV6(cipher, aead, passphrase, sessionKey));
            PacketWriter.Write(outp, PacketTag.SymEncryptedIntegrityProtected, BuildSeipdV2(cipher, aead, chunkByte, sessionKey, inner));
            return outp.ToArray();
        }

        static byte[] BuildSkeskV6(SymmetricAlgorithm cipher, int aead, string passphrase, byte[] sessionKey)
        {
            int keySize = PgpCrypto.KeySize(cipher);
            PgpCrypto.S2K s2k = PgpCrypto.S2K.Salted(HashAlgorithm.Sha256);
            byte[] s2kKey = s2k.DeriveKey(Encoding.UTF8.GetBytes(passphrase), keySize);
            byte[] info = { 0xC3, 0x06, (byte)cipher, (byte)aead };
            byte[] kek = Bytes.Slice(PgpCrypto.Hkdf(null, s2kKey, info, keySize), 0, keySize);
            byte[] iv = PgpCrypto.Random(PgpCrypto.AeadNonceSize(aead));
            byte[] esk = PgpCrypto.OcbEncrypt(kek, iv, info, sessionKey);

            MemoryStream s2kStream = new MemoryStream();
            s2k.Write(s2kStream);
            byte[] s2kBytes = s2kStream.ToArray();
            int s2kLen = s2kBytes.Length;

            MemoryStream b = new MemoryStream();
            b.WriteByte(6);
            b.WriteByte((byte)(1 + 1 + 1 + s2kLen + iv.Length));      // scalar count of the fields that follow
            b.WriteByte((byte)cipher);
            b.WriteByte((byte)aead);
            b.WriteByte((byte)s2kLen);
            b.Write(s2kBytes, 0, s2kLen);
            b.Write(iv, 0, iv.Length);
            b.Write(esk, 0, esk.Length);
            return b.ToArray();
        }

        static byte[] BuildSeipdV2(SymmetricAlgorithm cipher, int aead, int chunkByte, byte[] sessionKey, byte[] payload)
        {
            int keySize = PgpCrypto.KeySize(cipher);
            int nonceLen = PgpCrypto.AeadNonceSize(aead);
            byte[] salt = PgpCrypto.Random(32);
            byte[] info = { 0xD2, 0x02, (byte)cipher, (byte)aead, (byte)chunkByte };
            byte[] okm = PgpCrypto.Hkdf(salt, sessionKey, info, keySize + nonceLen - 8);
            byte[] messageKey = Bytes.Slice(okm, 0, keySize);
            byte[] ivPrefix = Bytes.Slice(okm, keySize, nonceLen - 8);

            // One chunk holds the whole handshake message (well under 8 KiB).
            byte[] chunk = PgpCrypto.OcbEncrypt(messageKey, ChunkNonce(ivPrefix, 0), info, payload);
            byte[] finalInfo = Bytes.Concat(info, BeUInt64(payload.Length));
            byte[] finalTag = PgpCrypto.OcbEncrypt(messageKey, ChunkNonce(ivPrefix, 1), finalInfo, new byte[0]);

            MemoryStream b = new MemoryStream();
            b.WriteByte(2);
            b.WriteByte((byte)cipher);
            b.WriteByte((byte)aead);
            b.WriteByte((byte)chunkByte);
            b.Write(salt, 0, salt.Length);
            b.Write(chunk, 0, chunk.Length);
            b.Write(finalTag, 0, finalTag.Length);
            return b.ToArray();
        }

        static byte[] SignedLiteral(byte[] plaintext, PgpSecretKey signer, DateTime time, IList<Subpacket> extraHashed)
        {
            MemoryStream ms = new MemoryStream();
            if (signer != null)
            {
                MemoryStream ops = new MemoryStream();
                ops.WriteByte(3);
                ops.WriteByte((byte)SignatureType.Binary);
                ops.WriteByte((byte)HashAlgorithm.Sha256);
                ops.WriteByte((byte)signer.Algorithm);
                ops.Write(signer.KeyId, 0, 8);
                ops.WriteByte(1);
                PacketWriter.Write(ms, PacketTag.OnePassSignature, ops.ToArray());
            }
            PacketWriter.Write(ms, PacketTag.LiteralData, Literal(plaintext, time, "b"));
            if (signer != null)
            {
                byte[] sig = PgpSignature.Create(SignatureType.Binary, signer, HashAlgorithm.Sha256, time, extraHashed, plaintext);
                PacketWriter.Write(ms, PacketTag.Signature, sig);
            }
            return ms.ToArray();
        }

        static byte[] Literal(byte[] data, DateTime time, string format)
        {
            MemoryStream ms = new MemoryStream();
            ms.WriteByte((byte)format[0]);
            ms.WriteByte(0);                                   // no file name
            PacketWriter.WriteTime(ms, time);
            ms.Write(data, 0, data.Length);
            return ms.ToArray();
        }

        // Symmetrically encrypted integrity protected data: a random block plus its last
        // two bytes again, the packets, and the MDC over all of it.
        static byte[] Seipd(SymmetricAlgorithm cipher, byte[] key, byte[] packets)
        {
            int bs = PgpCrypto.BlockSize(cipher);
            byte[] prefix = PgpCrypto.Random(bs + 2);
            prefix[bs] = prefix[bs - 2];
            prefix[bs + 1] = prefix[bs - 1];
            byte[] mdcHeader = { 0xD3, 0x14 };
            byte[] hashed = Bytes.Concat(prefix, packets, mdcHeader);
            byte[] mdc = PgpCrypto.Sha1(hashed);
            byte[] plain = Bytes.Concat(hashed, mdc);
            byte[] enc = PgpCrypto.Cfb(cipher, key, plain, true);
            return Bytes.Concat(new byte[] { 1 }, enc);
        }

        static byte[] SessionKeyBlock(SymmetricAlgorithm cipher, byte[] key)
        {
            byte[] m = new byte[key.Length + 3];
            m[0] = (byte)cipher;
            Array.Copy(key, 0, m, 1, key.Length);
            int sum = 0;
            foreach (byte b in key) sum = (sum + b) & 0xFFFF;
            m[m.Length - 2] = (byte)(sum >> 8);
            m[m.Length - 1] = (byte)sum;
            return m;
        }

        static byte[] EncryptSessionKey(PgpPublicKey k, SymmetricAlgorithm cipher, byte[] sessionKey)
        {
            MemoryStream ms = new MemoryStream();
            ms.WriteByte(3);
            ms.Write(k.KeyId, 0, 8);
            ms.WriteByte((byte)k.Algorithm);
            byte[] m = SessionKeyBlock(cipher, sessionKey);
            if (k.IsRsa)
            {
                Mpi.Write(ms, PgpCrypto.RsaEncryptPkcs1(k.RsaN, k.RsaE, m));
            }
            else if (k.IsCurve25519)
            {
                byte[] scalar = PgpCrypto.Random(32);
                byte[] ephemeral = PgpCrypto.X25519Public(scalar);
                byte[] shared = PgpCrypto.X25519Agree(scalar, k.Raw25519);
                byte[] kek = EcdhKek(k, shared);
                // PKCS#5 padding to the 8-byte granularity of the key wrap.
                int pad = 8 - (m.Length % 8);
                byte[] padded = new byte[m.Length + pad];
                Array.Copy(m, padded, m.Length);
                for (int i = m.Length; i < padded.Length; i++) padded[i] = (byte)pad;
                byte[] wrapped = PgpCrypto.AesWrap(kek, padded);
                Mpi.Write(ms, Bytes.Concat(new byte[] { 0x40 }, ephemeral));
                ms.WriteByte((byte)wrapped.Length);
                ms.Write(wrapped, 0, wrapped.Length);
            }
            else throw new PgpException("Cannot encrypt to key algorithm " + k.Algorithm + ".");
            return ms.ToArray();
        }

        // The key derivation of RFC 6637 section 7, binding the shared secret to the curve,
        // the KDF parameters and the recipient's fingerprint.
        static byte[] EcdhKek(PgpPublicKey k, byte[] shared)
        {
            MemoryStream p = new MemoryStream();
            p.WriteByte((byte)k.CurveOid.Length);
            p.Write(k.CurveOid, 0, k.CurveOid.Length);
            p.WriteByte((byte)PublicKeyAlgorithm.Ecdh);
            p.WriteByte(3);
            p.WriteByte(1);
            p.WriteByte((byte)k.KdfHash);
            p.WriteByte((byte)k.KdfSym);
            p.Write(AnonymousSender, 0, AnonymousSender.Length);
            p.Write(k.Fingerprint, 0, k.Fingerprint.Length);
            byte[] digest = PgpCrypto.Digest(k.KdfHash, new byte[] { 0, 0, 0, 1 }, shared, p.ToArray());
            return Bytes.Slice(digest, 0, PgpCrypto.KeySize(k.KdfSym));
        }

        // For PgpDebug: the packets inside the encrypted container, decompressed.
        internal static List<PgpPacket> DebugInnerPackets(byte[] message, PgpSecretKeyRing own)
        {
            List<PgpPacket> packets = PacketReader.ReadAll(message);
            List<PgpPacket> esks = new List<PgpPacket>();
            PgpPacket encrypted = null;
            foreach (PgpPacket p in packets)
            {
                if (p.Tag == PacketTag.PublicKeyEncryptedSessionKey) esks.Add(p);
                else if (p.Tag == PacketTag.SymEncryptedIntegrityProtected) { encrypted = p; break; }
            }
            SymmetricAlgorithm cipher;
            byte[] key = FindSessionKey(esks, own, null, out cipher);
            List<PgpPacket> inner = OpenSeipd(encrypted.Body, cipher, key);
            for (int i = 0; i < inner.Count; i++)
                if (inner[i].Tag == PacketTag.CompressedData)
                {
                    List<PgpPacket> unpacked = PacketReader.ReadAll(Decompress(inner[i].Body));
                    inner.RemoveAt(i);
                    inner.InsertRange(i, unpacked);
                    i--;
                }
            return inner;
        }

        // ------------------------------------------------------------ decrypt
        public static DecryptResult Decrypt(byte[] message, PgpSecretKeyRing own, IList<PgpKeyRing> signerCandidates)
        {
            return DecryptCore(message, own, null, signerCandidates);
        }

        public static DecryptResult DecryptWithPassphrase(byte[] message, string passphrase)
        {
            return DecryptCore(message, null, passphrase, null);
        }

        static DecryptResult DecryptCore(byte[] message, PgpSecretKeyRing own, string passphrase, IList<PgpKeyRing> signerCandidates)
        {
            List<PgpPacket> packets = PacketReader.ReadAll(message);
            DecryptResult result = new DecryptResult();

            List<PgpPacket> esks = new List<PgpPacket>();
            PgpPacket encrypted = null;
            foreach (PgpPacket p in packets)
            {
                if (p.Tag == PacketTag.PublicKeyEncryptedSessionKey || p.Tag == PacketTag.SymmetricKeyEncryptedSessionKey) esks.Add(p);
                else if (p.Tag == PacketTag.SymEncryptedIntegrityProtected || p.Tag == PacketTag.SymmetricallyEncryptedData)
                {
                    encrypted = p;
                    break;
                }
            }

            List<PgpPacket> inner;
            if (encrypted == null)
            {
                inner = packets;                              // signed or plain, not encrypted
            }
            else
            {
                if (encrypted.Tag == PacketTag.SymmetricallyEncryptedData)
                    throw new PgpException("Message is encrypted without integrity protection.");

                SymmetricAlgorithm cipher;
                byte[] key = FindSessionKey(esks, own, passphrase, out cipher);
                if (key == null) throw new PgpException("Message is not encrypted to this key.");

                // SEIPD version 2 (AEAD, RFC 9580) uses the found key as HKDF input keying
                // material; version 1 uses it directly with CFB. Current Delta Chat sends the
                // SecureJoin v3 handshake as v2/OCB.
                inner = encrypted.Body.Length > 0 && encrypted.Body[0] == 2
                    ? OpenSeipdV2(encrypted.Body, key)
                    : OpenSeipd(encrypted.Body, cipher, key);
                result.WasEncrypted = true;
            }

            ReadInner(inner, result, signerCandidates, own);
            return result;
        }

        static byte[] FindSessionKey(List<PgpPacket> esks, PgpSecretKeyRing own, string passphrase, out SymmetricAlgorithm cipher)
        {
            cipher = SymmetricAlgorithm.Plain;
            PgpException last = null;
            foreach (PgpPacket p in esks)
            {
                try
                {
                    if (p.Tag == PacketTag.PublicKeyEncryptedSessionKey)
                    {
                        if (own == null) continue;
                        byte[] k = DecryptPkesk(p.Body, own, out cipher);
                        if (k != null) return k;
                    }
                    else if (passphrase != null)
                    {
                        byte[] k = DecryptSkesk(p.Body, passphrase, out cipher);
                        if (k != null) return k;
                    }
                }
                catch (PgpException e) { last = e; }
            }
            if (last != null && passphrase != null) throw last;
            return null;
        }

        static byte[] DecryptPkesk(byte[] body, PgpSecretKeyRing own, out SymmetricAlgorithm cipher)
        {
            cipher = SymmetricAlgorithm.Plain;
            int pos = 0;
            if (body[pos++] != 3) return null;
            byte[] keyId = Bytes.Slice(body, pos, 8);
            pos += 8;
            PublicKeyAlgorithm alg = (PublicKeyAlgorithm)body[pos++];

            List<PgpSecretKey> candidates = new List<PgpSecretKey>();
            bool wildcard = true;
            foreach (byte b in keyId) if (b != 0) wildcard = false;
            if (wildcard) candidates.AddRange(own.AllSecretKeys());
            else
            {
                PgpSecretKey k = own.FindSecret(keyId);
                if (k == null) return null;
                candidates.Add(k);
            }

            foreach (PgpSecretKey k in candidates)
            {
                if (k.Locked || !k.IsSupported) continue;
                byte[] m = null;
                int p = pos;
                try
                {
                    if ((alg == PublicKeyAlgorithm.RsaGeneral || alg == PublicKeyAlgorithm.RsaEncrypt) && k.IsRsa)
                    {
                        byte[] c = Mpi.Read(body, ref p);
                        m = PgpCrypto.RsaDecryptPkcs1(k.RsaPrivate, c);
                    }
                    else if (alg == PublicKeyAlgorithm.Ecdh && k.IsCurve25519)
                    {
                        byte[] eph = Mpi.Read(body, ref p);
                        if (eph.Length != 33 || eph[0] != 0x40) throw new PgpException("Malformed ECDH ephemeral key.");
                        int wl = body[p++];
                        byte[] wrapped = Bytes.Slice(body, p, wl);
                        byte[] shared = PgpCrypto.X25519Agree(k.Secret25519, Bytes.Slice(eph, 1, 32));
                        byte[] padded = PgpCrypto.AesUnwrap(EcdhKek(k, shared), wrapped);
                        int pad = padded[padded.Length - 1];
                        if (pad < 1 || pad > padded.Length - 3) throw new PgpException("Malformed ECDH padding.");
                        m = Bytes.Slice(padded, 0, padded.Length - pad);
                    }
                    else continue;
                }
                catch (PgpException) { if (wildcard) continue; throw; }

                if (m == null || m.Length < 3) continue;
                int sum = 0;
                for (int i = 1; i < m.Length - 2; i++) sum = (sum + m[i]) & 0xFFFF;
                if (sum != ((m[m.Length - 2] << 8) | m[m.Length - 1])) throw new PgpException("Session key checksum mismatch.");
                cipher = (SymmetricAlgorithm)m[0];
                if (PgpCrypto.KeySize(cipher) != m.Length - 3) throw new PgpException("Session key length mismatch.");
                return Bytes.Slice(m, 1, m.Length - 3);
            }
            return null;
        }

        static byte[] DecryptSkesk(byte[] body, string passphrase, out SymmetricAlgorithm cipher)
        {
            int pos = 0;
            int version = body[pos++];
            if (version == 6) return DecryptSkeskV6(body, pos, passphrase, out cipher);
            if (version != 4) throw new PgpException("Unsupported symmetric session key packet version " + version + ".");
            cipher = (SymmetricAlgorithm)body[pos++];
            PgpCrypto.S2K s2k = PgpCrypto.S2K.Read(body, ref pos);
            byte[] derived = s2k.DeriveKey(Encoding.UTF8.GetBytes(passphrase), PgpCrypto.KeySize(cipher));
            if (pos >= body.Length) return derived;              // the derived key is the session key
            byte[] plain = PgpCrypto.Cfb(cipher, derived, Bytes.Slice(body, pos, body.Length - pos), false);
            SymmetricAlgorithm inner = (SymmetricAlgorithm)plain[0];
            if (PgpCrypto.KeySize(inner) != plain.Length - 1) throw new PgpException("Wrong passphrase.");
            cipher = inner;
            return Bytes.Slice(plain, 1, plain.Length - 1);
        }

        static List<PgpPacket> OpenSeipd(byte[] body, SymmetricAlgorithm cipher, byte[] key)
        {
            if (body.Length < 1 || body[0] != 1) throw new PgpException("Unsupported encrypted data packet version.");
            byte[] plain = PgpCrypto.Cfb(cipher, key, Bytes.Slice(body, 1, body.Length - 1), false);
            int bs = PgpCrypto.BlockSize(cipher);
            if (plain.Length < bs + 2 + 22) throw new PgpException("Encrypted data too short.");
            if (plain[bs] != plain[bs - 2] || plain[bs + 1] != plain[bs - 1]) throw new PgpException("Decryption failed (wrong key).");

            int mdcAt = plain.Length - 22;
            if (plain[mdcAt] != 0xD3 || plain[mdcAt + 1] != 0x14) throw new PgpException("Missing modification detection code.");
            byte[] expected = PgpCrypto.Sha1(Bytes.Slice(plain, 0, mdcAt + 2));
            if (!Bytes.Equal(expected, Bytes.Slice(plain, mdcAt + 2, 20))) throw new PgpException("Message integrity check failed.");

            return PacketReader.ReadAll(plain, bs + 2, mdcAt - bs - 2);
        }

        // Version-6 symmetric-key encrypted session key (RFC 9580 section 5.3), used with a
        // version-2 SEIPD. The session key is AEAD-wrapped under a key that HKDF derives from
        // the S2K output of the passphrase. Delta Chat's SecureJoin v3 sends this.
        static byte[] DecryptSkeskV6(byte[] body, int pos, string passphrase, out SymmetricAlgorithm cipher)
        {
            pos++;                                               // scalar octet count of the next fields
            cipher = (SymmetricAlgorithm)body[pos++];
            int aead = body[pos++];
            int s2kLen = body[pos++];
            int s2kStart = pos;
            PgpCrypto.S2K s2k = PgpCrypto.S2K.Read(body, ref pos);
            pos = s2kStart + s2kLen;                             // the S2K field length is authoritative
            int ivLen = PgpCrypto.AeadNonceSize(aead);
            byte[] iv = Bytes.Slice(body, pos, ivLen); pos += ivLen;
            byte[] esk = Bytes.Slice(body, pos, body.Length - pos);

            int keySize = PgpCrypto.KeySize(cipher);
            byte[] s2kKey = s2k.DeriveKey(Encoding.UTF8.GetBytes(passphrase), keySize);
            byte[] info = { 0xC3, 0x06, (byte)cipher, (byte)aead };
            byte[] kek = Bytes.Slice(PgpCrypto.Hkdf(null, s2kKey, info, keySize), 0, keySize);
            return PgpCrypto.OcbDecrypt(kek, iv, info, esk);
        }

        // Version-2 SEIPD (RFC 9580 section 5.13.2): AEAD in equal-size chunks, each with its
        // own tag, then a final tag over the total length. The session key is HKDF input, not
        // the AEAD key. Delta Chat sends SecureJoin v3 handshake messages this way (AES-OCB).
        static List<PgpPacket> OpenSeipdV2(byte[] body, byte[] sessionKey)
        {
            int pos = 1;                                         // version 2, already checked
            SymmetricAlgorithm cipher = (SymmetricAlgorithm)body[pos++];
            int aead = body[pos++];
            int chunkSizeByte = body[pos++];
            byte[] salt = Bytes.Slice(body, pos, 32); pos += 32;
            byte[] enc = Bytes.Slice(body, pos, body.Length - pos);

            int keySize = PgpCrypto.KeySize(cipher);
            int nonceLen = PgpCrypto.AeadNonceSize(aead);
            byte[] info = { 0xD2, 0x02, (byte)cipher, (byte)aead, (byte)chunkSizeByte };
            byte[] okm = PgpCrypto.Hkdf(salt, sessionKey, info, keySize + nonceLen - 8);
            byte[] messageKey = Bytes.Slice(okm, 0, keySize);
            byte[] ivPrefix = Bytes.Slice(okm, keySize, nonceLen - 8);

            long chunkSize = 1L << (6 + chunkSizeByte);
            const int tag = 16;
            if (enc.Length < tag) throw new PgpException("SEIPD v2 data too short.");
            int dataEnd = enc.Length - tag;                      // the trailing final tag
            MemoryStream plain = new MemoryStream();
            long chunkIndex = 0;
            int p = 0;
            while (p < dataEnd)
            {
                int encChunk = (int)Math.Min(chunkSize + tag, dataEnd - p);
                byte[] pt = PgpCrypto.OcbDecrypt(messageKey, ChunkNonce(ivPrefix, chunkIndex), info, Bytes.Slice(enc, p, encChunk));
                plain.Write(pt, 0, pt.Length);
                p += encChunk;
                chunkIndex++;
            }
            byte[] finalInfo = Bytes.Concat(info, BeUInt64(plain.Length));
            PgpCrypto.OcbDecrypt(messageKey, ChunkNonce(ivPrefix, chunkIndex), finalInfo, Bytes.Slice(enc, dataEnd, tag));
            return PacketReader.ReadAll(plain.ToArray());
        }

        static byte[] ChunkNonce(byte[] ivPrefix, long index)
        {
            byte[] nonce = new byte[ivPrefix.Length + 8];
            Array.Copy(ivPrefix, nonce, ivPrefix.Length);
            byte[] be = BeUInt64(index);
            Array.Copy(be, 0, nonce, ivPrefix.Length, 8);
            return nonce;
        }

        static byte[] BeUInt64(long v)
        {
            byte[] b = new byte[8];
            for (int i = 7; i >= 0; i--) { b[i] = (byte)(v & 0xFF); v >>= 8; }
            return b;
        }

        static void ReadInner(List<PgpPacket> packets, DecryptResult result, IList<PgpKeyRing> candidates, PgpSecretKeyRing own)
        {
            List<PgpSignature> signatures = new List<PgpSignature>();
            byte[] literal = null;
            for (int i = 0; i < packets.Count; i++)
            {
                PgpPacket p = packets[i];
                switch (p.Tag)
                {
                    case PacketTag.CompressedData:
                        {
                            List<PgpPacket> unpacked = PacketReader.ReadAll(Decompress(p.Body));
                            // Splice the decompressed packets in place of the container.
                            packets.RemoveAt(i);
                            packets.InsertRange(i, unpacked);
                            i--;
                            break;
                        }
                    case PacketTag.LiteralData:
                        {
                            int pos = 0;
                            char format = (char)p.Body[pos++];
                            int nl = p.Body[pos++];
                            result.LiteralName = Encoding.UTF8.GetString(p.Body, pos, nl);
                            pos += nl;
                            result.LiteralTime = PacketWriter.FromUnix(PacketReader.ReadUInt32(p.Body, pos));
                            pos += 4;
                            literal = Bytes.Slice(p.Body, pos, p.Body.Length - pos);
                            break;
                        }
                    case PacketTag.Signature:
                        try { signatures.Add(PgpSignature.Parse(p.Body)); }
                        catch (PgpException) { }
                        catch (IndexOutOfRangeException) { }
                        break;
                    default:
                        break;
                }
            }
            if (literal == null) throw new PgpException("No literal data in message.");
            result.Plaintext = literal;

            foreach (PgpSignature sig in signatures)
            {
                if (sig.Type != SignatureType.Binary && sig.Type != SignatureType.Text) continue;
                result.WasSigned = true;
                result.Signatures.Add(sig);
                byte[] issuer = sig.IssuerKeyId;
                if (issuer != null) result.SignerKeyIds.Add(issuer);
                if (result.SignatureValid) continue;

                byte[] material = sig.Type == SignatureType.Text ? PgpSignature.CanonicalText(literal) : literal;
                if (candidates != null)
                {
                    foreach (PgpKeyRing ring in candidates)
                    {
                        if (ring == null) continue;
                        PgpPublicKey key = issuer != null ? ring.FindByKeyId(issuer) : ring.Primary;
                        if (key == null || !key.CanSign) continue;
                        if (sig.Verify(key, material))
                        {
                            result.SignatureValid = true;
                            result.Signer = ring;
                            break;
                        }
                    }
                }
                if (!result.SignatureValid && own != null && own.Public != null)
                {
                    PgpPublicKey key = issuer != null ? own.Public.FindByKeyId(issuer) : own.Public.Primary;
                    if (key != null && sig.Verify(key, material))
                    {
                        result.SignatureValid = true;
                        result.Signer = own.Public;
                    }
                }
            }
        }

        static byte[] Decompress(byte[] body)
        {
            CompressionAlgorithm alg = (CompressionAlgorithm)body[0];
            int skip = 1;
            switch (alg)
            {
                case CompressionAlgorithm.Uncompressed:
                    return Bytes.Slice(body, 1, body.Length - 1);
                case CompressionAlgorithm.Zip:
                    break;
                case CompressionAlgorithm.Zlib:
                    skip = 3;                                    // the two-byte zlib header
                    break;
                default:
                    throw new PgpException("Unsupported compression algorithm " + alg + ".");
            }
            using (MemoryStream input = new MemoryStream(body, skip, body.Length - skip))
            using (DeflateStream z = new DeflateStream(input, CompressionMode.Decompress))
            using (MemoryStream outp = new MemoryStream())
            {
                byte[] buf = new byte[16384];
                int n;
                try
                {
                    while ((n = z.Read(buf, 0, buf.Length)) > 0) outp.Write(buf, 0, n);
                }
                catch (InvalidDataException e) { throw new PgpException("Corrupt compressed data.", e); }
                return outp.ToArray();
            }
        }
    }
}
