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

// The primitives underneath the packet layer, each a thin call into BouncyCastle 1.8.5:
// digests, AES in the CFB mode OpenPGP uses, RFC 3394 key wrap for ECDH, RSA with PKCS#1
// v1.5 padding, X25519 agreement, Ed25519 signatures, and the string-to-key functions of
// RFC 4880 section 3.7 for passphrase-protected setup messages.
//
// CFB is done by hand on the AES block function rather than through BouncyCastle's mode
// classes, because a SEIPD body is rarely a whole number of blocks and the exact
// behaviour of BufferedBlockCipher on a partial trailing block differs between releases.
// Ten lines of XOR are easier to be sure of.
using System;
using System.IO;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Encodings;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Math;

namespace DeltaChat.Core.Pgp
{
    public static class PgpCrypto
    {
        // ------------------------------------------------------------- random
        static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();

        public static byte[] Random(int count)
        {
            byte[] b = new byte[count];
            lock (Rng) Rng.GetBytes(b);
            return b;
        }

        // ------------------------------------------------------------ digests
        public static IDigest CreateDigest(HashAlgorithm h)
        {
            switch (h)
            {
                case HashAlgorithm.Md5: return new MD5Digest();
                case HashAlgorithm.Sha1: return new Sha1Digest();
                case HashAlgorithm.RipeMd160: return new RipeMD160Digest();
                case HashAlgorithm.Sha256: return new Sha256Digest();
                case HashAlgorithm.Sha384: return new Sha384Digest();
                case HashAlgorithm.Sha512: return new Sha512Digest();
                case HashAlgorithm.Sha224: return new Sha224Digest();
            }
            throw new PgpException("Unsupported hash algorithm " + (int)h + ".");
        }

        public static byte[] Digest(HashAlgorithm h, params byte[][] parts)
        {
            IDigest d = CreateDigest(h);
            foreach (byte[] p in parts) d.BlockUpdate(p, 0, p.Length);
            byte[] r = new byte[d.GetDigestSize()];
            d.DoFinal(r, 0);
            return r;
        }

        public static byte[] Sha1(params byte[][] parts) { return Digest(HashAlgorithm.Sha1, parts); }
        public static byte[] Sha256(params byte[][] parts) { return Digest(HashAlgorithm.Sha256, parts); }

        // The DER DigestInfo prefixes for EMSA-PKCS1-v1_5, RFC 8017 section 9.2 note 1.
        public static byte[] DigestInfoPrefix(HashAlgorithm h)
        {
            switch (h)
            {
                case HashAlgorithm.Md5: return new byte[] { 0x30, 0x20, 0x30, 0x0c, 0x06, 0x08, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x02, 0x05, 0x05, 0x00, 0x04, 0x10 };
                case HashAlgorithm.Sha1: return new byte[] { 0x30, 0x21, 0x30, 0x09, 0x06, 0x05, 0x2b, 0x0e, 0x03, 0x02, 0x1a, 0x05, 0x00, 0x04, 0x14 };
                case HashAlgorithm.RipeMd160: return new byte[] { 0x30, 0x21, 0x30, 0x09, 0x06, 0x05, 0x2b, 0x24, 0x03, 0x02, 0x01, 0x05, 0x00, 0x04, 0x14 };
                case HashAlgorithm.Sha224: return new byte[] { 0x30, 0x2d, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x04, 0x05, 0x00, 0x04, 0x1c };
                case HashAlgorithm.Sha256: return new byte[] { 0x30, 0x31, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20 };
                case HashAlgorithm.Sha384: return new byte[] { 0x30, 0x41, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x02, 0x05, 0x00, 0x04, 0x30 };
                case HashAlgorithm.Sha512: return new byte[] { 0x30, 0x51, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x03, 0x05, 0x00, 0x04, 0x40 };
            }
            throw new PgpException("Unsupported hash algorithm " + (int)h + ".");
        }

        // ------------------------------------------------------- symmetric
        public static int KeySize(SymmetricAlgorithm a)
        {
            switch (a)
            {
                case SymmetricAlgorithm.Aes128: return 16;
                case SymmetricAlgorithm.Aes192: return 24;
                case SymmetricAlgorithm.Aes256: return 32;
                case SymmetricAlgorithm.TripleDes: return 24;
                case SymmetricAlgorithm.Cast5: return 16;
                case SymmetricAlgorithm.Blowfish: return 16;
                case SymmetricAlgorithm.Twofish: return 32;
                case SymmetricAlgorithm.Idea: return 16;
            }
            throw new PgpException("Unsupported symmetric algorithm " + (int)a + ".");
        }

