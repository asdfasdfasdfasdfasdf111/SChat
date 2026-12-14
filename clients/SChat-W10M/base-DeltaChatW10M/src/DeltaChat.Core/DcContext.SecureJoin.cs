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

// dc_get_securejoin_qr, dc_check_qr, dc_join_securejoin - the calls behind the plugin's
// two menu items - and the Autocrypt Setup Message (dc_initiate_key_transfer,
// dc_continue_key_transfer) for bringing an existing identity onto the phone.
using System;
using System.Collections.Generic;
using System.Text;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Model;
using DeltaChat.Core.Pgp;
using DeltaChat.Core.Sync;

namespace DeltaChat.Core
{
    public sealed partial class DcContext
    {
        // "Copy QR to chat with me": chatId 0 for a contact code, a group's id for an invite.
        public string GetSecurejoinQr(uint chatId)
        {
            return SecureJoin.GetQr(chatId);
        }

        public QrInfo CheckQr(string qr)
        {
            lock (SyncRoot) return SecureJoin.CheckQr(qr);
        }

        // "Add chat using QR code": returns the chat, 0 if the code was not usable.
        public uint JoinSecurejoin(string qr)
        {
            uint id = SecureJoin.Join(qr);
            if (id != 0) InterruptSmtp();
            return id;
        }

        // ----------------------------------------------------- key transfer
        // Sends an Autocrypt Setup Message to oneself and returns the setup code to type
        // on the other device. Null if it could not be built.
        public string InitiateKeyTransfer()
        {
            using (Lock())
            {
                PgpSecretKeyRing key = SelfKey;
                if (key == null) return null;
                string code = CreateSetupCode();
                string armoredKey = Armor.Encode(Armor.PrivateKey, key.EncodedSecret);
                byte[] encrypted = PgpMessage.EncryptWithPassphrase(Encoding.UTF8.GetBytes(armoredKey), code);
                List<KeyValuePair<string, string>> headers = new List<KeyValuePair<string, string>>();
                headers.Add(new KeyValuePair<string, string>("Passphrase-Format", "numeric9x4"));
                headers.Add(new KeyValuePair<string, string>("Passphrase-Begin", code.Substring(0, 2)));
                string armored = Armor.Encode(Armor.Message, encrypted, headers);

                string html = "<!DOCTYPE html>\r\n<html><head><title>Autocrypt Setup Message</title></head><body>\r\n" +
                    "<h1>Autocrypt Setup Message</h1>\r\n<p>This is the Autocrypt Setup Message used to transfer your end-to-end setup between clients.</p>\r\n" +
                    "<p>To decrypt and use your setup, open the message in an Autocrypt-compliant client and enter the setup code presented on the generating device.</p>\r\n" +
                    "<pre>\r\n" + armored + "</pre>\r\n</body></html>\r\n";

                string self = SelfAddr;
                RenderedMail r = new RenderedMail();
                r.Recipients.Add(self);
                r.RfcMsgId = MimeFactory.CreateRfcMsgId(null, self);
                MimeEntity text = MimeWriter.TextPart("This is the Autocrypt Setup Message used to transfer your key between clients.\r\n\r\nTo decrypt and use your key, open the message in an Autocrypt-compliant client and enter the setup code presented on the generating device.\r\n");
                MimeEntity attachment = MimeWriter.BinaryPart(Encoding.UTF8.GetBytes(html), "application/autocrypt-setup", "autocrypt-setup-message.html", "attachment");
                MimeEntity content = MimeWriter.Multipart("mixed", text, attachment);
                MimeEntity outer = new MimeEntity();
                outer.AddHeader("MIME-Version", "1.0");
                outer.AddHeader("From", self);
                outer.AddHeader("To", self);
                outer.AddHeader("Subject", "Autocrypt Setup Message");
                outer.AddHeader("Date", MimeCodec.FormatDate(Now));
                outer.AddHeader("Message-ID", "<" + r.RfcMsgId + ">");
                outer.AddHeader("Autocrypt-Setup-Message", "v1");
                outer.Headers.AddRange(content.Headers);
                outer.Parts = content.Parts;
                r.Bytes = MimeWriter.Render(outer);
                EnqueueJob(0, r, "setup");
                Info("Autocrypt Setup Message queued.");
                return code;
            }
        }

        // 36 digits in nine groups of four, as Autocrypt specifies.
        static string CreateSetupCode()
        {
            byte[] rnd = PgpCrypto.Random(36);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 36; i++)
            {
                if (i > 0 && i % 4 == 0) sb.Append('-');
                sb.Append((char)('0' + rnd[i] % 10));
            }
            return sb.ToString();
        }

        // The digits, regrouped: what deltachat-core's normalize_setup_code does.
        public static string NormalizeSetupCode(string s)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in s ?? "")
            {
                if (c < '0' || c > '9') continue;
                sb.Append(c);
                // A dash after every fourth digit, eight of them for nine groups.
                if (sb.Length % 5 == 4 && sb.Length < 44) sb.Append('-');
            }
            return sb.ToString().TrimEnd('-');
        }

        // Imports the key from a received setup message with the code shown on the
        // other device. Returns true when the key was replaced.
        public bool ContinueKeyTransfer(uint msgId, string setupCode)
        {
            using (Lock())
            {
                Msg m = Store.GetMsg(msgId);
                if (m == null || !m.IsSetupMessage || !m.HasFile) { Error("Not a setup message."); return false; }
                byte[] file = Store.ReadBlob(m.File);
                if (file == null) { Error("Setup message file missing."); return false; }
                string text = Encoding.UTF8.GetString(file, 0, file.Length);
                try
                {
                    Armor.Block block = Armor.Decode(text);
                    if (block == null) { Error("No PGP message in the setup file."); return false; }
                    string code = NormalizeSetupCode(setupCode);
                    DecryptResult r = PgpMessage.DecryptWithPassphrase(block.Data, code);
                    string inner = Encoding.UTF8.GetString(r.Plaintext, 0, r.Plaintext.Length);
                    Armor.Block keyBlock = Armor.Decode(inner);
                    byte[] keyData = keyBlock != null ? keyBlock.Data : r.Plaintext;
                    PgpSecretKeyRing ring = PgpSecretKeyRing.ParseSecret(keyData);
                    if (ring.Locked) ring.Unlock("");
                    SetSelfKey(ring);
                    Info("Key imported from setup message: " + ring.FingerprintHex);
                    Emit(DcEventId.ImexProgress, 1000, 0);
                    return true;
                }
                catch (PgpException e)
                {
                    Error("Bad setup code: " + e.Message);
                    return false;
                }
                catch (Exception e)
                {
                    Error("Setup message could not be read: " + e.Message);
                    return false;
                }
            }
        }
    }
}
