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

// Outgoing messages: deltachat-core's mimefactory. Given a chat and a message it decides
// the recipients, whether to encrypt (every recipient has a key), builds the MIME
// structure of the chatmail spec, and for encrypted messages wraps the whole inner entity
// - with the Chat-* headers protected inside it - in PGP/MIME (RFC 3156):
//
//     multipart/encrypted; protocol="application/pgp-encrypted"
//       application/pgp-encrypted            "Version: 1"
//       application/octet-stream             armored PGP MESSAGE of:
//           <inner headers: Subject, Chat-*, Autocrypt-Gossip, ...>
//           text/plain  |  multipart/mixed (text + attachment)
//
// The outer message keeps only what the transport needs (From, To, Date, Message-ID,
// Chat-Version, the Autocrypt header) and "[...]" as its Subject.
using System;
using System.Collections.Generic;
using System.Text;
using DeltaChat.Core.Autocrypt;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Model;
using DeltaChat.Core.Pgp;

namespace DeltaChat.Core.Sync
{
    internal sealed class RenderedMail
    {
        public byte[] Bytes;
        public List<string> Recipients = new List<string>();
        public string RfcMsgId;
        public bool Encrypted;
    }

    internal sealed class MimeFactory
    {
        readonly DcContext ctx;

        public MimeFactory(DcContext ctx) { this.ctx = ctx; }

