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

// The OpenPGP vocabulary (RFC 4880, RFC 6637 for ECDH, and the 4880bis/RFC 9580 legacy
// Ed25519 form that Delta Chat's rPGP emits). Only what an Autocrypt messenger meets on
// the wire is listed; the numbers are the registry values and must not change.
using System;

namespace DeltaChat.Core.Pgp
{
    public enum PacketTag
    {
        Reserved = 0,
        PublicKeyEncryptedSessionKey = 1,
        Signature = 2,
        SymmetricKeyEncryptedSessionKey = 3,
        OnePassSignature = 4,
        SecretKey = 5,
        PublicKey = 6,
        SecretSubkey = 7,
        CompressedData = 8,
        SymmetricallyEncryptedData = 9,
        Marker = 10,
        LiteralData = 11,
        Trust = 12,
        UserId = 13,
        PublicSubkey = 14,
        UserAttribute = 17,
        SymEncryptedIntegrityProtected = 18,
        ModificationDetectionCode = 19,
        Padding = 21,
    }

    public enum PublicKeyAlgorithm
    {
        RsaGeneral = 1,
        RsaEncrypt = 2,
        RsaSign = 3,
        ElGamal = 16,
        Dsa = 17,
        Ecdh = 18,
        Ecdsa = 19,
        EdDsa = 22,
        X25519 = 25,
        Ed25519 = 27,
    }

    public enum SymmetricAlgorithm
    {
        Plain = 0,
        Idea = 1,
        TripleDes = 2,
        Cast5 = 3,
        Blowfish = 4,
        Aes128 = 7,
        Aes192 = 8,
        Aes256 = 9,
        Twofish = 10,
    }

    public enum HashAlgorithm
    {
        Md5 = 1,
        Sha1 = 2,
        RipeMd160 = 3,
        Sha256 = 8,
        Sha384 = 9,
        Sha512 = 10,
        Sha224 = 11,
    }

    public enum CompressionAlgorithm
    {
        Uncompressed = 0,
        Zip = 1,
        Zlib = 2,
        BZip2 = 3,
    }

    public enum SignatureType
    {
        Binary = 0x00,
        Text = 0x01,
        Standalone = 0x02,
        GenericCertification = 0x10,
        PersonaCertification = 0x11,
        CasualCertification = 0x12,
        PositiveCertification = 0x13,
        SubkeyBinding = 0x18,
        PrimaryKeyBinding = 0x19,
        DirectKey = 0x1F,
        KeyRevocation = 0x20,
        SubkeyRevocation = 0x28,
        CertificationRevocation = 0x30,
        Timestamp = 0x40,
        ThirdParty = 0x50,
    }

    public enum SubpacketType
    {
        CreationTime = 2,
        ExpirationTime = 3,
        Exportable = 4,
        Trust = 5,
        RegularExpression = 6,
        Revocable = 7,
        KeyExpirationTime = 9,
        PreferredSymmetric = 11,
        RevocationKey = 12,
        Issuer = 16,
        NotationData = 20,
        PreferredHash = 21,
        PreferredCompression = 22,
        KeyServerPreferences = 23,
        PreferredKeyServer = 24,
        PrimaryUserId = 25,
        PolicyUri = 26,
        KeyFlags = 27,
        SignerUserId = 28,
        RevocationReason = 29,
        Features = 30,
        SignatureTarget = 31,
        EmbeddedSignature = 32,
        IssuerFingerprint = 33,
        PreferredAead = 34,
        IntendedRecipient = 35,
    }

    [Flags]
    public enum KeyFlags
    {
        None = 0,
        Certify = 0x01,
        Sign = 0x02,
        EncryptCommunications = 0x04,
        EncryptStorage = 0x08,
        Split = 0x10,
        Authenticate = 0x20,
        Shared = 0x80,
    }

    public class PgpException : Exception
    {
        public PgpException(string message) : base(message) { }
        public PgpException(string message, Exception inner) : base(message, inner) { }
    }
}
