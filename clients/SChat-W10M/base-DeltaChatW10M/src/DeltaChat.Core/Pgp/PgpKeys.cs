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

// Keys: the version 4 key packets, transferable key rings (RFC 4880 section 11), and
// generation of the Ed25519 + Cv25519 pair that current Delta Chat produces. RSA keys are
// read and used in full, since older Delta Chat installations and most other Autocrypt
// clients still carry them; DSA, ElGamal and the NIST curves are recognised only so that
// a ring containing them still parses.
//
// Two conventions in the 25519 packets are easy to get wrong and are worth stating:
// the public point is the raw 32 bytes prefixed with 0x40; and the Cv25519 secret scalar
// is stored as a big-endian MPI, the reverse of the little-endian form RFC 7748 (and
// BouncyCastle) works with.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;

namespace DeltaChat.Core.Pgp
{
    public class PgpPublicKey
    {
        public static readonly byte[] OidEd25519 = { 0x2B, 0x06, 0x01, 0x04, 0x01, 0xDA, 0x47, 0x0F, 0x01 };
        public static readonly byte[] OidCurve25519 = { 0x2B, 0x06, 0x01, 0x04, 0x01, 0x97, 0x55, 0x01, 0x05, 0x01 };

        public int Version;
        public DateTime CreationTime;
        public PublicKeyAlgorithm Algorithm;
        public byte[] Body;                       // the public key packet body
        public byte[] Fingerprint;
        public byte[] KeyId;

        public BigInteger RsaN, RsaE;
        public byte[] CurveOid;
        public byte[] Point;                      // EC public point as carried in the MPI
        public HashAlgorithm KdfHash = HashAlgorithm.Sha256;
        public SymmetricAlgorithm KdfSym = SymmetricAlgorithm.Aes128;

        // Filled in by the ring parser from the self-signatures.
        public KeyFlags Flags;
        public bool HasFlags;
        public bool Revoked;
        public DateTime? Expires;
        public bool IsSubkey;

        protected int PublicLength;               // bytes of Body consumed by the public fields

        public bool IsRsa
        {
            get
            {
                return Algorithm == PublicKeyAlgorithm.RsaGeneral || Algorithm == PublicKeyAlgorithm.RsaEncrypt ||
                       Algorithm == PublicKeyAlgorithm.RsaSign;
            }
        }
        public bool IsEd25519 { get { return Algorithm == PublicKeyAlgorithm.EdDsa && Bytes.Equal(CurveOid, OidEd25519); } }
        public bool IsCurve25519 { get { return Algorithm == PublicKeyAlgorithm.Ecdh && Bytes.Equal(CurveOid, OidCurve25519); } }
        public bool IsSupported { get { return Version == 4 && (IsRsa || IsEd25519 || IsCurve25519); } }

        public bool CanEncrypt
        {
            get
            {
                if (!IsSupported || Revoked || IsExpired) return false;
                if (Algorithm == PublicKeyAlgorithm.RsaSign || Algorithm == PublicKeyAlgorithm.EdDsa) return false;
                if (HasFlags) return (Flags & (KeyFlags.EncryptCommunications | KeyFlags.EncryptStorage)) != 0;
                return true;
            }
        }

        public bool CanSign
        {
            get
            {
                if (!IsSupported || Revoked) return false;
                if (Algorithm == PublicKeyAlgorithm.RsaEncrypt || Algorithm == PublicKeyAlgorithm.Ecdh) return false;
                if (HasFlags) return (Flags & KeyFlags.Sign) != 0;
                return true;
            }
        }

        public bool IsExpired { get { return Expires.HasValue && Expires.Value < DateTime.UtcNow; } }

        // The 32 raw bytes of a 25519 point, without the 0x40 prefix.
        public byte[] Raw25519
        {
            get
            {
                if (Point == null || Point.Length != 33 || Point[0] != 0x40)
                    throw new PgpException("Malformed 25519 public point.");
                return Bytes.Slice(Point, 1, 32);
            }
        }

        public string FingerprintHex { get { return Bytes.ToHex(Fingerprint); } }
        public string KeyIdHex { get { return Bytes.ToHex(KeyId); } }

        public static PgpPublicKey Parse(byte[] body)
        {
            PgpPublicKey k = new PgpPublicKey();
            k.ParsePublic(body);
            return k;
        }

