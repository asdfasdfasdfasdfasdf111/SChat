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

// Turns a Delta Chat backup (the SQLite database and blobs another device sent us) into
// this library's account: server settings, the key, contacts with their keys and
// verification, chats, messages, reactions. deltachat-core 2.x keeps two contact rows
// per address (the "address contact" and the "key contact"); this store is per address,
// so they are merged onto the row that carries the key. Ids of chats and messages are
// kept, so the second device numbers things like the first.
using System;
using System.Collections.Generic;
using System.IO;
using DeltaChat.Core.Model;
using DeltaChat.Core.Net;
using DeltaChat.Core.Pgp;
using DeltaChat.Core.Storage;

namespace DeltaChat.Core.Transfer
{
    internal static class BackupImport
    {
        const int SupportedBackupVersion = 5;
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        static DateTime Time(long unix) { return unix <= 0 ? DateTime.MinValue : Epoch.AddSeconds(unix); }

        // key=value lines, deltachat-core's Params.
        static Dictionary<char, string> Params(string s)
        {
            Dictionary<char, string> d = new Dictionary<char, string>();
            if (string.IsNullOrEmpty(s)) return d;
            foreach (string line in s.Split('\n'))
            {
                if (line.Length < 2 || line[1] != '=') continue;
                d[line[0]] = line.Substring(2).TrimEnd('\r');
            }
            return d;
        }

        static string Param(Dictionary<char, string> p, char key) { string v; return p.TryGetValue(key, out v) ? v : null; }

        static string BlobName(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            path = path.Replace('\\', '/');
            return path.Substring(path.LastIndexOf('/') + 1);
        }

