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

// receive_imf: what happens to a message once it is fetched. Peer state is updated from
// the Autocrypt header, the sender and recipients become contacts, the group id (header
// or Gr. message id) or the sender picks the chat - creating it as a contact request
// when the sender is unknown - and the message is stored, unless it was a receipt, a
// reaction, an edit or deletion request, or SecureJoin traffic, which change other
// messages instead.
using System;
using System.Collections.Generic;
using System.Text;
using DeltaChat.Core.Autocrypt;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Model;
using DeltaChat.Core.Pgp;

namespace DeltaChat.Core.Sync
{
    internal sealed class Receiver
    {
        readonly DcContext ctx;

        public Receiver(DcContext ctx) { this.ctx = ctx; }

        // Returns true when the message was handled (stored or acted on); false when it
        // was skipped. Either way the caller records the UID as seen.
        // Test harnesses set this to keep a copy of everything fetched.
        internal Action<long, byte[]> DebugRawMail;

        public bool ReceiveImf(byte[] raw, long serverUid, string folder, bool seenOnServer)
        {
            if (DebugRawMail != null) DebugRawMail(serverUid, raw);
            ParsedMail pm;
            try { pm = ParsedMail.Parse(ctx, raw); }
            catch (Exception e)
            {
                ctx.Warn("Unparseable message (uid " + serverUid + "): " + e.Message);
                return false;
            }
            using (ctx.Lock())
            {
                return Process(pm, raw, serverUid, folder, seenOnServer);
            }
        }