        // ---------------------------------------------------------- messages
        // extraHeaders: Chat-Group-Member-Added and friends; Secure-Join fields.
        // forcePlain: SecureJoin's vc-request must go out unencrypted.
        public RenderedMail BuildMessage(Chat chat, Msg msg, IList<KeyValuePair<string, string>> extraHeaders, bool forcePlain)
        {
            string self = ctx.SelfAddr;
            List<Contact> recipients = new List<Contact>();
            foreach (uint id in chat.Members)
            {
                if (id == ContactId.Self) continue;
                Contact c = ctx.GetContact(id);
                if (c != null && MailAddress.IsValid(c.Addr)) recipients.Add(c);
            }
            // The chat with oneself ("Saved Messages") has no other member.
            bool toSelfOnly = recipients.Count == 0 && chat.Type == ChatType.Single && chat.Members.Contains(ContactId.Self);

            // Encrypt when every recipient has a key. In a protected chat only verified
            // keys count; if one is missing the message is refused, as deltachat-core does.
            List<PgpKeyRing> encryptTo = new List<PgpKeyRing>();
            bool encrypt = !forcePlain && ctx.GetConfigBool("e2ee_enabled") && (recipients.Count > 0 || toSelfOnly);
            if (encrypt)
            {
                foreach (Contact c in recipients)
                {
                    PgpKeyRing ring = PeerstateRules.KeyForEncryption(ctx.Store.GetPeerstate(c.Addr), chat.IsProtected);
                    if (ring == null)
                    {
                        if (chat.IsProtected) throw new InvalidOperationException("No verified key for " + c.Addr + ".");
                        encrypt = false;
                        break;
                    }
                    encryptTo.Add(ring);
                }
            }
            if (encrypt)
            {
                if (ctx.SelfKey.GetEncryptionKey() == null) encrypt = false; else encryptTo.Add(ctx.SelfKey.Public);
            }

            // ------------------------------------------------ inner content
            List<MimeHeader> protectedHeaders = new List<MimeHeader>();
            string subject = SubjectFor(chat, msg);
            protectedHeaders.Add(new MimeHeader("Subject", MimeCodec.EncodeHeaderText(subject)));
            protectedHeaders.Add(new MimeHeader("Chat-Version", "1.0"));
            // Our own key goes inside the encrypted, signed part too, not only in the outer
            // header. Delta Chat 2.x trusts the sender's key only from here (the outer copy
            // is unauthenticated), so without it the peer never refreshes our key from
            // ordinary messages and can fall back to "encryption not set up for this chat".
            {
                byte[] ownKey = ctx.SelfPublicKey;
                if (encrypt && ownKey != null)
                    protectedHeaders.Add(new MimeHeader("Autocrypt", AutocryptHeader.Format(self, true, ownKey)));
            }
            if (chat.Type == ChatType.Group)
            {
                protectedHeaders.Add(new MimeHeader("Chat-Group-ID", chat.GrpId));
                protectedHeaders.Add(new MimeHeader("Chat-Group-Name", MimeCodec.EncodeHeaderText(chat.Name)));
            }
            if (!string.IsNullOrEmpty(msg.InReplyTo))
                protectedHeaders.Add(new MimeHeader("In-Reply-To", "<" + msg.InReplyTo + ">"));
            if (ctx.GetConfigBool("mdns_enabled") && !msg.IsInfo && !msg.Hidden)
                protectedHeaders.Add(new MimeHeader("Chat-Disposition-Notification-To", self));
            if (msg.IsForwarded) protectedHeaders.Add(new MimeHeader("Chat-Forwarded", "1"));
            if (msg.ViewType == ViewType.Voice) protectedHeaders.Add(new MimeHeader("Chat-Voice-Message", "1"));
            if (msg.ViewType == ViewType.Sticker) protectedHeaders.Add(new MimeHeader("Chat-Content", "sticker"));
            if (msg.Duration > 0) protectedHeaders.Add(new MimeHeader("Chat-Duration", msg.Duration.ToString()));
            if (extraHeaders != null)
                foreach (KeyValuePair<string, string> h in extraHeaders)
                    protectedHeaders.Add(new MimeHeader(h.Key, h.Value));

            // A profile picture travels inside the encrypted part as a header, once per
            // contact until it changes (Chat-User-Avatar).
            string avatarHeader = SelfAvatarHeaderValue(chat);
            if (avatarHeader != null) protectedHeaders.Add(new MimeHeader("Chat-User-Avatar", avatarHeader));

            // Gossip the keys of all recipients, in every encrypted message: in a group so
            // everyone can write to everyone, and in a 1:1 chat because current Delta Chat
            // reads the recipient's own key there as "this message was meant for you" and
            // ignores SecureJoin handshake steps that lack it.
            if (encrypt)
            {
                foreach (Contact c in recipients)
                {
                    Peerstate p = ctx.Store.GetPeerstate(c.Addr);
                    byte[] key = p == null ? null : (chat.IsProtected ? p.VerifiedKey : p.PublicKey ?? p.VerifiedKey ?? p.GossipKey);
                    if (key != null)
                        protectedHeaders.Add(new MimeHeader("Autocrypt-Gossip", AutocryptHeader.FormatGossip(c.Addr, key, p.VerifiedKey != null && Bytes.Equal(p.VerifiedKey, key))));
                }
            }

            string bodyText = BodyText(msg);
            MimeEntity content;
            MimeEntity textPart = MimeWriter.TextPart(bodyText);
            if (msg.HasFile)
            {
                byte[] data = ctx.Store.ReadBlob(msg.File) ?? new byte[0];
                string mime = string.IsNullOrEmpty(msg.FileMime) ? GuessMime(msg.FileName ?? msg.File) : msg.FileMime;
                MimeEntity filePart = MimeWriter.BinaryPart(data, mime, msg.FileName ?? msg.File, "attachment");
                content = MimeWriter.Multipart("mixed", textPart, filePart);
            }
            // A chatmail relay lets an unencrypted vc-request through only as a multipart
            // with exactly one text/plain part whose body is the step name, so the
            // plain protocol message takes that shape.
            else if (forcePlain) content = MimeWriter.Multipart("mixed", textPart);
            else content = textPart;

            // ---------------------------------------------------- envelope
            string mid = msg.RfcMsgId;
            if (string.IsNullOrEmpty(mid)) mid = CreateRfcMsgId(chat, self);
            RenderedMail r = new RenderedMail();
            r.RfcMsgId = mid;

            MimeEntity outer = new MimeEntity();
            outer.AddHeader("MIME-Version", "1.0");
            outer.AddHeader("From", new MailAddress(ctx.SelfName == self ? "" : ctx.SelfName, self).ToString());
            List<MailAddress> to = new List<MailAddress>();
            foreach (Contact c in recipients)
            {
                to.Add(new MailAddress("", c.Addr));
                r.Recipients.Add(c.Addr);
            }
            if (toSelfOnly)
            {
                to.Add(new MailAddress("", self));
                r.Recipients.Add(self);
            }
            outer.AddHeader("To", to.Count > 0 ? MailAddress.FormatList(to) : "\"hidden-recipients\": ;");
            if (ctx.GetConfigBool("bcc_self") && !toSelfOnly && !r.Recipients.Contains(self)) r.Recipients.Add(self);
            outer.AddHeader("Date", MimeCodec.FormatDate(DcContext.Now));
            outer.AddHeader("Message-ID", "<" + mid + ">");
            if (!string.IsNullOrEmpty(msg.InReplyTo)) outer.AddHeader("In-Reply-To", "<" + msg.InReplyTo + ">");
            outer.AddHeader("Chat-Version", "1.0");
            byte[] selfKey = ctx.SelfPublicKey;
            if (selfKey != null)
                outer.AddHeader("Autocrypt", AutocryptHeader.Format(self, true, selfKey));

            if (encrypt)
            {
                outer.AddHeader("Subject", "[...]");
                // The inner entity: the protected headers followed by the content.
                MimeEntity inner = content;
                inner.Headers.InsertRange(0, protectedHeaders);
                inner.Headers.Insert(0, new MimeHeader("Message-ID", "<" + mid + ">"));
                inner.Headers.Insert(0, new MimeHeader("From", new MailAddress("", self).ToString()));
                byte[] plain = MimeWriter.Render(inner);
                byte[] cipher = PgpMessage.EncryptAndSign(plain, encryptTo, ctx.SelfKey.SigningKey);
                string armored = Armor.Encode(Armor.Message, cipher);

                MimeEntity version = new MimeEntity();
                version.AddHeader("Content-Type", "application/pgp-encrypted");
                version.AddHeader("Content-Description", "PGP/MIME version identification");
                version.RawBody = Encoding.ASCII.GetBytes("Version: 1\r\n");

                MimeEntity payload = new MimeEntity();
                payload.AddHeader("Content-Type", "application/octet-stream; name=\"encrypted.asc\"");
                payload.AddHeader("Content-Description", "OpenPGP encrypted message");
                payload.AddHeader("Content-Disposition", "inline; filename=\"encrypted.asc\"");
                payload.RawBody = Encoding.ASCII.GetBytes(armored);

                MimeEntity enc = MimeWriter.Multipart("encrypted", "protocol=\"application/pgp-encrypted\"", version, payload);
                outer.Headers.AddRange(enc.Headers);
                outer.Parts = enc.Parts;
                r.Encrypted = true;
            }
            else
            {
                foreach (MimeHeader h in protectedHeaders)
                {
                    // Gossip and avatars are only ever sent encrypted.
                    if (h.Is("Autocrypt-Gossip") || h.Is("Chat-User-Avatar") || h.Is("Chat-Version")) continue;
                    outer.AddHeader(h.Name, h.Value);
                }
                outer.Headers.AddRange(content.Headers);
                outer.Parts = content.Parts;
                outer.RawBody = content.RawBody;
            }

            r.Bytes = MimeWriter.Render(outer);
            return r;
        }

