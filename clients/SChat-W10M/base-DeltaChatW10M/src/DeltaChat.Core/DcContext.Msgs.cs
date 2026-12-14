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

// Messages: dc_send_text_msg / dc_send_msg, dc_get_msg, dc_get_chat_msgs,
// dc_markseen_msgs, dc_delete_msgs, dc_send_reaction, dc_forward_msgs. Sending stores
// the message as OUT_PENDING, renders it, and queues an SMTP job; the scheduler reports
// back through OnJobDone, which moves the state on and raises MSG_DELIVERED or
// MSG_FAILED - the two events the plugin maps to its own acknowledgements.
using System;
using System.Collections.Generic;
using System.IO;
using DeltaChat.Core.Model;
using DeltaChat.Core.Sync;

namespace DeltaChat.Core
{
    public sealed partial class DcContext
    {
        public Msg GetMsg(uint id)
        {
            lock (SyncRoot) return Store.GetMsg(id);
        }

        public List<uint> GetChatMsgs(uint chatId)
        {
            lock (SyncRoot)
            {
                List<uint> ids = new List<uint>();
                foreach (Msg m in Store.ChatMsgs(chatId)) if (!m.Hidden) ids.Add(m.Id);
                return ids;
            }
        }

        public List<Msg> GetChatMsgObjects(uint chatId)
        {
            lock (SyncRoot)
            {
                List<Msg> list = new List<Msg>();
                foreach (Msg m in Store.ChatMsgs(chatId)) if (!m.Hidden) list.Add(m);
                return list;
            }
        }

        public int GetFreshMsgCnt(uint chatId)
        {
            lock (SyncRoot)
            {
                int n = 0;
                foreach (Msg m in Store.ChatMsgs(chatId)) if (m.State == MsgState.InFresh && !m.Hidden) n++;
                return n;
            }
        }

        // Fresh messages across all chats that are not requests, muted or archived.
        public List<uint> GetFreshMsgs()
        {
            lock (SyncRoot)
            {
                List<uint> ids = new List<uint>();
                foreach (Chat c in Store.Chats.Values)
                {
                    if (c.Blocked != Blocked.Not || c.IsMuted || c.Visibility == ChatVisibility.Archived) continue;
                    foreach (Msg m in Store.ChatMsgs(c.Id)) if (m.State == MsgState.InFresh && !m.Hidden) ids.Add(m.Id);
                }
                return ids;
            }
        }

        // How many chats (not messages) have fresh messages, using the same filter as
        // GetFreshMsgs. This is what the tile badge shows.
        public int GetFreshChatCount()
        {
            lock (SyncRoot)
            {
                int chats = 0;
                foreach (Chat c in Store.Chats.Values)
                {
                    if (c.Blocked != Blocked.Not || c.IsMuted || c.Visibility == ChatVisibility.Archived) continue;
                    foreach (Msg m in Store.ChatMsgs(c.Id))
                        if (m.State == MsgState.InFresh && !m.Hidden) { chats++; break; }
                }
                return chats;
            }
        }

        // ---------------------------------------------------------------- send
        // dc_send_text_msg: returns the new message id, 0 on failure.
        public uint SendTextMsg(uint chatId, string text)
        {
            Msg m = new Msg { Text = text ?? "" };
            return SendMsg(chatId, m);
        }

