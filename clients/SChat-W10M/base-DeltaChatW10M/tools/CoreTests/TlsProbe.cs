using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Tls;

// Desktop trust: .NET's X509Chain, i.e. the Windows root store.
sealed class DesktopCertificateVerifier : ICertificateVerifier
{
    public Task<string> VerifyAsync(IList<byte[]> chainDer, string host)
    {
        var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        for (int i = 1; i < chainDer.Count; i++) chain.ChainPolicy.ExtraStore.Add(new X509Certificate2(chainDer[i]));
        bool ok = chain.Build(new X509Certificate2(chainDer[0]));
        if (ok) return Task.FromResult<string>(null);
        var sb = new StringBuilder();
        foreach (var s in chain.ChainStatus) sb.Append(s.StatusInformation.Trim()).Append(' ');
        return Task.FromResult(sb.ToString());
    }
}

// CoreTests tls <host> <port> [starttls-imap|starttls-smtp]: managed TLS 1.3 handshake,
// prints the suite, ALPN-less, and the server greeting.
static class TlsProbe
{
    public static async Task<int> Run(string[] args)
    {
        string host = args[1];
        int port = int.Parse(args[2]);
        var client = new TcpClient();
        await client.ConnectAsync(host, port);
        Stream s = client.GetStream();
        if (args.Length > 3)
        {
            var r = new StreamReader(s, Encoding.ASCII, false, 1024, true);
            Console.WriteLine("< " + await r.ReadLineAsync());
            string cmd = args[3] == "starttls-smtp" ? "EHLO x\r\n" : "a STARTTLS\r\n";
            if (args[3] == "starttls-smtp")
            {
                await Write(s, cmd);
                string l; while ((l = await r.ReadLineAsync()) != null) { Console.WriteLine("< " + l); if (l.StartsWith("250 ")) break; }
                await Write(s, "STARTTLS\r\n");
                Console.WriteLine("< " + await r.ReadLineAsync());
            }
            else
            {
                await Write(s, cmd);
                Console.WriteLine("< " + await r.ReadLineAsync());
            }
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var tls = await TlsStream.ConnectAsync(s, s, new TlsClientOptions { Host = host, PlatformVerifier = new DesktopCertificateVerifier() }, CancellationToken.None);
        Console.WriteLine("handshake ok in " + sw.ElapsedMilliseconds + " ms, suite " + tls.Suite.Name);
        var buf = new byte[4096];
        if (args.Length > 3 && args[3] == "starttls-smtp") await tls.WriteAsync(Encoding.ASCII.GetBytes("EHLO x\r\n"), 0, 8);
        else if (args.Length > 3) await tls.WriteAsync(Encoding.ASCII.GetBytes("b CAPABILITY\r\n"), 0, 14);
        await tls.FlushAsync();
        int n = await tls.ReadAsync(buf, 0, buf.Length);
        Console.WriteLine("< " + Encoding.ASCII.GetString(buf, 0, n).TrimEnd());
        await tls.WriteAsync(Encoding.ASCII.GetBytes(port == 465 || port == 587 ? "QUIT\r\n" : "c LOGOUT\r\n"), 0, port == 465 || port == 587 ? 6 : 10);
        await tls.FlushAsync();
        n = await tls.ReadAsync(buf, 0, buf.Length);
        Console.WriteLine("< " + Encoding.ASCII.GetString(buf, 0, n).TrimEnd());
        tls.Dispose();
        return 0;
    }

    static Task Write(Stream s, string t) { var b = Encoding.ASCII.GetBytes(t); return s.WriteAsync(b, 0, b.Length); }
}
