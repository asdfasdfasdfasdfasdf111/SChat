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

// SecureJoin (https://securejoin.readthedocs.io): the QR code behind the plugin's "Copy QR
// to chat with me" and "Add chat using QR code" menu items, dc_get_securejoin_qr,
// dc_check_qr and dc_join_securejoin. Alice shows a code carrying her fingerprint, an
// invite number and an auth secret; Bob sends vc-request in the clear, Alice answers
// vc-auth-required encrypted, Bob checks her fingerprint and answers vc-request-with-auth
// encrypted with the secret, Alice checks it and confirms. Both ends then hold a key they
// verified, and the chat is marked protected. The vg- variants do the same and end with
// Alice adding Bob to the group.
using System;
using System.Collections.Generic;
using System.Text;
using DeltaChat.Core.Autocrypt;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Model;
using DeltaChat.Core.Pgp;
using DeltaChat.Core.Storage;

namespace DeltaChat.Core.Sync
{
    // dc_lot_t as dc_check_qr fills it: the DC_QR_* state and what was read.
    public sealed class QrInfo
    {
        public const int AskVerifyContact = 200;
        public const int AskVerifyGroup = 202;
        public const int FprOk = 210;
        public const int FprMismatch = 220;
        public const int FprWithoutAddr = 230;
        public const int Account = 250;
        public const int Addr = 320;
        public const int Text = 330;
        public const int Url = 332;
        public const int Error = 400;
        public const int Login = 520;
        public const int Backup = 251;        // DC_QR_BACKUP2: another device offering its account

        public int State;
        public uint ContactId;
        public string Text1 = "";             // group name, domain, error text, url
        public string Fingerprint = "";
        public string Address = "";
        public string Name = "";
        public string InviteNumber = "";
        public string Auth = "";
        public string GrpId = "";
        public string GrpName = "";
    }

    internal sealed class SecureJoin
    {
        readonly DcContext ctx;

        // Bob's side of one join in progress; kept in the config so it survives a restart.
        sealed class BobState
        {
            public string Fingerprint;
            public string Addr;
            public string InviteNumber;
            public string Auth;
            public string GrpId;
            public string GrpName;
            public uint ContactId;
            public uint ChatId;
            public string Step;               // "requested", "auth-sent"
        }

        public SecureJoin(DcContext ctx) { this.ctx = ctx; }

        // ------------------------------------------------------------- QR out
        // dc_get_securejoin_qr: chatId 0 for a "setup contact" code, else a group invite.
        public string GetQr(uint chatId)
        {
            using (ctx.Lock())
            {
                string fpr = ctx.SelfFingerprint;
                if (fpr.Length == 0) return null;
                Chat group = null;
                if (chatId != 0)
                {
                    group = ctx.GetChat(chatId);
                    if (group == null || group.Type != ChatType.Group) return null;
                }
                string invite = GetToken("invitenumber", chatId);
                string auth = GetToken("auth", chatId);
                // v=3 marks the current "key-contacts" SecureJoin. A version-2 joiner sends
                // its first message (vc-request) UNENCRYPTED; current Delta Chat (core 2.59)
                // sends it as a bare text/plain, which chatmail relays reject as "Invalid
                // Unencrypted Mail", so the join never reaches us. A v3 joiner instead sends
                // vc-request-pubkey ENCRYPTED (OpenPGP v6 SKESK + v2 SEIPD, AES-OCB) - which
                // the relay accepts and OnRequestPubkey answers with a symmetric vc-pubkey.
                // We keep the invite number (i=) so a v2-only peer still has the legacy path.
                StringBuilder sb = new StringBuilder();
                sb.Append("OPENPGP4FPR:").Append(fpr);
                sb.Append("#v=3");
                sb.Append("&a=").Append(Uri.EscapeDataString(ctx.SelfAddr));
                if (group != null)
                {
                    sb.Append("&g=").Append(Uri.EscapeDataString(group.Name));
                    sb.Append("&x=").Append(Uri.EscapeDataString(group.GrpId));
                }
                else if (!string.IsNullOrEmpty(ctx.GetConfig("displayname")))
                    sb.Append("&n=").Append(Uri.EscapeDataString(ctx.GetConfig("displayname")));
                sb.Append("&i=").Append(invite).Append("&s=").Append(auth);
                return sb.ToString();
            }
        }