        protected void ParsePublic(byte[] body)
        {
            Body = body;
            int pos = 0;
            Version = body[pos++];
            if (Version != 4)
            {
                // Version 3 keys are decades old; version 5/6 keys are not yet in use by
                // any Autocrypt messenger. Either way the ring still needs to be walkable.
                Algorithm = 0;
                PublicLength = body.Length;
                Fingerprint = PgpCrypto.Sha256(body);
                KeyId = Bytes.Slice(Fingerprint, 0, 8);
                return;
            }
            CreationTime = PacketWriter.FromUnix(PacketReader.ReadUInt32(body, pos));
            pos += 4;
            Algorithm = (PublicKeyAlgorithm)body[pos++];
            switch (Algorithm)
            {
                case PublicKeyAlgorithm.RsaGeneral:
                case PublicKeyAlgorithm.RsaEncrypt:
                case PublicKeyAlgorithm.RsaSign:
                    RsaN = new BigInteger(1, Mpi.Read(body, ref pos));
                    RsaE = new BigInteger(1, Mpi.Read(body, ref pos));
                    break;
                case PublicKeyAlgorithm.Ecdh:
                    {
                        int ol = body[pos++];
                        CurveOid = Bytes.Slice(body, pos, ol);
                        pos += ol;
                        Point = Mpi.Read(body, ref pos);
                        int kl = body[pos++];
                        if (kl >= 3)
                        {
                            KdfHash = (HashAlgorithm)body[pos + 1];
                            KdfSym = (SymmetricAlgorithm)body[pos + 2];
                        }
                        pos += kl;
                        break;
                    }
                case PublicKeyAlgorithm.EdDsa:
                case PublicKeyAlgorithm.Ecdsa:
                    {
                        int ol = body[pos++];
                        CurveOid = Bytes.Slice(body, pos, ol);
                        pos += ol;
                        Point = Mpi.Read(body, ref pos);
                        break;
                    }
                case PublicKeyAlgorithm.Dsa:
                    for (int i = 0; i < 4; i++) Mpi.Read(body, ref pos);
                    break;
                case PublicKeyAlgorithm.ElGamal:
                    for (int i = 0; i < 3; i++) Mpi.Read(body, ref pos);
                    break;
                case PublicKeyAlgorithm.X25519:
                case PublicKeyAlgorithm.Ed25519:
                    pos += 32;
                    break;
                default:
                    pos = body.Length;
                    break;
            }
            PublicLength = pos;
            // A secret key packet hands its whole body in here; the fingerprint covers the
            // public fields only, so Body is trimmed to them.
            if (pos < body.Length) Body = body = Bytes.Slice(body, 0, pos);
            Fingerprint = PgpCrypto.Sha1(new byte[] { 0x99, (byte)(body.Length >> 8), (byte)body.Length }, body);
            KeyId = Bytes.Slice(Fingerprint, 12, 8);
        }

        // Builds the public key packet body for freshly generated material.
        public static byte[] EncodePublicBody(DateTime created, PublicKeyAlgorithm alg, byte[] curveOid, byte[] point,
            BigInteger n, BigInteger e)
        {
            MemoryStream ms = new MemoryStream();
            ms.WriteByte(4);
            PacketWriter.WriteTime(ms, created);
            ms.WriteByte((byte)alg);
            switch (alg)
            {
                case PublicKeyAlgorithm.RsaGeneral:
                    Mpi.Write(ms, n.ToByteArrayUnsigned());
                    Mpi.Write(ms, e.ToByteArrayUnsigned());
                    break;
                case PublicKeyAlgorithm.EdDsa:
                    ms.WriteByte((byte)curveOid.Length);
                    ms.Write(curveOid, 0, curveOid.Length);
                    Mpi.Write(ms, point);
                    break;
                case PublicKeyAlgorithm.Ecdh:
                    ms.WriteByte((byte)curveOid.Length);
                    ms.Write(curveOid, 0, curveOid.Length);
                    Mpi.Write(ms, point);
                    ms.WriteByte(3);
                    ms.WriteByte(1);
                    ms.WriteByte((byte)HashAlgorithm.Sha256);
                    ms.WriteByte((byte)SymmetricAlgorithm.Aes128);
                    break;
                default:
                    throw new PgpException("Cannot encode key algorithm " + alg + ".");
            }
            return ms.ToArray();
        }
    }

