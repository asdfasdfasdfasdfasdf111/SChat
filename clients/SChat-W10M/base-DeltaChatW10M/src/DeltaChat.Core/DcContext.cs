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

// dc_context_t. The Miranda plugin creates one per account (dc_context_new_closed on a
// path under the profile), sets the IMAP/SMTP configuration keys, calls dc_configure and
// dc_start_io, then reads the event emitter on a thread. This class keeps that shape:
// a data directory, string configuration keys with the same names, ConfigureAsync,
// StartIo/StopIo, and one Event stream carrying DC_EVENT_* ids.
//
// The rest of the plugin's calls - contacts, chats, messages, SecureJoin - are the other
// partial files of this class.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using DeltaChat.Core.Model;
using DeltaChat.Core.Net;
using DeltaChat.Core.Pgp;
using DeltaChat.Core.Storage;
using DeltaChat.Core.Sync;

namespace DeltaChat.Core
{
    public sealed partial class DcContext : IDisposable
    {
        public const string Version = "0.1.0";

        internal readonly DcStore Store;
        internal readonly IConnectionFactory Net;
        internal readonly object SyncRoot = new object();

        PgpSecretKeyRing selfKey;
        Scheduler scheduler;

        // The emitter: one handler per host, called on whatever thread produced the event.
        // Handlers must not block; the UI host hops to its dispatcher.
        public event Action<DcEvent> Event;

        public DcContext(string dataDir, IConnectionFactory net)
        {
            Store = new DcStore(dataDir);
            Store.Log = s => Emit(DcEventId.Info, 0, 0, s);
            Store.FlushUnder = a => { lock (SyncRoot) a(); };
            Net = net;
            Receiver = new Receiver(this);
            SecureJoin = new SecureJoin(this);
        }

        internal Receiver Receiver;
        internal SecureJoin SecureJoin;

        public bool IsOpen { get; private set; }

        // dc_context_open: loads what was stored. There is no database passphrase here;
        // the phone's app container is the boundary.
        public bool Open()
        {
            lock (SyncRoot)
            {
                if (IsOpen) return true;
                Store.Load();
                IsOpen = true;
                LoadSelfKey();
                return true;
            }
        }

        public void Dispose()
        {
            StopIo();
            Flush();
        }

        // Writes pending changes now; the host calls this when it is about to be suspended.
        public void Flush()
        {
            Store.Flush();
        }

        // Signing out: removes the account, its key and every chat from the device.
        public void DeleteAllData()
        {
            StopIo();
            lock (SyncRoot)
            {
                Store.Wipe();
                IsOpen = false;
                selfKey = null;
            }
        }

        // ------------------------------------------------------------- events
        [ThreadStatic] static List<DcEvent> pendingEvents;
        [ThreadStatic] static int lockDepth;

        // Holds the context lock; events emitted meanwhile are delivered on release, so a
        // handler never runs while the lock is held.
        internal IDisposable Lock()
        {
            Monitor.Enter(SyncRoot);
            lockDepth++;
            return new Releaser(this);
        }

        sealed class Releaser : IDisposable
        {
            readonly DcContext ctx;
            public Releaser(DcContext c) { ctx = c; }
            public void Dispose()
            {
                lockDepth--;
                List<DcEvent> toSend = null;
                if (lockDepth == 0 && pendingEvents != null && pendingEvents.Count > 0)
                {
                    toSend = pendingEvents;
                    pendingEvents = null;
                }
                Monitor.Exit(ctx.SyncRoot);
                if (toSend != null) foreach (DcEvent e in toSend) ctx.Deliver(e);
            }
        }

        internal void Emit(DcEventId id, long data1, long data2, string text)
        {
            DcEvent e = new DcEvent(id, data1, data2, text);
            if (lockDepth > 0)
            {
                if (pendingEvents == null) pendingEvents = new List<DcEvent>();
                pendingEvents.Add(e);
            }
            else Deliver(e);
        }

        internal void Emit(DcEventId id, long data1, long data2) { Emit(id, data1, data2, null); }

        void Deliver(DcEvent e)
        {
            Action<DcEvent> h = Event;
            if (h == null) return;
            try { h(e); }
            catch (Exception) { }
        }

