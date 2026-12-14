using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeltaChat.Core;
using DeltaChat.Core.Autocrypt;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Pgp;

// Decrypts and dumps one raw message (as saved by a mail client) using the account in dataDir;
// handy when a peer sends something this implementation does not understand.
static class Inspect
{
    public static void Run(string dataDir, string emlPath)
    {
        var ctx = new DcContext(dataDir, new DesktopConnectionFactory());
        ctx.Open();
        byte[] raw = File.ReadAllBytes(emlPath);
        var outer = MimeParser.Parse(raw);
        Console.WriteLine("From: " + outer.Header("From"));
        AutocryptHeader ah = null;
        foreach (var v in outer.AllHeaders("Autocrypt")) { ah = AutocryptHeader.Parse(v); Console.WriteLine("autocrypt parsed: " + (ah != null) + (ah != null ? " fpr " + ah.Key.FingerprintHex + " algo " + ah.Key.Primary.Algorithm + " subkeys " + ah.Key.Subkeys.Count : "")); }
        var enc = outer.FirstPart("multipart", "encrypted");
        var payload = enc.Parts[1];
        var block = Armor.Decode(Charsets.Latin1(payload.DecodedBody, 0, payload.DecodedBody.Length));
        Console.WriteLine("armor data " + block.Data.Length);
        foreach (var p in PacketReader.ReadAll(block.Data)) Console.WriteLine("  outer packet " + p.Tag + " len " + p.Body.Length);
        var own = ctx.SelfKey;
        var r = PgpMessage.Decrypt(block.Data, own, new List<PgpKeyRing>());
        Console.WriteLine("decrypted " + r.Plaintext.Length + " signed=" + r.WasSigned + " valid=" + r.SignatureValid);
        Console.WriteLine("---- plaintext head ----");
        Console.WriteLine(Encoding.UTF8.GetString(r.Plaintext).Substring(0, Math.Min(900, r.Plaintext.Length)));
        // Dig into the inner packets by re-doing the decrypt steps by hand via a hook: parse
        // the plaintext container through a helper exposed for debugging.
        var pm = DeltaChat.Core.Sync.ParsedMail.Parse(ctx, raw);
        Console.WriteLine("ParsedMail: encrypted=" + pm.Encrypted + " valid=" + pm.SignatureValid + " autocrypt=" + (pm.Autocrypt != null ? pm.Autocrypt.Key.FingerprintHex : "none") + " err=" + pm.DecryptError);
        PgpDebug.Inspect(block.Data, own, pm.Autocrypt != null ? pm.Autocrypt.Key : null);
    }
}
