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

// Version 4 signature packets (RFC 4880 section 5.2.3): parsing, the subpacket area, the
// hashing rules for each signature type, and the two algorithms an Autocrypt messenger
// meets - RSA with PKCS#1 v1.5 and EdDSA over Ed25519, where the "message" handed to
// Ed25519 is the digest itself.
using System;
using System.Collections.Generic;
using System.IO;
using Org.BouncyCastle.Crypto;

namespace DeltaChat.Core.Pgp
{
    public sealed class Subpacket
    {
        public SubpacketType Type;
        public bool Critical;
        public byte[] Data;

        public Subpacket() { }
        public Subpacket(SubpacketType type, byte[] data) { Type = type; Data = data; }

        public static List<Subpacket> ParseArea(byte[] area)
        {
            List<Subpacket> list = new List<Subpacket>();
            int pos = 0;
            while (pos < area.Length)
            {
                int first = area[pos++];
                int len;
                if (first < 192) len = first;
                else if (first < 255) len = ((first - 192) << 8) + area[pos++] + 192;
                else { len = PacketReader.ReadInt32(area, pos); pos += 4; }
                if (len < 1 || pos + len > area.Length) throw new PgpException("Malformed signature subpacket.");
                Subpacket sp = new Subpacket();
                int t = area[pos];
                sp.Critical = (t & 0x80) != 0;
                sp.Type = (SubpacketType)(t & 0x7F);
                sp.Data = Bytes.Slice(area, pos + 1, len - 1);
                pos += len;
                list.Add(sp);
            }
            return list;
        }

        public static byte[] EncodeArea(IList<Subpacket> packets)
        {
            MemoryStream ms = new MemoryStream();
            foreach (Subpacket sp in packets)
            {
                PacketWriter.WriteNewLength(ms, sp.Data.Length + 1);
                ms.WriteByte((byte)((int)sp.Type | (sp.Critical ? 0x80 : 0)));
                ms.Write(sp.Data, 0, sp.Data.Length);
            }
            return ms.ToArray();
        }

        public static Subpacket Time(SubpacketType type, DateTime t)
        {
            MemoryStream ms = new MemoryStream();
            PacketWriter.WriteTime(ms, t);
            return new Subpacket(type, ms.ToArray());
        }

        public static Subpacket Seconds(SubpacketType type, long seconds)
        {
            MemoryStream ms = new MemoryStream();
            PacketWriter.WriteInt32(ms, (int)seconds);
            return new Subpacket(type, ms.ToArray());
        }
    }

    public sealed class PgpSignature
    {
        public int Version;
        public SignatureType Type;
        public PublicKeyAlgorithm KeyAlgorithm;
        public HashAlgorithm Hash;
        public byte[] HashedArea;
        public byte[] UnhashedArea;
        public byte[] HashLeft;               // the two leading octets of the digest
        public byte[] RsaSignature;           // RSA: one MPI
        public byte[] EdR, EdS;               // EdDSA: two MPIs
        public byte[] Trailer;                // version .. hashed subpackets, as hashed
        public byte[] Body;                   // the whole packet body

        List<Subpacket> hashed, unhashed;

        public List<Subpacket> Hashed { get { return hashed ?? (hashed = Subpacket.ParseArea(HashedArea)); } }
        public List<Subpacket> Unhashed { get { return unhashed ?? (unhashed = Subpacket.ParseArea(UnhashedArea)); } }

        public static PgpSignature Parse(byte[] body)
        {
            PgpSignature s = new PgpSignature();
            s.Body = body;
            int pos = 0;
            s.Version = body[pos++];
            if (s.Version == 3)
            {
                // Version 3 signatures: a five-octet hashed block instead of subpackets.
                // Nothing current produces them; they are parsed so a key that carries one
                // can still be read, but never verified.
                if (body[pos++] != 5) throw new PgpException("Malformed v3 signature.");
                s.Type = (SignatureType)body[pos++];
                s.HashedArea = Bytes.Slice(body, pos - 1, 5);
                pos += 4;
                pos += 8;                                  // key id
                s.KeyAlgorithm = (PublicKeyAlgorithm)body[pos++];
                s.Hash = (HashAlgorithm)body[pos++];
                s.HashLeft = Bytes.Slice(body, pos, 2);
                pos += 2;
                s.UnhashedArea = new byte[0];
                s.Trailer = new byte[0];
                return s;
            }
            if (s.Version != 4 && s.Version != 5)
                throw new PgpException("Unsupported signature version " + s.Version + ".");

            s.Type = (SignatureType)body[pos++];
            s.KeyAlgorithm = (PublicKeyAlgorithm)body[pos++];
            s.Hash = (HashAlgorithm)body[pos++];
            int hl = (body[pos] << 8) | body[pos + 1];
            pos += 2;
            s.HashedArea = Bytes.Slice(body, pos, hl);
            pos += hl;
            s.Trailer = Bytes.Slice(body, 0, pos);
            int ul = (body[pos] << 8) | body[pos + 1];
            pos += 2;
            s.UnhashedArea = Bytes.Slice(body, pos, ul);
            pos += ul;
            s.HashLeft = Bytes.Slice(body, pos, 2);
            pos += 2;

            switch (s.KeyAlgorithm)
            {
                case PublicKeyAlgorithm.RsaGeneral:
                case PublicKeyAlgorithm.RsaSign:
                    s.RsaSignature = Mpi.Read(body, ref pos);
                    break;
                case PublicKeyAlgorithm.EdDsa:
                case PublicKeyAlgorithm.Ecdsa:
                case PublicKeyAlgorithm.Dsa:
                    s.EdR = Mpi.Read(body, ref pos);
                    s.EdS = Mpi.Read(body, ref pos);
                    break;
                default:
                    break;                                 // left unparsed; cannot verify
            }
            return s;
        }