    public sealed class PgpSecretKey : PgpPublicKey
    {
        public BigInteger RsaD, RsaP, RsaQ, RsaU;
        public byte[] Secret25519;                // Ed25519 seed, or X25519 scalar little-endian
        public byte[] SecretBody;                 // the secret key packet body, unprotected
        public bool Locked;                       // passphrase-protected and not yet unlocked

        byte s2kUsage;
        SymmetricAlgorithm protAlg;
        PgpCrypto.S2K protS2k;
        byte[] protIv, protData;

        public RsaPrivateCrtKeyParameters RsaPrivate
        {
            get
            {
                BigInteger pInv = RsaP.ModInverse(RsaQ);
                BigInteger dp = RsaD.Remainder(RsaP.Subtract(BigInteger.One));
                BigInteger dq = RsaD.Remainder(RsaQ.Subtract(BigInteger.One));
                return new RsaPrivateCrtKeyParameters(RsaN, RsaE, RsaD, RsaP, RsaQ, dp, dq, pInv);
            }
        }

        public static new PgpSecretKey Parse(byte[] body)
        {
            PgpSecretKey k = new PgpSecretKey();
            k.ParsePublic(body);
            if (k.Version != 4) return k;
            k.SecretBody = body;
            int pos = k.PublicLength;
            k.s2kUsage = body[pos++];
            if (k.s2kUsage == 0)
            {
                k.ReadSecretFields(body, pos, false);
            }
            else if (k.s2kUsage == 254 || k.s2kUsage == 255)
            {
                k.protAlg = (SymmetricAlgorithm)body[pos++];
                k.protS2k = PgpCrypto.S2K.Read(body, ref pos);
                int bs = PgpCrypto.BlockSize(k.protAlg);
                k.protIv = Bytes.Slice(body, pos, bs);
                pos += bs;
                k.protData = Bytes.Slice(body, pos, body.Length - pos);
                k.Locked = true;
            }
            else throw new PgpException("Unsupported secret key protection.");
            return k;
        }

        void ReadSecretFields(byte[] d, int pos, bool sha1Checksum)
        {
            int start = pos;
            switch (Algorithm)
            {
                case PublicKeyAlgorithm.RsaGeneral:
                case PublicKeyAlgorithm.RsaEncrypt:
                case PublicKeyAlgorithm.RsaSign:
                    RsaD = new BigInteger(1, Mpi.Read(d, ref pos));
                    RsaP = new BigInteger(1, Mpi.Read(d, ref pos));
                    RsaQ = new BigInteger(1, Mpi.Read(d, ref pos));
                    RsaU = new BigInteger(1, Mpi.Read(d, ref pos));
                    break;
                case PublicKeyAlgorithm.EdDsa:
                    Secret25519 = Mpi.ToFixed(Mpi.Read(d, ref pos), 32);
                    break;
                case PublicKeyAlgorithm.Ecdh:
                    Secret25519 = Bytes.Reverse(Mpi.ToFixed(Mpi.Read(d, ref pos), 32));
                    break;
                default:
                    return;
            }
            if (sha1Checksum)
            {
                byte[] h = PgpCrypto.Sha1(Bytes.Slice(d, start, pos - start));
                if (!Bytes.Equal(h, Bytes.Slice(d, pos, 20))) throw new PgpException("Wrong passphrase.");
            }
            else if (pos + 2 <= d.Length)
            {
                int sum = 0;
                for (int i = start; i < pos; i++) sum = (sum + d[i]) & 0xFFFF;
                if (sum != ((d[pos] << 8) | d[pos + 1])) throw new PgpException("Secret key checksum mismatch.");
            }
        }

        // Removes passphrase protection in place. Only RFC 4880 CFB protection (usage 254
        // and 255) is understood, which is what GnuPG and rPGP write.
        public void Unlock(string passphrase)
        {
            if (!Locked) return;
            byte[] key = protS2k.DeriveKey(Encoding.UTF8.GetBytes(passphrase ?? ""), PgpCrypto.KeySize(protAlg));
            byte[] plain = PgpCrypto.Cfb(protAlg, key, protIv, protData, false);
            ReadSecretFields(plain, 0, s2kUsage == 254);
            SecretBody = Bytes.Concat(Body, new byte[] { 0 }, plain);
            Locked = false;
        }

