// Diagnostics for the desktop harness: what is inside an encrypted message and why a
// signature does or does not verify. Not used by the app.
using System;
using System.Collections.Generic;
using System.IO;

namespace DeltaChat.Core.Pgp
{
    public static class PgpDebug
    {
        public static void Inspect(byte[] message, PgpSecretKeyRing own, PgpKeyRing signer)
        {
            List<PgpPacket> inner = PgpMessage.DebugInnerPackets(message, own);
            byte[] literal = null;
            List<PgpSignature> sigs = new List<PgpSignature>();
            foreach (PgpPacket p in inner)
            {
                Console.WriteLine("  inner packet " + p.Tag + " len " + p.Body.Length);
                if (p.Tag == PacketTag.OnePassSignature)
                    Console.WriteLine("    ops v" + p.Body[0] + " type " + p.Body[1] + " hash " + p.Body[2] + " alg " + p.Body[3] + " keyid " + Bytes.ToHex(Bytes.Slice(p.Body, 4, 8)) + " nested " + p.Body[12]);
                if (p.Tag == PacketTag.LiteralData)
                {
                    int pos = 0; char f = (char)p.Body[pos++]; int nl = p.Body[pos++]; pos += nl + 4;
                    literal = Bytes.Slice(p.Body, pos, p.Body.Length - pos);
                    Console.WriteLine("    literal format " + f + " name len " + nl + " data " + literal.Length);
                }
                if (p.Tag == PacketTag.Signature)
                {
                    PgpSignature s = PgpSignature.Parse(p.Body);
                    sigs.Add(s);
                    Console.WriteLine("    sig v" + s.Version + " type " + s.Type + " alg " + s.KeyAlgorithm + " hash " + s.Hash + " issuer " + Bytes.ToHex(s.IssuerKeyId ?? new byte[0]) + " fpr " + Bytes.ToHex(s.IssuerFingerprint ?? new byte[0]) + " left " + Bytes.ToHex(s.HashLeft));
                    foreach (Subpacket sp in s.Hashed) Console.WriteLine("      hashed subpacket " + sp.Type + " (" + (int)sp.Type + ") len " + sp.Data.Length + (sp.Critical ? " critical" : ""));
                    foreach (Subpacket sp in s.Unhashed) Console.WriteLine("      unhashed subpacket " + sp.Type + " (" + (int)sp.Type + ") len " + sp.Data.Length);
                }
            }
            if (signer == null || literal == null) return;
            Console.WriteLine("  signer ring primary " + signer.Primary.KeyIdHex + " algo " + signer.Primary.Algorithm + " canSign " + signer.Primary.CanSign + " flags " + signer.Primary.Flags + " hasFlags " + signer.Primary.HasFlags);
            foreach (PgpPublicKey k in signer.Subkeys) Console.WriteLine("  signer subkey " + k.KeyIdHex + " algo " + k.Algorithm + " flags " + k.Flags);
            foreach (PgpSignature s in sigs)
            {
                PgpPublicKey key = signer.FindByKeyId(s.IssuerKeyId);
                Console.WriteLine("  key for issuer found: " + (key != null));
                if (key == null) continue;
                byte[] d1 = s.ComputeDigest(literal);
                byte[] d2 = s.ComputeDigest(PgpSignature.CanonicalText(literal));
                Console.WriteLine("  digest binary " + Bytes.ToHex(d1).Substring(0, 8) + " text " + Bytes.ToHex(d2).Substring(0, 8) + " expected left " + Bytes.ToHex(s.HashLeft));
                Console.WriteLine("  verify binary " + s.VerifyDigest(key, d1) + " text " + s.VerifyDigest(key, d2));
            }
        }
    }
}
