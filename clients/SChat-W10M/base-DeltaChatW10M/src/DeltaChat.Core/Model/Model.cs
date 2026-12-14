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

// The objects behind dc_contact_t, dc_chat_t and dc_msg_t, with the numeric values of
// deltachat.h kept where the plugin compares them (DC_STATE_*, DC_CHAT_TYPE_*, DC_MSG_*,
// DC_CONTACT_ID_*). They are plain serialisable records; the logic lives in DcContext.
using System;
using System.Collections.Generic;

namespace DeltaChat.Core.Model
{
    public static class ContactId
    {
        public const uint Self = 1;          // DC_CONTACT_ID_SELF
        public const uint Info = 2;          // DC_CONTACT_ID_INFO: centred "member added" lines
        public const uint Device = 5;        // DC_CONTACT_ID_DEVICE
        public const uint LastSpecial = 9;
    }

    public static class ChatId
    {
        public const uint Trash = 3;
        public const uint LastSpecial = 9;
    }

    public enum ChatType
    {
        Undefined = 0,
        Single = 100,
        Group = 120,
        Mailinglist = 140,
    }

    public enum ChatVisibility
    {
        Normal = 0,
        Archived = 1,
        Pinned = 2,
    }

    // Why a chat is not shown in the normal list: DC's "blocked" column.
    public enum Blocked
    {
        Not = 0,
        Manually = 1,
        Request = 2,                          // a contact request, waiting to be accepted
    }

    public enum MsgState
    {
        Undefined = 0,
        InFresh = 10,
        InNoticed = 13,
        InSeen = 16,
        OutPreparing = 18,
        OutDraft = 19,
        OutPending = 20,
        OutFailed = 24,
        OutDelivered = 26,
        OutMdnRcvd = 28,
    }

    public enum ViewType
    {
        Unknown = 0,
        Text = 10,
        Image = 20,
        Gif = 21,
        Sticker = 23,
        Audio = 40,
        Voice = 41,
        Video = 50,
        File = 60,
        Vcard = 90,
    }

    // How a contact came to be known; the higher, the more deliberate. Mirrors the
    // priorities deltachat-core uses to decide whether a contact is shown and whether
    // mail from it is a chat or a request.
    public enum ContactOrigin
    {
        Unknown = 0,
        IncomingUnknownFrom = 0x10,
        IncomingUnknownCc = 0x20,
        IncomingUnknownTo = 0x40,
        IncomingReplyTo = 0x100,
        IncomingCc = 0x200,
        IncomingTo = 0x400,
        CreateChat = 0x800,
        OutgoingBcc = 0x1000,
        OutgoingCc = 0x2000,
        OutgoingTo = 0x4000,
        Internal = 0x40000,
        AddressBook = 0x80000,
        SecureJoinInvited = 0x1000000,
        SecureJoinJoined = 0x2000000,
        ManuallyCreated = 0x4000000,
    }

    public enum PreferEncrypt
    {
        NoPreference = 0,
        Mutual = 1,
        Reset = 20,
    }