        internal void Info(string s) { Emit(DcEventId.Info, 0, 0, s); }
        internal void Warn(string s) { Emit(DcEventId.Warning, 0, 0, s); }
        internal void Error(string s) { Emit(DcEventId.Error, 0, 0, s); }

        // ------------------------------------------------------------- config
        // dc_get_config / dc_set_config, with deltachat-core's key names and defaults.
        public string GetConfig(string key)
        {
            lock (SyncRoot)
            {
                string v = Store.GetConfig(key);
                if (v != null) return v;
                switch (key)
                {
                    case "mdns_enabled": return "1";
                    case "e2ee_enabled": return "1";
                    case "show_emails": return "0";
                    case "bcc_self": return "0";
                    case "delete_server_after": return "0";
                    case "fetch_existing_msgs": return "0";
                    case "mail_security": return "0";
                    case "send_security": return "0";
                    case "mail_port": return "0";
                    case "send_port": return "0";
                    case "configured": return "0";
                    case "selfstatus": return DefaultSelfStatus;
                    case "download_limit": return (10 * 1024 * 1024).ToString();
                    case "mail_user":
                    case "send_user":
                        return Store.GetConfig("addr") ?? "";
                    case "send_pw":
                        return Store.GetConfig("mail_pw") ?? "";
                    default: return null;
                }
            }
        }

        public const string DefaultSelfStatus = "Sent with DeltaChat for Windows 10 Mobile";

