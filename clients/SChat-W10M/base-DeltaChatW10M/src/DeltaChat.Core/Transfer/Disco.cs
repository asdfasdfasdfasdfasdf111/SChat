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

// iroh's "disco" datagrams (iroh/src/disco.rs, a Tailscale descendant): before a node
// accepts QUIC packets from an address it wants a ping from there, sealed with a
// crypto_box between the two node keys (RustCrypto's crypto_box::ChaChaBox, i.e. the
// NaCl secretbox construction over ChaCha20): X25519 of the keys turned from Ed25519
// into Montgomery form, HChaCha20 of that to make the box key, per message HChaCha20
// again with the first 16 nonce bytes, then the original 64-bit-nonce ChaCha20 whose
// first 32 keystream bytes key a Poly1305 over the ciphertext. The tag comes first, and
// iroh appends the 24-byte nonce. None of this exists in this BouncyCastle, so it is
// written out here; the primitives are small.
//
//   datagram = "TS💬" | sender node key (32) | tag (16) | ciphertext | nonce (24)
//   ping     = 0x01 0x00 | tx id (12) | node key (32)
//   pong     = 0x02 0x00 | tx id (12) | 0x00 | ip (16, v4-mapped) | port (2, LE)
using System;
using System.Text;
using DeltaChat.Core.Pgp;
using DeltaChat.Core.Tls;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Math;

namespace DeltaChat.Core.Transfer
{
    public static class Disco
    {
        public static readonly byte[] Magic = { 0x54, 0x53, 0xf0, 0x9f, 0x92, 0xac };
        public const byte Ping = 1, Pong = 2, CallMeMaybe = 3;

        // ------------------------------------------------------------- messages
        public static byte[] PingMessage(byte[] txId, byte[] nodeKey)
        {
            return TlsCrypto.Concat(new byte[] { Ping, 0 }, txId, nodeKey);
        }

        public static byte[] PongMessage(byte[] txId, byte[] observedIp, int observedPort)
        {
            byte[] ip16 = new byte[16];
            if (observedIp.Length == 4) { ip16[10] = 0xff; ip16[11] = 0xff; Buffer.BlockCopy(observedIp, 0, ip16, 12, 4); }
            else Buffer.BlockCopy(observedIp, 0, ip16, 0, 16);
            return TlsCrypto.Concat(new byte[] { Pong, 0 }, txId, new byte[] { 0 }, ip16, new[] { (byte)observedPort, (byte)(observedPort >> 8) });
        }

        public static bool LooksLikeDisco(byte[] d, int count)
        {
            if (count < Magic.Length + 32) return false;
            for (int i = 0; i < Magic.Length; i++) if (d[i] != Magic[i]) return false;
            return true;
        }

        // Seals payload from us to them; the complete datagram.
        public static byte[] Seal(byte[] ourEdSeed, byte[] ourEdPublic, byte[] theirEdPublic, byte[] payload)
        {
            byte[] key = BoxKey(ourEdSeed, theirEdPublic);
            byte[] nonce = TlsCrypto.Random(24);
            byte[] sealed_ = Secretbox(true, key, nonce, payload);
            return TlsCrypto.Concat(Magic, ourEdPublic, sealed_, nonce);
        }

        // Opens a datagram addressed to us. Null when it is not for us or was tampered with.
        public static byte[] Open(byte[] d, int count, byte[] ourEdSeed, out byte[] senderPublic)
        {
            senderPublic = null;
            if (!LooksLikeDisco(d, count) || count < Magic.Length + 32 + 16 + 24) return null;
            senderPublic = TlsCrypto.Slice(d, Magic.Length, 32);
            int bodyStart = Magic.Length + 32;
            byte[] nonce = TlsCrypto.Slice(d, count - 24, 24);
            byte[] sealed_ = TlsCrypto.Slice(d, bodyStart, count - 24 - bodyStart);
            try { return Secretbox(false, BoxKey(ourEdSeed, senderPublic), nonce, sealed_); }
            catch (Exception) { return null; }
        }

