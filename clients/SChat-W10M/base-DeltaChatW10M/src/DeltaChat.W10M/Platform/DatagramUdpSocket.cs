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

// The phone's UDP socket for the QUIC connection of "Add second device":
// Windows.Networking.Sockets.DatagramSocket. Talking to another device on the Wi-Fi
// needs the privateNetworkClientServer capability, declared in the manifest.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using DeltaChat.Core.Net;
using Windows.Networking;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace DeltaChat.W10M.Platform
{
    sealed class DatagramUdpSocket : IUdpSocket
    {
        DatagramSocket socket;
        Action<byte[], string, int> received;
        readonly Dictionary<string, IOutputStream> outputs = new Dictionary<string, IOutputStream>();
        long receivedCount, sentCount, receiveErrors;

        public async Task BindAsync(Action<byte[], string, int> callback)
        {
            received = callback;
            socket = new DatagramSocket();
            socket.Control.DontFragment = false;
            try { socket.Control.InboundBufferSizeInBytes = 1024 * 1024; } catch (Exception) { }
            socket.MessageReceived += OnMessage;
            await socket.BindServiceNameAsync("");
        }

        void OnMessage(DatagramSocket sender, DatagramSocketMessageReceivedEventArgs args)
        {
            try
            {
                DataReader reader = args.GetDataReader();
                byte[] data = new byte[reader.UnconsumedBufferLength];
                reader.ReadBytes(data);
                int port;
                int.TryParse(args.RemotePort, out port);
                receivedCount++;
                received(data, args.RemoteAddress.CanonicalName, port);
            }
            catch (Exception ex)
            {
                // A UDP "connection reset" (ICMP port unreachable for an earlier send) shows
                // up here; the socket itself stays usable.
                // A transient ICMP reset on Windows; the socket keeps delivering.
                receiveErrors++;
                var _ = ex;
            }
        }

        public async Task SendAsync(byte[] data, int count, string host, int port)
        {
            IOutputStream output;
            string key = host + ":" + port;
            lock (outputs) outputs.TryGetValue(key, out output);
            if (output == null)
            {
                output = await socket.GetOutputStreamAsync(new HostName(host), port.ToString());
                lock (outputs) outputs[key] = output;
            }
            byte[] payload = data;
            if (count != data.Length)
            {
                payload = new byte[count];
                System.Buffer.BlockCopy(data, 0, payload, 0, count);
            }
            try { await output.WriteAsync(payload.AsBuffer()); sentCount++; }
            catch (Exception ex)
            {
                lock (outputs) outputs.Remove(key);
                Session.Note("UDP send error after " + sentCount + " datagrams: " + ex.Message.Trim());
                throw;
            }
        }

        public void Dispose()
        {
            try { if (socket != null) socket.Dispose(); } catch (Exception) { }
        }
    }

    sealed class DatagramUdpSocketFactory : IUdpSocketFactory
    {
        public IUdpSocket Create() { return new DatagramUdpSocket(); }
    }
}
