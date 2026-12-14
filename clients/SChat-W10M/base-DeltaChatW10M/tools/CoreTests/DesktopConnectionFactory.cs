// The desktop side of IConnectionFactory: TcpClient with an SslStream. The phone uses
// StreamSocket instead (see DeltaChat.W10M/Platform/StreamSocketConnectionFactory.cs).
using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Net;

sealed class DesktopConnection : IConnection
{
    readonly TcpClient client;
    Stream stream;

    public DesktopConnection(TcpClient c, Stream s) { client = c; stream = s; }

    public Stream Input => stream;
    public Stream Output => stream;

    public async Task UpgradeToTlsAsync(string host)
    {
        var ssl = new SslStream(stream, false);
        await ssl.AuthenticateAsClientAsync(host, null, SslProtocols.Tls12 | SslProtocols.Tls13, true);
        stream = ssl;
    }

    public void Dispose()
    {
        try { stream.Dispose(); } catch { }
        try { client.Dispose(); } catch { }
    }
}

sealed class DesktopConnectionFactory : IConnectionFactory
{
    public async Task<IConnection> ConnectAsync(string host, int port, bool tls, int timeoutMs, CancellationToken ct)
    {
        var client = new TcpClient();
        var connect = client.ConnectAsync(host, port);
        if (await Task.WhenAny(connect, Task.Delay(timeoutMs, ct)) != connect)
        {
            client.Dispose();
            throw new TimeoutException("Could not reach " + host + ":" + port);
        }
        await connect;
        Stream s = client.GetStream();
        if (tls)
        {
            var ssl = new SslStream(s, false);
            await ssl.AuthenticateAsClientAsync(host, null, SslProtocols.Tls12 | SslProtocols.Tls13, true);
            s = ssl;
        }
        return new DesktopConnection(client, s);
    }
}