        public static void Import(DcContext ctx, string dir, Action<string> log)
        {
            DcStore store = ctx.Store;
            string dbPath = Path.Combine(dir, BackupReceiver.DatabaseName);
            using (SqliteReader db = new SqliteReader(new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.Read)))
            {
                Dictionary<string, string> config = new Dictionary<string, string>();
                foreach (SqliteReader.Row r in db.Rows("config")) config[r.Str("keyname")] = r.Str("value");
                int backupVersion;
                if (int.TryParse(Get(config, "backup_version", "2"), out backupVersion) && backupVersion > SupportedBackupVersion)
                    throw new IOException("This profile is from a newer Delta Chat (profile version " + backupVersion + ", this app knows " + SupportedBackupVersion + ").");
                string addr = Get(config, "configured_addr", Get(config, "addr", ""));
                if (addr.Length == 0) throw new IOException("The backup holds no configured account.");
                log("Import: account " + addr);

                // ------------------------------------------------------ servers
                if (!ImportTransports(db, store, addr, log)) ImportLegacyServers(config, store);
                store.SetConfig("addr", addr);
                store.SetConfig("configured_addr", addr);
                store.SetConfig("mail_pw", store.GetConfig("configured_mail_pw"));
                store.SetConfig("configured", "1");
                foreach (string key in new[] { "displayname", "selfstatus", "mdns_enabled", "e2ee_enabled", "show_emails", "delete_server_after", "is_chatmail" })
                    if (config.ContainsKey(key)) store.SetConfig(key, config[key]);
                store.SetConfig("bcc_self", "1");   // this is a second device now, as the other side also set

                // -------------------------------------------------------- blobs
                string blobs = Path.Combine(dir, "blobs");
                int copied = 0;
                if (Directory.Exists(blobs))
                    foreach (string f in Directory.GetFiles(blobs))
                    {
                        string name = DcStore.SafeName(Path.GetFileName(f));
                        File.Copy(f, store.BlobPath(name), true);
                        copied++;
                    }
                log("Import: " + copied + " blobs");
                string selfAvatar = BlobName(Get(config, "selfavatar", null));
                if (selfAvatar != null && File.Exists(store.BlobPath(selfAvatar))) store.SetConfig("selfavatar", selfAvatar);

                // ---------------------------------------------------------- key
                long keyId;
                long.TryParse(Get(config, "key_id", "0"), out keyId);
                byte[] secret = null, firstSecret = null;
                foreach (SqliteReader.Row r in db.Rows("keypairs"))
                {
                    byte[] pk = r.Blob("private_key");
                    if (pk == null) continue;
                    if (firstSecret == null) firstSecret = pk;
                    if (r.Rowid == keyId || (keyId == 0 && r.Int("is_default") != 0)) secret = pk;
                }
                if (secret == null) secret = firstSecret;
                if (secret == null) throw new IOException("The backup holds no encryption key.");
                PgpSecretKeyRing ring = PgpSecretKeyRing.ParseSecret(secret);
                ctx.SetSelfKey(ring);
                log("Import: key " + ring.FingerprintHex);

                // --------------------------------------------------- public keys
                Dictionary<string, byte[]> publicKeys = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                foreach (SqliteReader.Row r in db.Rows("public_keys"))
                {
                    byte[] k = r.Blob("public_key");
                    if (k != null) publicKeys[r.Str("fingerprint")] = k;
                }

                // ------------------------------------------------------ contacts
                Contact self = store.Contacts[ContactId.Self];
                self.Addr = addr;
                self.Name = Get(config, "displayname", "");
                self.Avatar = store.GetConfig("selfavatar");
                store.PutContact(self);
                // DC id -> our id (rows with the same address collapse onto the key row).
                Dictionary<long, uint> contactMap = new Dictionary<long, uint>();
                Dictionary<string, Contact> byAddr = new Dictionary<string, Contact>(StringComparer.OrdinalIgnoreCase);
                Dictionary<uint, long> verifierOf = new Dictionary<uint, long>();
                List<SqliteReader.Row> contactRows = new List<SqliteReader.Row>();
                foreach (SqliteReader.Row r in db.Rows("contacts")) if (r.Rowid > ContactId.LastSpecial) contactRows.Add(r);
                // Key rows first, so they win the address.
                contactRows.Sort((a, b) => (b.Str("fingerprint").Length > 0 ? 1 : 0).CompareTo(a.Str("fingerprint").Length > 0 ? 1 : 0));
                uint maxContactId = ContactId.LastSpecial;
                foreach (SqliteReader.Row r in contactRows)
                {
                    string caddr = r.Str("addr").Trim().ToLowerInvariant();
                    if (caddr.Length == 0) continue;
                    if (string.Equals(caddr, addr, StringComparison.OrdinalIgnoreCase)) { contactMap[r.Rowid] = ContactId.Self; continue; }
                    Contact c;
                    if (byAddr.TryGetValue(caddr, out c))
                    {
                        contactMap[r.Rowid] = c.Id;
                        if (c.Name.Length == 0) c.Name = r.Str("name");
                        if (c.AuthName.Length == 0) c.AuthName = r.Str("authname");
                        continue;
                    }
                    Dictionary<char, string> p = Params(r.Str("param"));
                    c = new Contact
                    {
                        Id = (uint)r.Rowid,
                        Addr = caddr,
                        Name = r.Str("name"),
                        AuthName = r.Str("authname"),
                        Origin = (ContactOrigin)r.Int("origin"),
                        Blocked = r.Int("blocked") != 0,
                        Status = r.Str("status"),
                        LastSeen = Time(r.Int("last_seen")),
                        Avatar = BlobName(Param(p, 'i')),
                    };
                    string fingerprint = r.Str("fingerprint");
                    long verifier = r.Int("verifier");
                    byte[] key;
                    if (fingerprint.Length > 0 && publicKeys.TryGetValue(fingerprint, out key))
                    {
                        Peerstate ps = new Peerstate
                        {
                            Addr = caddr,
                            LastSeen = c.LastSeen,
                            LastSeenAutocrypt = c.LastSeen,
                            Prefer = PreferEncrypt.Mutual,
                            PublicKey = key,
                            PublicKeyFingerprint = fingerprint,
                        };
                        if (verifier != 0)
                        {
                            ps.VerifiedKey = key;
                            ps.VerifiedKeyFingerprint = fingerprint;
                            c.IsVerified = true;
                            verifierOf[c.Id] = verifier;
                        }
                        store.PutPeerstate(ps);
                    }
                    byAddr[caddr] = c;
                    contactMap[r.Rowid] = c.Id;
                    store.PutContact(c);
                    if (c.Id > maxContactId) maxContactId = c.Id;
                }
                // Verifier addresses, now that every contact is known.
                foreach (KeyValuePair<uint, long> kv in verifierOf)
                {
                    Contact c = store.Contacts[kv.Key];
                    Peerstate ps = store.GetPeerstate(c.Addr);
                    uint vid;
                    if (ps != null && kv.Value != ContactId.Self && contactMap.TryGetValue(kv.Value, out vid) && store.Contacts.ContainsKey(vid))
                    {
                        ps.Verifier = store.Contacts[vid].Addr;
                        store.PutPeerstate(ps);
                    }
                }
                store.SetConfig("_next_contact_id", maxContactId.ToString());
                log("Import: " + byAddr.Count + " contacts, " + store.Peerstates.Count + " with keys");

                // --------------------------------------------------------- chats
                Dictionary<long, List<uint>> members = new Dictionary<long, List<uint>>();
                foreach (SqliteReader.Row r in db.Rows("chats_contacts"))
                {
                    if (r.Int("remove_timestamp") > r.Int("add_timestamp")) continue;
                    uint id;
                    long dcId = r.Int("contact_id");
                    if (dcId == ContactId.Self) id = ContactId.Self;
                    else if (dcId == ContactId.Device) id = ContactId.Device;
                    else if (!contactMap.TryGetValue(dcId, out id)) continue;
                    List<uint> l;
                    if (!members.TryGetValue(r.Int("chat_id"), out l)) members[r.Int("chat_id")] = l = new List<uint>();
                    if (!l.Contains(id)) l.Add(id);
                }
                HashSet<uint> chatIds = new HashSet<uint>();
                uint maxChatId = ChatId.LastSpecial;
                foreach (SqliteReader.Row r in db.Rows("chats"))
                {
                    if (r.Rowid <= ChatId.LastSpecial) continue;
                    long type = r.Int("type");
                    Dictionary<char, string> p = Params(r.Str("param"));
                    Chat chat = new Chat
                    {
                        Id = (uint)r.Rowid,
                        Name = r.Str("name"),
                        GrpId = r.Str("grpid"),
                        Created = Time(r.Int("created_timestamp")),
                        Visibility = r.Int("archived") == 1 ? ChatVisibility.Archived : r.Int("archived") == 2 ? ChatVisibility.Pinned : ChatVisibility.Normal,
                        Blocked = (Blocked)r.Int("blocked"),
                        IsProtected = r.Int("protected") != 0,
                        IsMuted = r.Int("muted_until") != 0 && (r.Int("muted_until") == -1 || Time(r.Int("muted_until")) > DateTime.UtcNow),
                        Avatar = BlobName(Param(p, 'i')),
                        LastSubject = Param(p, 't') ?? "",
                        Draft = r.Str("draft_txt"),
                    };
                    List<uint> m;
                    members.TryGetValue(r.Rowid, out m);
                    if (type == 100)
                    {
                        chat.Type = ChatType.Single;
                        if (Param(p, 'K') == "1") chat.Members.Add(ContactId.Self);
                        else if (Param(p, 'D') == "1") chat.Members.Add(ContactId.Device);
                        else if (m != null && m.Count > 0) chat.Members.Add(m[0]);
                        else continue;
                        if (chat.Members[0] != ContactId.Self && chat.Members[0] != ContactId.Device)
                        {
                            Contact partner;
                            if (store.Contacts.TryGetValue(chat.Members[0], out partner)) chat.Name = partner.DisplayName;
                        }
                    }
                    else if (type == 120 || type == 160 || type == 170)
                    {
                        chat.Type = ChatType.Group;
                        if (m != null) chat.Members.AddRange(m);
                        if (Param(p, 'M') == "1" || type == 160 || type == 170) { /* broadcast lists: kept as groups */ }
                    }
                    else if (type == 140)
                    {
                        chat.Type = ChatType.Mailinglist;
                        if (m != null) chat.Members.AddRange(m);
                    }
                    else continue;
                    store.PutChat(chat);
                    chatIds.Add(chat.Id);
                    if (chat.Id > maxChatId) maxChatId = chat.Id;
                }
                store.SetConfig("_next_chat_id", maxChatId.ToString());
                log("Import: " + chatIds.Count + " chats");

                // ------------------------------------------------------ messages
                Dictionary<long, Dictionary<uint, string>> reactions = new Dictionary<long, Dictionary<uint, string>>();
                foreach (SqliteReader.Row r in db.Rows("reactions"))
                {
                    uint cid;
                    long dcId = r.Int("contact_id");
                    if (dcId == ContactId.Self) cid = ContactId.Self;
                    else if (!contactMap.TryGetValue(dcId, out cid)) continue;
                    Dictionary<uint, string> d;
                    if (!reactions.TryGetValue(r.Int("msg_id"), out d)) reactions[r.Int("msg_id")] = d = new Dictionary<uint, string>();
                    string reaction = r.Str("reaction").Trim();
                    if (reaction.Length > 0) d[cid] = reaction;
                }
                List<Msg> msgs = new List<Msg>();
                uint maxMsgId = 9;
                foreach (SqliteReader.Row r in db.Rows("msgs"))
                {
                    if (r.Rowid <= 9) continue;
                    uint chatId = (uint)r.Int("chat_id");
                    if (!chatIds.Contains(chatId)) continue;
                    if (r.Int("hidden") != 0 || r.Int("deleted") != 0) continue;
                    Dictionary<char, string> p = Params(r.Str("param"));
                    long from = r.Int("from_id");
                    uint fromId;
                    if (from == ContactId.Self || from == ContactId.Info || from == ContactId.Device) fromId = (uint)from;
                    else if (!contactMap.TryGetValue(from, out fromId)) fromId = ContactId.Info;
                    Msg m = new Msg
                    {
                        Id = (uint)r.Rowid,
                        ChatId = chatId,
                        FromId = fromId,
                        Timestamp = Time(r.Int("timestamp")),
                        TimestampRcvd = Time(r.Int("timestamp_rcvd")),
                        State = (MsgState)r.Int("state"),
                        ViewType = MapViewType(r.Int("type")),
                        Text = r.Str("txt"),
                        Subject = r.Str("subject"),
                        RfcMsgId = r.Str("rfc724_mid"),
                        InReplyTo = r.Str("mime_in_reply_to").Trim('<', '>', ' '),
                        Error = r.Str("error"),
                        IsInfo = from == ContactId.Info || Param(p, 'S') != null,
                        IsEncrypted = Param(p, 'c') == "1",
                        IsSigned = Param(p, 'c') == "1",
                        IsForwarded = Param(p, 'a') == "1",
                        QuoteText = Param(p, 'q'),
                        FileName = Param(p, 'v'),
                        FileMime = Param(p, 'm'),
                    };
                    if (m.Timestamp == DateTime.MinValue) m.Timestamp = Time(r.Int("timestamp_sent"));
                    string file = BlobName(Param(p, 'f'));
                    if (file != null)
                    {
                        m.File = file;
                        if (m.FileName == null) m.FileName = file;
                        try { m.FileBytes = new FileInfo(store.BlobPath(file)).Length; } catch (Exception) { }
                    }
                    int duration;
                    if (int.TryParse(Param(p, 'd') ?? "", out duration)) m.Duration = duration;
                    Dictionary<uint, string> re;
                    if (reactions.TryGetValue(r.Rowid, out re)) m.Reactions = re;
                    if (m.State == MsgState.Undefined) m.State = fromId == ContactId.Self ? MsgState.OutDelivered : MsgState.InSeen;
                    msgs.Add(m);
                    if (m.Id > maxMsgId) maxMsgId = m.Id;
                }
                msgs.Sort((a, b) => a.Id.CompareTo(b.Id));
                foreach (Msg m in msgs) store.AddMsg(m);
                store.SetConfig("_next_msg_id", maxMsgId.ToString());
                log("Import: " + msgs.Count + " messages");

                // -------------------------------------------------------- tokens
                foreach (SqliteReader.Row r in db.Rows("tokens"))
                {
                    long ns = r.Int("namespc");
                    string value = r.Str("token");
                    if (value.Length == 0 || (ns != 100 && ns != 110)) continue;
                    uint chatId = 0;
                    string fk = r.Str("foreign_key");
                    uint.TryParse(fk, out chatId);
                    store.Tokens.Add(new Token { Namespace = ns == 100 ? "invitenumber" : "auth", ChatId = chatId, Value = value, Created = Time(r.Int("timestamp")) });
                }
                store.TokensChanged();
            }
            store.Flush();
        }

