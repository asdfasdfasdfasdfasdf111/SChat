// Reproduces the "second scan" direction of SecureJoin, where our app is the INVITER
// (Alice) and a genuine Delta Chat (tools/interop/dc_join.py) is the JOINER (Bob) - i.e.
// the peer scans OUR QR. The everyday online test covers the opposite direction only.
//
//   CoreTests invite <dataDir> <addr> <password> <peerAddr> <handoffDir>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core;
using DeltaChat.Core.Model;

static class Invite
{
    public static async Task<int> Run(string[] a)
    {
        string dir = a[1], addr = a[2], pw = a[3], peer = a[4], handoff = a[5];
        var events = new List<DcEvent>();
        var gate = new object();
        void Log(string s) => Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s);

        var ctx = new DcContext(dir, new DesktopConnectionFactory());
        ctx.Event += e =>
        {
            lock (gate) events.Add(e);
            if (e.Id == DcEventId.Info && (e.Text ?? "").StartsWith("IMAP>")) return;
            if (e.Id == DcEventId.Info && (e.Text ?? "").StartsWith("SMTP>")) return;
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
            if (!await ctx.ConfigureAsync(CancellationToken.None)) { Log("configure failed"); return 1; }
        }
        Log("self " + ctx.SelfAddr + " fpr " + ctx.SelfFingerprint);
        ctx.StartIo();

        bool WaitFor(Func<bool> cond, int seconds, string what)
        {
            Log("waiting: " + what);
            for (int i = 0; i < seconds * 2; i++) { if (cond()) { Log("ok: " + what); return true; } Thread.Sleep(500); }
            Log("TIMEOUT: " + what);
            return false;
        }

        // Publish our QR for the peer to scan.
        string qr = ctx.GetSecurejoinQr(0);
        File.WriteAllText(Path.Combine(handoff, "invite_qr.txt"), qr);
        Log("published our invite QR: " + qr);

        // The peer scans it and runs the joiner handshake; we should reach inviter success.
        if (!WaitFor(() => { lock (gate) return events.Any(e => e.Id == DcEventId.SecurejoinInviterProgress && e.Data2 == 1000); }, 300, "securejoin inviter success"))
        {
            DumpContacts(ctx, peer, Log);
            return 5;
        }

        // The peer then sends a message; it must arrive encrypted and from a verified contact.
        uint peerContact = ctx.LookupContactIdByAddr(peer);
        uint chatId = peerContact == 0 ? 0 : ctx.GetChatIdByContactId(peerContact);
        WaitFor(() =>
        {
            if (chatId == 0 && peerContact != 0) chatId = ctx.GetChatIdByContactId(peerContact);
            if (chatId == 0) return false;
            return ctx.GetChatMsgObjects(chatId).Any(m => !m.IsOutgoing && !m.IsInfo && (m.Text ?? "").Contains("hello from real"));
        }, 120, "peer's hello");

        DumpContacts(ctx, peer, Log);
        if (chatId != 0)
        {
            var hello = ctx.GetChatMsgObjects(chatId).LastOrDefault(m => !m.IsOutgoing && !m.IsInfo && (m.Text ?? "").Contains("hello from real"));
            if (hello != null) Log("peer hello: encrypted=" + hello.IsEncrypted + " signed=" + hello.IsSigned);
            // Reply, so the peer can confirm OUR side is encrypted too.
            ctx.SendTextMsg(chatId, "hello from w10m core, invite direction");
            Log("sent reply; chat encrypted=" + ctx.ChatIsEncrypted(chatId) + " protected=" + ctx.GetChat(chatId).IsProtected);
        }
        Thread.Sleep(8000); // let the reply go out
        ctx.StopIo();
        ctx.Flush();
        return 0;
    }

    static void DumpContacts(DcContext ctx, string peer, Action<string> Log)
    {
        uint id = ctx.LookupContactIdByAddr(peer);
        if (id == 0) { Log("peer contact: NONE"); return; }
        var c = ctx.GetContact(id);
        Log("peer contact " + id + " " + c.Addr + " verified=" + c.IsVerified + " hasKey=" + ctx.ContactHasKey(id));
    }
}