        bool Process(ParsedMail pm, byte[] raw, long serverUid, string folder, bool seenOnServer)
        {
            string self = ctx.SelfAddr;
            if (pm.From == null || !MailAddress.IsValid(pm.From.Addr))
            {
                ctx.Info("Message without a usable From, skipped.");
                return false;
            }
            bool outgoing = pm.From.Addr == self;

            if (string.IsNullOrEmpty(pm.RfcMsgId))
                pm.RfcMsgId = "Gen." + Bytes.ToHex(PgpCrypto.Sha1(raw)).Substring(0, 24) + "@localhost";

            // Already known: a copy of our own message coming back (bcc_self, the Sent
            // folder), or a re-delivery.
            Msg existing = ctx.Store.FindByRfcMsgId(pm.RfcMsgId);
            if (existing != null)
            {
                if (existing.ServerUid == 0 && existing.ChatId != ChatId.Trash)
                {
                    existing.ServerUid = serverUid;
                    existing.ServerFolder = folder;
                    ctx.Store.MsgChanged(existing);
                }
                return true;
            }

            DateTime sent = pm.Date;

            // --------------------------------------------------- peer state
            if (!outgoing)
            {
                Peerstate p = ctx.Store.GetPeerstate(pm.From.Addr);
                if (pm.Autocrypt != null)
                {
                    if (p == null) p = new Peerstate { Addr = pm.From.Addr };
                    if (PeerstateRules.ApplyHeader(p, pm.Autocrypt, sent)) ctx.Store.PutPeerstate(p);
                    else ctx.Store.PutPeerstate(p);
                }
                else if (p != null && PeerstateRules.ApplyNoHeader(p, sent)) ctx.Store.PutPeerstate(p);
            }

            // ------------------------------------------------------ contacts
            uint fromId = outgoing ? ContactId.Self
                : ctx.AddOrLookupContact(pm.From.Name, pm.From.Addr, pm.IsChatMessage ? ContactOrigin.IncomingReplyTo : ContactOrigin.IncomingUnknownFrom, false);
            if (fromId == 0) return false;

            List<uint> toIds = new List<uint>();
            bool selfIsRecipient = outgoing;
            foreach (MailAddress a in pm.Recipients)
            {
                if (a.Addr == self) { selfIsRecipient = true; continue; }
                uint id = ctx.AddOrLookupContact(a.Name, a.Addr,
                    outgoing ? ContactOrigin.OutgoingTo : pm.IsChatMessage ? ContactOrigin.IncomingTo : ContactOrigin.IncomingUnknownTo, false);
                if (id != 0 && !toIds.Contains(id)) toIds.Add(id);
            }

            // Gossip: keys of the other members, from inside an encrypted, signed message.
            if (!outgoing && pm.Gossip.Count > 0)
            {
                HashSet<string> recipientAddrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (MailAddress a in pm.Recipients) recipientAddrs.Add(a.Addr);
                foreach (AutocryptHeader g in pm.Gossip)
                {
                    if (g.Addr == self || !recipientAddrs.Contains(g.Addr)) continue;
                    Peerstate gp = ctx.Store.GetPeerstate(g.Addr) ?? new Peerstate { Addr = g.Addr };
                    if (PeerstateRules.ApplyGossip(gp, g, sent) || gp.LastSeen == DateTime.MinValue) ctx.Store.PutPeerstate(gp);
                }
            }

            // The sender's footer is their status line.
            if (!outgoing && pm.IsChatMessage)
            {
                Contact sender = ctx.GetContact(fromId);
                if (sender != null && pm.Footer != null && sender.Status != pm.Footer)
                {
                    sender.Status = pm.Footer;
                    ctx.Store.PutContact(sender);
                }
                if (sender != null && pm.Encrypted && pm.SignatureValid) ApplyUserAvatar(pm, sender);
            }

            // --------------------------------------------------- special forms
            if (pm.IsMdn)
            {
                HandleMdn(pm, fromId);
                return true;
            }

            string secureJoin = pm.Header("Secure-Join");
            if (!string.IsNullOrEmpty(secureJoin) && !outgoing)
            {
                if (ctx.SecureJoin.HandleIncoming(pm, fromId, secureJoin.Trim())) return true;
            }

            if (pm.IsReaction)
            {
                HandleReaction(pm, fromId);
                return true;
            }

            string editMid = StripAngle(pm.Header("Chat-Edit"));
            if (!string.IsNullOrEmpty(editMid))
            {
                HandleEdit(pm, fromId, editMid);
                return true;
            }
            string deleteMid = StripAngle(pm.Header("Chat-Delete"));
            if (!string.IsNullOrEmpty(deleteMid))
            {
                HandleDelete(pm, fromId, deleteMid);
                return true;
            }

            // ---------------------------------------------- classic mail filter
            if (!pm.IsChatMessage && !pm.IsSetupMessage && !outgoing)
            {
                int show = ctx.GetConfigInt("show_emails");
                if (show == 0) { ctx.Info("Non-chat mail from " + pm.From.Addr + " skipped."); return false; }
                if (show == 1)
                {
                    Contact sender = ctx.GetContact(fromId);
                    uint chatWith = ctx.GetChatIdByContactId(fromId);
                    Chat existingChat = chatWith == 0 ? null : ctx.GetChat(chatWith);
                    bool accepted = existingChat != null && existingChat.Blocked == Blocked.Not;
                    if (!accepted && (sender == null || sender.Origin < ContactOrigin.CreateChat)) return false;
                }
            }

            // ---------------------------------------------------------- chat
            Contact fromContact = ctx.GetContact(fromId);
            if (fromContact != null && fromContact.Blocked && !outgoing) return false;

            Chat chat = null;
            bool createdAsRequest = false;
            string grpid = pm.GroupId;
            if (!string.IsNullOrEmpty(grpid))
                chat = ResolveGroup(pm, grpid, fromId, toIds, outgoing, selfIsRecipient, sent, out createdAsRequest);

            if (chat == null)
            {
                uint partner;
                if (outgoing) partner = toIds.Count > 0 ? toIds[0] : ContactId.Self;
                else partner = fromId;
                if (pm.IsSetupMessage) partner = ContactId.Self;
                uint chatId = ctx.GetChatIdByContactId(partner);
                if (chatId != 0) chat = ctx.GetChat(chatId);
                else
                {
                    Contact pc = ctx.GetContact(partner);
                    if (pc == null) return false;
                    Blocked blocked = Blocked.Not;
                    if (!outgoing && partner != ContactId.Self && pc.Origin < ContactOrigin.CreateChat) blocked = Blocked.Request;
                    if (partner == ContactId.Self && pc.Origin < ContactOrigin.CreateChat) { }
                    chatId = ctx.CreateSingleChat(pc, blocked);
                    chat = ctx.GetChat(chatId);
                    createdAsRequest = blocked == Blocked.Request;
                }
            }
            if (chat == null) return false;

            if (!outgoing && chat.Type == ChatType.Single && chat.Blocked == Blocked.Request && fromContact != null && fromContact.Origin >= ContactOrigin.CreateChat)
            {
                chat.Blocked = Blocked.Not;
                ctx.Store.PutChat(chat);
            }

            // -------------------------------------------------------- message
            Msg m = new Msg
            {
                Id = ctx.Store.NextMsgId(),
                ChatId = chat.Id,
                FromId = fromId,
                Timestamp = sent,
                TimestampRcvd = DcContext.Now,
                RfcMsgId = pm.RfcMsgId,
                InReplyTo = pm.InReplyTo,
                Subject = pm.Subject,
                IsEncrypted = pm.Encrypted,
                IsSigned = pm.Encrypted && pm.SignatureValid,
                IsForwarded = pm.IsForwarded,
                OriginalSender = pm.ForwardedFrom,
                ServerUid = serverUid,
                ServerFolder = folder,
                MdnRequested = !outgoing && pm.MdnTo != null && pm.IsChatMessage,
            };
            m.State = outgoing ? MsgState.OutDelivered : seenOnServer ? MsgState.InSeen : MsgState.InFresh;

            string text = pm.Text;
            if (pm.DecryptError != null && !pm.Encrypted)
            {
                text = "[This message cannot be decrypted: " + pm.DecryptError + "]";
                m.Error = pm.DecryptError;
            }
            else if (!pm.IsChatMessage && pm.Subject.Length > 0 && !pm.IsSetupMessage)
            {
                // Classic mail: the subject is part of what was said.
                string subj = MimeFactory.StripRe(pm.Subject);
                if (subj.Length > 0 && !text.StartsWith(subj, StringComparison.OrdinalIgnoreCase))
                    text = subj + (text.Length > 0 ? " – " + text : "");
            }

            // A quote: leading "> " lines answering a known message.
            if (!string.IsNullOrEmpty(pm.InReplyTo) && text.StartsWith(">", StringComparison.Ordinal))
            {
                Msg quoted = ctx.Store.FindByRfcMsgId(pm.InReplyTo);
                StringBuilder q = new StringBuilder();
                string[] lines = text.Split('\n');
                int i = 0;
                for (; i < lines.Length && lines[i].StartsWith(">", StringComparison.Ordinal); i++)
                {
                    string l = lines[i].Substring(1);
                    if (l.StartsWith(" ", StringComparison.Ordinal)) l = l.Substring(1);
                    if (q.Length > 0) q.Append('\n');
                    q.Append(l);
                }
                if (i < lines.Length || quoted != null)
                {
                    m.QuoteText = q.ToString();
                    if (quoted != null) m.QuoteMsgId = quoted.Id;
                    text = string.Join("\n", lines, i, lines.Length - i).Trim();
                }
            }

            if (pm.IsSetupMessage)
            {
                m.IsSetupMessage = true;
                m.ViewType = ViewType.File;
                text = "This is the Autocrypt Setup Message used to transfer your key between devices.\n\nTo decrypt and use your key, open the message and enter the setup code shown on the other device.";
                if (pm.SetupMessageText != null)
                {
                    m.File = ctx.Store.WriteBlob("autocrypt-setup-message.html", Encoding.UTF8.GetBytes(pm.SetupMessageText));
                    m.FileName = "autocrypt-setup-message.html";
                    m.FileMime = "application/autocrypt-setup";
                }
                m.MdnRequested = false;
            }

            // Group avatar: an attachment named by the header, or "0" to remove.
            string groupAvatar = pm.Header("Chat-Group-Avatar");
            MimeEntity avatarPart = null;
            if (chat.Type == ChatType.Group && !string.IsNullOrEmpty(groupAvatar))
            {
                if (groupAvatar.Trim() == "0") { chat.Avatar = null; ctx.Store.PutChat(chat); ctx.Emit(DcEventId.ChatModified, chat.Id, 0); }
                else
                {
                    foreach (MimeEntity a in pm.Attachments)
                        if (string.Equals(a.FileName, groupAvatar.Trim(), StringComparison.OrdinalIgnoreCase) || a.ContentType == "image") { avatarPart = a; break; }
                    if (avatarPart != null)
                    {
                        chat.Avatar = ctx.Store.WriteBlob("group-avatar-" + chat.Id + System.IO.Path.GetExtension(avatarPart.FileName ?? ".jpg"), avatarPart.DecodedBody);
                        ctx.Store.PutChat(chat);
                        ctx.Emit(DcEventId.ChatModified, chat.Id, 0);
                    }
                }
            }

            m.Text = text;
            List<Msg> extraMsgs = new List<Msg>();
            bool first = true;
            foreach (MimeEntity a in pm.Attachments)
            {
                if (a == avatarPart) continue;
                Msg target = m;
                if (!first)
                {
                    target = new Msg
                    {
                        Id = ctx.Store.NextMsgId(),
                        ChatId = chat.Id,
                        FromId = fromId,
                        Timestamp = sent,
                        TimestampRcvd = DcContext.Now,
                        RfcMsgId = pm.RfcMsgId + "-" + extraMsgs.Count,
                        State = m.State,
                        IsEncrypted = m.IsEncrypted,
                        IsSigned = m.IsSigned,
                        ServerUid = serverUid,
                        ServerFolder = folder,
                    };
                    extraMsgs.Add(target);
                }
                first = false;
                AttachFile(target, a, pm);
            }
            if (m.HasFile && string.IsNullOrEmpty(m.Text) && !pm.IsChatMessage && pm.Subject.Length > 0) m.Text = pm.Subject;
            if (string.IsNullOrEmpty(m.Text) && !m.HasFile && !m.IsSetupMessage)
            {
                if (pm.Encrypted || pm.IsChatMessage) return true;     // empty protocol message, nothing to show
                m.Text = pm.Subject.Length > 0 ? pm.Subject : "[Empty message]";
            }
            if (pm.IsChatMessage && pm.Header("Chat-Content") == "sticker" && m.ViewType == ViewType.Image) m.ViewType = ViewType.Sticker;
            if (pm.Header("Chat-Voice-Message") != null && m.HasFile) m.ViewType = ViewType.Voice;
            int dur;
            if (int.TryParse(pm.Header("Chat-Duration") ?? "", out dur)) m.Duration = dur;

            ctx.Store.AddMsg(m);
            foreach (Msg x in extraMsgs) ctx.Store.AddMsg(x);

            if (!m.IsInfo && !pm.IsSetupMessage && pm.Subject.Length > 0)
            {
                chat.LastSubject = pm.Subject;
                ctx.Store.PutChat(chat);
            }

            ctx.Emit(DcEventId.MsgsChanged, chat.Id, m.Id);
            if (!outgoing && m.State == MsgState.InFresh)
            {
                ctx.Emit(DcEventId.IncomingMsg, chat.Id, m.Id);
                foreach (Msg x in extraMsgs) ctx.Emit(DcEventId.IncomingMsg, chat.Id, x.Id);
            }
            ctx.Emit(DcEventId.ChatlistItemChanged, chat.Id, 0);
            ctx.Emit(DcEventId.ChatlistChanged, 0, 0);
            return true;
        }

