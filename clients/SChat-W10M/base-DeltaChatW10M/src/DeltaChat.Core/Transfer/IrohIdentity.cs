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

// An iroh node identity for the backup transfer: an Ed25519 key, and the TLS certificate
// iroh's x509 mode wants (iroh/src/tls/certificate.rs, the libp2p TLS scheme): a
// self-signed X.509 with an empty name and one critical extension,
// 1.3.6.1.4.1.53594.1.1 = SEQUENCE { OCTET STRING node key, OCTET STRING signature },
// the signature being the node key's over "libp2p-tls-handshake:" + the certificate's
// SubjectPublicKeyInfo. The certificate key is Ed25519 too, which iroh accepts and lets
// the TLS CertificateVerify be signed with the same code. The server name a peer is
// contacted under is its node id in base32 + ".iroh.invalid".
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using DeltaChat.Core.Pgp;
using DeltaChat.Core.Tls;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.X509;

namespace DeltaChat.Core.Transfer
{
    public sealed class IrohIdentity
    {
        static readonly DerObjectIdentifier P2pExtension = new DerObjectIdentifier("1.3.6.1.4.1.53594.1.1");
        static readonly DerObjectIdentifier Ed25519Oid = new DerObjectIdentifier("1.3.101.112");
        static readonly byte[] SigningPrefix = Encoding.ASCII.GetBytes("libp2p-tls-handshake:");

        public readonly byte[] Seed, PublicKey;
        public readonly byte[] CertificateDer;

        public IrohIdentity()
        {
            Seed = TlsCrypto.Random(32);
            PublicKey = PgpCrypto.Ed25519Public(Seed);
            CertificateDer = MakeCertificate();
        }

        public string NodeIdHex { get { return TlsCrypto.Hex(PublicKey); } }

        public byte[] Sign(byte[] message) { return PgpCrypto.Ed25519Sign(Seed, message); }