        // dc_send_msg: text, or a file already copied into the blob directory (see
        // SaveBlob), with an optional quote.
        public uint SendMsg(uint chatId, Msg m)
        {
            using (Lock())
            {
                Chat chat = GetChat(chatId);
                if (chat == null) { Error("No such chat."); return 0; }
                if (!chat.CanSend) { Error("Cannot send to this chat."); return 0; }
                if (string.IsNullOrEmpty(m.Text) && !m.HasFile) return 0;
                if (chat.Blocked == Blocked.Request) AcceptChat(chatId);

                m.Id = Store.NextMsgId();
                m.ChatId = chatId;
                m.FromId = ContactId.Self;
                m.Timestamp = Now;
                m.TimestampRcvd = Now;
                m.State = MsgState.OutPending;
                // A message with a file needs its real view type (image/audio/...); the
                // default is Text, so an attachment left at the default would show as a
                // plain file with no thumbnail. Only derive it when the caller has not
                // already chosen a media type (e.g. Voice/Sticker set explicitly).
                if (m.HasFile && (m.ViewType == ViewType.Unknown || m.ViewType == ViewType.Text))
                    m.ViewType = ViewTypeFor(m.FileMime, m.FileName);
                else if (m.ViewType == ViewType.Unknown)
                    m.ViewType = ViewType.Text;
                if (m.QuoteMsgId != 0)
                {
                    Msg q = Store.GetMsg(m.QuoteMsgId);
                    if (q != null)
                    {
                        m.InReplyTo = q.RfcMsgId;
                        if (string.IsNullOrEmpty(m.QuoteText)) m.QuoteText = string.IsNullOrEmpty(q.Text) ? (q.FileName ?? "") : q.Text;
                    }
                }
                else if (string.IsNullOrEmpty(m.InReplyTo))
                {
                    // Reply to the last message in the chat so classic mail clients thread it.
                    List<Msg> msgs = Store.ChatMsgs(chatId);
                    for (int i = msgs.Count - 1; i >= 0; i--)
                        if (!msgs[i].Hidden && !string.IsNullOrEmpty(msgs[i].RfcMsgId)) { m.InReplyTo = msgs[i].RfcMsgId; break; }
                }
                return QueueOutgoing(chat, m, null, false);
            }
        }

        internal static ViewType ViewTypeFor(string mime, string name)
        {
            string t = (mime ?? "").ToLowerInvariant();
            string ext = Path.GetExtension(name ?? "").ToLowerInvariant();
            if (t == "image/gif" || ext == ".gif") return ViewType.Gif;
            if (t.StartsWith("image/", StringComparison.Ordinal) || ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".webp") return ViewType.Image;
            if (t.StartsWith("video/", StringComparison.Ordinal) || ext == ".mp4" || ext == ".3gp" || ext == ".mov") return ViewType.Video;
            if (t.StartsWith("audio/", StringComparison.Ordinal) || ext == ".mp3" || ext == ".m4a" || ext == ".ogg" || ext == ".opus" || ext == ".aac" || ext == ".wav") return ViewType.Audio;
            if (t == "text/vcard" || t == "text/x-vcard" || ext == ".vcf") return ViewType.Vcard;
            return ViewType.File;
        }

        // Renders, stores and queues. Runs under the lock; the rendering is the expensive
        // part (encryption), acceptable for a message being sent by the user.
        internal uint QueueOutgoing(Chat chat, Msg m, IList<KeyValuePair<string, string>> extraHeaders, bool forcePlain)
        {
            RenderedMail mail;
            try
            {
                mail = new MimeFactory(this).BuildMessage(chat, m, extraHeaders, forcePlain);
            }
            catch (Exception e)
            {
                m.State = MsgState.OutFailed;
                m.Error = e.Message;
                Store.AddMsg(m);
                Emit(DcEventId.MsgsChanged, chat.Id, m.Id);
                Emit(DcEventId.MsgFailed, chat.Id, m.Id);
                Error("Could not build message: " + e.Message);
                return m.Id;
            }
            m.RfcMsgId = mail.RfcMsgId;
            m.IsEncrypted = mail.Encrypted;
            m.IsSigned = mail.Encrypted;
            Store.AddMsg(m);
            if (!m.IsInfo && !m.Hidden)
            {
                chat.LastSubject = SubjectOf(chat, m);
                Store.PutChat(chat);
            }
            EnqueueJob(m.Id, mail, m.Hidden || m.IsInfo ? "sys" : "msg");
            Emit(DcEventId.MsgsChanged, chat.Id, m.Id);
            Emit(DcEventId.ChatlistItemChanged, chat.Id, 0);
            return m.Id;
        }