        public int GetConfigInt(string key)
        {
            int n;
            string v = GetConfig(key);
            return v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        public bool GetConfigBool(string key) { return GetConfigInt(key) != 0; }

        public void SetConfig(string key, string value)
        {
            using (Lock())
            {
                if (key == "addr" && value != null) value = Mime.MailAddress.Normalize(value);
                Store.SetConfig(key, value);
                if (key == "selfstatus" || key == "displayname")
                    Emit(DcEventId.ContactsChanged, ContactId.Self, 0);
            }
        }

        public void SetConfig(string key, int value) { SetConfig(key, value.ToString(CultureInfo.InvariantCulture)); }

        public bool IsConfigured { get { return GetConfigInt("configured") != 0; } }

        public string SelfAddr { get { return GetConfig("configured_addr") ?? GetConfig("addr") ?? ""; } }

        public string SelfName
        {
            get
            {
                string n = GetConfig("displayname");
                return string.IsNullOrEmpty(n) ? SelfAddr : n;
            }
        }

        // ---------------------------------------------------------------- key
        const string SelfKeyBlob = "self-key.secret.pgp";

        // True once we know whether a stored key exists, so the getter never regenerates a
        // key over one that is merely unreadable this run (which would change our identity
        // and break every verification the peers have of us).
        bool selfKeyBlobPresent;

        void LoadSelfKey()
        {
            byte[] data = Store.ReadBlob(SelfKeyBlob);
            selfKeyBlobPresent = data != null;
            if (data == null) return;
            try { selfKey = PgpSecretKeyRing.ParseSecret(data); }
            catch (Exception e) { Error("Own key present but unreadable (" + e.Message + "); NOT regenerating - the identity is kept."); }
        }

        // The account's key, created on first use as deltachat-core does on first send.
        // A new key is only ever generated when there is genuinely none stored: replacing
        // an existing key would make every peer that verified us show "not encrypted".
        internal PgpSecretKeyRing SelfKey
        {
            get
            {
                lock (SyncRoot)
                {
                    if (selfKey == null && !selfKeyBlobPresent && !string.IsNullOrEmpty(SelfAddr))
                    {
                        Info("Generating a new Ed25519/Cv25519 key pair ...");
                        selfKey = PgpSecretKeyRing.Generate(SelfAddr);
                        File.WriteAllBytes(Store.BlobPath(SelfKeyBlob), selfKey.EncodedSecret);
                        Store.SetConfig("key_fingerprint", selfKey.FingerprintHex);
                        selfKeyBlobPresent = true;
                        Info("Key generated: " + selfKey.FingerprintHex);
                    }
                    return selfKey;
                }
            }
        }

        public bool HasSelfKey { get { lock (SyncRoot) return selfKey != null; } }

        // Replaces the account key, e.g. after importing an Autocrypt Setup Message.
        internal void SetSelfKey(PgpSecretKeyRing key)
        {
            lock (SyncRoot)
            {
                selfKey = key;
                File.WriteAllBytes(Store.BlobPath(SelfKeyBlob), key.EncodedSecret);
                Store.SetConfig("key_fingerprint", key.FingerprintHex);
                selfKeyBlobPresent = true;
            }
        }

        public string SelfFingerprint
        {
            get
            {
                PgpSecretKeyRing k = SelfKey;
                return k == null ? "" : k.FingerprintHex;
            }
        }

        // The public key as the Autocrypt header carries it.
        public byte[] SelfPublicKey
        {
            get
            {
                PgpSecretKeyRing k = SelfKey;
                return k == null ? null : k.Encoded;
            }
        }

        public string ExportSelfPublicKeyArmored()
        {
            PgpSecretKeyRing k = SelfKey;
            return k == null ? "" : Armor.Encode(Armor.PublicKey, k.Encoded);
        }

        public string ExportSelfSecretKeyArmored()
        {
            PgpSecretKeyRing k = SelfKey;
            return k == null ? "" : Armor.Encode(Armor.PrivateKey, k.EncodedSecret);
        }

        // Imports a secret key (armored or binary), replacing the current one. Used for
        // moving an existing Delta Chat identity onto the phone.
        public bool ImportSelfSecretKey(string armoredOrBase64, string passphrase)
        {
            try
            {
                byte[] data;
                Armor.Block b = Armor.Decode(armoredOrBase64);
                if (b != null) data = b.Data;
                else data = Convert.FromBase64String(armoredOrBase64.Trim());
                PgpSecretKeyRing ring = PgpSecretKeyRing.ParseSecret(data);
                if (ring.Locked) ring.Unlock(passphrase ?? "");
                SetSelfKey(ring);
                Emit(DcEventId.Info, 0, 0, "Imported key " + ring.FingerprintHex);
                return true;
            }
            catch (Exception e)
            {
                Error("Key import failed: " + e.Message);
                return false;
            }
        }

        // ------------------------------------------------------------------ io
        // dc_start_io: the IMAP and SMTP loops. dc_stop_io ends them.
        public void StartIo()
        {
            lock (SyncRoot)
            {
                if (scheduler != null) return;
                if (!IsConfigured) { Warn("StartIo: not configured"); return; }
                scheduler = new Scheduler(this);
                scheduler.Start();
            }
        }

        public void StopIo()
        {
            Scheduler s;
            lock (SyncRoot)
            {
                s = scheduler;
                scheduler = null;
            }
            if (s != null) s.Stop();
        }

        public bool IsIoRunning { get { lock (SyncRoot) return scheduler != null; } }

        public Connectivity Connectivity
        {
            get
            {
                Scheduler s = scheduler;
                return s == null ? Connectivity.NotConnected : s.Connectivity;
            }
        }

        // Wakes the IMAP loop to look for mail now, and the SMTP loop to send what waits.
        public void Interrupt()
        {
            Scheduler s = scheduler;
            if (s != null) { s.InterruptInbox(); s.InterruptSmtp(); }
        }

        internal void InterruptSmtp()
        {
            Scheduler s = scheduler;
            if (s != null) s.InterruptSmtp();
        }

        // Runs one fetch and one send pass without holding a connection open afterwards:
        // what a background wake-up on the phone does.
        public System.Threading.Tasks.Task<bool> FetchOnceAsync(CancellationToken ct)
        {
            return new Scheduler(this).RunOnceAsync(ct);
        }

        // --------------------------------------------------------------- misc
        public string BlobPath(string name) { return Store.BlobPath(name); }

        public string BlobDir { get { return Store.BlobDir; } }

        internal static DateTime Now { get { return DateTime.UtcNow; } }

        // Random alphanumerics for group ids, message ids and tokens.
        internal static string RandomId(int length)
        {
            const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
            byte[] r = PgpCrypto.Random(length);
            char[] c = new char[length];
            for (int i = 0; i < length; i++) c[i] = chars[r[i] % chars.Length];
            return new string(c);
        }
    }
}