        public static int BlockSize(SymmetricAlgorithm a)
        {
            switch (a)
            {
                case SymmetricAlgorithm.Aes128:
                case SymmetricAlgorithm.Aes192:
                case SymmetricAlgorithm.Aes256:
                case SymmetricAlgorithm.Twofish:
                    return 16;
                case SymmetricAlgorithm.TripleDes:
                case SymmetricAlgorithm.Cast5:
                case SymmetricAlgorithm.Blowfish:
                case SymmetricAlgorithm.Idea:
                    return 8;
            }
            throw new PgpException("Unsupported symmetric algorithm " + (int)a + ".");
        }

        static IBlockCipher CreateEngine(SymmetricAlgorithm a, byte[] key)
        {
            IBlockCipher e;
            switch (a)
            {
                case SymmetricAlgorithm.Aes128:
                case SymmetricAlgorithm.Aes192:
                case SymmetricAlgorithm.Aes256:
                    e = new AesEngine(); break;
                case SymmetricAlgorithm.Twofish: e = new TwofishEngine(); break;
                case SymmetricAlgorithm.TripleDes: e = new DesEdeEngine(); break;
                case SymmetricAlgorithm.Cast5: e = new Cast5Engine(); break;
                case SymmetricAlgorithm.Blowfish: e = new BlowfishEngine(); break;
                case SymmetricAlgorithm.Idea: e = new IdeaEngine(); break;
                default: throw new PgpException("Unsupported symmetric algorithm " + (int)a + ".");
            }
            e.Init(true, new KeyParameter(key));      // CFB only ever encrypts the block function
            return e;
        }

        // Plain CFB with a zero IV: the mode used by SEIPD (tag 18) packets and by the
        // session key field of a symmetric-key ESK packet. There is no "resync" here; that
        // quirk belongs to the obsolete tag 9 packet, which is not supported.
        public static byte[] Cfb(SymmetricAlgorithm a, byte[] key, byte[] data, bool encrypt)
        {
            return Cfb(a, key, new byte[BlockSize(a)], data, encrypt);
        }

        public static byte[] Cfb(SymmetricAlgorithm a, byte[] key, byte[] iv, byte[] data, bool encrypt)
        {
            IBlockCipher engine = CreateEngine(a, key);
            int bs = BlockSize(a);
            byte[] feedback = (byte[])iv.Clone();
            byte[] keystream = new byte[bs];
            byte[] outp = new byte[data.Length];
            for (int off = 0; off < data.Length; off += bs)
            {
                engine.ProcessBlock(feedback, 0, keystream, 0);
                int n = Math.Min(bs, data.Length - off);
                for (int i = 0; i < n; i++)
                {
                    outp[off + i] = (byte)(data[off + i] ^ keystream[i]);
                    feedback[i] = encrypt ? outp[off + i] : data[off + i];
                }
            }
            return outp;
        }

        // RFC 3394 key wrap, used by ECDH to protect the session key (RFC 6637 section 8).
        public static byte[] AesWrap(byte[] kek, byte[] data)
        {
            Rfc3394WrapEngine w = new Rfc3394WrapEngine(new AesEngine());
            w.Init(true, new KeyParameter(kek));
            return w.Wrap(data, 0, data.Length);
        }

        public static byte[] AesUnwrap(byte[] kek, byte[] data)
        {
            Rfc3394WrapEngine w = new Rfc3394WrapEngine(new AesEngine());
            w.Init(false, new KeyParameter(kek));
            try { return w.Unwrap(data, 0, data.Length); }
            catch (InvalidCipherTextException e) { throw new PgpException("Key unwrap failed.", e); }
        }

        // ------------------------------------------------------- AEAD (RFC 9580)
        // HKDF-SHA256 (RFC 5869). OpenPGP's v6 SKESK and v2 SEIPD packets derive their
        // AEAD keys and nonces this way. A null salt means the all-zero salt of RFC 5869.
        public static byte[] Hkdf(byte[] salt, byte[] ikm, byte[] info, int length)
        {
            HkdfBytesGenerator gen = new HkdfBytesGenerator(new Sha256Digest());
            gen.Init(new HkdfParameters(ikm, salt, info));
            byte[] okm = new byte[length];
            gen.GenerateBytes(okm, 0, length);
            return okm;
        }

