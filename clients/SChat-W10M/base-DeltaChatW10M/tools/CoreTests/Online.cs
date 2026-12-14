// A scripted session against a real mail server, driven in lockstep with a genuine Delta
// Chat (deltachat-rpc-server through tools/interop/dc_peer.py) on another account:
// configure, send, receive, receipt, SecureJoin as joiner, a group, a reaction.
//
//   CoreTests online <dataDir> <addr> <password> <peerAddr>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core;
using DeltaChat.Core.Model;

static class Online
{
    static DcContext ctx;
    static readonly List<DcEvent> events = new List<DcEvent>();
    static readonly object gate = new object();

    static void Log(string s) { Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s); }

    static bool WaitFor(Func<bool> cond, int seconds, string what)
    {
        Log("waiting: " + what);
        for (int i = 0; i < seconds * 2; i++)
        {
            if (cond()) { Log("ok: " + what); return true; }
            Thread.Sleep(500);
        }
        Log("TIMEOUT: " + what);
        return false;
    }

    static Msg LastIncoming(uint chatId, string containing)
    {
        foreach (var m in ctx.GetChatMsgObjects(chatId).AsEnumerable().Reverse())
            if (!m.IsOutgoing && !m.IsInfo && (containing == null || (m.Text ?? "").Contains(containing))) return m;
        return null;
    }

    public static async Task<int> Run(string[] a)
    {
        string dir = a[1], addr = a[2], pw = a[3], peer = a[4];
        ctx = new DcContext(dir, new DesktopConnectionFactory());
        ctx.Event += e =>
        {
            lock (gate) events.Add(e);
            if (e.Id == DcEventId.Info && (e.Text ?? "").StartsWith("IMAP>")) return;
            Log("  ev " + e);
        };
        ctx.Open();
        string rawDir = Path.Combine(dir, "raw");
        Directory.CreateDirectory(rawDir);
        ctx.Receiver.DebugRawMail = (uid, bytes) => File.WriteAllBytes(Path.Combine(rawDir, uid + ".eml"), bytes);
        if (!ctx.IsConfigured)
        {
            ctx.SetConfig("addr", addr);
            ctx.SetConfig("mail_pw", pw);
            ctx.SetConfig("displayname", "W10M Core");
            bool ok = await ctx.ConfigureAsync(CancellationToken.None);
            Log("configure: " + ok);
            if (!ok) return 1;
        }
        Log("self " + ctx.SelfAddr + " fpr " + ctx.SelfFingerprint);
        ctx.StartIo();

        // 1. On a chatmail relay nothing unencrypted is accepted, and Delta Chat 2.x does
        // not even try; the first contact is therefore a SecureJoin. The peer writes its
        // invite code to qr.txt and we join.
        string qrFile = Path.Combine(dir, "qr.txt");
        if (!WaitFor(() => File.Exists(qrFile), 180, "qr.txt from peer")) return 4;
        string qr = File.ReadAllText(qrFile).Trim();
        var info = ctx.CheckQr(qr);
        Log("qr: state " + info.State + " addr " + info.Address + " fpr " + info.Fingerprint);
        uint chat = ctx.JoinSecurejoin(qr);
        Log("join -> chat " + chat);
        if (!WaitFor(() => { lock (gate) return events.Any(e => e.Id == DcEventId.SecurejoinJoinerProgress && e.Data2 == 1000); }, 240, "securejoin joiner success")) return 5;
        uint peerId = ctx.LookupContactIdByAddr(peer);
        Log("peer verified: " + ctx.GetContact(peerId).IsVerified + " chat protected: " + ctx.GetChat(chat).IsProtected + " chat encrypted: " + ctx.ChatIsEncrypted(chat));

        // 2. our first message, encrypted; then the peer's reply and our receipt for it
        uint hello = ctx.SendTextMsg(chat, "hello from w10m core");
        Log("hello queued, encrypted=" + ctx.GetMsg(hello).IsEncrypted);
        if (!WaitFor(() => ctx.GetMsg(hello).State >= MsgState.OutDelivered, 120, "hello delivered")) return 3;
        Log("hello state " + ctx.GetMsg(hello).State + " " + ctx.GetMsg(hello).Error);
        if (!WaitFor(() => LastIncoming(chat, "hello from real deltachat") != null, 180, "reply from real Delta Chat")) return 2;
        var first = LastIncoming(chat, "hello from real deltachat");
        Log("got: '" + first.Text + "' encrypted=" + first.IsEncrypted + " signed=" + first.IsSigned + " mdnRequested=" + first.MdnRequested);
        ctx.MarkseenMsgs(new[] { first.Id });
        WaitFor(() => ctx.GetMsg(hello).State == MsgState.OutMdnRcvd, 120, "read receipt from real Delta Chat");

        // 4. the peer creates a group and adds us
        if (!WaitFor(() => ctx.GetChatlist(false, null).Any(i => i.Chat.IsGroup), 180, "group from peer")) return 6;
        var grp = ctx.GetChatlist(false, null).First(i => i.Chat.IsGroup);
        Log("group '" + grp.Chat.Name + "' members " + grp.Chat.Members.Count + " protected " + grp.Chat.IsProtected + " request " + grp.Chat.IsContactRequest);
        if (!WaitFor(() => LastIncoming(grp.ChatId, "group hello") != null, 120, "group message")) return 7;
        var gm = LastIncoming(grp.ChatId, "group hello");
        Log("group msg: '" + gm.Text + "' encrypted=" + gm.IsEncrypted + " signed=" + gm.IsSigned);
        uint greply = ctx.SendTextMsg(grp.ChatId, "group reply from w10m core");
        WaitFor(() => ctx.GetMsg(greply).State >= MsgState.OutDelivered, 120, "group reply delivered");
        Log("group reply state " + ctx.GetMsg(greply).State + " encrypted " + ctx.GetMsg(greply).IsEncrypted);

        // 5. a reaction from the peer on our group reply, and one from us on theirs
        WaitFor(() => ctx.GetMsg(greply).Reactions.Count > 0, 120, "reaction from peer");
        Log("reactions on our group reply: " + string.Join(",", ctx.GetMsg(greply).Reactions.Values));
        ctx.SendReaction(gm.Id, "❤");
        Thread.Sleep(15000);

        // 6. a file from the peer
        WaitFor(() => ctx.GetChatMsgObjects(chat).Any(m => !m.IsOutgoing && m.HasFile), 120, "file from peer");
        var fm = ctx.GetChatMsgObjects(chat).LastOrDefault(m => !m.IsOutgoing && m.HasFile);
        if (fm != null) Log("file: " + fm.FileName + " " + fm.FileMime + " " + fm.FileBytes + " bytes viewtype " + fm.ViewType + " text '" + fm.Text + "'");

        Thread.Sleep(5000);
        ctx.StopIo();
        ctx.Flush();
        Log("done");
        return 0;
    }
}