        string GetToken(string ns, uint chatId)
        {
            foreach (Token t in ctx.Store.Tokens)
                if (t.Namespace == ns && t.ChatId == chatId) return t.Value;
            Token n = new Token { Namespace = ns, ChatId = chatId, Value = DcContext.RandomId(32), Created = DcContext.Now };
            ctx.Store.Tokens.Add(n);
            ctx.Store.TokensChanged();
            return n.Value;
        }

        bool TokenExists(string ns, string value, out uint chatId)
        {
            chatId = 0;
            foreach (Token t in ctx.Store.Tokens)
                if (t.Namespace == ns && t.Value == value) { chatId = t.ChatId; return true; }
            return false;
        }

        // -------------------------------------------------------------- QR in
        // dc_check_qr: what a scanned or pasted code means, without acting on it.
        public QrInfo CheckQr(string qr)
        {
            QrInfo info = new QrInfo();
            qr = (qr ?? "").Trim();
            if (qr.Length == 0) { info.State = QrInfo.Error; info.Text1 = "Empty code."; return info; }

            string payload = null;
            if (qr.StartsWith("DCBACKUP", StringComparison.OrdinalIgnoreCase))
            {
                Transfer.BackupTicket ticket = Transfer.BackupTicket.Parse(qr);
                if (ticket == null) { info.State = QrInfo.Error; info.Text1 = "Unreadable backup code."; return info; }
                info.State = QrInfo.Backup;
                info.Text1 = ticket.Addresses.Count > 0 ? ticket.Addresses[0].Key : "";
                return info;
            }
            if (qr.StartsWith("OPENPGP4FPR:", StringComparison.OrdinalIgnoreCase)) payload = qr.Substring(12);
            else if (qr.StartsWith("https://i.delta.chat/", StringComparison.OrdinalIgnoreCase) || qr.StartsWith("http://i.delta.chat/", StringComparison.OrdinalIgnoreCase))
            {
                // The link form: https://i.delta.chat/#<FPR>&a=...&n=...  Normalised to the
                // OPENPGP4FPR form, where "#" separates the fingerprint from the parameters.
                int hash = qr.IndexOf('#');
                if (hash >= 0)
                {
                    string frag = qr.Substring(hash + 1);
                    int amp = frag.IndexOf('&');
                    payload = amp < 0 ? frag : frag.Substring(0, amp) + "#" + frag.Substring(amp + 1);
                }
            }
            if (payload != null)
            {
                int hash = payload.IndexOf('#');
                string fpr = (hash < 0 ? payload : payload.Substring(0, hash)).Replace(" ", "").ToUpperInvariant();
                info.Fingerprint = fpr;
                if (fpr.Length != 40) { info.State = QrInfo.Error; info.Text1 = "Malformed fingerprint."; return info; }
                if (hash >= 0)
                    foreach (string kv in payload.Substring(hash + 1).Split('&'))
                    {
                        int eq = kv.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = kv.Substring(0, eq), v = Uri.UnescapeDataString(kv.Substring(eq + 1).Replace('+', ' '));
                        switch (k)
                        {
                            case "a": info.Address = MailAddress.Normalize(v); break;
                            case "n": info.Name = v; break;
                            case "i": info.InviteNumber = v; break;
                            case "s": info.Auth = v; break;
                            case "g": info.GrpName = v; break;
                            case "x": info.GrpId = v; break;
                        }
                    }

                if (info.Address.Length > 0 && info.InviteNumber.Length > 0 && info.Auth.Length > 0)
                {
                    if (fpr == ctx.SelfFingerprint && info.GrpId.Length == 0)
                    {
                        info.State = QrInfo.Error;
                        info.Text1 = "This is your own code.";
                        return info;
                    }
                    uint cid = ctx.LookupContactIdByAddr(info.Address);
                    info.ContactId = cid;
                    if (info.GrpId.Length > 0) { info.State = QrInfo.AskVerifyGroup; info.Text1 = info.GrpName; }
                    else { info.State = QrInfo.AskVerifyContact; info.Text1 = info.Name.Length > 0 ? info.Name : info.Address; }
                    return info;
                }
                if (info.Address.Length == 0) { info.State = QrInfo.FprWithoutAddr; info.Text1 = DcContext.FormatFingerprint(fpr); return info; }
                uint id = ctx.LookupContactIdByAddr(info.Address);
                info.ContactId = id;
                string known = id == 0 ? "" : ctx.ContactFingerprint(id);
                info.State = known.Length > 0 && known == fpr ? QrInfo.FprOk : QrInfo.FprMismatch;
                info.Text1 = info.Address;
                return info;
            }

            if (qr.StartsWith("DCACCOUNT:", StringComparison.OrdinalIgnoreCase))
            {
                info.State = QrInfo.Account;
                info.Text1 = qr.Substring(10).Trim();
                try { info.Text1 = new Uri(info.Text1).Host; } catch (Exception) { }
                info.Address = qr.Substring(10).Trim();
                return info;
            }
            if (qr.StartsWith("DCLOGIN:", StringComparison.OrdinalIgnoreCase))
            {
                info.State = QrInfo.Login;
                string rest = qr.Substring(8);
                int q = rest.IndexOf('?');
                info.Text1 = q < 0 ? rest : rest.Substring(0, q);
                info.Address = rest;
                return info;
            }
            if (qr.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            {
                string a = qr.Substring(7);
                int q = a.IndexOf('?');
                info.Address = MailAddress.Normalize(q < 0 ? a : a.Substring(0, q));
                info.State = QrInfo.Addr;
                info.Text1 = info.Address;
                return info;
            }
            if (MailAddress.IsValid(qr))
            {
                info.Address = MailAddress.Normalize(qr);
                info.State = QrInfo.Addr;
                info.Text1 = info.Address;
                return info;
            }
            if (qr.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || qr.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                info.State = QrInfo.Url;
                info.Text1 = qr;
                return info;
            }
            info.State = QrInfo.Text;
            info.Text1 = qr;
            return info;
        }

        // -------------------------------------------------------------- join
        // dc_join_securejoin (Bob): returns the chat the join is about, 0 on error.
        public uint Join(string qr)
        {
            using (ctx.Lock())
            {
                QrInfo info = CheckQr(qr);
                if (info.State != QrInfo.AskVerifyContact && info.State != QrInfo.AskVerifyGroup)
                {
                    ctx.Error("Not a SecureJoin code: " + info.Text1);
                    return 0;
                }
                uint contactId = ctx.AddOrLookupContact(info.Name, info.Address, ContactOrigin.SecureJoinInvited, false);
                if (contactId == 0) { ctx.Error("Invalid address in code."); return 0; }
                Contact alice = ctx.GetContact(contactId);

                BobState bob = new BobState
                {
                    Fingerprint = info.Fingerprint,
                    Addr = info.Address,
                    InviteNumber = info.InviteNumber,
                    Auth = info.Auth,
                    GrpId = info.GrpId,
                    GrpName = info.GrpName,
                    ContactId = contactId,
                    Step = "requested",
                };

                uint chatId;
                if (info.GrpId.Length > 0)
                {
                    Chat group = null;
                    foreach (Chat c in ctx.Store.Chats.Values) if (c.Type == ChatType.Group && c.GrpId == info.GrpId) group = c;
                    if (group == null)
                    {
                        group = new Chat
                        {
                            Id = ctx.Store.NextChatId(),
                            Type = ChatType.Group,
                            Name = info.GrpName,
                            GrpId = info.GrpId,
                            Created = DcContext.Now,
                            IsProtected = true,
                        };
                        group.Members.Add(ContactId.Self);
                        group.Members.Add(contactId);
                        ctx.Store.PutChat(group);
                        ctx.Emit(DcEventId.ChatlistChanged, 0, 0);
                    }
                    chatId = group.Id;
                }
                else
                {
                    chatId = ctx.CreateChatByContactId(contactId);
                }
                bob.ChatId = chatId;
                SaveBob(bob);

                List<KeyValuePair<string, string>> h = new List<KeyValuePair<string, string>>();
                string step = info.GrpId.Length > 0 ? "vg-request" : "vc-request";
                h.Add(new KeyValuePair<string, string>("Secure-Join", step));
                h.Add(new KeyValuePair<string, string>("Secure-Join-Invitenumber", info.InviteNumber));
                SendProtocolMail(alice, step, h, true);
                ctx.Emit(DcEventId.SecurejoinJoinerProgress, contactId, 400);
                ctx.Info("SecureJoin: sent " + step + " to " + alice.Addr);
                return chatId;
            }
        }

        BobState LoadBob()
        {
            string s = ctx.GetConfig("bobstate");
            if (string.IsNullOrEmpty(s)) return null;
            try
            {
                Dictionary<string, object> o = Json.Parse(s) as Dictionary<string, object>;
                if (o == null) return null;
                return new BobState
                {
                    Fingerprint = Json.Str(o, "Fingerprint"), Addr = Json.Str(o, "Addr"), InviteNumber = Json.Str(o, "InviteNumber"),
                    Auth = Json.Str(o, "Auth"), GrpId = Json.Str(o, "GrpId"), GrpName = Json.Str(o, "GrpName"),
                    ContactId = (uint)Json.Num(o, "ContactId"), ChatId = (uint)Json.Num(o, "ChatId"), Step = Json.Str(o, "Step"),
                };
            }
            catch (Exception) { return null; }
        }

        void SaveBob(BobState b)
        {
            if (b == null) { ctx.Store.SetConfig("bobstate", null); return; }
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["Fingerprint"] = b.Fingerprint; o["Addr"] = b.Addr; o["InviteNumber"] = b.InviteNumber; o["Auth"] = b.Auth;
            o["GrpId"] = b.GrpId; o["GrpName"] = b.GrpName; o["ContactId"] = b.ContactId; o["ChatId"] = b.ChatId; o["Step"] = b.Step;
            ctx.Store.SetConfig("bobstate", Json.Serialize(o));
        }

        // A protocol message: hidden, no footer, sent to one contact. Encrypted unless the
        // step is the initial request, which precedes any key exchange.
        void SendProtocolMail(Contact peer, string step, List<KeyValuePair<string, string>> headers, bool plain)
        {
            Chat transient = new Chat { Id = 0, Type = ChatType.Single, Name = peer.DisplayName };
            transient.Members.Add(peer.Id);
            Msg m = new Msg { Text = "Secure-Join: " + step, Hidden = true, IsInfo = true, FromId = ContactId.Self };
            RenderedMail mail = new MimeFactory(ctx).BuildMessage(transient, m, headers, plain);
            if (!plain && !mail.Encrypted) throw new InvalidOperationException("Could not encrypt " + step + ": no key for " + peer.Addr);
            ctx.EnqueueJob(0, mail, "securejoin");
        }

        // ---------------------------------------------------------- incoming
        // Called by the receiver for every message carrying Secure-Join. Returns true when
        // the message was protocol traffic and is consumed; false to let it be shown.
        public bool HandleIncoming(ParsedMail pm, uint fromId, string step)
        {
            Contact peer = ctx.GetContact(fromId);
            if (peer == null || peer.IsSpecial) return true;
            try
            {
                switch (step)
                {
                    case "vc-request-pubkey":
                        OnRequestPubkey(pm, peer);
                        return true;
                    case "vc-request":
                    case "vg-request":
                        OnRequest(pm, peer, step == "vg-request");
                        return true;
                    case "vc-auth-required":
                    case "vg-auth-required":
                        OnAuthRequired(pm, peer);
                        return true;
                    case "vc-request-with-auth":
                    case "vg-request-with-auth":
                        OnRequestWithAuth(pm, peer, step == "vg-request-with-auth");
                        return true;
                    case "vc-contact-confirm":
                        OnContactConfirm(pm, peer);
                        return true;
                    case "vg-member-added":
                        OnMemberAdded(pm, peer);
                        return false;                                // shown as the group message it is
                    case "vc-contact-confirm-received":
                    case "vg-member-added-received":
                        return true;
                    default:
                        ctx.Warn("SecureJoin: unknown step " + step);
                        return true;
                }
            }
            catch (Exception e)
            {
                ctx.Error("SecureJoin failed: " + e.Message);
                return true;
            }
        }

        // Every candidate password for a SecureJoin v3 symmetric message addressed to us:
        // one per outstanding auth token, "securejoin/<our fingerprint>/<auth>", exactly as
        // Delta Chat derives it. ParsedMail tries these when a message is not encrypted to
        // our key. Snapshotted because this runs before the receive lock is taken.
        internal IEnumerable<string> SharedSecrets()
        {
            string fp = ctx.SelfFingerprint;
            if (string.IsNullOrEmpty(fp)) yield break;
            List<Token> tokens = new List<Token>(ctx.Store.Tokens);
            foreach (Token t in tokens)
                if (t.Namespace == "auth") yield return "securejoin/" + fp + "/" + t.Value;
        }

        // Alice (v3): Bob asks for our public key with a symmetric vc-request-pubkey. He does
        // not have our key yet, so we answer vc-pubkey - symmetric under the same shared
        // secret, signed and carrying our key - which lets him verify our fingerprint and
        // then send the encrypted vc-request-with-auth handled by OnRequestWithAuth.
        void OnRequestPubkey(ParsedMail pm, Contact bob)
        {
            string auth = (pm.Header("Secure-Join-Auth") ?? "").Trim();
            uint chatId;
            if (auth.Length == 0 || !TokenExists("auth", auth, out chatId)) { ctx.Warn("SecureJoin: bad auth in vc-request-pubkey from " + bob.Addr); return; }
            if (bob.Blocked) { ctx.Warn("SecureJoin: ignoring vc-request-pubkey from blocked " + bob.Addr); return; }
            if (bob.Origin < ContactOrigin.SecureJoinInvited) { bob.Origin = ContactOrigin.SecureJoinInvited; ctx.Store.PutContact(bob); }

            ctx.Emit(DcEventId.SecurejoinInviterProgress, bob.Id, 300);
            string secret = "securejoin/" + ctx.SelfFingerprint + "/" + auth;
            RenderedMail mail = new MimeFactory(ctx).BuildSymmetricSecureJoin(bob.Addr, "vc-pubkey", auth, secret);
            ctx.EnqueueJob(0, mail, "securejoin");
            ctx.Info("SecureJoin: sent vc-pubkey to " + bob.Addr);
        }

        // Alice: Bob asks to join. His key arrived in this message's Autocrypt header.
        void OnRequest(ParsedMail pm, Contact bob, bool group)
        {
            string invite = (pm.Header("Secure-Join-Invitenumber") ?? "").Trim();
            uint chatId;
            if (!TokenExists("invitenumber", invite, out chatId)) { ctx.Warn("SecureJoin: unknown invite number from " + bob.Addr); return; }
            if (group != (chatId != 0)) { ctx.Warn("SecureJoin: invite number does not match the request kind"); return; }
            if (!PeerstateRules.HasKey(ctx.Store.GetPeerstate(bob.Addr))) { ctx.Warn("SecureJoin: no key for " + bob.Addr); return; }
            if (bob.Origin < ContactOrigin.SecureJoinInvited) { bob.Origin = ContactOrigin.SecureJoinInvited; ctx.Store.PutContact(bob); }

            ctx.Emit(DcEventId.SecurejoinInviterProgress, bob.Id, 300);
            string step = group ? "vg-auth-required" : "vc-auth-required";
            List<KeyValuePair<string, string>> h = new List<KeyValuePair<string, string>>();
            h.Add(new KeyValuePair<string, string>("Secure-Join", step));
            SendProtocolMail(bob, step, h, false);
            ctx.Info("SecureJoin: sent " + step + " to " + bob.Addr);
        }

        // Bob: Alice answered. Her message must be signed by the key whose fingerprint the
        // QR code carried; then the auth secret goes back, encrypted.
        void OnAuthRequired(ParsedMail pm, Contact alice)
        {
            BobState bob = LoadBob();
            if (bob == null || bob.Addr != alice.Addr) { ctx.Warn("SecureJoin: unexpected auth-required from " + alice.Addr); return; }
            if (!pm.Encrypted || !pm.SignatureValid || pm.Signer == null)
            {
                Fail(bob, "The message from " + alice.Addr + " was not encrypted or signed correctly (encrypted=" + pm.Encrypted +
                    ", signature=" + pm.SignatureValid + ", error=" + (pm.DecryptError ?? "none") + ", signer ids=" + pm.SignerKeyIds.Count + ").");
                return;
            }
            if (!string.Equals(pm.Signer.FingerprintHex, bob.Fingerprint, StringComparison.OrdinalIgnoreCase))
            {
                Fail(bob, "Fingerprint of " + alice.Addr + " does not match the code.");
                return;
            }
            MarkVerified(alice, pm.Signer, "");

            bool group = bob.GrpId.Length > 0;
            string step = group ? "vg-request-with-auth" : "vc-request-with-auth";
            List<KeyValuePair<string, string>> h = new List<KeyValuePair<string, string>>();
            h.Add(new KeyValuePair<string, string>("Secure-Join", step));
            h.Add(new KeyValuePair<string, string>("Secure-Join-Auth", bob.Auth));
            h.Add(new KeyValuePair<string, string>("Secure-Join-Fingerprint", ctx.SelfFingerprint));
            if (group) h.Add(new KeyValuePair<string, string>("Secure-Join-Group", bob.GrpId));
            SendProtocolMail(alice, step, h, false);
            bob.Step = "auth-sent";
            SaveBob(bob);
            ctx.Emit(DcEventId.SecurejoinJoinerProgress, alice.Id, 400);
            ctx.Info("SecureJoin: sent " + step + " to " + alice.Addr);
        }

        // Alice: Bob proved he saw the code. Verify him, confirm, or add him to the group.
        void OnRequestWithAuth(ParsedMail pm, Contact bob, bool group)
        {
            if (!pm.Encrypted || !pm.SignatureValid || pm.Signer == null) { ctx.Warn("SecureJoin: request-with-auth not properly encrypted/signed"); return; }
            string fpr = (pm.Header("Secure-Join-Fingerprint") ?? "").Replace(" ", "").ToUpperInvariant();
            if (!string.Equals(pm.Signer.FingerprintHex, fpr, StringComparison.OrdinalIgnoreCase)) { ctx.Warn("SecureJoin: fingerprint mismatch from " + bob.Addr); return; }
            string auth = (pm.Header("Secure-Join-Auth") ?? "").Trim();
            uint tokenChat;
            if (!TokenExists("auth", auth, out tokenChat)) { ctx.Warn("SecureJoin: wrong auth secret from " + bob.Addr); return; }

            MarkVerified(bob, pm.Signer, "");
            if (bob.Origin < ContactOrigin.SecureJoinInvited) { bob.Origin = ContactOrigin.SecureJoinInvited; ctx.Store.PutContact(bob); }
            ctx.Emit(DcEventId.SecurejoinInviterProgress, bob.Id, 600);

            if (!group)
            {
                uint chatId = ctx.CreateChatByContactId(bob.Id);
                Chat chat = ctx.GetChat(chatId);
                if (chat != null && !chat.IsProtected)
                {
                    chat.IsProtected = true;
                    ctx.Store.PutChat(chat);
                    ctx.Emit(DcEventId.ChatModified, chat.Id, 0);
                }
                if (chat != null) ctx.AddInfoMsg(chat, bob.DisplayName + " verified.", DcContext.Now);

                List<KeyValuePair<string, string>> h = new List<KeyValuePair<string, string>>();
                h.Add(new KeyValuePair<string, string>("Secure-Join", "vc-contact-confirm"));
                SendProtocolMail(bob, "vc-contact-confirm", h, false);
                ctx.Emit(DcEventId.SecurejoinInviterProgress, bob.Id, 1000);
                ctx.Info("SecureJoin: " + bob.Addr + " verified, confirmation sent");
                return;
            }

            string grpid = (pm.Header("Secure-Join-Group") ?? "").Trim();
            Chat groupChat = tokenChat != 0 ? ctx.GetChat(tokenChat) : null;
            if (groupChat == null || groupChat.Type != ChatType.Group || (grpid.Length > 0 && groupChat.GrpId != grpid))
            {
                ctx.Warn("SecureJoin: group for the invitation not found");
                return;
            }
            if (!groupChat.Members.Contains(bob.Id))
            {
                groupChat.Members.Add(bob.Id);
                ctx.Store.PutChat(groupChat);
                ctx.Emit(DcEventId.ChatModified, groupChat.Id, 0);
            }
            Msg m = new Msg
            {
                Id = ctx.Store.NextMsgId(),
                ChatId = groupChat.Id,
                FromId = ContactId.Self,
                Timestamp = DcContext.Now,
                TimestampRcvd = DcContext.Now,
                State = MsgState.OutPending,
                Text = "Member " + bob.DisplayName + " added by me.",
                IsInfo = true,
            };
            List<KeyValuePair<string, string>> extra = new List<KeyValuePair<string, string>>();
            extra.Add(new KeyValuePair<string, string>("Chat-Group-Member-Added", bob.Addr));
            extra.Add(new KeyValuePair<string, string>("Secure-Join", "vg-member-added"));
            ctx.QueueOutgoing(groupChat, m, extra, false);
            ctx.Emit(DcEventId.SecurejoinInviterProgress, bob.Id, 800);
            ctx.Emit(DcEventId.SecurejoinInviterProgress, bob.Id, 1000);
            ctx.Info("SecureJoin: " + bob.Addr + " verified and added to " + groupChat.Name);
        }

        // Bob: Alice confirmed. The 1:1 chat becomes protected.
        void OnContactConfirm(ParsedMail pm, Contact alice)
        {
            BobState bob = LoadBob();
            if (!pm.Encrypted || !pm.SignatureValid || pm.Signer == null) { ctx.Warn("SecureJoin: contact-confirm not properly encrypted/signed"); return; }
            Peerstate p = ctx.Store.GetPeerstate(alice.Addr);
            if (p == null || p.VerifiedKeyFingerprint != pm.Signer.FingerprintHex)
            {
                if (bob != null && bob.Addr == alice.Addr && string.Equals(pm.Signer.FingerprintHex, bob.Fingerprint, StringComparison.OrdinalIgnoreCase))
                    MarkVerified(alice, pm.Signer, "");
                else { ctx.Warn("SecureJoin: contact-confirm signed by an unverified key"); return; }
            }
            uint chatId = ctx.CreateChatByContactId(alice.Id);
            Chat chat = ctx.GetChat(chatId);
            if (chat != null && !chat.IsProtected)
            {
                chat.IsProtected = true;
                ctx.Store.PutChat(chat);
                ctx.Emit(DcEventId.ChatModified, chat.Id, 0);
                ctx.AddInfoMsg(chat, alice.DisplayName + " verified.", DcContext.Now);
            }
            if (bob != null && bob.Addr == alice.Addr && bob.GrpId.Length == 0) SaveBob(null);
            ctx.Emit(DcEventId.SecurejoinJoinerProgress, alice.Id, 1000);
            ctx.Info("SecureJoin: " + alice.Addr + " verified");
        }

        // Bob: Alice added him to the group; the message itself is handled as a normal
        // group message afterwards.
        void OnMemberAdded(ParsedMail pm, Contact alice)
        {
            BobState bob = LoadBob();
            if (!pm.Encrypted || !pm.SignatureValid) return;
            string added = MailAddress.Normalize(pm.Header("Chat-Group-Member-Added"));
            if (added != ctx.SelfAddr) return;
            if (bob != null && bob.Addr == alice.Addr)
            {
                Chat chat = ctx.GetChat(bob.ChatId);
                if (chat != null && !chat.IsProtected) { chat.IsProtected = true; ctx.Store.PutChat(chat); }
                SaveBob(null);
                ctx.Emit(DcEventId.SecurejoinJoinerProgress, alice.Id, 1000);
                ctx.Info("SecureJoin: added to group by " + alice.Addr);
            }
        }

        void Fail(BobState bob, string why)
        {
            ctx.Error("SecureJoin: " + why);
            ctx.Emit(DcEventId.SecurejoinJoinerProgress, bob.ContactId, 0);
            SaveBob(null);
        }

        // Records the key as verified for the contact, and the contact as verified.
        internal void MarkVerified(Contact c, PgpKeyRing key, string verifier)
        {
            Peerstate p = ctx.Store.GetPeerstate(c.Addr) ?? new Peerstate { Addr = c.Addr, LastSeen = DcContext.Now };
            p.VerifiedKey = key.Encoded;
            p.VerifiedKeyFingerprint = key.FingerprintHex;
            p.Verifier = verifier ?? "";
            if (p.PublicKey == null) { p.PublicKey = key.Encoded; p.PublicKeyFingerprint = key.FingerprintHex; }
            ctx.Store.PutPeerstate(p);
            if (!c.IsVerified)
            {
                c.IsVerified = true;
                ctx.Store.PutContact(c);
                ctx.Emit(DcEventId.ContactsChanged, c.Id, 0);
            }
        }
    }
}