        static string Get(Dictionary<string, string> d, string key, string def) { string v; return d.TryGetValue(key, out v) ? v : def; }

        static ViewType MapViewType(long t)
        {
            switch (t)
            {
                case 20: return ViewType.Image;
                case 21: return ViewType.Gif;
                case 23: return ViewType.Sticker;
                case 40: return ViewType.Audio;
                case 41: return ViewType.Voice;
                case 50: return ViewType.Video;
                case 60: case 70: case 80: case 95: return ViewType.File;
                case 90: return ViewType.Vcard;
                default: return ViewType.Text;
            }
        }

        // deltachat-core 2.x: the `transports` table, configured_param JSON with imap/smtp
        // candidate lists. False when the table is missing (older cores).
        static bool ImportTransports(SqliteReader db, DcStore store, string addr, Action<string> log)
        {
            if (db.GetTable("transports") == null) return false;
            foreach (SqliteReader.Row r in db.Rows("transports"))
            {
                Dictionary<string, object> cp = Json.Parse(r.Str("configured_param")) as Dictionary<string, object>;
                if (cp == null) continue;
                if (!string.Equals(Json.Str(cp, "addr"), addr, StringComparison.OrdinalIgnoreCase) && r.Rowid != 1) continue;
                Dictionary<string, object> imap = PickServer(Json.List(cp, "imap"));
                Dictionary<string, object> smtp = PickServer(Json.List(cp, "smtp"));
                if (imap == null || smtp == null) continue;
                Dictionary<string, object> ic = Json.Obj(imap, "connection"), sc = Json.Obj(smtp, "connection");
                string imapUser = Json.Str(imap, "user"); if (imapUser.Length == 0) imapUser = Json.Str(cp, "imap_user"); if (imapUser.Length == 0) imapUser = addr;
                string smtpUser = Json.Str(smtp, "user"); if (smtpUser.Length == 0) smtpUser = Json.Str(cp, "smtp_user"); if (smtpUser.Length == 0) smtpUser = imapUser;
                string imapPw = Json.Str(cp, "imap_password"), smtpPw = Json.Str(cp, "smtp_password");
                if (smtpPw.Length == 0) smtpPw = imapPw;
                store.SetConfig("configured_mail_server", Json.Str(ic, "host"));
                store.SetConfig("configured_mail_port", Json.Num(ic, "port").ToString());
                store.SetConfig("configured_mail_security", ((int)Security(Json.Str(ic, "security"))).ToString());
                store.SetConfig("configured_mail_user", imapUser);
                store.SetConfig("configured_mail_pw", imapPw);
                store.SetConfig("configured_send_server", Json.Str(sc, "host"));
                store.SetConfig("configured_send_port", Json.Num(sc, "port").ToString());
                store.SetConfig("configured_send_security", ((int)Security(Json.Str(sc, "security"))).ToString());
                store.SetConfig("configured_send_user", smtpUser);
                store.SetConfig("configured_send_pw", smtpPw);
                log("Import: IMAP " + Json.Str(ic, "host") + ":" + Json.Num(ic, "port") + ", SMTP " + Json.Str(sc, "host") + ":" + Json.Num(sc, "port"));
                return true;
            }
            return false;
        }