        // --------------------------------------------------------- subpackets
        Subpacket Find(SubpacketType t, bool hashedOnly)
        {
            foreach (Subpacket sp in Hashed) if (sp.Type == t) return sp;
            if (!hashedOnly) foreach (Subpacket sp in Unhashed) if (sp.Type == t) return sp;
            return null;
        }

        public DateTime CreationTime
        {
            get
            {
                Subpacket sp = Find(SubpacketType.CreationTime, true);
                if (sp == null || sp.Data.Length < 4)
                {
                    if (Version == 3 && HashedArea.Length == 5)
                        return PacketWriter.FromUnix(PacketReader.ReadUInt32(HashedArea, 1));
                    return DateTime.MinValue;
                }
                return PacketWriter.FromUnix(PacketReader.ReadUInt32(sp.Data, 0));
            }
        }

        // Seconds after the key's creation, or 0 for never.
        public long KeyExpirationSeconds
        {
            get
            {
                Subpacket sp = Find(SubpacketType.KeyExpirationTime, true);
                return sp == null || sp.Data.Length < 4 ? 0 : PacketReader.ReadUInt32(sp.Data, 0);
            }
        }

        public long SignatureExpirationSeconds
        {
            get
            {
                Subpacket sp = Find(SubpacketType.ExpirationTime, true);
                return sp == null || sp.Data.Length < 4 ? 0 : PacketReader.ReadUInt32(sp.Data, 0);
            }
        }

        public KeyFlags KeyFlags
        {
            get
            {
                Subpacket sp = Find(SubpacketType.KeyFlags, true);
                return sp == null || sp.Data.Length < 1 ? KeyFlags.None : (KeyFlags)sp.Data[0];
            }
        }

        public bool HasKeyFlags { get { return Find(SubpacketType.KeyFlags, true) != null; } }

        public byte[] IssuerKeyId
        {
            get
            {
                Subpacket sp = Find(SubpacketType.Issuer, false);
                if (sp != null && sp.Data.Length == 8) return sp.Data;
                byte[] fp = IssuerFingerprint;
                if (fp != null && fp.Length >= 8) return Bytes.Slice(fp, fp.Length - 8, 8);
                if (Version == 3 && Body.Length >= 15) return Bytes.Slice(Body, 7, 8);
                return null;
            }
        }

        public byte[] IssuerFingerprint
        {
            get
            {
                Subpacket sp = Find(SubpacketType.IssuerFingerprint, false);
                if (sp == null || sp.Data.Length < 2) return null;
                return Bytes.Slice(sp.Data, 1, sp.Data.Length - 1);   // first octet is the key version
            }
        }

        public bool IsPrimaryUserId
        {
            get
            {
                Subpacket sp = Find(SubpacketType.PrimaryUserId, true);
                return sp != null && sp.Data.Length > 0 && sp.Data[0] != 0;
            }
        }

        // ------------------------------------------------------------ hashing
        // The digest over the signed material followed by the signature's own trailer,
        // RFC 4880 section 5.2.4.
        public byte[] ComputeDigest(params byte[][] material)
        {
            IDigest d = PgpCrypto.CreateDigest(Hash);
            foreach (byte[] m in material) d.BlockUpdate(m, 0, m.Length);
            FinishTrailer(d, Trailer);
            byte[] r = new byte[d.GetDigestSize()];
            d.DoFinal(r, 0);
            return r;
        }

        static void FinishTrailer(IDigest d, byte[] trailer)
        {
            d.BlockUpdate(trailer, 0, trailer.Length);
            byte[] tail = new byte[6];
            tail[0] = 0x04;
            tail[1] = 0xFF;
            tail[2] = (byte)(trailer.Length >> 24);
            tail[3] = (byte)(trailer.Length >> 16);
            tail[4] = (byte)(trailer.Length >> 8);
            tail[5] = (byte)trailer.Length;
            d.BlockUpdate(tail, 0, 6);
        }

