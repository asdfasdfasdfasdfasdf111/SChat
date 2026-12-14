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

// Chats: dc_create_chat_by_contact_id, dc_get_chat, dc_get_chatlist, dc_accept_chat,
// dc_block_chat, dc_delete_chat, the group calls, and dc_chat_can_send that the plugin
// consults to mark a contact read-only.
using System;
using System.Collections.Generic;
using DeltaChat.Core.Model;

namespace DeltaChat.Core
{
    public sealed partial class DcContext
    {
        public Chat GetChat(uint id)
        {
            lock (SyncRoot)
            {
                Chat c;
                return Store.Chats.TryGetValue(id, out c) ? c : null;
            }
        }

        // The 1:1 chat with a contact, if there is one.
        public uint GetChatIdByContactId(uint contactId)
        {
            lock (SyncRoot)
            {
                foreach (Chat c in Store.Chats.Values)
                    if (c.Type == ChatType.Single && c.Members.Count == 1 && c.Members[0] == contactId) return c.Id;
                return 0;
            }
        }

        // dc_create_chat_by_contact_id: also what accepting a contact request does.
        public uint CreateChatByContactId(uint contactId)
        {
            using (Lock())
            {
                Contact contact;
                if (!Store.Contacts.TryGetValue(contactId, out contact)) return 0;
                if (contactId != ContactId.Self && contact.IsSpecial) return 0;

                uint existing = GetChatIdByContactId(contactId);
                if (existing != 0)
                {
                    Chat c = Store.Chats[existing];
                    if (c.Blocked != Blocked.Not)
                    {
                        c.Blocked = Blocked.Not;
                        Store.PutChat(c);
                        Emit(DcEventId.ChatModified, c.Id, 0);
                    }
                    if (contact.Origin < ContactOrigin.CreateChat && !contact.IsSpecial)
                    {
                        contact.Origin = ContactOrigin.CreateChat;
                        Store.PutContact(contact);
                    }
                    Emit(DcEventId.ChatlistChanged, 0, 0);
                    return existing;
                }
                return CreateSingleChat(contact, Blocked.Not);
            }
        }

        internal uint CreateSingleChat(Contact contact, Blocked blocked)
        {
            Chat chat = new Chat
            {
                Id = Store.NextChatId(),
                Type = ChatType.Single,
                Name = contact.DisplayName,
                Created = Now,
                Blocked = blocked,
                IsProtected = contact.IsVerified,
            };
            chat.Members.Add(contact.Id);
            Store.PutChat(chat);
            if (blocked == Blocked.Not && contact.Origin < ContactOrigin.CreateChat && !contact.IsSpecial)
            {
                contact.Origin = ContactOrigin.CreateChat;
                Store.PutContact(contact);
            }
            Emit(DcEventId.ChatlistChanged, 0, 0);
            return chat.Id;
        }

        // The display name of a chat: a group's name, or the contact's current name.
        public string GetChatName(uint chatId)
        {
            lock (SyncRoot)
            {
                Chat c = GetChat(chatId);
                if (c == null) return "";
                if (c.Type == ChatType.Single && c.Members.Count == 1)
                {
                    Contact partner = GetContact(c.Members[0]);
                    if (partner != null) return partner.Id == ContactId.Self ? "Saved Messages" : partner.DisplayName;
                }
                return c.Name;
            }
        }

        public string GetChatAvatar(uint chatId)
        {
            lock (SyncRoot)
            {
                Chat c = GetChat(chatId);
                if (c == null) return null;
                if (c.Type == ChatType.Single && c.Members.Count == 1)
                {
                    Contact partner = GetContact(c.Members[0]);
                    return partner == null ? null : partner.Avatar;
                }
                return c.Avatar;
            }
        }

