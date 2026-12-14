using System;
using System.Text;
using DeltaChat.Core.Pgp;

static class Program
{
    static int failures;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) failures++;
    }

    static int Main(string[] args)
    {
        // Modes beyond the self-contained tests:
        //   online <dataDir> <addr> <password> <peerAddr>   talk to a real Delta Chat peer (see tools/interop)
        //   inspect <dataDir> <file.eml>                    decrypt and dump a raw message with the account in dataDir
        //   keytest <dir>                                   write a fresh key pair as pub.asc/sec.asc for checking with GnuPG
        //   keydecrypt <dir>                                decrypt <dir>/gpgmsg.asc (made by GnuPG) with <dir>/sec.asc
        if (args.Length > 5 && args[0] == "mutual") return Mutual.Run(args).GetAwaiter().GetResult();
        if (args.Length > 5 && args[0] == "invite") return Invite.Run(args).GetAwaiter().GetResult();
        if (args.Length > 2 && args[0] == "backup") return BackupProbe.Run(args).GetAwaiter().GetResult();
        if (args.Length > 2 && args[0] == "tls") return TlsProbe.Run(args).GetAwaiter().GetResult();
        if (args.Length > 0 && args[0] == "online") return Online.Run(args).GetAwaiter().GetResult();
        if (args.Length > 2 && args[0] == "inspect") { Inspect.Run(args[1], args[2]); return 0; }
        if (args.Length > 2 && args[0] == "sjv3") { Sjv3.Run(args[1], args[2]); return 0; }
        if (args.Length > 1 && args[0] == "keydecrypt") { KeyTools.Decrypt(args[1]); return 0; }
        if (args.Length > 1 && args[0] == "keytest") { KeyTools.Run(args[1]); return 0; }
        PgpTests.Run();
        LoopTests.Run();
        Console.WriteLine(failures == 0 ? "all passed" : failures + " failed");
        return failures == 0 ? 0 : 1;
    }

    public static void Assert(bool ok, string what) { Check(ok, what); }
}

