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

// Keeping the app useful once it leaves the screen.
//
// Windows 10 Mobile suspends an app within seconds of it being backgrounded, and a
// suspended app holds no IMAP connection. Two ways round that, and they are different
// bargains:
//
//   Periodic   the system wakes the app on a timer, it fetches, raises what it finds and
//              goes back to sleep. Cheap on battery. Fifteen minutes is the shortest
//              interval Windows will schedule.
//
//   Always     the app asks to keep running through an extended execution session, which
//              on this platform means declaring itself a location-tracking app. IMAP IDLE
//              stays up and messages arrive within seconds. The phone pays in battery, the
//              app shows up in the list of things using location, and the system can still
//              revoke the session.
//
// The mechanics - consent, a live Geolocator that reads nothing, the session taken while
// still on screen - are those of the VKLumessenger and Gnotifier builds.
using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.Background;
using Windows.ApplicationModel.ExtendedExecution;
using Windows.Devices.Geolocation;

namespace DeltaChat.W10M.Platform
{
    public static class BackgroundWork
    {
        public const string TaskName = "DeltaChat.Fetch";
        public const int MinimumIntervalMinutes = 15;

        public const string Off = "off";
        public const string Periodic = "periodic";
        public const string Always = "always";

        public static string LastResult { get; private set; }
        public static int Wakeups { get; private set; }
        public static DateTime LastWakeup { get; private set; }
        public static string LastWakeupError { get; private set; }

        public static void NoteWakeup() { Wakeups++; LastWakeup = DateTime.Now; }
        public static void NoteError(string e) { LastWakeupError = e; }

        // -- the timer task -----------------------------------------------------

        public static async Task ApplyAsync()
        {
            var settings = Session.Settings;
            if (settings == null) return;
            Unregister();

            if (settings.BackgroundKind == Always)
            {
                var allowed = await RequestLocationConsentAsync();
                if (!allowed) return;
                StartTracking();
                await BeginAlwaysAsync();
                return;
            }

            StopTracking();
            End();

            if (settings.BackgroundKind != Periodic)
            {
                LastResult = "off";
                return;
            }

            BackgroundAccessStatus access;
            try { access = await BackgroundExecutionManager.RequestAccessAsync(); }
            catch (Exception ex) { LastResult = ex.Message; return; }

            if (access == BackgroundAccessStatus.DeniedByUser ||
                access == BackgroundAccessStatus.DeniedBySystemPolicy ||
                access == BackgroundAccessStatus.Unspecified)
            {
                LastResult = "denied";
                return;
            }

            var minutes = settings.BackgroundMinutes;
            if (minutes < MinimumIntervalMinutes) minutes = MinimumIntervalMinutes;

            try
            {
                var builder = new BackgroundTaskBuilder { Name = TaskName };
                // No TaskEntryPoint: runs inside the app and arrives at App.OnBackgroundActivated.
                builder.SetTrigger(new TimeTrigger((uint)minutes, false));
                // No conditions: a condition the system never considers satisfied is one of
                // the standard reasons a task simply never runs. Being offline is handled
                // inside the fetch.
                builder.Register();
                LastResult = "every " + minutes + " min";
            }
            catch (Exception ex) { LastResult = ex.Message; }
        }

        public static void Unregister()
        {
            foreach (var task in BackgroundTaskRegistration.AllTasks)
                if (task.Value.Name == TaskName) task.Value.Unregister(true);
        }

        public static bool IsRegistered
        {
            get
            {
                foreach (var task in BackgroundTaskRegistration.AllTasks)
                    if (task.Value.Name == TaskName) return true;
                return false;
            }
        }

        // -- staying alive -------------------------------------------------------

        public static async Task<bool> RequestLocationConsentAsync()
        {
            try
            {
                var status = await Geolocator.RequestAccessAsync();
                switch (status)
                {
                    case GeolocationAccessStatus.Allowed: return true;
                    case GeolocationAccessStatus.Denied: LastResult = "location denied"; return false;
                    default: LastResult = "location unavailable"; return false;
                }
            }
            catch (Exception ex) { LastResult = ex.Message; return false; }
        }

        static ExtendedExecutionSession _session;
        static Geolocator _tracker;

        public static bool IsRunningContinuously { get { return _session != null; } }

        /// <summary>
        /// A live location session, which is what the system judges "tracking" by. Positions
        /// arrive and are dropped: nothing reads, stores or sends them.
        /// </summary>
        public static void StartTracking()
        {
            if (_tracker != null) return;
            try
            {
                _tracker = new Geolocator
                {
                    DesiredAccuracy = PositionAccuracy.Default,
                    MovementThreshold = 10000,
                    ReportInterval = 900000,
                };
                _tracker.PositionChanged += OnPositionIgnored;
            }
            catch (Exception ex)
            {
                LastResult = ex.Message;
                _tracker = null;
            }
        }

        public static void StopTracking()
        {
            if (_tracker == null) return;
            try { _tracker.PositionChanged -= OnPositionIgnored; } catch (Exception) { }
            _tracker = null;
        }

        static void OnPositionIgnored(Geolocator sender, PositionChangedEventArgs args) { }

        public static async Task<bool> BeginAlwaysAsync()
        {
            if (_session != null) return true;
            var session = new ExtendedExecutionSession
            {
                Reason = ExtendedExecutionReason.LocationTracking,
                Description = "DeltaChat keeps its connection to the mail server open",
            };
            session.Revoked += OnRevoked;
            try
            {
                var result = await session.RequestExtensionAsync();
                if (result == ExtendedExecutionResult.Allowed)
                {
                    _session = session;
                    LastResult = "always";
                    return true;
                }
                session.Dispose();
                LastResult = "refused";
                return false;
            }
            catch (Exception ex)
            {
                session.Dispose();
                LastResult = ex.Message;
                return false;
            }
        }

        public static void End()
        {
            if (_session == null) return;
            try { _session.Dispose(); } catch (Exception) { }
            _session = null;
        }

        static void OnRevoked(object sender, ExtendedExecutionRevokedEventArgs e)
        {
            LastResult = "revoked: " + e.Reason;
            End();
        }
    }
}