        public static byte[] EncodeSecretBody(byte[] publicBody, PublicKeyAlgorithm alg, byte[] secret25519,
            RsaPrivateCrtKeyParameters rsa)
        {
            MemoryStream secret = new MemoryStream();
            switch (alg)
            {
                case PublicKeyAlgorithm.EdDsa:
                    Mpi.Write(secret, secret25519);
                    break;
                case PublicKeyAlgorithm.Ecdh:
                    Mpi.Write(secret, Bytes.Reverse(secret25519));
                    break;
                case PublicKeyAlgorithm.RsaGeneral:
                    Mpi.Write(secret, rsa.Exponent.ToByteArrayUnsigned());
                    Mpi.Write(secret, rsa.P.ToByteArrayUnsigned());
                    Mpi.Write(secret, rsa.Q.ToByteArrayUnsigned());
                    Mpi.Write(secret, rsa.P.ModInverse(rsa.Q).ToByteArrayUnsigned());
                    break;
                default:
                    throw new PgpException("Cannot encode key algorithm " + alg + ".");
            }
            byte[] s = secret.ToArray();
            int sum = 0;
            foreach (byte b in s) sum = (sum + b) & 0xFFFF;
            return Bytes.Concat(publicBody, new byte[] { 0 }, s, new byte[] { (byte)(sum >> 8), (byte)sum });
        }
    }

    // A transferable public key: primary key, user ids, subkeys, and what their
    // self-signatures say about each. The binding signatures are read for their flags and
    // expiry; they are not cryptographically checked. Whoever can tamper with an Autocrypt
    // header can substitute the whole key, so verifying its internal bindings would not
    // add protection, and SecureJoin verifies the fingerprint of the whole thing anyway.
    public class PgpKeyRing
    {
        public PgpPublicKey Primary;
        public List<string> UserIds = new List<string>();
        public List<PgpPublicKey> Subkeys = new List<PgpPublicKey>();
        public byte[] Encoded;                    // the public ring exactly as parsed or built

        public byte[] Fingerprint { get { return Primary.Fingerprint; } }
        public string FingerprintHex { get { return Primary.FingerprintHex; } }

        public string PrimaryUserId { get { return UserIds.Count > 0 ? UserIds[0] : ""; } }

        public static PgpKeyRing ParsePublic(byte[] data)
        {
            PgpKeyRing r = new PgpKeyRing();
            r.Encoded = data;
            r.Load(PacketReader.ReadAll(data), false);
            return r;
        }

        protected void Load(List<PgpPacket> packets, bool secret)
        {
            PgpPublicKey current = null;
            PgpPublicKey primary = null;
            string currentUid = null;
            bool sawPrimaryFlags = false;
            DateTime bestUidSigTime = DateTime.MinValue;

            foreach (PgpPacket p in packets)
            {
                switch (p.Tag)
                {
                    case PacketTag.PublicKey:
                    case PacketTag.SecretKey:
                        if (primary != null) goto done;            // a second key: ring ends
                        primary = current = secret && p.Tag == PacketTag.SecretKey ? PgpSecretKey.Parse(p.Body) : PgpPublicKey.Parse(p.Body);
                        OnPrimary(current);
                        currentUid = null;
                        break;
                    case PacketTag.PublicSubkey:
                    case PacketTag.SecretSubkey:
                        if (primary == null) throw new PgpException("Subkey before primary key.");
                        current = secret && p.Tag == PacketTag.SecretSubkey ? PgpSecretKey.Parse(p.Body) : PgpPublicKey.Parse(p.Body);
                        current.IsSubkey = true;
                        OnSubkey(current);
                        currentUid = null;
                        break;
                    case PacketTag.UserId:
                        if (primary == null) throw new PgpException("User id before primary key.");
                        currentUid = Encoding.UTF8.GetString(p.Body, 0, p.Body.Length);
                        UserIds.Add(currentUid);
                        current = primary;
                        break;
                    case PacketTag.UserAttribute:
                        current = primary;
                        currentUid = null;
                        break;
                    case PacketTag.Signature:
                        {
                            if (current == null) break;
                            PgpSignature sig;
                            try { sig = PgpSignature.Parse(p.Body); }
                            catch (PgpException) { break; }
                            catch (IndexOutOfRangeException) { break; }
                            switch (sig.Type)
                            {
                                case SignatureType.GenericCertification:
                                case SignatureType.PersonaCertification:
                                case SignatureType.CasualCertification:
                                case SignatureType.PositiveCertification:
                                    // Only self-certifications describe the primary key.
                                    if (current == primary && currentUid != null && IsSelf(sig, primary))
                                    {
                                        // The newest self-signature wins, RFC 4880 5.2.3.3.
                                        if (sig.CreationTime >= bestUidSigTime)
                                        {
                                            bestUidSigTime = sig.CreationTime;
                                            ApplyKeyInfo(primary, sig);
                                            sawPrimaryFlags = sig.HasKeyFlags;
                                            if (sig.IsPrimaryUserId && UserIds.Count > 1)
                                            {
                                                UserIds.Remove(currentUid);
                                                UserIds.Insert(0, currentUid);
                                            }
                                        }
                                    }
                                    break;
                                case SignatureType.DirectKey:
                                    if (current == primary && IsSelf(sig, primary) && !sawPrimaryFlags)
                                        ApplyKeyInfo(primary, sig);
                                    break;
                                case SignatureType.SubkeyBinding:
                                    if (current != primary && IsSelf(sig, primary)) ApplyKeyInfo(current, sig);
                                    break;
                                case SignatureType.KeyRevocation:
                                    if (current == primary && IsSelf(sig, primary)) primary.Revoked = true;
                                    break;
                                case SignatureType.SubkeyRevocation:
                                    if (current != primary && IsSelf(sig, primary)) current.Revoked = true;
                                    break;
                            }
                            break;
                        }
                    default:
                        break;
                }
            }
        done:
            if (primary == null) throw new PgpException("No key in data.");
            Primary = primary;
        }