        // The material for a certification over a user id, or a binding over a subkey.
        public static byte[] KeyMaterial(PgpPublicKey key)
        {
            byte[] b = key.Body;
            return Bytes.Concat(new byte[] { 0x99, (byte)(b.Length >> 8), (byte)b.Length }, b);
        }

        public static byte[] UserIdMaterial(byte[] userId)
        {
            return Bytes.Concat(new byte[] { 0xB4, (byte)(userId.Length >> 24), (byte)(userId.Length >> 16),
                (byte)(userId.Length >> 8), (byte)userId.Length }, userId);
        }

        // Text signatures are computed over the data with line endings canonicalised to CRLF.
        public static byte[] CanonicalText(byte[] data)
        {
            MemoryStream ms = new MemoryStream(data.Length + 16);
            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];
                if (b == (byte)'\r') continue;
                if (b == (byte)'\n') ms.WriteByte((byte)'\r');
                ms.WriteByte(b);
            }
            return ms.ToArray();
        }

        // ------------------------------------------------------------- verify
        public bool Verify(PgpPublicKey key, params byte[][] material)
        {
            if (Version != 4 || key == null) return false;
            byte[] digest;
            try { digest = ComputeDigest(material); }
            catch (PgpException) { return false; }
            if (HashLeft[0] != digest[0] || HashLeft[1] != digest[1]) return false;
            return VerifyDigest(key, digest);
        }

        public bool VerifyDigest(PgpPublicKey key, byte[] digest)
        {
            switch (KeyAlgorithm)
            {
                case PublicKeyAlgorithm.RsaGeneral:
                case PublicKeyAlgorithm.RsaSign:
                    if (!key.IsRsa || RsaSignature == null) return false;
                    return PgpCrypto.RsaVerifyPkcs1(key.RsaN, key.RsaE, Hash, digest, RsaSignature);
                case PublicKeyAlgorithm.EdDsa:
                    if (!key.IsEd25519 || EdR == null) return false;
                    try
                    {
                        byte[] sig = Bytes.Concat(Mpi.ToFixed(EdR, 32), Mpi.ToFixed(EdS, 32));
                        return PgpCrypto.Ed25519Verify(key.Raw25519, digest, sig);
                    }
                    catch (PgpException) { return false; }
                default:
                    return false;
            }
        }

        // --------------------------------------------------------------- sign
        public static byte[] Create(SignatureType type, PgpSecretKey key, HashAlgorithm hash, DateTime time,
            IList<Subpacket> extraHashed, params byte[][] material)
        {
            List<Subpacket> hashedList = new List<Subpacket>();
            hashedList.Add(Subpacket.Time(SubpacketType.CreationTime, time));
            hashedList.Add(new Subpacket(SubpacketType.IssuerFingerprint, Bytes.Concat(new byte[] { 4 }, key.Fingerprint)));
            if (extraHashed != null) hashedList.AddRange(extraHashed);
            byte[] hashedArea = Subpacket.EncodeArea(hashedList);

            List<Subpacket> unhashedList = new List<Subpacket>();
            unhashedList.Add(new Subpacket(SubpacketType.Issuer, key.KeyId));
            byte[] unhashedArea = Subpacket.EncodeArea(unhashedList);

            PublicKeyAlgorithm alg = key.Algorithm;
            if (alg == PublicKeyAlgorithm.RsaEncrypt) throw new PgpException("Key cannot sign.");

            MemoryStream trailer = new MemoryStream();
            trailer.WriteByte(4);
            trailer.WriteByte((byte)type);
            trailer.WriteByte((byte)alg);
            trailer.WriteByte((byte)hash);
            PacketWriter.WriteInt16(trailer, hashedArea.Length);
            trailer.Write(hashedArea, 0, hashedArea.Length);
            byte[] trailerBytes = trailer.ToArray();

            IDigest d = PgpCrypto.CreateDigest(hash);
            foreach (byte[] m in material) d.BlockUpdate(m, 0, m.Length);
            FinishTrailer(d, trailerBytes);
            byte[] digest = new byte[d.GetDigestSize()];
            d.DoFinal(digest, 0);

            MemoryStream body = new MemoryStream();
            body.Write(trailerBytes, 0, trailerBytes.Length);
            PacketWriter.WriteInt16(body, unhashedArea.Length);
            body.Write(unhashedArea, 0, unhashedArea.Length);
            body.WriteByte(digest[0]);
            body.WriteByte(digest[1]);

            if (key.IsRsa)
            {
                Mpi.Write(body, PgpCrypto.RsaSignPkcs1(key.RsaPrivate, hash, digest));
            }
            else if (key.IsEd25519)
            {
                byte[] sig = PgpCrypto.Ed25519Sign(key.Secret25519, digest);
                Mpi.Write(body, Bytes.Slice(sig, 0, 32));
                Mpi.Write(body, Bytes.Slice(sig, 32, 32));
            }
            else throw new PgpException("Key algorithm cannot sign.");

            return body.ToArray();
        }
    }
}