        string SubjectOf(Chat chat, Msg m)
        {
            if (!string.IsNullOrEmpty(m.Subject)) return m.Subject;
            if (chat.Type == ChatType.Group) return string.IsNullOrEmpty(chat.LastSubject) ? chat.Name : chat.LastSubject;
            return string.IsNullOrEmpty(chat.LastSubject) ? "Message from " + SelfName : chat.LastSubject;
        }

        internal void EnqueueJob(uint msgId, RenderedMail mail, string kind)
        {
            if (mail.Recipients.Count == 0) return;
            SmtpJob job = new SmtpJob
            {
                Id = Store.NextJobId(),
                MsgId = msgId,
                From = SelfAddr,
                Recipients = mail.Recipients,
                Kind = kind,
                NextTry = Now,
            };
            job.BodyBlob = Store.WriteBlob("out-" + job.Id + ".eml", mail.Bytes);
            Store.SmtpJobs.Add(job);
            Store.JobsChanged();
            InterruptSmtp();
        }

        // Called by the scheduler after an SMTP attempt.
        internal void OnJobDone(SmtpJob job, bool ok, bool permanent, string error)
        {
            using (Lock())
            {
                Msg m = job.MsgId == 0 ? null : Store.GetMsg(job.MsgId);
                if (ok)
                {
                    Store.SmtpJobs.Remove(job);
                    Store.JobsChanged();
                    Store.DeleteBlob(job.BodyBlob);
                    if (m != null && m.State == MsgState.OutPending)
                    {
                        m.State = MsgState.OutDelivered;
                        Store.MsgChanged(m);
                        Emit(DcEventId.MsgDelivered, m.ChatId, m.Id);
                    }
                    Emit(DcEventId.SmtpMessageSent, 0, 0, job.Recipients.Count + " recipient(s)");
                    return;
                }
                job.Attempts++;
                job.LastError = error;
                if (permanent || job.Attempts >= 8)
                {
                    Store.SmtpJobs.Remove(job);
                    Store.JobsChanged();
                    Store.DeleteBlob(job.BodyBlob);
                    if (m != null)
                    {
                        m.State = MsgState.OutFailed;
                        m.Error = error;
                        Store.MsgChanged(m);
                        Emit(DcEventId.MsgFailed, m.ChatId, m.Id);
                    }
                    Error("Sending failed: " + error);
                }
                else
                {
                    // 30s, 1m, 2m, 4m ... between tries.
                    job.NextTry = Now.AddSeconds(30 * Math.Pow(2, job.Attempts - 1));
                    Store.JobsChanged();
                    if (m != null) { m.Error = error; Store.MsgChanged(m); }
                    Warn("Sending failed, will retry: " + error);
                }
            }
        }

        // Copies a file into the blob directory; the returned name goes into Msg.File.
        public string SaveBlob(string suggestedName, byte[] data)
        {
            lock (SyncRoot) return Store.WriteBlob(suggestedName, data);
        }

        // ------------------------------------------------------------ mark seen
        // dc_markseen_msgs: read state locally, \Seen on the server, and a read receipt
        // when the sender asked for one and receipts are enabled.
        public void MarkseenMsgs(IList<uint> msgIds)
        {
            using (Lock())
            {
                HashSet<uint> chats = new HashSet<uint>();
                foreach (uint id in msgIds)
                {
                    Msg m = Store.GetMsg(id);
                    if (m == null || m.IsOutgoing) continue;
                    Chat chat = GetChat(m.ChatId);
                    if (chat == null) continue;
                    if (m.State == MsgState.InFresh || m.State == MsgState.InNoticed)
                    {
                        m.State = MsgState.InSeen;
                        Store.MsgChanged(m);
                        chats.Add(m.ChatId);
                        if (m.ServerUid > 0) QueueImapFlag(m.ServerUid);
                    }
                    if (m.MdnRequested && !m.MdnSent && chat.Blocked == Blocked.Not && GetConfigBool("mdns_enabled") && !m.Hidden)
                    {
                        Contact sender = GetContact(m.FromId);
                        if (sender != null && !sender.IsSpecial)
                        {
                            try
                            {
                                RenderedMail mdn = new MimeFactory(this).BuildMdn(m, sender);
                                EnqueueJob(0, mdn, "mdn");
                                m.MdnSent = true;
                                Store.MsgChanged(m);
                            }
                            catch (Exception e) { Warn("Could not build read receipt: " + e.Message); }
                        }
                    }
                }
                foreach (uint c in chats)
                {
                    Emit(DcEventId.MsgsNoticed, c, 0);
                    Emit(DcEventId.ChatlistItemChanged, c, 0);
                }
                if (chats.Count > 0) Interrupt();
            }
        }

