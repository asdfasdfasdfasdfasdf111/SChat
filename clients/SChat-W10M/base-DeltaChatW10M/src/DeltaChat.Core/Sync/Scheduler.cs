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

// dc_start_io: the inbox loop and the SMTP loop. The inbox loop keeps one IMAP connection,
// fetches what is new above the last seen UID, applies pending \Seen and \Deleted flags,
// then sits in IDLE until the server speaks or nine minutes pass; the SMTP loop sends the
// queued jobs when woken and backs off when a server refuses. Both reconnect with a growing
// delay after a failure, because on a phone the connection dying is the normal case.
//
// The cadence and the reasons behind it - renew IDLE well inside the 29 minutes of RFC
// 2177, re-scan on every renewal so a lost push event costs minutes and not a message -
// are the Gnotifier IdleWatcher's.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Imap;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Model;
using DeltaChat.Core.Net;
using DeltaChat.Core.Smtp;

namespace DeltaChat.Core.Sync
{
    internal sealed class Scheduler
    {
        const int IdleRenewMs = 9 * 60 * 1000;
        const int PollMs = 60 * 1000;
        static readonly int[] BackoffMs = { 2000, 5000, 15000, 30000, 60000, 120000 };

        readonly DcContext ctx;
        CancellationTokenSource cts;
        Task inboxTask, smtpTask;
        ImapSession imap;
        readonly SemaphoreSlim inboxWake = new SemaphoreSlim(0, int.MaxValue);
        readonly SemaphoreSlim smtpWake = new SemaphoreSlim(0, int.MaxValue);
        Connectivity connectivity = Connectivity.NotConnected;

        public Scheduler(DcContext ctx) { this.ctx = ctx; }

        public Connectivity Connectivity { get { return connectivity; } }

        void SetConnectivity(Connectivity c)
        {
            if (connectivity == c) return;
            connectivity = c;
            ctx.Emit(DcEventId.ConnectivityChanged, 0, 0);
        }

        public void Start()
        {
            cts = new CancellationTokenSource();
            CancellationToken ct = cts.Token;
            inboxTask = Task.Run(() => InboxLoopAsync(ct));
            smtpTask = Task.Run(() => SmtpLoopAsync(ct));
        }

        public void Stop()
        {
            if (cts == null) return;
            cts.Cancel();
            ImapSession s = imap;
            if (s != null) { s.Interrupt(); s.Dispose(); }
            inboxWake.Release();
            smtpWake.Release();
            try { Task.WaitAll(new[] { inboxTask, smtpTask }, 3000); } catch (Exception) { }
            SetConnectivity(Connectivity.NotConnected);
        }

        public void InterruptInbox()
        {
            ImapSession s = imap;
            if (s != null && s.Idling) s.Interrupt();
            inboxWake.Release();
        }

        public void InterruptSmtp()
        {
            smtpWake.Release();
        }

        // --------------------------------------------------------------- once
        // One connect-fetch-send pass, for a background wake-up with a time budget.
        public async Task<bool> RunOnceAsync(CancellationToken ct)
        {
            bool ok = true;
            try
            {
                using (ImapSession s = await ConnectImapAsync(ct).ConfigureAwait(false))
                {
                    if (s == null) ok = false;
                    else
                    {
                        await FetchNewAsync(s, ct).ConfigureAwait(false);
                        await ApplyFlagsAsync(s).ConfigureAwait(false);
                        await s.LogoutAsync().ConfigureAwait(false);
                    }
                }
            }
            catch (Exception e) { ctx.Warn("Fetch failed: " + e.Message); ok = false; }
            try { await SendPendingAsync(ct).ConfigureAwait(false); }
            catch (Exception e) { ctx.Warn("Send failed: " + e.Message); }
            return ok;
        }