        static string StripAngle(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            if (s.StartsWith("<", StringComparison.Ordinal) && s.EndsWith(">", StringComparison.Ordinal)) s = s.Substring(1, s.Length - 2);
            return s;
        }

        void AttachFile(Msg m, MimeEntity a, ParsedMail pm)
        {
            byte[] data = a.DecodedBody;
            string name = a.FileName;
            string mime = a.MediaType;
            if (a.IsMessage) { mime = "message/rfc822"; data = a.RawBody ?? data; if (name == null) name = "message.eml"; }
            if (string.IsNullOrEmpty(name))
            {
                string ext = ExtensionFor(mime);
                name = (a.ContentType == "image" ? "image" : a.ContentType == "audio" ? "audio" : a.ContentType == "video" ? "video" : "file") + ext;
            }
            m.File = ctx.Store.WriteBlob(name, data);
            m.FileName = name;
            m.FileMime = mime;
            m.FileBytes = data.Length;
            m.ViewType = DcContext.ViewTypeFor(mime, name);
            if (pm.Header("Chat-Voice-Message") != null && m.ViewType == ViewType.Audio) m.ViewType = ViewType.Voice;
        }

        static string ExtensionFor(string mime)
        {
            switch ((mime ?? "").ToLowerInvariant())
            {
                case "image/jpeg": return ".jpg";
                case "image/png": return ".png";
                case "image/gif": return ".gif";
                case "image/webp": return ".webp";
                case "video/mp4": return ".mp4";
                case "audio/mpeg": return ".mp3";
                case "audio/ogg": return ".ogg";
                case "audio/opus": return ".opus";
                case "audio/aac": return ".aac";
                case "audio/mp4": return ".m4a";
                case "application/pdf": return ".pdf";
                case "text/vcard": return ".vcf";
                default: return ".bin";
            }
        }

