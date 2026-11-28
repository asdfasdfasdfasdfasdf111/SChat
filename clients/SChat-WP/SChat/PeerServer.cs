using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace SChat;

/// <summary>
/// 局域网 P2P（发送侧）。
///
/// 为什么用 <see cref="TcpListener"/> 而不是 HttpListener：HttpListener 监听 `http://+:port/`
/// 需要管理员权限或预先 netsh 注册 URL ACL，普通用户直接 AccessDenied。
/// TcpListener 不用任何授权，自己拼 HTTP 响应头就行——反正只有一个文件、一个 GET。
///
/// 和 Android 那版协议一致：GET /token → 200 + 原始字节。
/// </summary>
public static class PeerServer
{
    static TcpListener? _listener;
    static CancellationTokenSource? _cts;
    static StorageFile? _file;
    static string _token = "";

    public static int Port { get; private set; }

    /// <summary>起服务，返回 "内网IP:端口/token"；拿不到就返回 null（调用方回退服务器）。</summary>
    public static async Task<string?> ServeAsync(StorageFile file)
    {
        Stop();
        _file = file;
        _token = Guid.NewGuid().ToString("N").Substring(0, 16);
        try
        {
            _listener = new TcpListener(IPAddress.Any, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }
        catch { Stop(); return null; }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => AcceptLoop(token));

        var ip = LocalIp();
        if (ip == null) { Stop(); return null; }
        await Task.CompletedTask;
        return $"{ip}:{Port}/{_token}";
    }

    public static void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null; _cts = null; _file = null; _token = ""; Port = 0;
    }

    static async Task AcceptLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener != null)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(token); }
            catch { break; }
            _ = Task.Run(() => Handle(client));
        }
    }

    static async Task Handle(TcpClient client)
    {
        try
        {
            using (client)
            {
                client.ReceiveTimeout = 10000;
                var stream = client.GetStream();
                var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync();
                if (requestLine == null) return;
                while (true)
                {
                    var line = await reader.ReadLineAsync();
                    if (string.IsNullOrEmpty(line)) break;
                }

                var parts = requestLine.Split(' ');
                var path = parts.Length > 1 ? parts[1] : "";
                var file = _file;
                if (file == null || _token.Length == 0 || !path.Contains(_token))
                {
                    var notFound = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(notFound);
                    return;
                }

                var props = await file.GetBasicPropertiesAsync();
                var head = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: application/octet-stream\r\n" +
                    $"Content-Length: {props.Size}\r\n" +
                    "Connection: close\r\n\r\n");
                await stream.WriteAsync(head);

                using var source = await file.OpenStreamForReadAsync();
                await source.CopyToAsync(stream);
                await stream.FlushAsync();
            }
        }
        catch { }
    }

    /// <summary>本机局域网 IPv4，优先常见私网段。</summary>
    public static string? LocalIp()
    {
        var all = new List<string>();
        foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                all.Add(ua.Address.ToString());
            }
        }
        foreach (var ip in all) if (ip.StartsWith("192.168.")) return ip;
        foreach (var ip in all) if (ip.StartsWith("10.")) return ip;
        foreach (var ip in all)
        {
            var p = ip.Split('.');
            if (p.Length == 4 && p[0] == "172" && int.TryParse(p[1], out var second) && second >= 16 && second <= 31)
                return ip;
        }
        return all.Count > 0 ? all[0] : null;
    }
}
