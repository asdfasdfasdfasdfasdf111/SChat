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

// The event stream. The plugin's ServerThread loops on dc_get_next_event and switches on
// the id, reading data1/data2 as ints or strings; the ids here are deltachat.h's
// DC_EVENT_* values so that switch reads the same, and the two data words keep their
// meaning (chat id and message id for the message events, progress for configure).
using System;

namespace DeltaChat.Core
{
    public enum DcEventId
    {
        Info = 100,
        SmtpConnected = 101,
        ImapConnected = 102,
        SmtpMessageSent = 103,
        ImapMessageDeleted = 104,
        ImapInboxIdle = 106,
        Warning = 300,
        Error = 400,
        ErrorSelfNotInGroup = 410,
        MsgsChanged = 2000,
        ReactionsChanged = 2001,
        IncomingReaction = 2002,
        IncomingMsg = 2005,
        IncomingMsgBunch = 2006,
        MsgsNoticed = 2008,
        MsgDelivered = 2010,
        MsgFailed = 2012,
        MsgRead = 2015,
        MsgDeleted = 2016,
        ChatModified = 2020,
        ChatDeleted = 2023,
        ContactsChanged = 2030,
        ConfigureProgress = 2041,
        ImexProgress = 2051,
        SecurejoinInviterProgress = 2060,
        SecurejoinJoinerProgress = 2061,
        ConnectivityChanged = 2100,
        SelfavatarChanged = 2110,
        ChatlistChanged = 2300,
        ChatlistItemChanged = 2301,
    }

    public sealed class DcEvent
    {
        public DcEventId Id;
        public long Data1;
        public long Data2;
        public string Text;                 // data2 as a string for Info/Warning/Error/ConfigureProgress

        public DcEvent(DcEventId id, long data1, long data2, string text)
        {
            Id = id;
            Data1 = data1;
            Data2 = data2;
            Text = text;
        }

        public uint ChatId { get { return (uint)Data1; } }
        public uint MsgId { get { return (uint)Data2; } }

        public override string ToString()
        {
            return Id + " (" + Data1 + ", " + Data2 + (Text != null ? " <" + Text + ">" : "") + ")";
        }
    }

    // What the connectivity indicator shows: DC's dc_get_connectivity values.
    public enum Connectivity
    {
        NotConnected = 1000,
        Connecting = 2000,
        Working = 3000,
        Connected = 4000,
    }
}