        // ---------------------------------------------------------- groups
        Chat ResolveGroup(ParsedMail pm, string grpid, uint fromId, List<uint> toIds, bool outgoing, bool selfIsRecipient, DateTime sent, out bool createdAsRequest)
        {
            createdAsRequest = false;
            Chat chat = null;
            foreach (Chat c in ctx.Store.Chats.Values)
                if (c.Type == ChatType.Group && c.GrpId == grpid) { chat = c; break; }

            string groupName = pm.HeaderText("Chat-Group-Name");
            string memberAdded = MailAddress.Normalize(pm.Header("Chat-Group-Member-Added"));
            string memberRemoved = MailAddress.Normalize(pm.Header("Chat-Group-Member-Removed"));
            string nameChanged = pm.HeaderText("Chat-Group-Name-Changed");
            bool selfAdded = memberAdded.Length > 0 && memberAdded == ctx.SelfAddr;

            if (chat == null)
            {
                // Only a chat message with a group name (or one adding us) creates a group,
                // and only if we are actually part of it.
                if (!pm.IsChatMessage || string.IsNullOrEmpty(groupName) && !selfAdded) return null;
                if (!selfIsRecipient && !outgoing && !selfAdded) return null;
                Contact sender = ctx.GetContact(fromId);
                Blocked blocked = !outgoing && (sender == null || sender.Origin < ContactOrigin.CreateChat) ? Blocked.Request : Blocked.Not;
                chat = new Chat
                {
                    Id = ctx.Store.NextChatId(),
                    Type = ChatType.Group,
                    Name = string.IsNullOrEmpty(groupName) ? "Group" : groupName,
                    GrpId = grpid,
                    Created = sent,
                    Blocked = blocked,
                };
                chat.Members.Add(ContactId.Self);
                if (fromId != ContactId.Self) chat.Members.Add(fromId);
                foreach (uint id in toIds) if (!chat.Members.Contains(id)) chat.Members.Add(id);
                ctx.Store.PutChat(chat);
                createdAsRequest = blocked == Blocked.Request;
                ctx.Emit(DcEventId.ChatlistChanged, 0, 0);
                if (memberAdded.Length > 0) AddInfo(chat, fromId, memberAdded, "added", sent);
                return chat;
            }

            // Member changes only on the explicit headers.
            if (memberAdded.Length > 0)
            {
                bool changed = false;
                foreach (uint id in toIds) if (!chat.Members.Contains(id)) { chat.Members.Add(id); changed = true; }
                if (!chat.Members.Contains(fromId)) { chat.Members.Add(fromId); changed = true; }
                if (selfAdded && !chat.Members.Contains(ContactId.Self)) { chat.Members.Add(ContactId.Self); changed = true; }
                uint addedId = memberAdded == ctx.SelfAddr ? ContactId.Self : ctx.AddOrLookupContact("", memberAdded, ContactOrigin.IncomingTo, false);
                if (addedId != 0 && !chat.Members.Contains(addedId)) { chat.Members.Add(addedId); changed = true; }
                if (changed) { ctx.Store.PutChat(chat); ctx.Emit(DcEventId.ChatModified, chat.Id, 0); }
                AddInfo(chat, fromId, memberAdded, "added", sent);
            }
            else if (memberRemoved.Length > 0)
            {
                uint removedId = memberRemoved == ctx.SelfAddr ? ContactId.Self : ctx.LookupContactIdByAddr(memberRemoved);
                if (removedId == 0)
                    foreach (Contact c in ctx.Store.Contacts.Values) if (c.Addr == memberRemoved) removedId = c.Id;
                if (removedId != 0 && chat.Members.Remove(removedId))
                {
                    ctx.Store.PutChat(chat);
                    ctx.Emit(DcEventId.ChatModified, chat.Id, 0);
                }
                AddInfo(chat, fromId, memberRemoved, removedId == fromId ? "left" : "removed", sent);
            }
            if (!string.IsNullOrEmpty(nameChanged) && !string.IsNullOrEmpty(groupName) && chat.Name != groupName)
            {
                string old = chat.Name;
                chat.Name = groupName;
                ctx.Store.PutChat(chat);
                ctx.Emit(DcEventId.ChatModified, chat.Id, 0);
                ctx.AddInfoMsg(chat, "Group name changed from \"" + old + "\" to \"" + groupName + "\" by " + NameOf(fromId) + ".", sent);
            }
            else if (!string.IsNullOrEmpty(groupName) && chat.Name != groupName && ctx.Store.ChatMsgs(chat.Id).Count == 0)
            {
                chat.Name = groupName;
                ctx.Store.PutChat(chat);
            }
            return chat;
        }

