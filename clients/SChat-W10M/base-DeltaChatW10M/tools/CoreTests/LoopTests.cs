// Two (or more) contexts talking to each other with no server in between: every SMTP job
// one of them queues is handed straight to the receiver of whoever it is addressed to.
// This covers the message factory, decryption, chat and group resolution, receipts,
// reactions, edits and the SecureJoin handshake end to end.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeltaChat.Core;
using DeltaChat.Core.Model;
using DeltaChat.Core.Sync;

static class LoopTests
{
    static readonly List<DcContext> World = new List<DcContext>();
    static readonly Dictionary<DcContext, long> Uids = new Dictionary<DcContext, long>();
    static readonly Dictionary<DcContext, List<DcEvent>> Events = new Dictionary<DcContext, List<DcEvent>>();
    static readonly string Root = Path.Combine(Path.GetTempPath(), "dc-w10m-tests", Guid.NewGuid().ToString("N"));

    public static DcContext Make(string name, string addr)
    {
        var ctx = new DcContext(Path.Combine(Root, name), new DesktopConnectionFactory());
        ctx.Open();
        ctx.SetConfig("addr", addr);
        ctx.SetConfig("configured_addr", addr);
        ctx.SetConfig("configured", "1");
        ctx.SetConfig("displayname", name);
        var list = new List<DcEvent>();
        Events[ctx] = list;
        ctx.Event += e =>
        {
            lock (list) list.Add(e);
            if (e.Id == DcEventId.Error || e.Id == DcEventId.Warning) Console.WriteLine("    [" + name + "] " + e);
        };
        Uids[ctx] = 0;
        World.Add(ctx);
        return ctx;
    }

    static readonly Dictionary<string, DcContext> Redirect = new Dictionary<string, DcContext>();

    static DcContext ByAddr(string addr)
    {
        DcContext r;
        if (Redirect.TryGetValue(addr, out r)) return r;
        foreach (var c in World) if (c.SelfAddr == addr) return c;
        return null;
    }

    // Delivers every queued job in the world until nothing is queued any more.
    public static int DeliverAll()
    {
        int delivered = 0;
        for (int round = 0; round < 20; round++)
        {
            bool any = false;
            foreach (var from in World.ToArray())
            {
                List<SmtpJob> jobs;
                lock (from.SyncRoot) jobs = new List<SmtpJob>(from.Store.SmtpJobs);
                foreach (var job in jobs)
                {
                    byte[] body = from.Store.ReadBlob(job.BodyBlob);
                    foreach (var rcpt in job.Recipients)
                    {
                        var to = ByAddr(rcpt);
                        if (to == null) continue;
                        Uids[to]++;
                        to.Receiver.ReceiveImf(body, Uids[to], "INBOX", false);
                    }
                    from.OnJobDone(job, true, false, null);
                    delivered++;
                    any = true;
                }
            }
            if (!any) break;
        }
        return delivered;
    }

    static bool HadEvent(DcContext c, DcEventId id)
    {
        lock (Events[c]) return Events[c].Any(e => e.Id == id);
    }

    static Msg LastMsg(DcContext c, uint chatId)
    {
        var ids = c.GetChatMsgs(chatId);
        return ids.Count == 0 ? null : c.GetMsg(ids[ids.Count - 1]);
    }

