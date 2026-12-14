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

// A UDP socket, for QUIC. The phone supplies DatagramSocket, the desktop UdpClient.
using System;
using System.Threading.Tasks;

namespace DeltaChat.Core.Net
{
    public interface IUdpSocket : IDisposable
    {
        // Binds to an ephemeral port on all interfaces and starts delivering datagrams
        // to Received (from any thread; the callback must not block for long).
        Task BindAsync(Action<byte[], string, int> received);
        Task SendAsync(byte[] data, int count, string host, int port);
    }

    public interface IUdpSocketFactory
    {
        IUdpSocket Create();
    }
}