        void AddInfo(Chat chat, uint actorId, string memberAddr, string what, DateTime when)
        {
            string member = memberAddr == ctx.SelfAddr ? "you" : memberAddr;
            uint cid = ctx.LookupContactIdByAddr(memberAddr);
            if (cid != 0 && cid != ContactId.Self) { Contact c = ctx.GetContact(cid); if (c != null) member = c.DisplayName; }
            string text;
            switch (what)
            {
                case "added": text = "Member " + member + " added by " + NameOf(actorId) + "."; break;
                case "left": text = "Group left by " + NameOf(actorId) + "."; break;
                default: text = "Member " + member + " removed by " + NameOf(actorId) + "."; break;
            }
            ctx.AddInfoMsg(chat, text, when);
        }

        string NameOf(uint contactId)
        {
            if (contactId == ContactId.Self) return "me";
            Contact c = ctx.GetContact(contactId);
            return c == null ? "?" : c.DisplayName;
        }

        // --------------------------------------------------------- receipts
        void HandleMdn(ParsedMail pm, uint fromId)
        {
            Msg m = ctx.Store.FindByRfcMsgId(pm.MdnOriginalMid);
            if (m == null || !m.IsOutgoing) return;
            if (m.State == MsgState.OutDelivered || m.State == MsgState.OutPending)
            {
                m.State = MsgState.OutMdnRcvd;
                ctx.Store.MsgChanged(m);
                ctx.Emit(DcEventId.MsgRead, m.ChatId, m.Id);
            }
        }