        // dc_get_chatlist: newest first, requests included and flagged, archived left out
        // unless asked for.
        public List<ChatlistItem> GetChatlist(bool archivedOnly, string query)
        {
            lock (SyncRoot)
            {
                List<ChatlistItem> items = new List<ChatlistItem>();
                foreach (Chat c in Store.Chats.Values)
                {
                    if (c.Id <= ChatId.LastSpecial) continue;
                    // A blocked 1:1 contact stays in the list (marked blocked, with an unblock
                    // option) so it can be managed; a blocked/left group stays hidden.
                    if (c.Blocked == Blocked.Manually && c.Type != ChatType.Single) continue;
                    bool archived = c.Visibility == ChatVisibility.Archived;
                    if (archived != archivedOnly) continue;
                    if (!string.IsNullOrEmpty(query) && GetChatName(c.Id).IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    ChatlistItem item = new ChatlistItem { ChatId = c.Id, Chat = c };
                    List<Msg> msgs = Store.ChatMsgs(c.Id);
                    for (int i = msgs.Count - 1; i >= 0; i--)
                    {
                        if (msgs[i].Hidden) continue;
                        item.LastMsg = msgs[i];
                        item.LastMsgId = msgs[i].Id;
                        break;
                    }
                    foreach (Msg m in msgs) if (m.State == MsgState.InFresh && !m.Hidden) item.FreshCount++;
                    items.Add(item);
                }
                items.Sort((a, b) =>
                {
                    bool ap = a.Chat.Visibility == ChatVisibility.Pinned, bp = b.Chat.Visibility == ChatVisibility.Pinned;
                    if (ap != bp) return ap ? -1 : 1;
                    DateTime at = a.LastMsg != null ? a.LastMsg.Sort : a.Chat.Created;
                    DateTime bt = b.LastMsg != null ? b.LastMsg.Sort : b.Chat.Created;
                    return bt.CompareTo(at);
                });
                return items;
            }
        }

        public bool HasArchivedChats()
        {
            lock (SyncRoot)
            {
                foreach (Chat c in Store.Chats.Values)
                    if (c.Visibility == ChatVisibility.Archived && c.Blocked != Blocked.Manually) return true;
                return false;
            }
        }

        // dc_accept_chat: turns a contact request into a normal chat.
        public void AcceptChat(uint chatId)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                if (c == null) return;
                if (c.Blocked != Blocked.Not)
                {
                    c.Blocked = Blocked.Not;
                    Store.PutChat(c);
                }
                foreach (uint id in c.Members)
                {
                    Contact contact;
                    if (Store.Contacts.TryGetValue(id, out contact) && !contact.IsSpecial && contact.Origin < ContactOrigin.CreateChat)
                    {
                        contact.Origin = ContactOrigin.CreateChat;
                        Store.PutContact(contact);
                    }
                }
                Emit(DcEventId.ChatModified, chatId, 0);
                Emit(DcEventId.ChatlistChanged, 0, 0);
            }
        }