        // ----------------------------------------------------------- our cert
        byte[] MakeCertificate()
        {
            // The certificate key is the node key itself.
            byte[] spki = TlsCrypto.Ed25519Spki(PublicKey);
            byte[] extSig = PgpCrypto.Ed25519Sign(Seed, TlsCrypto.Concat(SigningPrefix, spki));
            byte[] signedKey = new DerSequence(new DerOctetString(PublicKey), new DerOctetString(extSig)).GetDerEncoded();

            AlgorithmIdentifier ed = new AlgorithmIdentifier(Ed25519Oid);
            byte[] serial = TlsCrypto.Random(8);
            serial[0] &= 0x7f;
            Asn1EncodableVector tbs = new Asn1EncodableVector();
            tbs.Add(new DerTaggedObject(true, 0, new DerInteger(2)));
            tbs.Add(new DerInteger(new Org.BouncyCastle.Math.BigInteger(1, serial)));
            tbs.Add(ed);
            tbs.Add(new DerSequence()); // issuer: empty name, like rcgen's default
            tbs.Add(new DerSequence(new DerUtcTime(new DateTime(1975, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
                                    new DerGeneralizedTime(new DateTime(4096, 1, 1, 0, 0, 0, DateTimeKind.Utc))));
            tbs.Add(new DerSequence()); // subject
            tbs.Add(SubjectPublicKeyInfo.GetInstance(Asn1Object.FromByteArray(spki)));
            Asn1EncodableVector ext = new Asn1EncodableVector();
            ext.Add(new DerSequence(P2pExtension, DerBoolean.True, new DerOctetString(signedKey)));
            tbs.Add(new DerTaggedObject(true, 3, new DerSequence(ext)));
            DerSequence tbsSeq = new DerSequence(tbs);
            byte[] tbsDer = tbsSeq.GetDerEncoded();
            byte[] sig = PgpCrypto.Ed25519Sign(Seed, tbsDer);
            return new DerSequence(tbsSeq, ed, new DerBitString(sig)).GetDerEncoded();
        }

        // ---------------------------------------------------------- peer cert
        // Checks a peer's certificate the way iroh does and returns null when it belongs
        // to expectedNodeId, otherwise the reason.
        public static string VerifyPeerCertificate(byte[] der, byte[] expectedNodeId)
        {
            X509Certificate cert;
            try { cert = new X509CertificateParser().ReadCertificate(der); }
            catch (Exception ex) { return "unreadable certificate: " + ex.Message; }
            DateTime now = DateTime.UtcNow;
            if (now < cert.NotBefore.ToUniversalTime() || now > cert.NotAfter.ToUniversalTime()) return "certificate not valid now";
            Asn1OctetString extValue = cert.GetExtensionValue(P2pExtension);
            if (extValue == null) return "no libp2p extension";
            byte[] nodeKey, extSig;
            try
            {
                Asn1Sequence seq = Asn1Sequence.GetInstance(Asn1Object.FromByteArray(extValue.GetOctets()));
                nodeKey = Asn1OctetString.GetInstance(seq[0]).GetOctets();
                extSig = Asn1OctetString.GetInstance(seq[1]).GetOctets();
            }
            catch (Exception) { return "malformed libp2p extension"; }
            if (nodeKey.Length != 32) return "bad node key length";
            byte[] spki = cert.CertificateStructure.SubjectPublicKeyInfo.GetDerEncoded();
            if (!PgpCrypto.Ed25519Verify(nodeKey, TlsCrypto.Concat(SigningPrefix, spki), extSig)) return "libp2p extension signature invalid";
            if (!TlsCrypto.ConstantTimeEquals(nodeKey, expectedNodeId)) return "certificate belongs to node " + TlsCrypto.Hex(nodeKey) + ", not the one in the code";
            // The certificate's own signature, by the certificate key.
            string sigAlg = cert.SigAlgOid;
            if (sigAlg == Ed25519Oid.Id)
            {
                byte[] pub = cert.CertificateStructure.SubjectPublicKeyInfo.PublicKeyData.GetBytes();
                if (!PgpCrypto.Ed25519Verify(pub, cert.GetTbsCertificate(), cert.GetSignature())) return "certificate self-signature invalid";
            }
            else
            {
                try { cert.Verify(cert.GetPublicKey()); }
                catch (Exception ex) { return "certificate self-signature invalid: " + ex.Message; }
            }
            return null;
        }

        // TLS server name for a node: BASE32_DNSSEC (RFC 4648 extended hex alphabet in
        // lower case, no padding) of the 32 key bytes, then ".iroh.invalid".
        public static string ServerName(byte[] nodeId)
        {
            const string alphabet = "0123456789abcdefghijklmnopqrstuv";
            StringBuilder sb = new StringBuilder();
            int buffer = 0, bits = 0;
            foreach (byte b in nodeId)
            {
                buffer = (buffer << 8) | b;
                bits += 8;
                while (bits >= 5)
                {
                    bits -= 5;
                    sb.Append(alphabet[(buffer >> bits) & 31]);
                }
            }
            if (bits > 0) sb.Append(alphabet[(buffer << (5 - bits)) & 31]);
            return sb + ".iroh.invalid";
        }

        // TlsClientOptions for connecting to node: our certificate, their key check.
        public TlsClientOptions TlsOptionsFor(byte[] peerNodeId, string alpn, byte[] transportParameters)
        {
            return new TlsClientOptions
            {
                Host = ServerName(peerNodeId),
                Alpn = new[] { alpn },
                QuicTransportParameters = transportParameters,
                ClientCertificateDer = CertificateDer,
                ClientSignatureScheme = TlsCrypto.Ed25519,
                ClientSign = Sign,
                CustomServerVerifier = (IList<byte[]> chain, string host) =>
                    Task.FromResult(chain.Count != 1 ? "unexpected certificate chain" : VerifyPeerCertificate(chain[0], peerNodeId)),
            };
        }
    }
}