        protected virtual void OnPrimary(PgpPublicKey key) { }
        protected virtual void OnSubkey(PgpPublicKey key) { Subkeys.Add(key); }

        static bool IsSelf(PgpSignature sig, PgpPublicKey primary)
        {
            byte[] fp = sig.IssuerFingerprint;
            if (fp != null) return Bytes.Equal(fp, primary.Fingerprint);
            byte[] id = sig.IssuerKeyId;
            return id == null || Bytes.Equal(id, primary.KeyId);
        }

        static void ApplyKeyInfo(PgpPublicKey key, PgpSignature sig)
        {
            if (sig.HasKeyFlags)
            {
                key.Flags = sig.KeyFlags;
                key.HasFlags = true;
            }
            long exp = sig.KeyExpirationSeconds;
            key.Expires = exp > 0 ? (DateTime?)key.CreationTime.AddSeconds(exp) : null;
        }

        // The key to encrypt to: the newest usable encryption subkey, else the primary if it
        // is itself an encryption-capable RSA key.
        public PgpPublicKey GetEncryptionKey()
        {
            PgpPublicKey best = null;
            foreach (PgpPublicKey k in Subkeys)
                if (k.CanEncrypt && (best == null || k.CreationTime >= best.CreationTime)) best = k;
            if (best != null) return best;
            if (Primary.CanEncrypt && Primary.IsRsa && !Primary.IsSubkey &&
                (!Primary.HasFlags || (Primary.Flags & (KeyFlags.EncryptCommunications | KeyFlags.EncryptStorage)) != 0))
                return Primary;
            return null;
        }

        public PgpPublicKey FindByKeyId(byte[] keyId)
        {
            if (keyId == null) return null;
            if (Bytes.Equal(Primary.KeyId, keyId)) return Primary;
            foreach (PgpPublicKey k in Subkeys) if (Bytes.Equal(k.KeyId, keyId)) return k;
            return null;
        }

        public PgpPublicKey FindByFingerprint(byte[] fp)
        {
            if (fp == null) return null;
            if (Bytes.Equal(Primary.Fingerprint, fp)) return Primary;
            foreach (PgpPublicKey k in Subkeys) if (Bytes.Equal(k.Fingerprint, fp)) return k;
            return null;
        }

        public bool Contains(PgpPublicKey key)
        {
            return key != null && FindByFingerprint(key.Fingerprint) != null;
        }