        // ------------------------------------------------------ key conversion
        // crypto_box key: HChaCha20(X25519(our scalar, their point), 0).
        static byte[] BoxKey(byte[] ourEdSeed, byte[] theirEdPublic)
        {
            byte[] shared = PgpCrypto.X25519Agree(Ed25519ToX25519Secret(ourEdSeed), Ed25519ToX25519Public(theirEdPublic));
            return HChaCha20(shared, new byte[16]);
        }

        // The Ed25519 signing scalar doubles as the X25519 secret: SHA-512 of the seed,
        // lower half, clamped (ed25519_dalek's to_scalar()).
        public static byte[] Ed25519ToX25519Secret(byte[] seed)
        {
            Sha512Digest d = new Sha512Digest();
            d.BlockUpdate(seed, 0, seed.Length);
            byte[] h = new byte[64];
            d.DoFinal(h, 0);
            byte[] s = TlsCrypto.Slice(h, 0, 32);
            s[0] &= 248; s[31] &= 127; s[31] |= 64;
            return s;
        }

        static readonly BigInteger P25519 = BigInteger.One.ShiftLeft(255).Subtract(BigInteger.ValueOf(19));

        // Birational map from the Edwards y to the Montgomery u: u = (1 + y) / (1 - y).
        public static byte[] Ed25519ToX25519Public(byte[] edPublic)
        {
            byte[] yBytes = (byte[])edPublic.Clone();
            yBytes[31] &= 0x7f;
            Array.Reverse(yBytes);
            BigInteger y = new BigInteger(1, yBytes);
            BigInteger u = BigInteger.One.Add(y).Multiply(BigInteger.One.Subtract(y).Mod(P25519).ModInverse(P25519)).Mod(P25519);
            byte[] ub = u.ToByteArrayUnsigned();
            byte[] r = new byte[32];
            for (int i = 0; i < ub.Length; i++) r[i] = ub[ub.Length - 1 - i];
            return r;
        }