static class PgpTests
{
    public static void Run()
    {
        Console.WriteLine("PGP");
        var alice = PgpSecretKeyRing.Generate("alice@example.org");
        var bob = PgpSecretKeyRing.Generate("bob@example.org");
        Program.Assert(alice.Primary.IsEd25519, "primary is Ed25519");
        Program.Assert(alice.Subkeys.Count == 1 && alice.Subkeys[0].IsCurve25519, "subkey is Cv25519");
        Program.Assert(alice.GetEncryptionKey() == alice.Subkeys[0], "encryption key is the subkey");
        Program.Assert(alice.Primary.CanSign && !alice.Primary.CanEncrypt, "primary flags");
        Program.Assert(alice.Subkeys[0].CanEncrypt && !alice.Subkeys[0].CanSign, "subkey flags");
        Program.Assert(alice.UserIdAddress == "alice@example.org", "user id address");

        // Re-parse the public ring from bytes, as a peer receives it in an Autocrypt header.
        var alicePub = PgpKeyRing.ParsePublic(alice.Encoded);
        Program.Assert(alicePub.FingerprintHex == alice.FingerprintHex, "public ring fingerprint");
        Program.Assert(alicePub.GetEncryptionKey() != null && alicePub.GetEncryptionKey().IsCurve25519, "public ring encryption key");

        // Re-parse the secret ring too.
        var alice2 = PgpSecretKeyRing.ParseSecret(alice.EncodedSecret);
        Program.Assert(alice2.FingerprintHex == alice.FingerprintHex, "secret ring round trip");

        // Verify the self-signatures we produced against our own verifier.
        bool certOk = false, bindOk = false;
        foreach (var p in PacketReader.ReadAll(alice.Encoded))
        {
            if (p.Tag != PacketTag.Signature) continue;
            var sig = PgpSignature.Parse(p.Body);
            if (sig.Type == SignatureType.PositiveCertification)
                certOk = sig.Verify(alicePub.Primary, PgpSignature.KeyMaterial(alicePub.Primary),
                    PgpSignature.UserIdMaterial(Encoding.UTF8.GetBytes("<alice@example.org>")));
            if (sig.Type == SignatureType.SubkeyBinding)
                bindOk = sig.Verify(alicePub.Primary, PgpSignature.KeyMaterial(alicePub.Primary),
                    PgpSignature.KeyMaterial(alicePub.Subkeys[0]));
        }
        Program.Assert(certOk, "self certification verifies");
        Program.Assert(bindOk, "subkey binding verifies");

        // Encrypt from Alice to Bob (and herself), decrypt as Bob and as Alice.
        byte[] text = Encoding.UTF8.GetBytes("Hello Bob, this is a chat message \u2014 with unicode.");
        var bobPub = PgpKeyRing.ParsePublic(bob.Encoded);
        byte[] msg = PgpMessage.EncryptAndSign(text, new[] { bobPub, alicePub }, alice.SigningKey);
        var r = PgpMessage.Decrypt(msg, bob, new[] { alicePub });
        Program.Assert(r.WasEncrypted && r.WasSigned && r.SignatureValid, "bob decrypts + verifies");
        Program.Assert(Encoding.UTF8.GetString(r.Plaintext) == Encoding.UTF8.GetString(text), "bob plaintext matches");
        Program.Assert(r.Signer != null && r.Signer.FingerprintHex == alice.FingerprintHex, "signer is alice");
        var r2 = PgpMessage.Decrypt(msg, alice, new PgpKeyRing[0]);
        Program.Assert(r2.WasEncrypted && r2.SignatureValid, "alice decrypts own copy, verifies own sig");

        // Wrong signer candidate: decrypts, but not verified.
        var carol = PgpSecretKeyRing.Generate("carol@example.org");
        var r3 = PgpMessage.Decrypt(msg, bob, new[] { PgpKeyRing.ParsePublic(carol.Encoded) });
        Program.Assert(r3.WasSigned && !r3.SignatureValid, "unknown signer not verified");

        // Not a recipient.
        bool threw = false;
        try { PgpMessage.Decrypt(msg, carol, null); } catch (PgpException) { threw = true; }
        Program.Assert(threw, "non-recipient cannot decrypt");

        // Armor round trip.
        string armored = Armor.Encode(Armor.Message, msg);
        var block = Armor.Decode(armored);
        Program.Assert(block != null && block.Type == Armor.Message, "armor type");
        Program.Assert(Convert.ToBase64String(block.Data) == Convert.ToBase64String(msg), "armor data round trip");

        // Passphrase (Autocrypt Setup Message) round trip.
        byte[] setup = PgpMessage.EncryptWithPassphrase(Encoding.UTF8.GetBytes("secret payload"), "1234-5678-9012-3456-7890-1234-5678-9012-3456");
        var rs = PgpMessage.DecryptWithPassphrase(setup, "1234-5678-9012-3456-7890-1234-5678-9012-3456");
        Program.Assert(Encoding.UTF8.GetString(rs.Plaintext) == "secret payload", "passphrase round trip");
        threw = false;
        try { PgpMessage.DecryptWithPassphrase(setup, "0000-0000-0000-0000-0000-0000-0000-0000-0000"); } catch (PgpException) { threw = true; }
        Program.Assert(threw, "wrong passphrase rejected");

        // SecureJoin v3: v6 SKESK + v2 SEIPD (AES-OCB), signed. Round trip through our own reader.
        byte[] v2 = PgpMessage.EncryptSymmetricV2(Encoding.UTF8.GetBytes("vc-pubkey body"), "securejoin/FP/AUTH", alice.SigningKey);
        var rv2 = PgpMessage.DecryptWithPassphrase(v2, "securejoin/FP/AUTH");
        Program.Assert(rv2.WasEncrypted && Encoding.UTF8.GetString(rv2.Plaintext) == "vc-pubkey body", "v2/OCB symmetric round trip");
        Program.Assert(rv2.WasSigned && rv2.TryVerify(alicePub), "v2/OCB signature verifies");
        threw = false;
        try { PgpMessage.DecryptWithPassphrase(v2, "securejoin/FP/WRONG"); } catch (PgpException) { threw = true; }
        Program.Assert(threw, "v2/OCB wrong secret rejected");

        // Tampering is detected.
        byte[] bad = (byte[])msg.Clone();
        bad[bad.Length - 30] ^= 1;
        threw = false;
        try { PgpMessage.Decrypt(bad, bob, new[] { alicePub }); } catch (PgpException) { threw = true; }
        Program.Assert(threw, "tampered ciphertext rejected");
    }
}