        // The email address inside the first user id, "Name <addr>" or a bare address.
        public string UserIdAddress
        {
            get
            {
                string uid = PrimaryUserId;
                int lt = uid.LastIndexOf('<'), gt = uid.LastIndexOf('>');
                if (lt >= 0 && gt > lt) return uid.Substring(lt + 1, gt - lt - 1).Trim();
                return uid.Trim();
            }
        }
    }

    public sealed class PgpSecretKeyRing : PgpKeyRing
    {
        public PgpSecretKey SecretPrimary;
        public List<PgpSecretKey> SecretSubkeys = new List<PgpSecretKey>();
        public byte[] EncodedSecret;
        public PgpKeyRing Public;

        protected override void OnPrimary(PgpPublicKey key) { SecretPrimary = key as PgpSecretKey; }
        protected override void OnSubkey(PgpPublicKey key)
        {
            base.OnSubkey(key);
            PgpSecretKey s = key as PgpSecretKey;
            if (s != null) SecretSubkeys.Add(s);
        }

        public static PgpSecretKeyRing ParseSecret(byte[] data)
        {
            PgpSecretKeyRing r = new PgpSecretKeyRing();
            r.EncodedSecret = data;
            List<PgpPacket> packets = PacketReader.ReadAll(data);
            r.Load(packets, true);
            if (r.SecretPrimary == null) throw new PgpException("Not a secret key.");
            r.Encoded = ToPublic(packets);
            r.Public = PgpKeyRing.ParsePublic(r.Encoded);
            return r;
        }

        public bool Locked
        {
            get
            {
                if (SecretPrimary.Locked) return true;
                foreach (PgpSecretKey k in SecretSubkeys) if (k.Locked) return true;
                return false;
            }
        }

        public void Unlock(string passphrase)
        {
            SecretPrimary.Unlock(passphrase);
            foreach (PgpSecretKey k in SecretSubkeys) k.Unlock(passphrase);
            // Re-encode without protection so the stored copy needs no passphrase.
            MemoryStream ms = new MemoryStream();
            foreach (PgpPacket p in PacketReader.ReadAll(EncodedSecret))
            {
                if (p.Tag == PacketTag.SecretKey) PacketWriter.Write(ms, p.Tag, SecretPrimary.SecretBody);
                else if (p.Tag == PacketTag.SecretSubkey)
                {
                    PgpPublicKey pub = PgpPublicKey.Parse(p.Body);   // parse only the public part to match
                    PgpSecretKey match = null;
                    foreach (PgpSecretKey k in SecretSubkeys) if (Bytes.Equal(k.Fingerprint, pub.Fingerprint)) match = k;
                    PacketWriter.Write(ms, p.Tag, match != null ? match.SecretBody : p.Body);
                }
                else PacketWriter.Write(ms, p.Tag, p.Body);
            }
            EncodedSecret = ms.ToArray();
        }

        // The public ring is the secret ring with the secret halves of the key packets
        // stripped; the signatures and user ids are shared.
        static byte[] ToPublic(List<PgpPacket> packets)
        {
            MemoryStream ms = new MemoryStream();
            foreach (PgpPacket p in packets)
            {
                switch (p.Tag)
                {
                    case PacketTag.SecretKey:
                        PacketWriter.Write(ms, PacketTag.PublicKey, PgpSecretKey.Parse(p.Body).Body);
                        break;
                    case PacketTag.SecretSubkey:
                        PacketWriter.Write(ms, PacketTag.PublicSubkey, PgpSecretKey.Parse(p.Body).Body);
                        break;
                    case PacketTag.Trust:
                        break;
                    default:
                        PacketWriter.Write(ms, p.Tag, p.Body);
                        break;
                }
            }
            return ms.ToArray();
        }

        public PgpSecretKey SigningKey { get { return SecretPrimary; } }

        public PgpSecretKey FindSecret(byte[] keyId)
        {
            if (keyId == null) return null;
            if (Bytes.Equal(SecretPrimary.KeyId, keyId)) return SecretPrimary;
            foreach (PgpSecretKey k in SecretSubkeys) if (Bytes.Equal(k.KeyId, keyId)) return k;
            return null;
        }

        public IEnumerable<PgpSecretKey> AllSecretKeys()
        {
            yield return SecretPrimary;
            foreach (PgpSecretKey k in SecretSubkeys) yield return k;
        }

