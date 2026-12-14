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

// The one thing the library cannot do for itself on every host: open a TCP connection
// with TLS. On the phone it is Windows.Networking.Sockets.StreamSocket - the sockets in
// System.Net are not supported below 16299 - and on the desktop it is TcpClient with an
// SslStream. Each host provides an IConnectionFactory; IMAP and SMTP see only streams.
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DeltaChat.Core.Net
{
    // Mirrors DC_SOCKET_*: how the connection to a server is secured.
    public enum SocketSecurity
    {
        Automatic = 0,
        Ssl = 1,
        StartTls = 2,
        Plain = 3,
    }

    public interface IConnection : IDisposable
    {
        Stream Input { get; }
        Stream Output { get; }

        // STARTTLS: the plaintext conversation has reached the point where the server
        // expects the handshake. Input and Output are replaced by the encrypted streams.
        Task UpgradeToTlsAsync(string host);
    }

    public interface IConnectionFactory
    {
        // tls: negotiate TLS immediately (implicit TLS, ports 993/465). Otherwise plain,
        // with UpgradeToTlsAsync available later.
        Task<IConnection> ConnectAsync(string host, int port, bool tls, int timeoutMs, CancellationToken ct);
    }
}
