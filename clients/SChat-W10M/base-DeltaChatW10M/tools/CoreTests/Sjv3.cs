// sjv3 <file.eml> <shared-secret>
// Decrypts a SecureJoin v3 symmetric handshake message (OpenPGP v6 SKESK + v2 SEIPD / OCB)
// with a password of the form "securejoin/<inviter-fpr>/<auth>", to check our AEAD path
// against a message produced by genuine Delta Chat.
using System;
using System.IO;
using System.Text;
using DeltaChat.Core.Pgp;

static class Sjv3
{
    public static void Run(string emlPath, string secret)
    {
        string text = File.ReadAllText(emlPath);
        int b = text.IndexOf("-----BEGIN PGP MESSAGE-----", StringComparison.Ordinal);
        int e = text.IndexOf("-----END PGP MESSAGE-----", StringComparison.Ordinal);
        if (b < 0 || e < 0) { Console.WriteLine("no PGP MESSAGE block"); return; }
        string armored = text.Substring(b, e - b + "-----END PGP MESSAGE-----".Length);
        Armor.Block block = Armor.Decode(armored);
        Console.WriteLine("armored payload bytes: " + block.Data.Length);
        Console.WriteLine("shared secret: " + secret);
        try
        {
            DecryptResult r = PgpMessage.DecryptWithPassphrase(block.Data, secret);
            Console.WriteLine("WasEncrypted=" + r.WasEncrypted + " WasSigned=" + r.WasSigned + " SignatureValid=" + r.SignatureValid);
            string inner = Encoding.UTF8.GetString(r.Plaintext);
            Console.WriteLine("---- decrypted inner MIME (first 800 bytes) ----");
            Console.WriteLine(inner.Length > 800 ? inner.Substring(0, 800) : inner);
        }
        catch (Exception ex) { Console.WriteLine("DECRYPT FAILED: " + ex.GetType().Name + ": " + ex.Message); }
    }
}