        // UIDs waiting for a \Seen flag on the server, applied by the IMAP loop.
        internal readonly List<long> PendingSeenUids = new List<long>();
        internal readonly List<long> PendingDeleteUids = new List<long>();

        void QueueImapFlag(long uid)
        {
            lock (PendingSeenUids) if (!PendingSeenUids.Contains(uid)) PendingSeenUids.Add(uid);
        }

        // ------------------------------------------------------------- delete
        // dc_delete_msgs: locally always; on the server when delete_server_after is set.
        public void DeleteMsgs(IList<uint> msgIds)
        {
            using (Lock())
            {
                HashSet<uint> chats = new HashSet<uint>();
                foreach (uint id in msgIds)
                {
                    Msg m = Store.GetMsg(id);
                    if (m == null) continue;
                    chats.Add(m.ChatId);
                    DeleteMsgInternal(m, GetConfigInt("delete_server_after") != 0);
                    Emit(DcEventId.MsgDeleted, m.ChatId, m.Id);
                }
                foreach (uint c in chats)
                {
                    Emit(DcEventId.MsgsChanged, c, 0);
                    Emit(DcEventId.ChatlistItemChanged, c, 0);
                }
                Interrupt();
            }
        }

        void DeleteMsgInternal(Msg m, bool onServer)
        {
            if (m.HasFile) Store.DeleteBlob(m.File);
            if (onServer && m.ServerUid > 0)
                lock (PendingDeleteUids) if (!PendingDeleteUids.Contains(m.ServerUid)) PendingDeleteUids.Add(m.ServerUid);
            // Moved to the trash chat rather than forgotten: the Message-ID stays known so
            // a copy still on the server is not downloaded again.
            Store.RemoveMsg(m);
            m.Text = "";
            m.File = null;
            m.QuoteText = null;
            m.Reactions = new Dictionary<uint, string>();
            m.ChatId = ChatId.Trash;
            Store.AddMsg(m);
        }

        // Asks the other side to delete too: the Chat-Delete header.
        public void DeleteMsgsForAll(IList<uint> msgIds)
        {
            using (Lock())
            {
                foreach (uint id in msgIds)
                {
                    Msg m = Store.GetMsg(id);
                    if (m == null || !m.IsOutgoing || string.IsNullOrEmpty(m.RfcMsgId)) continue;
                    Chat chat = GetChat(m.ChatId);
                    if (chat == null) continue;
                    Msg req = new Msg
                    {
                        Id = Store.NextMsgId(),
                        ChatId = chat.Id,
                        FromId = ContactId.Self,
                        Timestamp = Now,
                        TimestampRcvd = Now,
                        State = MsgState.OutPending,
                        Text = "🗑",
                        Hidden = true,
                        IsInfo = true,
                    };
                    List<KeyValuePair<string, string>> extra = new List<KeyValuePair<string, string>>();
                    extra.Add(new KeyValuePair<string, string>("Chat-Delete", "<" + m.RfcMsgId + ">"));
                    QueueOutgoing(chat, req, extra, false);
                }
                DeleteMsgs(msgIds);
            }
        }