        // dc_block_chat: for a 1:1 chat, blocks the contact; for a group, leaves it hidden.
        public void BlockChat(uint chatId)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                if (c == null) return;
                if (c.Type == ChatType.Single && c.Members.Count == 1) BlockContact(c.Members[0], true);
                else
                {
                    c.Blocked = Blocked.Manually;
                    Store.PutChat(c);
                    Emit(DcEventId.ChatModified, chatId, 0);
                    Emit(DcEventId.ChatlistChanged, 0, 0);
                }
            }
        }

        // Reverse of BlockChat for a 1:1 chat: unblocks the contact so its messages arrive
        // again. (Groups are not shown while blocked, so there is nothing to unblock there.)
        public void UnblockChat(uint chatId)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                if (c == null) return;
                if (c.Type == ChatType.Single && c.Members.Count == 1) BlockContact(c.Members[0], false);
                else
                {
                    c.Blocked = Blocked.Not;
                    Store.PutChat(c);
                    Emit(DcEventId.ChatModified, chatId, 0);
                    Emit(DcEventId.ChatlistChanged, 0, 0);
                }
            }
        }

        // dc_delete_chat: the local copy and, when configured, the server copies.
        public void DeleteChat(uint chatId)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                if (c == null) return;
                List<Msg> msgs = new List<Msg>(Store.ChatMsgs(chatId));
                foreach (Msg m in msgs) DeleteMsgInternal(m, true);
                Store.RemoveChat(c);
                Emit(DcEventId.ChatDeleted, chatId, 0);
                Emit(DcEventId.ChatlistChanged, 0, 0);
            }
        }

        public void SetChatVisibility(uint chatId, ChatVisibility visibility)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                if (c == null) return;
                c.Visibility = visibility;
                Store.PutChat(c);
                Emit(DcEventId.ChatModified, chatId, 0);
                Emit(DcEventId.ChatlistChanged, 0, 0);
            }
        }

        public void SetChatMuted(uint chatId, bool muted)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                if (c == null) return;
                c.IsMuted = muted;
                Store.PutChat(c);
                Emit(DcEventId.ChatModified, chatId, 0);
            }
        }

        public List<uint> GetChatContacts(uint chatId)
        {
            lock (SyncRoot)
            {
                Chat c = GetChat(chatId);
                return c == null ? new List<uint>() : new List<uint>(c.Members);
            }
        }

        public bool ChatCanSend(uint chatId)
        {
            lock (SyncRoot)
            {
                Chat c = GetChat(chatId);
                return c != null && c.CanSend;
            }
        }

        // Whether the next message to this chat would be encrypted: every member has a key.
        public bool ChatIsEncrypted(uint chatId)
        {
            lock (SyncRoot)
            {
                Chat c = GetChat(chatId);
                if (c == null || !GetConfigBool("e2ee_enabled")) return false;
                foreach (uint id in c.Members)
                {
                    if (id == ContactId.Self) continue;
                    Contact contact = GetContact(id);
                    if (contact == null || !Autocrypt.PeerstateRules.HasKey(Store.GetPeerstate(contact.Addr))) return false;
                }
                return true;
            }
        }

        public void SetDraft(uint chatId, string text)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                if (c == null) return;
                if (c.Draft == (text ?? "")) return;
                c.Draft = text ?? "";
                Store.PutChat(c);
            }
        }

        // Marks every fresh message noticed: the badge count drops, the messages stay
        // unread for the read-receipt logic (dc_marknoticed_chat).
        public void MarknoticedChat(uint chatId)
        {
            using (Lock())
            {
                bool any = false;
                foreach (Msg m in Store.ChatMsgs(chatId))
                    if (m.State == MsgState.InFresh) { m.State = MsgState.InNoticed; any = true; }
                if (any)
                {
                    Store.MarkDirty(System.IO.Path.Combine("msgs", chatId + ".json"));
                    Emit(DcEventId.MsgsNoticed, chatId, 0);
                    Emit(DcEventId.ChatlistItemChanged, chatId, 0);
                }
            }
        }

        // ------------------------------------------------------------- groups
        public uint CreateGroupChat(bool isProtected, string name)
        {
            using (Lock())
            {
                Chat chat = new Chat
                {
                    Id = Store.NextChatId(),
                    Type = ChatType.Group,
                    Name = (name ?? "").Trim().Length == 0 ? "Group" : name.Trim(),
                    GrpId = RandomId(16),
                    Created = Now,
                    IsProtected = isProtected,
                };
                chat.Members.Add(ContactId.Self);
                Store.PutChat(chat);
                Emit(DcEventId.ChatlistChanged, 0, 0);
                return chat.Id;
            }
        }

        public bool IsContactInChat(uint chatId, uint contactId)
        {
            lock (SyncRoot)
            {
                Chat c = GetChat(chatId);
                return c != null && c.Members.Contains(contactId);
            }
        }

        // dc_add_contact_to_chat: a member-added message goes out to everyone.
        public bool AddContactToChat(uint chatId, uint contactId)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                Contact contact = GetContact(contactId);
                if (c == null || contact == null || c.Type != ChatType.Group || !c.SelfInGroup) return false;
                if (c.IsProtected && !contact.IsVerified) { Error("Contact is not verified."); return false; }
                if (c.Members.Contains(contactId)) return true;
                c.Members.Add(contactId);
                Store.PutChat(c);
                Emit(DcEventId.ChatModified, chatId, 0);

                if (Store.ChatMsgs(chatId).Count > 0 || c.Members.Count > 2)
                {
                    Msg m = NewSystemMsg(c, "Member " + contact.DisplayName + " added.");
                    m.Text = "Member " + contact.DisplayName + " added by me.";
                    SendSystemMsg(c, m, "Chat-Group-Member-Added", contact.Addr);
                }
                return true;
            }
        }

        public bool RemoveContactFromChat(uint chatId, uint contactId)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                Contact contact = GetContact(contactId);
                if (c == null || contact == null || c.Type != ChatType.Group || !c.SelfInGroup) return false;
                if (!c.Members.Contains(contactId)) return false;

                // Announced while the leaver is still a member so they receive it too.
                if (Store.ChatMsgs(chatId).Count > 0)
                {
                    Msg m = NewSystemMsg(c, contactId == ContactId.Self ? "Group left by me." : "Member " + contact.DisplayName + " removed by me.");
                    SendSystemMsg(c, m, "Chat-Group-Member-Removed", contact.Addr);
                }
                c.Members.Remove(contactId);
                Store.PutChat(c);
                Emit(DcEventId.ChatModified, chatId, 0);
                return true;
            }
        }

        public bool SetChatName(uint chatId, string name)
        {
            using (Lock())
            {
                Chat c = GetChat(chatId);
                name = (name ?? "").Trim();
                if (c == null || c.Type != ChatType.Group || name.Length == 0 || !c.SelfInGroup) return false;
                if (c.Name == name) return true;
                string old = c.Name;
                c.Name = name;
                Store.PutChat(c);
                Emit(DcEventId.ChatModified, chatId, 0);
                if (Store.ChatMsgs(chatId).Count > 0)
                {
                    Msg m = NewSystemMsg(c, "Group name changed from \"" + old + "\" to \"" + name + "\" by me.");
                    SendSystemMsg(c, m, "Chat-Group-Name-Changed", old);
                }
                return true;
            }
        }

        Msg NewSystemMsg(Chat c, string text)
        {
            return new Msg
            {
                Id = Store.NextMsgId(),
                ChatId = c.Id,
                FromId = ContactId.Self,
                Timestamp = Now,
                TimestampRcvd = Now,
                State = MsgState.OutPending,
                Text = text,
                IsInfo = true,
            };
        }

        void SendSystemMsg(Chat c, Msg m, string headerName, string headerValue)
        {
            List<KeyValuePair<string, string>> extra = new List<KeyValuePair<string, string>>();
            extra.Add(new KeyValuePair<string, string>(headerName, headerValue));
            QueueOutgoing(c, m, extra, false);
        }

        // Where the "info" contact sits: internal lines like "Alice added Bob".
        internal void AddInfoMsg(Chat chat, string text, DateTime time)
        {
            Msg m = new Msg
            {
                Id = Store.NextMsgId(),
                ChatId = chat.Id,
                FromId = ContactId.Info,
                Timestamp = time,
                TimestampRcvd = Now,
                State = MsgState.InNoticed,
                Text = text,
                IsInfo = true,
            };
            Store.AddMsg(m);
            Emit(DcEventId.MsgsChanged, chat.Id, m.Id);
        }
    }
}
