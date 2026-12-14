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

// Contacts: dc_create_contact, dc_lookup_contact_id_by_addr, dc_get_contact,
// dc_delete_contact, dc_block_contact and the list behind dc_get_contacts. The plugin
// creates a contact from an e-mail address typed into the search dialog, then a chat for
// it; that is CreateContact followed by CreateChatByContactId.
using System;
using System.Collections.Generic;
using DeltaChat.Core.Autocrypt;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Model;

namespace DeltaChat.Core
{
    public sealed partial class DcContext
    {
        public Contact GetContact(uint id)
        {
            lock (SyncRoot)
            {
                Contact c;
                if (!Store.Contacts.TryGetValue(id, out c)) return null;
                if (id == ContactId.Self)
                {
                    c.Addr = SelfAddr;
                    c.Name = GetConfig("displayname") ?? "";
                    c.Status = GetConfig("selfstatus") ?? "";
                    c.Avatar = GetConfig("selfavatar");
                }
                return c;
            }
        }

        public uint LookupContactIdByAddr(string addr)
        {
            addr = MailAddress.Normalize(addr);
            lock (SyncRoot)
            {
                if (addr.Length == 0) return 0;
                if (addr == SelfAddr) return ContactId.Self;
                foreach (Contact c in Store.Contacts.Values)
                    if (!c.IsSpecial && c.Addr == addr && c.Origin >= ContactOrigin.IncomingReplyTo) return c.Id;
                return 0;
            }
        }

        // dc_create_contact: a contact the user asked for, by address.
        public uint CreateContact(string name, string addr)
        {
            using (Lock())
            {
                return AddOrLookupContact(name, addr, ContactOrigin.ManuallyCreated, true);
            }
        }

        // Finds or creates the contact for an address, raising its origin if the new
        // reason for knowing it is a stronger one. A name is stored as the user's own
        // when set deliberately, else as the name the contact announced.
        internal uint AddOrLookupContact(string name, string addr, ContactOrigin origin, bool nameIsManual)
        {
            addr = MailAddress.Normalize(addr);
            if (!MailAddress.IsValid(addr)) return 0;
            if (addr == SelfAddr) return ContactId.Self;
            name = (name ?? "").Trim();
            // A "name" that is just the address again is no name.
            if (string.Equals(name, addr, StringComparison.OrdinalIgnoreCase)) name = "";

            Contact found = null;
            foreach (Contact c in Store.Contacts.Values)
                if (!c.IsSpecial && c.Addr == addr) { found = c; break; }

            bool changed = false;
            if (found == null)
            {
                found = new Contact { Id = Store.NextContactId(), Addr = addr, Origin = origin };
                if (nameIsManual) found.Name = name; else found.AuthName = name;
                Store.PutContact(found);
                changed = true;
            }
            else
            {
                if (origin > found.Origin) { found.Origin = origin; changed = true; }
                if (name.Length > 0)
                {
                    if (nameIsManual && found.Name != name) { found.Name = name; changed = true; }
                    else if (!nameIsManual && found.AuthName != name) { found.AuthName = name; changed = true; }
                }
                if (changed) Store.PutContact(found);
            }
            if (changed) Emit(DcEventId.ContactsChanged, found.Id, 0);
            return found.Id;
        }

        // The contacts worth listing: known by more than an incoming Cc.
        public List<uint> GetContacts(string query)
        {
            lock (SyncRoot)
            {
                List<Contact> list = new List<Contact>();
                foreach (Contact c in Store.Contacts.Values)
                {
                    if (c.IsSpecial || c.Blocked) continue;
                    if (c.Origin < ContactOrigin.IncomingReplyTo) continue;
                    if (!string.IsNullOrEmpty(query) &&
                        c.Addr.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                        c.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    list.Add(c);
                }
                list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
                List<uint> ids = new List<uint>();
                foreach (Contact c in list) ids.Add(c.Id);
                return ids;
            }
        }

        public List<uint> GetBlockedContacts()
        {
            lock (SyncRoot)
            {
                List<uint> ids = new List<uint>();
                foreach (Contact c in Store.Contacts.Values) if (c.Blocked) ids.Add(c.Id);
                return ids;
            }
        }

        public void SetContactName(uint id, string name)
        {
            using (Lock())
            {
                Contact c;
                if (!Store.Contacts.TryGetValue(id, out c) || c.IsSpecial) return;
                c.Name = (name ?? "").Trim();
                Store.PutContact(c);
                Emit(DcEventId.ContactsChanged, id, 0);
                foreach (Chat chat in new List<Chat>(Store.Chats.Values))
                    if (chat.Type == ChatType.Single && chat.Members.Contains(id)) Emit(DcEventId.ChatModified, chat.Id, 0);
            }
        }

        public void BlockContact(uint id, bool block)
        {
            using (Lock())
            {
                Contact c;
                if (!Store.Contacts.TryGetValue(id, out c) || c.IsSpecial) return;
                c.Blocked = block;
                Store.PutContact(c);
                // Snapshot the chats before touching them: PutChat and the inline event
                // handlers fired by Emit can modify Store.Chats, and iterating the live
                // dictionary while it changes throws "collection was modified" (this crashed
                // the app on block). Collect the affected ids, then emit after the loop.
                List<uint> affected = new List<uint>();
                foreach (Chat chat in new List<Chat>(Store.Chats.Values))
                {
                    if (chat.Type != ChatType.Single || !chat.Members.Contains(id)) continue;
                    chat.Blocked = block ? Blocked.Manually : Blocked.Not;
                    Store.PutChat(chat);
                    affected.Add(chat.Id);
                }
                foreach (uint cid in affected) Emit(DcEventId.ChatModified, cid, 0);
                Emit(DcEventId.ContactsChanged, id, 0);
                Emit(DcEventId.ChatlistChanged, 0, 0);
            }
        }

        // dc_delete_contact: refused while the contact is in a group, as in deltachat-core.
        public bool DeleteContact(uint id)
        {
            using (Lock())
            {
                Contact c;
                if (!Store.Contacts.TryGetValue(id, out c) || c.IsSpecial) return false;
                foreach (Chat chat in Store.Chats.Values)
                    if (chat.Type == ChatType.Group && chat.Members.Contains(id)) return false;
                Store.RemoveContact(id);
                Emit(DcEventId.ContactsChanged, 0, 0);
                return true;
            }
        }

        // Encryption state as the UI shows it: whether we hold a key for this contact.
        public bool ContactHasKey(uint id)
        {
            lock (SyncRoot)
            {
                Contact c = GetContact(id);
                if (c == null) return false;
                if (id == ContactId.Self) return selfKey != null;
                return PeerstateRules.HasKey(Store.GetPeerstate(c.Addr));
            }
        }

        public string ContactFingerprint(uint id)
        {
            lock (SyncRoot)
            {
                Contact c = GetContact(id);
                if (c == null) return "";
                if (id == ContactId.Self) return SelfFingerprint;
                Peerstate p = Store.GetPeerstate(c.Addr);
                if (p == null) return "";
                return p.VerifiedKeyFingerprint ?? p.PublicKeyFingerprint ?? p.GossipKeyFingerprint ?? "";
            }
        }

        // "1234 5678 ..." grouping of a fingerprint for display.
        public static string FormatFingerprint(string fp)
        {
            if (string.IsNullOrEmpty(fp)) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < fp.Length; i += 4)
            {
                if (i > 0) sb.Append(i % 20 == 0 ? '\n' : ' ');
                sb.Append(fp, i, Math.Min(4, fp.Length - i));
            }
            return sb.ToString();
        }
    }
}
