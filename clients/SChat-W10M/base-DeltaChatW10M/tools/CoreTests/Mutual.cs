// Both sides scan each other's QR (as a real pair of phones does): our app is inviter AND
// joiner at the same time, against a genuine Delta Chat doing likewise (dc_mutual.py).
// Reproduces the report where one side ends up verified and the other does not.
//
//   CoreTests mutual <dataDir> <address> <password> <peerAddr> <handoffDir>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core;
using DeltaChat.Core.Model;

static class Mutual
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
            string t = e.Text ?? "";
            if (e.Id == DcEventId.Info && (t.StartsWith("IMAP>") || t.StartsWith("SMTP>"))) return;
            if (e.Id == DcEventId.SecurejoinInviterProgress || e.Id == DcEventId.SecurejoinJoinerProgress ||
                e.Id == DcEventId.Warning || e.Id == DcEventId.Error ||
                (e.Id == DcEventId.Info && t.IndexOf("ecure", StringComparison.Ordinal) >= 0))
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

        // Publish our QR, then scan the peer's.
        File.WriteAllText(Path.Combine(handoff, "invite_qr.txt"), ctx.GetSecurejoinQr(0));
        Log("published our QR");
        string joinQrFile = Path.Combine(handoff, "join_qr.txt");
        if (!WaitFor(() => File.Exists(joinQrFile), 180, "peer QR")) return 3;
        Thread.Sleep(1000);
        string peerQr = File.ReadAllText(joinQrFile).Trim();
        uint joinedChat = ctx.JoinSecurejoin(peerQr);
        Log("scanned peer QR -> chat " + joinedChat);

        bool inviter = WaitFor(() => { lock (gate) return events.Any(e => e.Id == DcEventId.SecurejoinInviterProgress && e.Data2 == 1000); }, 300, "inviter success (peer verified us)");
        bool joiner = WaitFor(() => { lock (gate) return events.Any(e => e.Id == DcEventId.SecurejoinJoinerProgress && e.Data2 == 1000); }, 60, "joiner success (we verified peer)");

        uint peerContact = ctx.LookupContactIdByAddr(peer);
        var c = peerContact == 0 ? null : ctx.GetContact(peerContact);
        Log("RESULT L1(our app): inviterOk=" + inviter + " joinerOk=" + joiner +
            " | peer verified=" + (c != null && c.IsVerified) + " hasKey=" + (peerContact != 0 && ctx.ContactHasKey(peerContact)));
        uint chatId = peerContact == 0 ? 0 : ctx.GetChatIdByContactId(peerContact);
        if (chatId != 0) Log("chat encrypted=" + ctx.ChatIsEncrypted(chatId) + " protected=" + ctx.GetChat(chatId).IsProtected);
        Thread.Sleep(10000);
        ctx.StopIo();
        ctx.Flush();
        return 0;
    }
}