        static string GuessMime(string name)
        {
            string ext = (System.IO.Path.GetExtension(name ?? "") ?? "").ToLowerInvariant();
            switch (ext)
            {
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".png": return "image/png";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                case ".mp4": return "video/mp4";
                case ".3gp": return "video/3gpp";
                case ".mp3": return "audio/mpeg";
                case ".m4a": return "audio/mp4";
                case ".aac": return "audio/aac";
                case ".ogg": case ".oga": return "audio/ogg";
                case ".opus": return "audio/opus";
                case ".wav": return "audio/wav";
                case ".pdf": return "application/pdf";
                case ".txt": return "text/plain";
                case ".vcf": return "text/vcard";
                case ".zip": return "application/zip";
                default: return "application/octet-stream";
            }
        }

        // Message from <name> / Re: ... / the group name, following the spec.
        string SubjectFor(Chat chat, Msg msg)
        {
            if (!string.IsNullOrEmpty(msg.Subject)) return msg.Subject;
            if (chat.Type == ChatType.Group)
                return string.IsNullOrEmpty(chat.LastSubject) ? chat.Name : "Re: " + StripRe(chat.LastSubject);
            if (!string.IsNullOrEmpty(chat.LastSubject)) return "Re: " + StripRe(chat.LastSubject);
            return "Message from " + ctx.SelfName;
        }