        // The Chat-Edit header: the text of an own message replaced everywhere.
        public bool SendEdit(uint msgId, string newText)
        {
            using (Lock())
            {
                Msg m = Store.GetMsg(msgId);
                newText = (newText ?? "").Trim();
                if (m == null || !m.IsOutgoing || newText.Length == 0 || string.IsNullOrEmpty(m.RfcMsgId)) return false;
                Chat chat = GetChat(m.ChatId);
                if (chat == null) return false;
                Msg req = new Msg
                {
                    Id = Store.NextMsgId(),
                    ChatId = chat.Id,
                    FromId = ContactId.Self,
                    Timestamp = Now,
                    TimestampRcvd = Now,
                    State = MsgState.OutPending,
                    Text = "✏️" + newText,
                    InReplyTo = m.RfcMsgId,
                    Hidden = true,
                    IsInfo = true,
                };
                List<KeyValuePair<string, string>> extra = new List<KeyValuePair<string, string>>();
                extra.Add(new KeyValuePair<string, string>("Chat-Edit", "<" + m.RfcMsgId + ">"));
                QueueOutgoing(chat, req, extra, false);
                m.Text = newText;
                Store.MsgChanged(m);
                Emit(DcEventId.MsgsChanged, chat.Id, m.Id);
                return true;
            }
        }

        // ----------------------------------------------------------- reactions
        // dc_send_reaction: one reaction per sender per message; "" retracts.
        public bool SendReaction(uint msgId, string reaction)
        {
            using (Lock())
            {
                Msg target = Store.GetMsg(msgId);
                if (target == null || string.IsNullOrEmpty(target.RfcMsgId)) return false;
                Chat chat = GetChat(target.ChatId);
                if (chat == null || !chat.CanSend) return false;
                reaction = (reaction ?? "").Trim();
                if (reaction.Length == 0) target.Reactions.Remove(ContactId.Self);
                else target.Reactions[ContactId.Self] = reaction;
                Store.MsgChanged(target);
                try
                {
                    RenderedMail mail = new MimeFactory(this).BuildReaction(chat, target, reaction);
                    EnqueueJob(0, mail, "reaction");
                }
                catch (Exception e) { Warn("Could not send reaction: " + e.Message); }
                Emit(DcEventId.ReactionsChanged, chat.Id, target.Id);
                return true;
            }
        }

        // ------------------------------------------------------------- forward
        public void ForwardMsgs(IList<uint> msgIds, uint toChatId)
        {
            using (Lock())
            {
                Chat chat = GetChat(toChatId);
                if (chat == null || !chat.CanSend) return;
                foreach (uint id in msgIds)
                {
                    Msg src = Store.GetMsg(id);
                    if (src == null) continue;
                    Msg m = new Msg
                    {
                        Text = src.Text,
                        ViewType = src.ViewType,
                        FileName = src.FileName,
                        FileMime = src.FileMime,
                        FileBytes = src.FileBytes,
                        IsForwarded = true,
                    };
                    if (src.HasFile)
                    {
                        byte[] data = Store.ReadBlob(src.File);
                        if (data != null) m.File = Store.WriteBlob(src.FileName ?? src.File, data);
                    }
                    if (string.IsNullOrEmpty(m.Text) && !m.HasFile) continue;
                    SendMsg(toChatId, m);
                }
            }
        }

        // Resends a failed message.
        public void ResendMsg(uint msgId)
        {
            using (Lock())
            {
                Msg m = Store.GetMsg(msgId);
                if (m == null || !m.IsOutgoing || m.State != MsgState.OutFailed) return;
                Chat chat = GetChat(m.ChatId);
                if (chat == null) return;
                m.State = MsgState.OutPending;
                m.Error = null;
                m.RfcMsgId = "";
                try
                {
                    RenderedMail mail = new MimeFactory(this).BuildMessage(chat, m, null, false);
                    m.RfcMsgId = mail.RfcMsgId;
                    m.IsEncrypted = mail.Encrypted;
                    Store.ReindexRfcMsgId(m);
                    Store.MsgChanged(m);
                    EnqueueJob(m.Id, mail, "msg");
                }
                catch (Exception e)
                {
                    m.State = MsgState.OutFailed;
                    m.Error = e.Message;
                    Store.MsgChanged(m);
                }
                Emit(DcEventId.MsgsChanged, chat.Id, m.Id);
            }
        }

        // How many messages still wait in the outbox.
        public int PendingJobCount { get { lock (SyncRoot) return Store.SmtpJobs.Count; } }
    }
}
