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

// dc_receive_backup: becoming a second device of an account that lives on another
// Delta Chat, from its "Add second device" QR code.
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Net;
using DeltaChat.Core.Transfer;

namespace DeltaChat.Core
{
    public sealed partial class DcContext
    {
        // Fetches the backup behind a DCBACKUP code over the local network and makes it
        // this context's account. The context must not be configured yet. Progress comes
        // as ImexProgress events (1..999, 1000 = done, 0 = failed) and the result as the
        // return value; the reason for a failure comes as an Error event.
        public async Task<bool> ReceiveBackupAsync(string qr, IUdpSocketFactory udp, CancellationToken ct)
        {
            BackupTicket ticket = BackupTicket.Parse(qr);
            if (ticket == null) { Error("This is not an \"Add second device\" code."); Emit(DcEventId.ImexProgress, 0, 0); return false; }
            if (IsConfigured) { Error("This device already has an account; sign out first."); Emit(DcEventId.ImexProgress, 0, 0); return false; }
            string dir = Path.Combine(Store.Dir, "import");
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Emit(DcEventId.ImexProgress, 1, 0);
                long lastShown = -1;
                await BackupReceiver.ReceiveAsync(ticket, udp, dir, (done, total) =>
                {
                    // 1..800 while receiving, the rest for the import.
                    long p = total > 0 ? 10 + done * 790 / total : 10;
                    if (p != lastShown) { lastShown = p; Emit(DcEventId.ImexProgress, p, 0); }
                }, Info, ct).ConfigureAwait(false);
                Emit(DcEventId.ImexProgress, 850, 0);
                using (Lock()) BackupImport.Import(this, dir, Info);
                Emit(DcEventId.ImexProgress, 1000, 0);
                Emit(DcEventId.ChatlistChanged, 0, 0);
                return true;
            }
            catch (OperationCanceledException)
            {
                Error("Transfer cancelled.");
                Emit(DcEventId.ImexProgress, 0, 0);
                return false;
            }
            catch (Exception ex)
            {
                Error(ex.Message);
                Emit(DcEventId.ImexProgress, 0, 0);
                // Whatever was half-imported must not look like an account.
                try { Store.SetConfig("configured", null); } catch (Exception) { }
                return false;
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { }
            }
        }
    }
}
