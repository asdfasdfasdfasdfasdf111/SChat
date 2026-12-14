using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Net;
using DeltaChat.Core.Transfer;

// The desktop UDP socket for QUIC: UdpClient on an ephemeral port.
sealed class DesktopUdpSocket : IUdpSocket
{
    UdpClient client;

    public Task BindAsync(Action<byte[], string, int> received)
    {
        string bind = Environment.GetEnvironmentVariable("DCBACKUP_BIND");
        IPAddress local = string.IsNullOrEmpty(bind) ? IPAddress.Any : IPAddress.Parse(bind);
        client = new UdpClient(new IPEndPoint(local, 0));
        // Windows surfaces an ICMP port-unreachable from a prior send as a WSAECONNRESET on
        // the next receive; without disabling it, one stray reset kills the receive loop.
        try { client.Client.IOControl(unchecked((int)0x9800000C), new byte[] { 0, 0, 0, 0 }, null); } catch { }
        try { client.Client.ReceiveBufferSize = 8 * 1024 * 1024; } catch { }
        var c = client;
        Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    var r = await c.ReceiveAsync();
                    received(r.Buffer, r.RemoteEndPoint.Address.ToString(), r.RemoteEndPoint.Port);
                }
                catch (ObjectDisposedException) { return; }
                catch (Exception) { }  // transient (ICMP reset): keep receiving
            }
        });
        return Task.CompletedTask;
    }

    int sends, sendErrs; long lastSendLog;
    public async Task SendAsync(byte[] data, int count, string host, int port)
    {
        try { await client.SendAsync(data, count, host, port); sends++; }
        catch (Exception ex) { sendErrs++; if (sendErrs <= 5) Console.WriteLine("  SEND ERR to " + host + ":" + port + " : " + ex.GetType().Name + " " + ex.Message); }
        long now = Environment.TickCount64;
        if (now - lastSendLog > 2000) { lastSendLog = now; Console.WriteLine("  sends=" + sends + " sendErrs=" + sendErrs + " -> " + host + ":" + port); }
    }
    public void Dispose() { try { client?.Dispose(); } catch { } }
}

sealed class DesktopUdpSocketFactory : IUdpSocketFactory
{
    public IUdpSocket Create() => new DesktopUdpSocket();
}

// CoreTests backup <dataDir> <DCBACKUP code | @file>: becomes a second device of the
// account another Delta Chat offers (see tools/interop/dc_provide.py): receives the
// backup into a fresh context in dataDir, lists what was imported, then connects.
static class BackupProbe
{
    public static async Task<int> Run(string[] args)
    {
        string dir = args[1];
        string qr = args[2].StartsWith("@") ? File.ReadAllText(args[2].Substring(1)).Trim() : args[2];
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var ctx = new DeltaChat.Core.DcContext(dir, new DesktopConnectionFactory());
        ctx.Event += e =>
        {
            if (e.Id == DeltaChat.Core.DcEventId.Info || e.Id == DeltaChat.Core.DcEventId.Warning || e.Id == DeltaChat.Core.DcEventId.Error)
                Console.WriteLine("  [" + e.Id + "] " + e.Text);
            else if (e.Id == DeltaChat.Core.DcEventId.ImexProgress) Console.WriteLine("  progress " + e.Data1);
        };
        ctx.Open();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool ok = await ctx.ReceiveBackupAsync(qr, new DesktopUdpSocketFactory(), CancellationToken.None);
        Console.WriteLine((ok ? "imported" : "FAILED") + " in " + sw.ElapsedMilliseconds + " ms");
        if (!ok) return 1;
        Console.WriteLine("self: " + ctx.SelfAddr + " key " + ctx.SelfFingerprint + " name " + ctx.GetConfig("displayname"));
        foreach (var item in ctx.GetChatlist(false, null))
        {
            var chat = item.Chat;
            Console.WriteLine("chat " + chat.Id + " [" + chat.Type + (chat.IsProtected ? ", verified" : "") + "] " + ctx.GetChatName(chat.Id) + " members=" + string.Join(",", chat.Members) + " fresh=" + item.FreshCount);
            foreach (var m in ctx.GetChatMsgObjects(chat.Id))
            {
                string re = m.Reactions.Count > 0 ? " reactions=" + string.Join(" ", m.Reactions.Values) : "";
                Console.WriteLine("   " + m.Id + " " + m.Timestamp.ToString("MM-dd HH:mm") + " from=" + m.FromId + " state=" + m.State + (m.IsEncrypted ? " lock" : "") + (m.IsInfo ? " info" : "") + " " + (m.File != null ? "[" + m.FileName + "] " : "") + m.Text.Replace("\n", " ").Substring(0, Math.Min(60, m.Text.Length)) + re);
            }
        }
        foreach (var cid in ctx.GetContacts(null)) { var c = ctx.GetContact(cid); Console.WriteLine("contact " + c.Id + " " + c.Addr + " " + c.DisplayName + (c.IsVerified ? " verified" : "") + " encrypt=" + ctx.ContactHasKey(c.Id)); }
        Console.WriteLine("connecting with the imported settings ...");
        ctx.StartIo();
        await Task.Delay(12000);
        Console.WriteLine("connectivity: " + ctx.Connectivity);
        ctx.StopIo();
        ctx.Flush();
        return 0;
    }
}