    public static void Run()
    {
        Console.WriteLine("Loopback");
        var alice = Make("alice", "alice@example.org");
        var bob = Make("bob", "bob@example.org");
        var carol = Make("carol", "carol@example.org");
        var dave = Make("dave", "dave@example.org");

        // ---- 1. first contact, unencrypted, becomes a request on Bob's side
        uint bobId = alice.CreateContact("Bob", "bob@example.org");
        uint aliceBobChat = alice.CreateChatByContactId(bobId);
        uint m1 = alice.SendTextMsg(aliceBobChat, "Hello Bob");
        Program.Assert(m1 != 0 && alice.GetMsg(m1).State == MsgState.OutPending, "message queued as pending");
        Program.Assert(!alice.GetMsg(m1).IsEncrypted, "first message is not encrypted (no key for bob)");
        DeliverAll();
        Program.Assert(alice.GetMsg(m1).State == MsgState.OutDelivered, "message delivered");
        var bobList = bob.GetChatlist(false, null);
        Program.Assert(bobList.Count == 1, "bob has one chat");
        Program.Assert(bobList[0].Chat.IsContactRequest, "bob's chat is a contact request");
        Program.Assert(bobList[0].LastMsg != null && bobList[0].LastMsg.Text == "Hello Bob", "bob got the text");
        Program.Assert(bob.GetChatName(bobList[0].ChatId) == "alice", "bob sees alice's name from the header");
        Program.Assert(bob.ContactHasKey(bobList[0].Chat.Members[0]), "bob learned alice's key from the Autocrypt header");
        Program.Assert(HadEvent(bob, DcEventId.IncomingMsg), "INCOMING_MSG raised");
        uint bobAliceChat = bobList[0].ChatId;
        uint aliceId = bobList[0].Chat.Members[0];

        // ---- 2. reply, encrypted; read receipt
        bob.AcceptChat(bobAliceChat);
        uint m2 = bob.SendTextMsg(bobAliceChat, "Hi Alice, this is encrypted");
        Program.Assert(bob.GetMsg(m2).IsEncrypted, "reply is encrypted");
        DeliverAll();
        var got = LastMsg(alice, aliceBobChat);
        if (got == null || got.Text != "Hi Alice, this is encrypted") { Console.WriteLine("    DEBUG got=" + (got == null ? "null" : got.Text + " err=" + got.Error)); lock (Events[alice]) foreach (var e in Events[alice]) Console.WriteLine("    DEBUG ev " + e); }
        Program.Assert(got != null && got.Text == "Hi Alice, this is encrypted", "alice decrypted the reply");
        Program.Assert(got.IsEncrypted && got.IsSigned, "alice sees it as encrypted and signed");
        Program.Assert(got.State == MsgState.InFresh && got.MdnRequested, "fresh, receipt requested");
        Program.Assert(alice.ContactHasKey(bobId), "alice now has bob's key");
        alice.MarkseenMsgs(new[] { got.Id });
        Program.Assert(alice.GetMsg(got.Id).State == MsgState.InSeen, "marked seen");
        int n = DeliverAll();
        Program.Assert(n == 1, "one receipt delivered");
        Program.Assert(bob.GetMsg(m2).State == MsgState.OutMdnRcvd, "bob's message shows as read");
        Program.Assert(HadEvent(bob, DcEventId.MsgRead), "MSG_READ raised");

        // ---- 3. now alice encrypts too, with a quote
        var m3msg = new Msg { Text = "Great!", QuoteMsgId = got.Id };
        uint m3 = alice.SendMsg(aliceBobChat, m3msg);
        Program.Assert(alice.GetMsg(m3).IsEncrypted, "alice's second message is encrypted");
        DeliverAll();
        var got3 = LastMsg(bob, bobAliceChat);
        Program.Assert(got3.Text == "Great!" && got3.QuoteText == "Hi Alice, this is encrypted" && got3.QuoteMsgId == m2, "quote carried over");
        Program.Assert(bob.ChatIsEncrypted(bobAliceChat) && alice.ChatIsEncrypted(aliceBobChat), "both sides report the chat as encrypted");

        // ---- 4. reaction
        bob.SendReaction(got3.Id, "👍");
        DeliverAll();
        string r;
        Program.Assert(alice.GetMsg(m3).Reactions.TryGetValue(bobId, out r) && r == "👍", "alice sees bob's reaction");
        Program.Assert(HadEvent(alice, DcEventId.IncomingReaction), "INCOMING_REACTION raised");
        bob.SendReaction(got3.Id, "");
        DeliverAll();
        Program.Assert(!alice.GetMsg(m3).Reactions.ContainsKey(bobId), "retracted reaction removed");

        // ---- 5. edit and delete for all
        bob.SendEdit(m2, "Hi Alice, this is encrypted (edited)");
        DeliverAll();
        Program.Assert(alice.GetMsg(got.Id).Text == "Hi Alice, this is encrypted (edited)", "edit applied at alice");
        uint m5 = bob.SendTextMsg(bobAliceChat, "oops wrong chat");
        DeliverAll();
        var oops = LastMsg(alice, aliceBobChat);
        Program.Assert(oops.Text == "oops wrong chat", "message to delete arrived");
        bob.DeleteMsgsForAll(new[] { m5 });
        DeliverAll();
        Program.Assert(LastMsg(alice, aliceBobChat).Id != oops.Id, "deleted for all at alice");

        // ---- 6. group: created, members from headers, gossip spreads keys
        uint carolId = alice.CreateContact("Carol", "carol@example.org");
        uint grp = alice.CreateGroupChat(false, "Test Group");
        alice.AddContactToChat(grp, bobId);
        alice.AddContactToChat(grp, carolId);
        uint g1 = alice.SendTextMsg(grp, "Hello group");
        Program.Assert(!alice.GetMsg(g1).IsEncrypted, "group message unencrypted while carol's key is unknown");
        DeliverAll();
        var bobGroup = bob.GetChatlist(false, null).First(i => i.Chat.IsGroup);
        Program.Assert(bobGroup.Chat.Name == "Test Group" && bobGroup.Chat.Members.Count == 3, "bob's group has 3 members");
        Program.Assert(!bobGroup.Chat.IsContactRequest, "group from a known contact is no request");
        var carolGroup = carol.GetChatlist(false, null).First(i => i.Chat.IsGroup);
        Program.Assert(carolGroup.Chat.IsContactRequest, "group from unknown alice is a request for carol");
        carol.AcceptChat(carolGroup.ChatId);
        carol.SendTextMsg(carolGroup.ChatId, "Hi from Carol");
        DeliverAll();
        Program.Assert(LastMsg(alice, grp).Text == "Hi from Carol" && LastMsg(bob, bobGroup.ChatId).Text == "Hi from Carol", "carol's reply reached both");
        uint g2 = alice.SendTextMsg(grp, "Now encrypted with gossip");
        Program.Assert(alice.GetMsg(g2).IsEncrypted, "group message encrypted once all keys known");
        DeliverAll();
        Program.Assert(LastMsg(carol, carolGroup.ChatId).Text == "Now encrypted with gossip", "carol decrypted the group message");
        uint bobCarol = bob.LookupContactIdByAddr("carol@example.org");
        Program.Assert(bobCarol != 0 && bob.ContactHasKey(bobCarol), "bob learned carol's key from gossip");
        uint g3 = bob.SendTextMsg(bobGroup.ChatId, "Bob encrypted to all");
        Program.Assert(bob.GetMsg(g3).IsEncrypted, "bob encrypts to the group");
        DeliverAll();
        Program.Assert(LastMsg(carol, carolGroup.ChatId).Text == "Bob encrypted to all", "carol got bob's encrypted group message");

        // ---- 7. member added / removed / renamed
        uint daveId = alice.CreateContact("Dave", "dave@example.org");
        alice.AddContactToChat(grp, daveId);
        DeliverAll();
        Program.Assert(bob.GetChat(bobGroup.ChatId).Members.Count == 4, "bob's group grew to 4");
        var daveGroup = dave.GetChatlist(false, null).FirstOrDefault(i => i.Chat.IsGroup);
        Program.Assert(daveGroup != null && daveGroup.Chat.Members.Count == 4, "dave created the group with 4 members");
        alice.SetChatName(grp, "Renamed Group");
        DeliverAll();
        Program.Assert(bob.GetChat(bobGroup.ChatId).Name == "Renamed Group", "rename propagated");
        alice.RemoveContactFromChat(grp, daveId);
        DeliverAll();
        Program.Assert(bob.GetChat(bobGroup.ChatId).Members.Count == 3, "removal propagated");
        Program.Assert(!dave.GetChat(daveGroup.ChatId).SelfInGroup, "dave knows he was removed");

        // ---- 8. SecureJoin, contact
        string qr = alice.GetSecurejoinQr(0);
        Program.Assert(qr != null && qr.StartsWith("OPENPGP4FPR:" + alice.SelfFingerprint), "qr carries alice's fingerprint");
        var info = bob.CheckQr(qr);
        Program.Assert(info.State == QrInfo.AskVerifyContact && info.Address == "alice@example.org", "bob understands the qr");
        uint joinChat = bob.JoinSecurejoin(qr);
        Program.Assert(joinChat == bobAliceChat, "join returns the existing 1:1 chat");
        int steps = DeliverAll();
        Program.Assert(steps >= 4, "handshake took " + steps + " messages");
        Program.Assert(bob.GetContact(aliceId).IsVerified, "bob verified alice");
        Program.Assert(alice.GetContact(bobId).IsVerified, "alice verified bob");
        Program.Assert(bob.GetChat(bobAliceChat).IsProtected && alice.GetChat(aliceBobChat).IsProtected, "1:1 chat protected on both sides");
        Program.Assert(LastMsg(alice, aliceBobChat).IsInfo && LastMsg(alice, aliceBobChat).Text.Contains("verified"), "alice got the 'verified' info line");

        // ---- 9. SecureJoin, group
        uint vgrp = alice.CreateGroupChat(true, "Verified Group");
        string gqr = alice.GetSecurejoinQr(vgrp);
        var ginfo = carol.CheckQr(gqr);
        Program.Assert(ginfo.State == QrInfo.AskVerifyGroup && ginfo.GrpName == "Verified Group", "carol understands the group qr");
        uint carolVgrp = carol.JoinSecurejoin(gqr);
        steps = DeliverAll();
        Program.Assert(alice.GetContact(carolId).IsVerified, "alice verified carol via group join");
        Program.Assert(alice.GetChat(vgrp).Members.Contains(carolId), "carol is in alice's verified group");
        Program.Assert(carol.GetChat(carolVgrp).Members.Count == 2 && carol.GetChat(carolVgrp).IsProtected, "carol's copy of the verified group has both members and is protected");
        uint vg1 = alice.SendTextMsg(vgrp, "Verified hello");
        Program.Assert(alice.GetMsg(vg1).IsEncrypted, "verified group message encrypted");
        DeliverAll();
        Program.Assert(LastMsg(carol, carolVgrp).Text == "Verified hello", "carol got the verified group message");

        // ---- 10. key transfer via Autocrypt Setup Message
        string code = alice.InitiateKeyTransfer();
        Program.Assert(code != null && code.Length == 44, "setup code generated: " + code);
        var alice2 = Make("alice2", "alice@example.org");
        Redirect["alice@example.org"] = alice2;               // the second device gets the mail
        DeliverAll();
        Redirect.Clear();
        var selfChat = alice2.GetChatlist(false, null).FirstOrDefault();
        Program.Assert(selfChat != null && selfChat.LastMsg != null && selfChat.LastMsg.IsSetupMessage, "second device received the setup message");
        Program.Assert(alice2.SelfFingerprint != alice.SelfFingerprint, "second device had its own key");
        Program.Assert(!alice2.ContinueKeyTransfer(selfChat.LastMsgId, "0000-0000-0000-0000-0000-0000-0000-0000-0000"), "wrong code refused");
        Program.Assert(alice2.ContinueKeyTransfer(selfChat.LastMsgId, code.Replace("-", " ")), "right code accepted (with spaces)");
        Program.Assert(alice2.SelfFingerprint == alice.SelfFingerprint, "second device now has alice's key");
        World.Remove(alice2);

        // ---- 11. classic e-mail
        string classic =
            "From: =?utf-8?B?SsO8cmdlbg==?= <juergen@example.net>\r\n" +
            "To: bob@example.org\r\n" +
            "Subject: =?iso-8859-1?Q?Gr=FC=DFe?=\r\n" +
            "Date: Tue, 5 Mar 2024 10:22:03 +0100\r\n" +
            "Message-ID: <classic1@example.net>\r\n" +
            "Content-Type: text/plain; charset=iso-8859-1\r\n" +
            "Content-Transfer-Encoding: quoted-printable\r\n" +
            "\r\n" +
            "Hallo Bob,\r\nsch=F6ne Gr=FC=DFe aus M=FCnchen!\r\n\r\nAm Montag schrieb Bob:\r\n> alter Text\r\n> noch mehr\r\n-- \r\nJ=FCrgen\r\n";
        byte[] classicBytes = Encoding.ASCII.GetBytes(classic);
        bob.SetConfig("show_emails", "0");
        Program.Assert(!bob.Receiver.ReceiveImf(classicBytes, 9001, "INBOX", false), "classic mail skipped with show_emails=0");
        bob.SetConfig("show_emails", "2");
        Program.Assert(bob.Receiver.ReceiveImf(classicBytes, 9002, "INBOX", false), "classic mail accepted with show_emails=2");
        var jChat = bob.GetChatlist(false, null).First(i => bob.GetChatName(i.ChatId) == "Jürgen");
        Program.Assert(jChat.LastMsg.Text == "Grüße – Hallo Bob,\nschöne Grüße aus München!", "charset, encoded words, quote and signature handled: " + jChat.LastMsg.Text.Replace("\n", "\\n"));
        Program.Assert(jChat.LastMsg.Timestamp == new DateTime(2024, 3, 5, 9, 22, 3, DateTimeKind.Utc), "date parsed with zone");

        // ---- 12. persistence: reload bob from disk
        bob.Flush();
        var bob2 = new DcContext(Path.Combine(Root, "bob"), new DesktopConnectionFactory());
        bob2.Open();
        Program.Assert(bob2.GetChatlist(false, null).Count == bob.GetChatlist(false, null).Count, "chat list survives a reload");
        Program.Assert(bob2.GetMsg(m2) != null && bob2.GetMsg(m2).State == MsgState.OutMdnRcvd, "message state survives a reload");
        Program.Assert(bob2.SelfFingerprint == bob.SelfFingerprint, "key survives a reload");
        Program.Assert(bob2.GetContact(aliceId).IsVerified, "verification survives a reload");

        foreach (var c in World) c.Dispose();
        try { Directory.Delete(Root, true); } catch { }
    }
}