        // ---------------------------------------------------------- generation
        // Ed25519 primary (certify + sign) with a Cv25519 encryption subkey, one user id of
        // the form "<addr>", the same shape as a key Delta Chat itself generates.
        public static PgpSecretKeyRing Generate(string addr)
        {
            return Generate(addr, DateTime.UtcNow);
        }

        public static PgpSecretKeyRing Generate(string addr, DateTime created)
        {
            created = new DateTime(created.Year, created.Month, created.Day, created.Hour, created.Minute, created.Second, DateTimeKind.Utc);

            byte[] seed = PgpCrypto.Random(32);
            byte[] edPub = PgpCrypto.Ed25519Public(seed);
            byte[] primaryBody = PgpPublicKey.EncodePublicBody(created, PublicKeyAlgorithm.EdDsa, PgpPublicKey.OidEd25519,
                Bytes.Concat(new byte[] { 0x40 }, edPub), null, null);
            PgpSecretKey primary = PgpSecretKey.Parse(PgpSecretKey.EncodeSecretBody(primaryBody, PublicKeyAlgorithm.EdDsa, seed, null));

            // The scalar is stored already clamped (RFC 7748 section 5), as GnuPG and rPGP
            // store it: a reader that derives the public key from it without clamping
            // would otherwise get a different point and reject the key.
            byte[] scalar = PgpCrypto.Random(32);
            scalar[0] &= 248;
            scalar[31] &= 127;
            scalar[31] |= 64;
            byte[] xPub = PgpCrypto.X25519Public(scalar);
            byte[] subBody = PgpPublicKey.EncodePublicBody(created, PublicKeyAlgorithm.Ecdh, PgpPublicKey.OidCurve25519,
                Bytes.Concat(new byte[] { 0x40 }, xPub), null, null);
            PgpSecretKey sub = PgpSecretKey.Parse(PgpSecretKey.EncodeSecretBody(subBody, PublicKeyAlgorithm.Ecdh, scalar, null));

            byte[] uid = Encoding.UTF8.GetBytes("<" + addr + ">");

            List<Subpacket> certPackets = new List<Subpacket>();
            certPackets.Add(new Subpacket(SubpacketType.KeyFlags, new byte[] { (byte)(KeyFlags.Certify | KeyFlags.Sign) }));
            certPackets.Add(new Subpacket(SubpacketType.PreferredSymmetric, new byte[] { (byte)SymmetricAlgorithm.Aes256, (byte)SymmetricAlgorithm.Aes128 }));
            certPackets.Add(new Subpacket(SubpacketType.PreferredHash, new byte[] { (byte)HashAlgorithm.Sha256, (byte)HashAlgorithm.Sha512 }));
            certPackets.Add(new Subpacket(SubpacketType.PreferredCompression, new byte[] { (byte)CompressionAlgorithm.Uncompressed, (byte)CompressionAlgorithm.Zlib, (byte)CompressionAlgorithm.Zip }));
            certPackets.Add(new Subpacket(SubpacketType.Features, new byte[] { 0x01 }));
            certPackets.Add(new Subpacket(SubpacketType.KeyServerPreferences, new byte[] { 0x80 }));
            byte[] certSig = PgpSignature.Create(SignatureType.PositiveCertification, primary, HashAlgorithm.Sha256, created,
                certPackets, PgpSignature.KeyMaterial(primary), PgpSignature.UserIdMaterial(uid));

            List<Subpacket> bindPackets = new List<Subpacket>();
            bindPackets.Add(new Subpacket(SubpacketType.KeyFlags, new byte[] { (byte)(KeyFlags.EncryptCommunications | KeyFlags.EncryptStorage) }));
            byte[] bindSig = PgpSignature.Create(SignatureType.SubkeyBinding, primary, HashAlgorithm.Sha256, created,
                bindPackets, PgpSignature.KeyMaterial(primary), PgpSignature.KeyMaterial(sub));

            MemoryStream secret = new MemoryStream();
            PacketWriter.Write(secret, PacketTag.SecretKey, primary.SecretBody);
            PacketWriter.Write(secret, PacketTag.UserId, uid);
            PacketWriter.Write(secret, PacketTag.Signature, certSig);
            PacketWriter.Write(secret, PacketTag.SecretSubkey, sub.SecretBody);
            PacketWriter.Write(secret, PacketTag.Signature, bindSig);

            return ParseSecret(secret.ToArray());
        }
    }
}
