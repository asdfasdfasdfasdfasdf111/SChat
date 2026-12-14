using System;
using System.IO;
using System.Text;
using DeltaChat.Core.Pgp;

// Writes a freshly generated key pair to disk, armored, for checking with GnuPG.
static class KeyTools
{
    public static void Run(string dir)
    {
        var ring = PgpSecretKeyRing.Generate("keytest@example.org");
        File.WriteAllText(Path.Combine(dir, "pub.asc"), Armor.Encode(Armor.PublicKey, ring.Encoded));
        File.WriteAllText(Path.Combine(dir, "sec.asc"), Armor.Encode(Armor.PrivateKey, ring.EncodedSecret));
        // and an encrypted+signed message to that key
        byte[] msg = PgpMessage.EncryptAndSign(Encoding.UTF8.GetBytes("hello gnupg\n"), new[] { ring.Public }, ring.SigningKey);
        File.WriteAllText(Path.Combine(dir, "msg.asc"), Armor.Encode(Armor.Message, msg));
        Console.WriteLine("fpr " + ring.FingerprintHex);
    }

    // Decrypts a message GnuPG produced for the key in sec.asc.
    public static void Decrypt(string dir)
    {
        var sec = PgpSecretKeyRing.ParseSecret(Armor.Decode(File.ReadAllText(Path.Combine(dir, "sec.asc"))).Data);
        var block = Armor.Decode(File.ReadAllText(Path.Combine(dir, "gpgmsg.asc")));
        var r = PgpMessage.Decrypt(block.Data, sec, new[] { sec.Public });
        Console.WriteLine("encrypted=" + r.WasEncrypted + " signed=" + r.WasSigned + " valid=" + r.SignatureValid + " text=" + Encoding.UTF8.GetString(r.Plaintext).Trim());
    }
}