        internal static string StripRe(string s)
        {
            s = (s ?? "").Trim();
            while (s.Length > 3 && (s.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Fwd:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Fw:", StringComparison.OrdinalIgnoreCase)))
                s = s.Substring(s.IndexOf(':') + 1).Trim();
            return s;
        }

        // Quote lines, the text, the "-- " footer with the status text.
        string BodyText(Msg msg)
        {
            StringBuilder sb = new StringBuilder();
            if (msg.IsForwarded)
            {
                sb.Append("---------- Forwarded message ----------\r\nFrom: ").Append(string.IsNullOrEmpty(msg.OriginalSender) ? "Messenger" : msg.OriginalSender).Append("\r\n\r\n");
            }
            if (!string.IsNullOrEmpty(msg.QuoteText))
            {
                foreach (string line in msg.QuoteText.Replace("\r\n", "\n").Split('\n'))
                    sb.Append("> ").Append(line).Append("\r\n");
                sb.Append("\r\n");
            }
            sb.Append((msg.Text ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"));
            string status = ctx.GetConfig("selfstatus");
            if (!string.IsNullOrEmpty(status) && !msg.IsInfo && !msg.Hidden)
                sb.Append("\r\n\r\n-- \r\n").Append(status.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            sb.Append("\r\n");
            return sb.ToString();
        }

        // Gr.<group id>.<random>@domain for groups, Mr.<random>.<random>@domain otherwise.
        internal static string CreateRfcMsgId(Chat chat, string selfAddr)
        {
            int at = selfAddr.IndexOf('@');
            string domain = at >= 0 ? selfAddr.Substring(at + 1) : "localhost";
            if (chat != null && chat.Type == ChatType.Group && !string.IsNullOrEmpty(chat.GrpId))
                return "Gr." + chat.GrpId + "." + DcContext.RandomId(16) + "@" + domain;
            return "Mr." + DcContext.RandomId(16) + "." + DcContext.RandomId(16) + "@" + domain;
        }

        // base64:<jpeg> once per chat until the picture changes; "0" once after removal.
        string SelfAvatarHeaderValue(Chat chat)
        {
            string avatar = ctx.GetConfig("selfavatar");
            string sent = ctx.GetConfig("_avatar_sent_" + chat.Id);
            string current = string.IsNullOrEmpty(avatar) ? "0" : avatar;
            if (sent == current) return null;
            ctx.Store.SetConfig("_avatar_sent_" + chat.Id, current);
            if (current == "0") return sent == null ? null : "0";
            byte[] data = ctx.Store.ReadBlob(avatar);
            if (data == null || data.Length > 40000) return null;
            return "base64:" + Convert.ToBase64String(data);
        }

        // ------------------------------------------------------------- MDN
        // A read receipt, RFC 8098, encrypted when the sender's key is known.
        public RenderedMail BuildMdn(Msg msg, Contact sender)
        {
            string self = ctx.SelfAddr;
            RenderedMail r = new RenderedMail();
            r.Recipients.Add(sender.Addr);
            r.RfcMsgId = CreateRfcMsgId(null, self);

            MimeEntity text = MimeWriter.TextPart("The \"" + Preview(msg) + "\" message you sent was displayed on the screen of the recipient.\r\n\r\nThis is no guarantee the content was read.\r\n");
            MimeEntity report = new MimeEntity();
            report.AddHeader("Content-Type", "message/disposition-notification");
            report.RawBody = Encoding.ASCII.GetBytes(
                "Reporting-UA: DeltaChat W10M\r\n" +
                "Original-Recipient: rfc822;" + self + "\r\n" +
                "Final-Recipient: rfc822;" + self + "\r\n" +
                "Original-Message-ID: <" + msg.RfcMsgId + ">\r\n" +
                "Disposition: manual-action/MDN-sent-automatically; displayed\r\n");
            MimeEntity content = MimeWriter.Multipart("report", "report-type=disposition-notification", text, report);

            MimeEntity outer = new MimeEntity();
            outer.AddHeader("MIME-Version", "1.0");
            outer.AddHeader("From", self);
            outer.AddHeader("To", sender.Addr);
            outer.AddHeader("Date", MimeCodec.FormatDate(DcContext.Now));
            outer.AddHeader("Message-ID", "<" + r.RfcMsgId + ">");
            outer.AddHeader("In-Reply-To", "<" + msg.RfcMsgId + ">");
            outer.AddHeader("Chat-Version", "1.0");
            outer.AddHeader("Auto-Submitted", "auto-replied");
            byte[] selfKey = ctx.SelfPublicKey;
            if (selfKey != null) outer.AddHeader("Autocrypt", AutocryptHeader.Format(self, true, selfKey));

            PgpKeyRing ring = ctx.GetConfigBool("e2ee_enabled") ? PeerstateRules.KeyForEncryption(ctx.Store.GetPeerstate(sender.Addr), false) : null;
            if (ring != null && ctx.SelfKey.GetEncryptionKey() != null)
            {
                outer.AddHeader("Subject", "[...]");
                content.Headers.Insert(0, new MimeHeader("Subject", "Receipt Notification"));
                byte[] plain = MimeWriter.Render(content);
                byte[] cipher = PgpMessage.EncryptAndSign(plain, new[] { ring, ctx.SelfKey.Public }, ctx.SelfKey.SigningKey);
                WrapEncrypted(outer, Armor.Encode(Armor.Message, cipher));
                r.Encrypted = true;
            }
            else
            {
                outer.AddHeader("Subject", "Receipt Notification");
                outer.Headers.AddRange(content.Headers);
                outer.Parts = content.Parts;
            }
            r.Bytes = MimeWriter.Render(outer);
            return r;
        }

        static string Preview(Msg m)
        {
            string t = (m.Text ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            if (t.Length == 0 && m.HasFile) t = m.FileName ?? "file";
            return t.Length > 32 ? t.Substring(0, 32) + "..." : t;
        }

        internal static void WrapEncrypted(MimeEntity outer, string armored)
        {
            MimeEntity version = new MimeEntity();
            version.AddHeader("Content-Type", "application/pgp-encrypted");
            version.AddHeader("Content-Description", "PGP/MIME version identification");
            version.RawBody = Encoding.ASCII.GetBytes("Version: 1\r\n");
            MimeEntity payload = new MimeEntity();
            payload.AddHeader("Content-Type", "application/octet-stream; name=\"encrypted.asc\"");
            payload.AddHeader("Content-Description", "OpenPGP encrypted message");
            payload.AddHeader("Content-Disposition", "inline; filename=\"encrypted.asc\"");
            payload.RawBody = Encoding.ASCII.GetBytes(armored);
            MimeEntity enc = MimeWriter.Multipart("encrypted", "protocol=\"application/pgp-encrypted\"", version, payload);
            outer.Headers.AddRange(enc.Headers);
            outer.Parts = enc.Parts;
            outer.RawBody = null;
        }

        // ------------------------------------------------ SecureJoin v3
        // A symmetric SecureJoin handshake message (our vc-pubkey reply). The inner part
        // carries the Secure-Join headers and our own key in an Autocrypt header, is signed
        // by us, and is encrypted under the shared secret "securejoin/<fpr>/<auth>" - so the
        // joiner, who does not have our key yet, can decrypt it and verify our fingerprint.
        // Sent to hidden recipients like every SecureJoin message. See DeltaChat's
        // render_symm_encrypted_securejoin_message.
        public RenderedMail BuildSymmetricSecureJoin(string peerAddr, string step, string auth, string sharedSecret)
        {
            string self = ctx.SelfAddr;
            RenderedMail r = new RenderedMail();
            r.Recipients.Add(peerAddr);
            r.RfcMsgId = CreateRfcMsgId(null, self);

            MimeEntity inner = MimeWriter.TextPart("Secure-Join");
            inner.AddHeader("From", new MailAddress("", self).ToString());
            inner.AddHeader("Message-ID", "<" + r.RfcMsgId + ">");
            inner.AddHeader("Secure-Join", step);
            inner.AddHeader("Secure-Join-Auth", auth);
            byte[] selfKey = ctx.SelfPublicKey;
            if (selfKey != null) inner.AddHeader("Autocrypt", AutocryptHeader.Format(self, true, selfKey));

            byte[] plain = MimeWriter.Render(inner);
            byte[] cipher = PgpMessage.EncryptSymmetricV2(plain, sharedSecret, ctx.SelfKey.SigningKey);
            string armored = Armor.Encode(Armor.Message, cipher);

            MimeEntity outer = new MimeEntity();
            outer.AddHeader("MIME-Version", "1.0");
            outer.AddHeader("From", new MailAddress(ctx.SelfName == self ? "" : ctx.SelfName, self).ToString());
            outer.AddHeader("To", "\"hidden-recipients\": ;");
            outer.AddHeader("Date", MimeCodec.FormatDate(DcContext.Now));
            outer.AddHeader("Message-ID", "<" + r.RfcMsgId + ">");
            outer.AddHeader("Subject", "[...]");
            WrapEncrypted(outer, armored);
            r.Encrypted = true;
            r.Bytes = MimeWriter.Render(outer);
            return r;
        }

        // -------------------------------------------------------- reactions
        // RFC 9078: a text/plain part with Content-Disposition: reaction whose body is the
        // emoji, In-Reply-To the message reacted to. Sent encrypted when possible.
        public RenderedMail BuildReaction(Chat chat, Msg target, string reaction)
        {
            return BuildReactionMail(chat, target, reaction);
        }

        RenderedMail BuildReactionMail(Chat chat, Msg target, string reaction)
        {
            // Built by hand rather than through BuildMessage so the text part carries the
            // reaction disposition and no footer.
            string self = ctx.SelfAddr;
            List<Contact> recipients = new List<Contact>();
            foreach (uint id in chat.Members)
            {
                if (id == ContactId.Self) continue;
                Contact c = ctx.GetContact(id);
                if (c != null && MailAddress.IsValid(c.Addr)) recipients.Add(c);
            }
            RenderedMail r = new RenderedMail();
            r.RfcMsgId = CreateRfcMsgId(chat, self);
            List<PgpKeyRing> encryptTo = new List<PgpKeyRing>();
            bool encrypt = ctx.GetConfigBool("e2ee_enabled") && recipients.Count > 0;
            foreach (Contact c in recipients)
            {
                r.Recipients.Add(c.Addr);
                if (!encrypt) continue;
                PgpKeyRing ring = PeerstateRules.KeyForEncryption(ctx.Store.GetPeerstate(c.Addr), chat.IsProtected);
                if (ring == null) encrypt = false; else encryptTo.Add(ring);
            }
            if (recipients.Count == 0) r.Recipients.Add(self);
            if (encrypt) encryptTo.Add(ctx.SelfKey.Public);

            MimeEntity text = MimeWriter.TextPart(reaction);
            text.AddHeader("Content-Disposition", "reaction");
            List<MimeHeader> prot = new List<MimeHeader>();
            prot.Add(new MimeHeader("Subject", "Re: " + StripRe(string.IsNullOrEmpty(chat.LastSubject) ? "Message from " + ctx.SelfName : chat.LastSubject)));
            prot.Add(new MimeHeader("Chat-Version", "1.0"));
            prot.Add(new MimeHeader("In-Reply-To", "<" + target.RfcMsgId + ">"));
            if (chat.Type == ChatType.Group)
            {
                prot.Add(new MimeHeader("Chat-Group-ID", chat.GrpId));
                prot.Add(new MimeHeader("Chat-Group-Name", MimeCodec.EncodeHeaderText(chat.Name)));
            }

            MimeEntity outer = new MimeEntity();
            outer.AddHeader("MIME-Version", "1.0");
            outer.AddHeader("From", new MailAddress("", self).ToString());
            List<MailAddress> to = new List<MailAddress>();
            foreach (string a in r.Recipients) to.Add(new MailAddress("", a));
            outer.AddHeader("To", MailAddress.FormatList(to));
            outer.AddHeader("Date", MimeCodec.FormatDate(DcContext.Now));
            outer.AddHeader("Message-ID", "<" + r.RfcMsgId + ">");
            outer.AddHeader("In-Reply-To", "<" + target.RfcMsgId + ">");
            outer.AddHeader("Chat-Version", "1.0");
            byte[] selfKey = ctx.SelfPublicKey;
            if (selfKey != null) outer.AddHeader("Autocrypt", AutocryptHeader.Format(self, true, selfKey));

            if (encrypt)
            {
                outer.AddHeader("Subject", "[...]");
                text.Headers.InsertRange(0, prot);
                byte[] cipher = PgpMessage.EncryptAndSign(MimeWriter.Render(text), encryptTo, ctx.SelfKey.SigningKey);
                WrapEncrypted(outer, Armor.Encode(Armor.Message, cipher));
                r.Encrypted = true;
            }
            else
            {
                foreach (MimeHeader h in prot) if (!h.Is("Chat-Version")) outer.AddHeader(h.Name, h.Value);
                outer.Headers.AddRange(text.Headers);
                outer.RawBody = text.RawBody;
            }
            r.Bytes = MimeWriter.Render(outer);
            return r;
        }
    }
}