        // The first candidate on a regular mail port; 443 is a chatmail fallback for
        // networks that block everything else, and not something this app tries first.
        static Dictionary<string, object> PickServer(List<object> candidates)
        {
            Dictionary<string, object> first = null;
            foreach (object o in candidates)
            {
                Dictionary<string, object> c = o as Dictionary<string, object>;
                if (c == null) continue;
                if (first == null) first = c;
                if (Json.Num(Json.Obj(c, "connection"), "port") != 443) return c;
            }
            return first;
        }

        static SocketSecurity Security(string s)
        {
            switch ((s ?? "").ToLowerInvariant())
            {
                case "starttls": return SocketSecurity.StartTls;
                case "plain": return SocketSecurity.Plain;
                default: return SocketSecurity.Ssl;
            }
        }

        // Cores before the transports table: configured_* keys in config.
        static void ImportLegacyServers(Dictionary<string, string> config, DcStore store)
        {
            string[] keys = { "configured_mail_server", "configured_mail_port", "configured_mail_user", "configured_mail_pw",
                "configured_send_server", "configured_send_port", "configured_send_user", "configured_send_pw" };
            foreach (string k in keys) if (config.ContainsKey(k)) store.SetConfig(k, config[k]);
            if (string.IsNullOrEmpty(store.GetConfig("configured_mail_pw"))) store.SetConfig("configured_mail_pw", Get(config, "mail_pw", ""));
            if (string.IsNullOrEmpty(store.GetConfig("configured_send_pw"))) store.SetConfig("configured_send_pw", store.GetConfig("configured_mail_pw"));
            // DC's socket flags: 1 = SSL, 2 = STARTTLS, 3 = plain, like ours.
            store.SetConfig("configured_mail_security", Get(config, "configured_mail_security", "1"));
            store.SetConfig("configured_send_security", Get(config, "configured_send_security", "1"));
            if (string.IsNullOrEmpty(store.GetConfig("configured_mail_server"))) throw new IOException("The backup holds no server settings.");
        }
    }
}