        // ------------------------------------------------------------- helpers
        static uint Rotl(uint v, int c) { return (v << c) | (v >> (32 - c)); }
        static uint Le(byte[] b, int o) { return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24)); }
        static void PutLe(byte[] b, int o, uint v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
        static readonly byte[] Sigma = Encoding.ASCII.GetBytes("expand 32-byte k");

        // ------------------------------------------------------------- ChaCha20
        static void QuarterRound(uint[] x, int a, int b, int c, int d)
        {
            x[a] += x[b]; x[d] = Rotl(x[d] ^ x[a], 16);
            x[c] += x[d]; x[b] = Rotl(x[b] ^ x[c], 12);
            x[a] += x[b]; x[d] = Rotl(x[d] ^ x[a], 8);
            x[c] += x[d]; x[b] = Rotl(x[b] ^ x[c], 7);
        }

        static void ChaChaRounds(uint[] x)
        {
            for (int i = 0; i < 10; i++)
            {
                QuarterRound(x, 0, 4, 8, 12); QuarterRound(x, 1, 5, 9, 13); QuarterRound(x, 2, 6, 10, 14); QuarterRound(x, 3, 7, 11, 15);
                QuarterRound(x, 0, 5, 10, 15); QuarterRound(x, 1, 6, 11, 12); QuarterRound(x, 2, 7, 8, 13); QuarterRound(x, 3, 4, 9, 14);
            }
        }

        // HChaCha20: like HSalsa20, the core without the final addition; words 0-3, 12-15.
        public static byte[] HChaCha20(byte[] key, byte[] input16)
        {
            uint[] x = new uint[16];
            x[0] = Le(Sigma, 0); x[1] = Le(Sigma, 4); x[2] = Le(Sigma, 8); x[3] = Le(Sigma, 12);
            for (int i = 0; i < 8; i++) x[4 + i] = Le(key, 4 * i);
            for (int i = 0; i < 4; i++) x[12 + i] = Le(input16, 4 * i);
            ChaChaRounds(x);
            byte[] r = new byte[32];
            for (int i = 0; i < 4; i++) { PutLe(r, 4 * i, x[i]); PutLe(r, 16 + 4 * i, x[12 + i]); }
            return r;
        }

        // ------------------------------------------------------------- Poly1305
        static readonly BigInteger P1305 = BigInteger.One.ShiftLeft(130).Subtract(BigInteger.ValueOf(5));

        public static byte[] Poly1305(byte[] key32, byte[] msg)
        {
            byte[] rb = TlsCrypto.Slice(key32, 0, 16);
            rb[3] &= 15; rb[7] &= 15; rb[11] &= 15; rb[15] &= 15; rb[4] &= 252; rb[8] &= 252; rb[12] &= 252;
            BigInteger r = LeToBig(rb, 0, 16);
            BigInteger s = LeToBig(key32, 16, 16);
            BigInteger acc = BigInteger.Zero;
            for (int pos = 0; pos < msg.Length; pos += 16)
            {
                int n = Math.Min(16, msg.Length - pos);
                byte[] block = new byte[n + 1];
                Buffer.BlockCopy(msg, pos, block, 0, n);
                block[n] = 1;
                acc = acc.Add(LeToBig(block, 0, block.Length)).Multiply(r).Mod(P1305);
            }
            acc = acc.Add(s);
            byte[] tag = new byte[16];
            byte[] ab = acc.ToByteArrayUnsigned();
            for (int i = 0; i < 16 && i < ab.Length; i++) tag[i] = ab[ab.Length - 1 - i];
            return tag;
        }

        static BigInteger LeToBig(byte[] b, int offset, int count)
        {
            byte[] be = new byte[count];
            for (int i = 0; i < count; i++) be[i] = b[offset + count - 1 - i];
            return new BigInteger(1, be);
        }

        // NaCl secretbox over ChaCha20 (crypto_secretbox::XChaCha20Poly1305). Encrypt:
        // returns tag | ciphertext; decrypt: throws on a bad tag.
        public static byte[] Secretbox(bool encrypt, byte[] key, byte[] nonce24, byte[] data)
        {
            byte[] subkey = HChaCha20(key, TlsCrypto.Slice(nonce24, 0, 16));
            byte[] nonce8 = TlsCrypto.Slice(nonce24, 16, 8);
            int len = encrypt ? data.Length : data.Length - 16;
            if (len < 0) throw new ArgumentException("too short");
            byte[] ks = LegacyChaCha20Keystream(subkey, nonce8, 32 + len);
            byte[] macKey = TlsCrypto.Slice(ks, 0, 32);
            if (encrypt)
            {
                byte[] ct = new byte[len];
                for (int i = 0; i < len; i++) ct[i] = (byte)(data[i] ^ ks[32 + i]);
                return TlsCrypto.Concat(Poly1305(macKey, ct), ct);
            }
            byte[] tag = TlsCrypto.Slice(data, 0, 16);
            byte[] body = TlsCrypto.Slice(data, 16, len);
            if (!TlsCrypto.ConstantTimeEquals(tag, Poly1305(macKey, body))) throw new ArgumentException("bad tag");
            byte[] plain = new byte[len];
            for (int i = 0; i < len; i++) plain[i] = (byte)(body[i] ^ ks[32 + i]);
            return plain;
        }

        // The original ChaCha20 with a 64-bit nonce and 64-bit block counter.
        static byte[] LegacyChaCha20Keystream(byte[] key, byte[] nonce8, int length)
        {
            byte[] r = new byte[length];
            ulong counter = 0;
            for (int pos = 0; pos < length; pos += 64, counter++)
            {
                uint[] s = new uint[16];
                s[0] = Le(Sigma, 0); s[1] = Le(Sigma, 4); s[2] = Le(Sigma, 8); s[3] = Le(Sigma, 12);
                for (int i = 0; i < 8; i++) s[4 + i] = Le(key, 4 * i);
                s[12] = (uint)counter; s[13] = (uint)(counter >> 32);
                s[14] = Le(nonce8, 0); s[15] = Le(nonce8, 4);
                uint[] x = (uint[])s.Clone();
                ChaChaRounds(x);
                byte[] block = new byte[64];
                for (int i = 0; i < 16; i++) PutLe(block, 4 * i, x[i] + s[i]);
                Buffer.BlockCopy(block, 0, r, pos, Math.Min(64, length - pos));
            }
            return r;
        }
    }
}