        // Nonce length in octets for an OpenPGP AEAD algorithm id (1 EAX, 2 OCB, 3 GCM).
        public static int AeadNonceSize(int aead)
        {
            switch (aead) { case 1: return 16; case 2: return 15; case 3: return 12; default: throw new PgpException("Unsupported AEAD algorithm " + aead + "."); }
        }

        // AES-OCB (RFC 7253) decryption, the mode current Delta Chat uses for its v2 SEIPD /
        // v6 SKESK SecureJoin messages. ciphertext carries the 16-byte tag at its end; the
        // tag is checked and a PgpException thrown if it does not verify.
        public static byte[] OcbDecrypt(byte[] key, byte[] nonce, byte[] aad, byte[] ciphertext)
        {
            OcbBlockCipher ocb = new OcbBlockCipher(new AesEngine(), new AesEngine());
            ocb.Init(false, new AeadParameters(new KeyParameter(key), 128, nonce, aad));
            byte[] outp = new byte[ocb.GetOutputSize(ciphertext.Length)];
            try
            {
                int len = ocb.ProcessBytes(ciphertext, 0, ciphertext.Length, outp, 0);
                len += ocb.DoFinal(outp, len);
                if (len == outp.Length) return outp;
                byte[] trimmed = new byte[len];
                Array.Copy(outp, trimmed, len);
                return trimmed;
            }
            catch (InvalidCipherTextException e) { throw new PgpException("AEAD authentication failed.", e); }
        }

        // AES-OCB encryption; returns ciphertext with the 16-byte tag appended.
        public static byte[] OcbEncrypt(byte[] key, byte[] nonce, byte[] aad, byte[] plaintext)
        {
            OcbBlockCipher ocb = new OcbBlockCipher(new AesEngine(), new AesEngine());
            ocb.Init(true, new AeadParameters(new KeyParameter(key), 128, nonce, aad));
            byte[] outp = new byte[ocb.GetOutputSize(plaintext.Length)];
            int len = ocb.ProcessBytes(plaintext, 0, plaintext.Length, outp, 0);
            ocb.DoFinal(outp, len);
            return outp;
        }

        // ------------------------------------------------------------- RSA
        public static byte[] RsaEncryptPkcs1(BigInteger n, BigInteger e, byte[] data)
        {
            Pkcs1Encoding c = new Pkcs1Encoding(new RsaBlindedEngine());
            c.Init(true, new ParametersWithRandom(new RsaKeyParameters(false, n, e), new Org.BouncyCastle.Security.SecureRandom()));
            return c.ProcessBlock(data, 0, data.Length);
        }

        public static byte[] RsaDecryptPkcs1(RsaPrivateCrtKeyParameters key, byte[] data)
        {
            Pkcs1Encoding c = new Pkcs1Encoding(new RsaBlindedEngine());
            c.Init(false, key);
            try { return c.ProcessBlock(data, 0, data.Length); }
            catch (InvalidCipherTextException ex) { throw new PgpException("RSA decryption failed.", ex); }
        }

        // EMSA-PKCS1-v1_5 over an already computed digest.
        public static byte[] RsaSignPkcs1(RsaPrivateCrtKeyParameters key, HashAlgorithm h, byte[] digest)
        {
            byte[] t = Bytes.Concat(DigestInfoPrefix(h), digest);
            Pkcs1Encoding c = new Pkcs1Encoding(new RsaBlindedEngine());
            c.Init(true, key);                       // a private key here means block type 1
            return c.ProcessBlock(t, 0, t.Length);
        }

        public static bool RsaVerifyPkcs1(BigInteger n, BigInteger e, HashAlgorithm h, byte[] digest, byte[] signature)
        {
            try
            {
                Pkcs1Encoding c = new Pkcs1Encoding(new RsaBlindedEngine());
                c.Init(false, new RsaKeyParameters(false, n, e));
                byte[] t = c.ProcessBlock(signature, 0, signature.Length);
                return Bytes.Equal(t, Bytes.Concat(DigestInfoPrefix(h), digest));
            }
            catch (Exception) { return false; }
        }

        // ----------------------------------------------------------- 25519
        public static byte[] X25519Public(byte[] scalarLittleEndian)
        {
            return new X25519PrivateKeyParameters(scalarLittleEndian, 0).GeneratePublicKey().GetEncoded();
        }

