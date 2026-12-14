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

// The phone's side of IConnectionFactory: Windows.Networking.Sockets.StreamSocket, which
// is what a UWP app below 16299 has for a TCP connection with TLS. Schannel on Windows 10
// Mobile stops at TLS 1.2, and chatmail relays accept nothing below 1.3, so when the
// system handshake fails the connection is made again in the clear and the library's own
// TLS 1.3 (DeltaChat.Core.Tls) runs over it. Hosts that needed that are remembered, so
// later connections skip the failed attempt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Net;
using DeltaChat.Core.Tls;
using Windows.Networking;
using Windows.Networking.Sockets;

namespace DeltaChat.W10M.Platform
{
    sealed class StreamSocketConnection : IConnection
    {
        readonly StreamSocket socket;
        Stream input, output;
        TlsStream managed;

        public StreamSocketConnection(StreamSocket s)
        {
            socket = s;
            Attach();
        }

        void Attach()
        {
            input = socket.InputStream.AsStreamForRead(0);
            output = socket.OutputStream.AsStreamForWrite(0);
        }

        public Stream Input { get { return input; } }
        public Stream Output { get { return output; } }

        // STARTTLS. A failed system handshake leaves the socket unusable, so that case
        // is reported (and remembered) rather than retried here; the caller reconnects.
        public async Task UpgradeToTlsAsync(string host)
        {
            if (StreamSocketConnectionFactory.NeedsManagedTls(host))
            {
                await UpgradeManagedAsync(host, CancellationToken.None);
                return;
            }
            try
            {
                await socket.UpgradeToSslAsync(SocketProtectionLevel.Tls12, new HostName(host));
                Attach();
            }
            catch (Exception ex)
            {
                StreamSocketConnectionFactory.RememberManagedTls(host);
                throw new IOException("TLS handshake with " + host + " failed (" + ex.Message.Trim() + "); the next attempt will use TLS 1.3.", ex);
            }
        }

        public async Task UpgradeManagedAsync(string host, CancellationToken ct)
        {
            managed = await TlsStream.ConnectAsync(input, output,
                new TlsClientOptions { Host = host, PlatformVerifier = new PlatformCertificateVerifier() }, ct);
            input = managed;
            output = managed;
        }

        public void Dispose()
        {
            try { if (managed != null) managed.Dispose(); } catch (Exception) { }
            try { socket.Dispose(); } catch (Exception) { }
        }
    }

    sealed class StreamSocketConnectionFactory : IConnectionFactory
    {
        static readonly HashSet<string> managedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // How long the system handshake gets before the library takes over. A server that
        // does not speak TLS 1.2 simply hangs up, and StreamSocket then waits rather than
        // fails, so this must be well below the connection timeout.
        const int SystemTlsTimeoutMs = 12000;

        public static bool NeedsManagedTls(string host)
        {
            if (Session.Settings != null && Session.Settings.BuiltInTls) return true;
            lock (managedHosts) return managedHosts.Contains(host);
        }
        public static void RememberManagedTls(string host) { lock (managedHosts) managedHosts.Add(host); Session.Note("TLS: " + host + " does not accept TLS 1.2 (Windows 10 Mobile's system TLS); switching to the built-in TLS 1.3. This is normal for chatmail servers."); }

        public async Task<IConnection> ConnectAsync(string host, int port, bool tls, int timeoutMs, CancellationToken ct)
        {
            if (!tls) return new StreamSocketConnection(await OpenAsync(host, port, timeoutMs, ct));
            if (!NeedsManagedTls(host))
            {
                StreamSocket socket = await OpenAsync(host, port, timeoutMs, ct);
                try
                {
                    Task upgrade = socket.UpgradeToSslAsync(SocketProtectionLevel.Tls12, new HostName(host)).AsTask(ct);
                    if (await Task.WhenAny(upgrade, Task.Delay(Math.Min(timeoutMs, SystemTlsTimeoutMs), ct)) != upgrade)
                        throw new TimeoutException("no answer to the TLS 1.2 handshake");
                    await upgrade;
                    return new StreamSocketConnection(socket);
                }
                catch (OperationCanceledException) { socket.Dispose(); throw; }
                catch (Exception)
                {
                    // Expected against a TLS-1.3-only server: the system TLS 1.2 handshake is
                    // refused. Not logged as an error; RememberManagedTls notes the switch.
                    socket.Dispose();
                    RememberManagedTls(host);
                }
            }
            // Plain connection, TLS 1.3 done by the library.
            StreamSocket plain = await OpenAsync(host, port, timeoutMs, ct);
            StreamSocketConnection conn = new StreamSocketConnection(plain);
            try
            {
                Task handshake = conn.UpgradeManagedAsync(host, ct);
                if (await Task.WhenAny(handshake, Task.Delay(timeoutMs, ct)) != handshake)
                    throw new TimeoutException("TLS handshake with " + host + " timed out.");
                await handshake;
            }
            catch (Exception)
            {
                conn.Dispose();
                throw;
            }
            return conn;
        }

        // Always a plain connect; ConnectAsync with a protection level was seen to hang
        // where a later upgrade succeeds.
        static async Task<StreamSocket> OpenAsync(string host, int port, int timeoutMs, CancellationToken ct)
        {
            StreamSocket socket = new StreamSocket();
            socket.Control.KeepAlive = true;
            try
            {
                Task connect = socket.ConnectAsync(new HostName(host), port.ToString(), SocketProtectionLevel.PlainSocket).AsTask(ct);
                if (await Task.WhenAny(connect, Task.Delay(timeoutMs, ct)) != connect)
                    throw new TimeoutException("Could not reach " + host + ":" + port + " (timed out).");
                await connect;
                return socket;
            }
            catch (Exception)
            {
                socket.Dispose();
                throw;
            }
        }
    }
}