        // -------------------------------------------------------- reactions
        void HandleReaction(ParsedMail pm, uint fromId)
        {
            Msg target = ctx.Store.FindByRfcMsgId(pm.InReplyTo);
            if (target == null) return;
            string reaction = pm.Text.Trim();
            if (reaction.Length == 0) target.Reactions.Remove(fromId);
            else target.Reactions[fromId] = reaction;
            ctx.Store.MsgChanged(target);
            ctx.Emit(DcEventId.ReactionsChanged, target.ChatId, target.Id);
            if (fromId != ContactId.Self && reaction.Length > 0)
                ctx.Emit(DcEventId.IncomingReaction, target.ChatId, target.Id, reaction);
        }

        void HandleEdit(ParsedMail pm, uint fromId, string mid)
        {
            Msg target = ctx.Store.FindByRfcMsgId(mid);
            if (target == null || target.FromId != fromId) return;
            string text = pm.Text;
            // The body may start with a quote and the pencil marker.
            int pencil = text.IndexOf("✏️", StringComparison.Ordinal);
            if (pencil >= 0) text = text.Substring(pencil + 2);
            else if (text.StartsWith("✏", StringComparison.Ordinal)) text = text.Substring(1);
            text = text.Trim();
            if (text.Length == 0) return;
            target.Text = text;
            ctx.Store.MsgChanged(target);
            ctx.Emit(DcEventId.MsgsChanged, target.ChatId, target.Id);
        }

        void HandleDelete(ParsedMail pm, uint fromId, string mid)
        {
            Msg target = ctx.Store.FindByRfcMsgId(mid);
            if (target == null || target.FromId != fromId) return;
            uint chatId = target.ChatId;
            ctx.DeleteMsgs(new[] { target.Id });
            ctx.Emit(DcEventId.MsgsChanged, chatId, 0);
        }

        // Chat-User-Avatar: base64:<image> sets the sender's picture, "0" removes it.
        void ApplyUserAvatar(ParsedMail pm, Contact sender)
        {
            string v = pm.Inner.Header("Chat-User-Avatar");
            if (string.IsNullOrEmpty(v)) return;
            v = v.Trim();
            if (v == "0")
            {
                if (sender.Avatar != null) { ctx.Store.DeleteBlob(sender.Avatar); sender.Avatar = null; ctx.Store.PutContact(sender); ctx.Emit(DcEventId.ContactsChanged, sender.Id, 0); }
                return;
            }
            if (!v.StartsWith("base64:", StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (char c in v.Substring(7)) if (!char.IsWhiteSpace(c)) sb.Append(c);
                byte[] data = Convert.FromBase64String(sb.ToString());
                if (data.Length == 0) return;
                if (sender.Avatar != null) ctx.Store.DeleteBlob(sender.Avatar);
                bool png = data.Length > 4 && data[0] == 0x89 && data[1] == 0x50;
                sender.Avatar = ctx.Store.WriteBlob("avatar-" + sender.Id + (png ? ".png" : ".jpg"), data);
                ctx.Store.PutContact(sender);
                ctx.Emit(DcEventId.ContactsChanged, sender.Id, 0);
            }
            catch (FormatException) { }
        }
    }
}
