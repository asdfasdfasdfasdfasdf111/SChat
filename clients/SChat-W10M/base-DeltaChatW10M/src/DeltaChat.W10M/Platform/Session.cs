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

// The context and everything around it that belongs to the phone rather than to the
// protocol: where the data lives, the app's own settings, the event fan-out onto the UI
// thread, and a short log the settings screen can show.
using System;
using System.Collections.Generic;
using System.IO;
using DeltaChat.Core;
using Windows.Storage;

namespace DeltaChat.W10M.Platform
{
    static class Session
    {
        static DcContext context;

        public static DcContext Context
        {
            get
            {
                Ensure();
                return context;
            }
        }

        public static bool HasContext { get { return context != null; } }

        public static AppSettings Settings { get; private set; }

        /// <summary>Hops a continuation onto the UI thread; set by App.</summary>
        public static Action<Action> Post = a => a();

        /// <summary>Raised on the UI thread for every event of the context.</summary>
        public static event Action<DcEvent> Event;

        /// <summary>A fresh incoming message (chat id, message id), on the UI thread.</summary>
        public static event Action<uint, uint> MessageArrived;

        public static string LastError = "";
        public static readonly List<string> Log = new List<string>();
        public static int MessagesSeen;

        public static void Ensure()
        {
            if (context != null) return;
            Settings = AppSettings.Load();
            string dir = Path.Combine(ApplicationData.Current.LocalFolder.Path, "account");
            context = new DcContext(dir, new StreamSocketConnectionFactory());
            context.Event += OnEvent;
            context.Open();
        }

        // A line for the in-app log and LocalState\log.txt (the phone shows nothing else).
        public static void Note(string text)
        {
            if (Settings == null) return;
            // Logging is off unless the user turns it on in Settings - except before an
            // account exists (sign-in and "add second device"), where it is always on:
            // that is the finicky first-run path where diagnostics matter, Settings is not
            // reachable to enable it, and there is nothing private to leak yet.
            bool preAccount = context == null || !context.IsConfigured;
            if (!Settings.EnableLog && !preAccount) return;
            string line = DateTime.Now.ToString("HH:mm:ss ") + text;
            lock (Log)
            {
                Log.Add(line);
                if (Log.Count > 300) Log.RemoveRange(0, 100);
                try
                {
                    string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "log.txt");
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 512 * 1024) File.Delete(path);
                    File.AppendAllText(path, line + Environment.NewLine);
                }
                catch (Exception) { }
            }
        }

        static void OnEvent(DcEvent e)
        {
            switch (e.Id)
            {
                case DcEventId.Info:
                case DcEventId.Warning:
                case DcEventId.Error:
                    if (e.Text != null && e.Text.StartsWith("IMAP>")) break;
                    Note((e.Id == DcEventId.Info ? "" : e.Id + ": ") + e.Text);
                    if (e.Id == DcEventId.Error) LastError = e.Text;
                    break;
            }
            Post(() =>
            {
                var h = Event;
                if (h != null) h(e);
                if (e.Id == DcEventId.IncomingMsg)
                {
                    MessagesSeen++;
                    var m = MessageArrived;
                    if (m != null) m(e.ChatId, e.MsgId);
                }
            });
        }

        /// <summary>Forgets the account: stops IO, wipes the data directory, starts over.</summary>
        public static void Reset()
        {
            if (context == null) return;
            context.StopIo();
            context.DeleteAllData();
            context = null;
            Ensure();
        }
    }

    /// <summary>
    /// The app's own preferences, in ApplicationData local settings. The account's
    /// configuration lives in the context (GetConfig/SetConfig), like the plugin's.
    /// </summary>
    sealed class AppSettings
    {
        public bool Notifications = true;
        public bool NotificationSound = false;
        public string BackgroundKind = BackgroundWork.Periodic;
        public int BackgroundMinutes = 15;
        public string Language = "";
        // Skip the system TLS and always use the library's TLS 1.3; for servers where
        // Schannel misbehaves rather than fails.
        public bool BuiltInTls = false;
        // Diagnostic logging (the in-app log and log.txt). Off by default; turned on only
        // when something needs to be diagnosed.
        public bool EnableLog = false;

        const string Key = "settings";

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                object v;
                if (values.TryGetValue("notifications", out v)) s.Notifications = (bool)v;
                if (values.TryGetValue("sound", out v)) s.NotificationSound = (bool)v;
                if (values.TryGetValue("background", out v)) s.BackgroundKind = (string)v;
                if (values.TryGetValue("backgroundMinutes", out v)) s.BackgroundMinutes = (int)v;
                if (values.TryGetValue("language", out v)) s.Language = (string)v;
                if (values.TryGetValue("builtInTls", out v)) s.BuiltInTls = (bool)v;
                if (values.TryGetValue("enableLog", out v)) s.EnableLog = (bool)v;
            }
            catch (Exception) { }
            return s;
        }

        public void Save()
        {
            try
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                values["notifications"] = Notifications;
                values["sound"] = NotificationSound;
                values["background"] = BackgroundKind;
                values["backgroundMinutes"] = BackgroundMinutes;
                values["language"] = Language ?? "";
                values["builtInTls"] = BuiltInTls;
                values["enableLog"] = EnableLog;
            }
            catch (Exception) { }
        }
    }
}