        public static byte[] X25519Agree(byte[] scalarLittleEndian, byte[] peerPublic)
        {
            X25519Agreement a = new X25519Agreement();
            a.Init(new X25519PrivateKeyParameters(scalarLittleEndian, 0));
            byte[] shared = new byte[a.AgreementSize];
            a.CalculateAgreement(new X25519PublicKeyParameters(peerPublic, 0), shared, 0);
            return shared;
        }

        public static byte[] Ed25519Public(byte[] seed)
        {
            return new Ed25519PrivateKeyParameters(seed, 0).GeneratePublicKey().GetEncoded();
        }

        public static byte[] Ed25519Sign(byte[] seed, byte[] message)
        {
            Ed25519Signer s = new Ed25519Signer();
            s.Init(true, new Ed25519PrivateKeyParameters(seed, 0));
            s.BlockUpdate(message, 0, message.Length);
            return s.GenerateSignature();
        }

        public static bool Ed25519Verify(byte[] publicKey, byte[] message, byte[] signature)
        {
            try
            {
                if (signature.Length != 64) return false;
                Ed25519Signer s = new Ed25519Signer();
                s.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
                s.BlockUpdate(message, 0, message.Length);
                return s.VerifySignature(signature);
            }
            catch (Exception) { return false; }
        }

        // ------------------------------------------------------------- S2K
        // String-to-key, RFC 4880 section 3.7.1. Reads the specifier from a packet body and
        // derives a key of the given size; longer keys are built from successive digest
        // contexts each preloaded with one more zero byte than the last.
        public sealed class S2K
        {
            public int Type;                  // 0 simple, 1 salted, 3 iterated and salted
            public HashAlgorithm Hash;
            public byte[] Salt;
            public int Count;                 // decoded iteration count in bytes

            public static S2K Read(byte[] d, ref int pos)
            {
                S2K s = new S2K();
                s.Type = d[pos++];
                s.Hash = (HashAlgorithm)d[pos++];
                if (s.Type == 1 || s.Type == 3)
                {
                    s.Salt = Bytes.Slice(d, pos, 8);
                    pos += 8;
                }
                if (s.Type == 3)
                {
                    int c = d[pos++];
                    s.Count = (16 + (c & 15)) << ((c >> 4) + 6);
                }
                else if (s.Type != 0 && s.Type != 1)
                    throw new PgpException("Unsupported S2K type " + s.Type + ".");
                return s;
            }

            public void Write(Stream s)
            {
                s.WriteByte((byte)Type);
                s.WriteByte((byte)Hash);
                if (Type == 1 || Type == 3) s.Write(Salt, 0, 8);
                if (Type == 3) s.WriteByte((byte)EncodeCount(Count));
            }

            public static int EncodeCount(int count)
            {
                // The nearest encodable value at or above the request.
                for (int c = 0; c < 256; c++)
                    if (((16 + (c & 15)) << ((c >> 4) + 6)) >= count) return c;
                return 255;
            }

            public static S2K Salted(HashAlgorithm h)
            {
                S2K s = new S2K();
                s.Type = 1;
                s.Hash = h;
                s.Salt = Random(8);
                return s;
            }

            public static S2K IteratedSalted(HashAlgorithm h, int count)
            {
                S2K s = new S2K();
                s.Type = 3;
                s.Hash = h;
                s.Salt = Random(8);
                s.Count = (16 + (EncodeCount(count) & 15)) << ((EncodeCount(count) >> 4) + 6);
                return s;
            }

            public byte[] DeriveKey(byte[] passphrase, int keySize)
            {
                MemoryStream key = new MemoryStream();
                for (int pass = 0; key.Length < keySize; pass++)
                {
                    IDigest d = CreateDigest(Hash);
                    for (int i = 0; i < pass; i++) d.Update(0);

                    byte[] block = Type == 0 ? passphrase : Bytes.Concat(Salt, passphrase);
                    if (Type == 3)
                    {
                        long remaining = Math.Max(Count, block.Length);
                        while (remaining > 0)
                        {
                            int n = (int)Math.Min(block.Length, remaining);
                            d.BlockUpdate(block, 0, n);
                            remaining -= n;
                        }
                    }
                    else d.BlockUpdate(block, 0, block.Length);

                    byte[] outp = new byte[d.GetDigestSize()];
                    d.DoFinal(outp, 0);
                    key.Write(outp, 0, outp.Length);
                }
                byte[] r = key.ToArray();
                if (r.Length == keySize) return r;
                return Bytes.Slice(r, 0, keySize);
            }
        }
    }
}