        // -------------------------------------------------------------- inbox
        async Task InboxLoopAsync(CancellationToken ct)
        {
            int failures = 0;
            while (!ct.IsCancellationRequested)
            {
                ImapSession session = null;
                try
                {
                    SetConnectivity(Connectivity.Connecting);
                    session = await ConnectImapAsync(ct).ConfigureAwait(false);
                    if (session == null) throw new Exception("IMAP connection failed.");
                    imap = session;

                    string junk = await session.FindJunkFolderAsync().ConfigureAwait(false);
                    DateTime lastJunkScan = DateTime.MinValue;

                    while (!ct.IsCancellationRequested && session.Connected)
                    {
                        SetConnectivity(Connectivity.Working);
                        await FetchNewAsync(session, ct).ConfigureAwait(false);
                        await ApplyFlagsAsync(session).ConfigureAwait(false);
                        // Providers such as Gmail file mail from unknown relays as spam; chat
                        // messages found there are moved back where they belong.
                        if (junk != null && (DateTime.UtcNow - lastJunkScan).TotalSeconds > 50)
                        {
                            lastJunkScan = DateTime.UtcNow;
                            await ScanJunkAsync(session, junk, ct).ConfigureAwait(false);
                        }
                        SetConnectivity(Connectivity.Connected);
                        failures = 0;

                        // Anything queued while we were busy is handled by the next round.
                        while (inboxWake.CurrentCount > 0) inboxWake.Wait(0);

                        if (session.SupportsIdle && await session.BeginIdleAsync().ConfigureAwait(false))
                        {
                            ctx.Emit(DcEventId.ImapInboxIdle, 0, 0);
                            List<ImapLine> events = await session.WaitForIdleEventAsync(IdleRenewMs).ConfigureAwait(false);
                            if (events == null) break;                      // connection died
                            await session.EndIdleAsync().ConfigureAwait(false);
                        }
                        else
                        {
                            Task wake = inboxWake.WaitAsync(ct);
                            await Task.WhenAny(wake, Task.Delay(PollMs, ct)).ConfigureAwait(false);
                            if (!session.Connected || !await session.NoopAsync().ConfigureAwait(false)) break;
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception e)
                {
                    if (!ct.IsCancellationRequested) ctx.Warn("IMAP: " + e.Message);
                }
                finally
                {
                    imap = null;
                    if (session != null) session.Dispose();
                }
                if (ct.IsCancellationRequested) break;
                SetConnectivity(Connectivity.NotConnected);
                int delay = BackoffMs[Math.Min(failures, BackoffMs.Length - 1)];
                failures++;
                try
                {
                    Task wake = inboxWake.WaitAsync(ct);
                    await Task.WhenAny(wake, Task.Delay(delay, ct)).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
            }
            SetConnectivity(Connectivity.NotConnected);
        }

        async Task<ImapSession> ConnectImapAsync(CancellationToken ct)
        {
            string host = ctx.GetConfig("configured_mail_server");
            int port = ctx.GetConfigInt("configured_mail_port");
            SocketSecurity sec = (SocketSecurity)ctx.GetConfigInt("configured_mail_security");
            string user = ctx.GetConfig("configured_mail_user") ?? ctx.GetConfig("mail_user");
            string pw = ctx.GetConfig("configured_mail_pw") ?? ctx.GetConfig("mail_pw");
            if (string.IsNullOrEmpty(host)) { ctx.Error("Not configured."); return null; }

            ImapSession s = new ImapSession(ctx.Net);
            s.Log = ctx.Info;
            string err = await s.ConnectAsync(host, port, sec, user, pw, ct).ConfigureAwait(false);
            if (err != null)
            {
                s.Dispose();
                ctx.Warn("IMAP: " + err);
                return null;
            }
            ctx.Emit(DcEventId.ImapConnected, 0, 0, host);
            err = await s.SelectAsync("INBOX").ConfigureAwait(false);
            if (err != null)
            {
                s.Dispose();
                ctx.Warn("IMAP: " + err);
                return null;
            }
            return s;
        }

        // Everything above the last UID we handled, in header-then-body passes so that
        // classic mail the user does not want is never downloaded.
        async Task FetchNewAsync(ImapSession s, CancellationToken ct)
        {
            long storedValidity = long.Parse(ctx.GetConfig("inbox_uidvalidity") ?? "0");
            long lastUid = long.Parse(ctx.GetConfig("inbox_last_uid") ?? "0");
            if (storedValidity != s.UidValidity)
            {
                // A new mailbox as far as UIDs go. Start at the end unless the user asked for
                // existing messages, as deltachat-core does on first configuration.
                lastUid = ctx.GetConfigBool("fetch_existing_msgs") ? 0 : Math.Max(0, s.UidNext - 1);
                ctx.SetConfig("inbox_uidvalidity", s.UidValidity.ToString());
                ctx.SetConfig("inbox_last_uid", lastUid.ToString());
                ctx.Info("INBOX: uidvalidity " + s.UidValidity + ", starting after uid " + lastUid);
            }
            // UIDNEXT is only known from SELECT; after an IDLE event the cheap summary
            // query below is the way to learn whether anything arrived.
            List<ImapFetched> summary = await s.FetchSummaryAsync(lastUid + 1).ConfigureAwait(false);
            if (summary.Count == 0) return;
            summary.Sort((a, b) => a.Uid.CompareTo(b.Uid));
            ctx.Info("INBOX: " + summary.Count + " new message(s)");

            long limit = ctx.GetConfigInt("download_limit");
            int show = ctx.GetConfigInt("show_emails");
            const int batch = 25;
            for (int i = 0; i < summary.Count; i += batch)
            {
                ct.ThrowIfCancellationRequested();
                List<long> uids = new List<long>();
                Dictionary<long, ImapFetched> byUid = new Dictionary<long, ImapFetched>();
                for (int j = i; j < Math.Min(i + batch, summary.Count); j++) { uids.Add(summary[j].Uid); byUid[summary[j].Uid] = summary[j]; }

                List<ImapFetched> headers = await s.FetchHeadersAsync(uids).ConfigureAwait(false);
                List<long> wanted = new List<long>();
                foreach (ImapFetched h in headers)
                {
                    if (WantsMessage(h, show, limit)) wanted.Add(h.Uid);
                }
                if (wanted.Count > 0)
                {
                    List<ImapFetched> full = await s.FetchFullAsync(wanted).ConfigureAwait(false);
                    full.Sort((a, b) => a.Uid.CompareTo(b.Uid));
                    foreach (ImapFetched f in full)
                    {
                        ct.ThrowIfCancellationRequested();
                        bool seen = f.Flags.Exists(x => string.Equals(x, "\\Seen", StringComparison.OrdinalIgnoreCase));
                        try { ctx.Receiver.ReceiveImf(f.Body, f.Uid, "INBOX", seen); }
                        catch (Exception e) { ctx.Error("Processing uid " + f.Uid + " failed: " + e.Message); }
                    }
                }
                long maxUid = uids[uids.Count - 1];
                if (maxUid > lastUid)
                {
                    lastUid = maxUid;
                    ctx.SetConfig("inbox_last_uid", lastUid.ToString());
                }
            }
            ctx.Emit(DcEventId.IncomingMsgBunch, 0, 0);
        }

        // Looks into the spam folder for chat messages - Chat-Version, encrypted, protocol
        // traffic - moves them to the inbox and processes them at once.
        async Task ScanJunkAsync(ImapSession s, string junk, CancellationToken ct)
        {
            try
            {
                string err = await s.SelectAsync(junk).ConfigureAwait(false);
                if (err != null) return;
                string validityKey = "junk_uidvalidity", lastKey = "junk_last_uid";
                long storedValidity = long.Parse(ctx.GetConfig(validityKey) ?? "0");
                long lastUid = long.Parse(ctx.GetConfig(lastKey) ?? "0");
                if (storedValidity != s.UidValidity)
                {
                    // Only the most recent spam is looked at on the first scan: enough to
                    // recover a handshake that landed there today, not a year of junk.
                    lastUid = Math.Max(0, s.UidNext - 21);
                    ctx.SetConfig(validityKey, s.UidValidity.ToString());
                    ctx.SetConfig(lastKey, lastUid.ToString());
                }
                List<ImapFetched> summary = await s.FetchSummaryAsync(lastUid + 1).ConfigureAwait(false);
                if (summary.Count > 0)
                {
                    List<long> uids = new List<long>();
                    foreach (ImapFetched f in summary) uids.Add(f.Uid);
                    List<ImapFetched> headers = await s.FetchHeadersAsync(uids).ConfigureAwait(false);
                    List<long> wanted = new List<long>();
                    foreach (ImapFetched h in headers)
                    {
                        MimeEntity head;
                        try { head = MimeParser.Parse(h.Body); } catch (Exception) { continue; }
                        string ctype = (head.Header("Content-Type") ?? "").ToLowerInvariant();
                        if (head.HasHeader("Chat-Version") || head.HasHeader("Secure-Join") || head.HasHeader("Autocrypt-Setup-Message") ||
                            ctype.Contains("multipart/encrypted") || head.HasHeader("Autocrypt"))
                            wanted.Add(h.Uid);
                    }
                    if (wanted.Count > 0)
                    {
                        ctx.Info(junk + ": " + wanted.Count + " chat message(s) found, moving to INBOX");
                        List<ImapFetched> full = await s.FetchFullAsync(wanted).ConfigureAwait(false);
                        foreach (ImapFetched f in full)
                        {
                            bool seen = f.Flags.Exists(x => string.Equals(x, "\\Seen", StringComparison.OrdinalIgnoreCase));
                            try { ctx.Receiver.ReceiveImf(f.Body, 0, junk, seen); }
                            catch (Exception e) { ctx.Error("Processing spam uid " + f.Uid + " failed: " + e.Message); }
                        }
                        await s.MoveAsync(wanted, "INBOX").ConfigureAwait(false);
                    }
                    long maxUid = uids[uids.Count - 1];
                    if (maxUid > lastUid) ctx.SetConfig(lastKey, maxUid.ToString());
                }
            }
            catch (Exception e) { ctx.Warn("Spam folder scan: " + e.Message); }
            finally
            {
                string back = await s.SelectAsync("INBOX").ConfigureAwait(false);
                if (back != null) s.Dispose();
            }
        }

        // Decides from the headers alone. Chat messages, encrypted messages, protocol
        // traffic and setup messages always; classic mail per show_emails; nothing whose
        // Message-ID we already have.
        bool WantsMessage(ImapFetched h, int show, long limit)
        {
            MimeEntity head;
            try { head = MimeParser.Parse(h.Body); }
            catch (Exception) { return false; }

            string mid = (head.Header("Message-ID") ?? "").Trim().Trim('<', '>');
            if (mid.Length > 0)
            {
                Msg known;
                lock (ctx.SyncRoot) known = ctx.Store.FindByRfcMsgId(mid);
                if (known != null)
                {
                    if (known.ServerUid == 0 && known.ChatId != ChatId.Trash)
                        lock (ctx.SyncRoot) { known.ServerUid = h.Uid; known.ServerFolder = "INBOX"; ctx.Store.MsgChanged(known); }
                    return false;
                }
            }
            if (limit > 0 && h.Size > limit)
            {
                ctx.Info("uid " + h.Uid + " skipped: " + (h.Size / 1024) + " KB exceeds the download limit");
                return false;
            }
            if (head.HasHeader("Chat-Version") || head.HasHeader("Secure-Join") || head.HasHeader("Autocrypt-Setup-Message")) return true;
            string ct = (head.Header("Content-Type") ?? "").ToLowerInvariant();
            if (ct.Contains("multipart/encrypted") || ct.Contains("multipart/report")) return true;
            if (head.HasHeader("Autocrypt")) return true;                  // an Autocrypt-capable sender; keys matter
            if (show == 2) return true;
            if (show == 1)
            {
                MailAddress from = MailAddress.ParseOne(head.Header("From"));
                if (from == null) return false;
                if (from.Addr == ctx.SelfAddr) return true;
                uint id = ctx.LookupContactIdByAddr(from.Addr);
                if (id == 0) return false;
                Contact c = ctx.GetContact(id);
                return c != null && c.Origin >= ContactOrigin.CreateChat;
            }
            MailAddress f = MailAddress.ParseOne(head.Header("From"));
            return f != null && f.Addr == ctx.SelfAddr && head.HasHeader("Chat-Version");
        }

        async Task ApplyFlagsAsync(ImapSession s)
        {
            List<long> seen, deleted;
            lock (ctx.PendingSeenUids) { seen = new List<long>(ctx.PendingSeenUids); ctx.PendingSeenUids.Clear(); }
            lock (ctx.PendingDeleteUids) { deleted = new List<long>(ctx.PendingDeleteUids); ctx.PendingDeleteUids.Clear(); }
            if (seen.Count > 0)
            {
                bool ok = await s.StoreFlagsAsync(seen, true, "\\Seen").ConfigureAwait(false);
                if (!ok) lock (ctx.PendingSeenUids) ctx.PendingSeenUids.AddRange(seen);
            }
            if (deleted.Count > 0)
            {
                bool ok = await s.DeleteAsync(deleted).ConfigureAwait(false);
                if (!ok) lock (ctx.PendingDeleteUids) ctx.PendingDeleteUids.AddRange(deleted);
                else ctx.Emit(DcEventId.ImapMessageDeleted, 0, 0, deleted.Count + " message(s)");
            }
        }

        // --------------------------------------------------------------- smtp
        async Task SmtpLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await SendPendingAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception e) { if (!ct.IsCancellationRequested) ctx.Warn("SMTP: " + e.Message); }
                if (ct.IsCancellationRequested) break;

                int wait = NextDueMs();
                try
                {
                    Task wake = smtpWake.WaitAsync(ct);
                    await Task.WhenAny(wake, Task.Delay(wait, ct)).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
            }
        }

        int NextDueMs()
        {
            lock (ctx.SyncRoot)
            {
                if (ctx.Store.SmtpJobs.Count == 0) return 10 * 60 * 1000;
                DateTime next = DateTime.MaxValue;
                foreach (SmtpJob j in ctx.Store.SmtpJobs) if (j.NextTry < next) next = j.NextTry;
                double ms = (next - DcContext.Now).TotalMilliseconds;
                return (int)Math.Max(1000, Math.Min(ms, 10 * 60 * 1000));
            }
        }

        async Task SendPendingAsync(CancellationToken ct)
        {
            List<SmtpJob> due = new List<SmtpJob>();
            lock (ctx.SyncRoot)
                foreach (SmtpJob j in ctx.Store.SmtpJobs) if (j.NextTry <= DcContext.Now) due.Add(j);
            if (due.Count == 0) return;

            string host = ctx.GetConfig("configured_send_server");
            int port = ctx.GetConfigInt("configured_send_port");
            SocketSecurity sec = (SocketSecurity)ctx.GetConfigInt("configured_send_security");
            string user = ctx.GetConfig("configured_send_user") ?? ctx.GetConfig("send_user");
            string pw = ctx.GetConfig("configured_send_pw") ?? ctx.GetConfig("send_pw");
            if (string.IsNullOrEmpty(host)) return;

            using (SmtpSession smtp = new SmtpSession(ctx.Net))
            {
                smtp.Log = ctx.Info;
                try
                {
                    await smtp.ConnectAsync(host, port, sec, user, pw, ct).ConfigureAwait(false);
                    ctx.Emit(DcEventId.SmtpConnected, 0, 0, host);
                }
                catch (SmtpException e)
                {
                    foreach (SmtpJob j in due) ctx.OnJobDone(j, false, e.Permanent && e.Code == 535, "SMTP: " + e.Message);
                    return;
                }
                catch (Exception e)
                {
                    foreach (SmtpJob j in due) ctx.OnJobDone(j, false, false, "SMTP: " + e.Message);
                    return;
                }

                foreach (SmtpJob j in due)
                {
                    ct.ThrowIfCancellationRequested();
                    byte[] body = ctx.Store.ReadBlob(j.BodyBlob);
                    if (body == null) { ctx.OnJobDone(j, false, true, "Message body lost."); continue; }
                    try
                    {
                        await smtp.SendMessageAsync(j.From, j.Recipients, body).ConfigureAwait(false);
                        ctx.OnJobDone(j, true, false, null);
                    }
                    catch (SmtpException e)
                    {
                        ctx.OnJobDone(j, false, e.Permanent, e.Message);
                        if (!smtp.Connected) break;
                    }
                    catch (Exception e)
                    {
                        ctx.OnJobDone(j, false, false, e.Message);
                        break;
                    }
                }
                await smtp.QuitAsync().ConfigureAwait(false);
            }
        }
    }
}