    public sealed class Contact
    {
        public uint Id;
        public string Addr = "";
        public string Name = "";              // set by the user
        public string AuthName = "";          // as the contact signs their own messages
        public ContactOrigin Origin;
        public bool Blocked;
        public string Avatar;                 // blob name
        public string Status = "";            // the contact's footer / signature text
        public DateTime LastSeen;
        public bool IsVerified;               // has a SecureJoin-verified key

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrEmpty(Name)) return Name;
                if (!string.IsNullOrEmpty(AuthName)) return AuthName;
                return Addr;
            }
        }

        public bool IsSpecial { get { return Id <= ContactId.LastSpecial; } }
    }

    public sealed class Chat
    {
        public uint Id;
        public ChatType Type;
        public string Name = "";
        public string GrpId = "";
        public List<uint> Members = new List<uint>();   // includes Self for groups
        public ChatVisibility Visibility;
        public Blocked Blocked;
        public bool IsProtected;              // a verified group / verified 1:1 chat
        public string Avatar;
        public DateTime Created;
        public string Draft = "";
        public bool IsMuted;
        public string LastSubject = "";       // for "Re:" threading of the next message

        public bool IsGroup { get { return Type == ChatType.Group; } }

        public bool IsContactRequest { get { return Blocked == Blocked.Request; } }

        public bool SelfInGroup { get { return Type != ChatType.Group || Members.Contains(ContactId.Self); } }

        // Whether messages can be written into it: the plugin marks a contact read-only
        // when dc_chat_can_send says no.
        public bool CanSend { get { return Type != ChatType.Mailinglist && SelfInGroup && Blocked != Blocked.Manually; } }
    }

    public sealed class Msg
    {
        public uint Id;
        public uint ChatId;
        public uint FromId;
        public DateTime Timestamp;            // as sent, from the Date header
        public DateTime TimestampRcvd;
        public DateTime SortTime;             // DC's sort_timestamp: never before the previous message
        public MsgState State;
        public ViewType ViewType = ViewType.Text;
        public string Text = "";
        public string Subject = "";
        public string RfcMsgId = "";          // the Message-ID, DC's rfc724_mid
        public string InReplyTo = "";
        public string File;                   // blob name of an attachment
        public string FileName;
        public string FileMime;
        public long FileBytes;
        public int Duration;                  // audio/video milliseconds
        public bool IsEncrypted;
        public bool IsSigned;                 // signed by the key we know for the sender
        public bool IsForwarded;
        public bool IsInfo;                   // "Alice added Bob", shown centred
        public bool IsSetupMessage;           // an Autocrypt Setup Message, offers key import
        public bool Hidden;                   // protocol traffic kept for bookkeeping only
        public bool IsBot;
        public string QuoteText;
        public uint QuoteMsgId;
        public string Error;
        public bool MdnRequested;             // the sender asked for a read receipt
        public bool MdnSent;
        public long ServerUid;
        public string ServerFolder;
        public string OriginalSender;         // for forwarded messages from classic mail
        public Dictionary<uint, string> Reactions = new Dictionary<uint, string>();

        public DateTime Sort { get { return SortTime == DateTime.MinValue ? Timestamp : SortTime; } }

        public bool IsOutgoing { get { return FromId == ContactId.Self; } }

        public bool HasFile { get { return !string.IsNullOrEmpty(File); } }

        public bool IsFresh { get { return State == MsgState.InFresh; } }

        public bool IsUnread { get { return State == MsgState.InFresh || State == MsgState.InNoticed; } }
    }

    // What Autocrypt Level 1 calls the peer state: everything remembered about the keys
    // a correspondent has announced.
    public sealed class Peerstate
    {
        public string Addr = "";
        public DateTime LastSeen;
        public DateTime LastSeenAutocrypt;
        public PreferEncrypt Prefer;
        public byte[] PublicKey;
        public string PublicKeyFingerprint;
        public byte[] GossipKey;
        public DateTime GossipTimestamp;
        public string GossipKeyFingerprint;
        public byte[] VerifiedKey;
        public string VerifiedKeyFingerprint;
        public string Verifier = "";          // who verified it: the address, or "" for us
        public bool BackwardVerified;
    }

    // SecureJoin invitation tokens: INVITENUMBER and AUTH, per chat.
    public sealed class Token
    {
        public string Namespace = "";         // "invitenumber" or "auth"
        public uint ChatId;                   // 0 for a contact ("setup contact") invitation
        public string Value = "";
        public DateTime Created;
    }

    // One queued SMTP delivery.
    public sealed class SmtpJob
    {
        public uint Id;
        public uint MsgId;                    // 0 for receipts and protocol messages
        public string From = "";
        public List<string> Recipients = new List<string>();
        public string BodyBlob = "";          // blob holding the rendered message
        public int Attempts;
        public DateTime NextTry;
        public string Kind = "msg";           // msg, mdn, securejoin, reaction, sync
        public string LastError;
    }

    public sealed class ChatlistItem
    {
        public uint ChatId;
        public uint LastMsgId;
        public Msg LastMsg;
        public Chat Chat;
        public int FreshCount;
    }
}
