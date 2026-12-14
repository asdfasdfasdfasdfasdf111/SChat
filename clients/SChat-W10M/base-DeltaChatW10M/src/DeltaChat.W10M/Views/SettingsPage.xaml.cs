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

// Settings: the context's configuration keys (displayname, selfstatus, mdns_enabled,
// e2ee_enabled, show_emails, delete_server_after, bcc_self - the same names as
// deltachat-core), the phone's own notification and background choices, and the key:
// fingerprint, setup message, import, export.
using System;
using System.IO;
using System.Text;
using DeltaChat.Core;
using DeltaChat.W10M.Platform;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace DeltaChat.W10M.Views
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsPage()
        {
            InitializeComponent();
            _showEmails.Items.Add(Strings.Get("ShowEmailsOff"));
            _showEmails.Items.Add(Strings.Get("ShowEmailsAccepted"));
            _showEmails.Items.Add(Strings.Get("ShowEmailsAll"));
            _background.Items.Add(Strings.Get("BackgroundOff"));
            _background.Items.Add(Strings.Get("BackgroundPeriodic"));
            _background.Items.Add(Strings.Get("BackgroundAlways"));
            foreach (var l in Strings.Supported) _language.Items.Add(l);
        }

        // True while the controls are being filled in OnNavigatedTo, so the change handlers
        // that autosave do not fire (and persist) during that initial population.
        bool _loading;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _loading = true;
            var ctx = App.Context;
            var s = Session.Settings;
            _addr.Text = ctx.SelfAddr;
            _displayName.Text = ctx.GetConfig("displayname") ?? "";
            _statusText.Text = ctx.GetConfig("selfstatus") ?? "";
            _mdns.IsOn = ctx.GetConfigBool("mdns_enabled");
            _e2ee.IsOn = ctx.GetConfigBool("e2ee_enabled");
            _showEmails.SelectedIndex = Math.Min(2, Math.Max(0, ctx.GetConfigInt("show_emails")));
            _deleteServer.IsOn = ctx.GetConfigInt("delete_server_after") != 0;
            _bccSelf.IsOn = ctx.GetConfigBool("bcc_self");
            _builtInTls.IsOn = s.BuiltInTls;
            _notifications.IsOn = s.Notifications;
            _sound.IsOn = s.NotificationSound;
            _enableLog.IsOn = s.EnableLog;
            _background.SelectedIndex = s.BackgroundKind == BackgroundWork.Always ? 2 : s.BackgroundKind == BackgroundWork.Periodic ? 1 : 0;
            for (int i = 0; i < Strings.Supported.Length; i++) if (Strings.Supported[i].Tag == Strings.Current) _language.SelectedIndex = i;
            _fingerprint.Text = DcContext.FormatFingerprint(ctx.SelfFingerprint);
            _servers.Text = "IMAP " + ctx.GetConfig("configured_mail_server") + ":" + ctx.GetConfig("configured_mail_port") +
                "\nSMTP " + ctx.GetConfig("configured_send_server") + ":" + ctx.GetConfig("configured_send_port");
            UpdateBackgroundState();
            RefreshLogView();
            _loading = false;
        }

        // The in-app log is only shown while logging is enabled. When it is off the view is
        // blank - otherwise lines collected earlier (or on the always-on sign-in path) would
        // keep showing on this screen even though the user turned logging off.
        void RefreshLogView()
        {
            if (Session.Settings.EnableLog)
            {
                var sb = new StringBuilder();
                lock (Session.Log)
                    for (int i = Math.Max(0, Session.Log.Count - 60); i < Session.Log.Count; i++) sb.AppendLine(Session.Log[i]);
                _log.Text = sb.ToString();
            }
            else _log.Text = "";
        }

        // Writes every setting to the account config and the app settings. Called both from
        // the Save button and, for autosave, from each control's change handler.
        void Persist()
        {
            var ctx = App.Context;
            var s = Session.Settings;
            ctx.SetConfig("displayname", _displayName.Text.Trim());
            ctx.SetConfig("selfstatus", _statusText.Text.Trim());
            ctx.SetConfig("mdns_enabled", _mdns.IsOn ? 1 : 0);
            ctx.SetConfig("e2ee_enabled", _e2ee.IsOn ? 1 : 0);
            ctx.SetConfig("show_emails", _showEmails.SelectedIndex);
            ctx.SetConfig("delete_server_after", _deleteServer.IsOn ? 1 : 0);
            ctx.SetConfig("bcc_self", _bccSelf.IsOn ? 1 : 0);
            s.BuiltInTls = _builtInTls.IsOn;
            s.Notifications = _notifications.IsOn;
            s.NotificationSound = _sound.IsOn;
            s.EnableLog = _enableLog.IsOn;
            s.BackgroundKind = _background.SelectedIndex == 2 ? BackgroundWork.Always : _background.SelectedIndex == 1 ? BackgroundWork.Periodic : BackgroundWork.Off;
            s.Save();
            ctx.Flush();
        }

        // Autosave: persist as soon as a control changes. The initial population is skipped
        // via _loading. Background scheduling is only reconciled when its own box changes.
        void OnSettingChanged(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Persist();
            // Turning logging off clears what was already collected so it stops appearing
            // on screen and does not sit in log.txt; turning it on just refreshes the view.
            if (sender == _enableLog)
            {
                if (!_enableLog.IsOn)
                {
                    lock (Session.Log) Session.Log.Clear();
                    try { File.Delete(Path.Combine(ApplicationData.Current.LocalFolder.Path, "log.txt")); } catch (Exception) { }
                }
                RefreshLogView();
            }
        }
        void OnComboChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) Persist(); }

        async void OnBackgroundChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            Persist();
            await BackgroundWork.ApplyAsync();
            UpdateBackgroundState();
        }

        // The persisted log (LocalState\log.txt survives restarts), falling back to the
        // in-memory buffer. This is what Copy/Share hand out so the log can leave the phone.
        static string ReadLog()
        {
            try
            {
                string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "log.txt");
                if (File.Exists(path)) { string t = File.ReadAllText(path); if (t.Length > 0) return t; }
            }
            catch (Exception) { }
            var sb = new StringBuilder();
            lock (Session.Log) foreach (var l in Session.Log) sb.AppendLine(l);
            return sb.ToString();
        }

        void OnCopyLog(object sender, RoutedEventArgs e)
        {
            try { var pkg = new DataPackage(); pkg.SetText(ReadLog()); Clipboard.SetContent(pkg); _log.Text = Strings.Get("Copied") + "\n" + _log.Text; }
            catch (Exception) { }
        }

        void OnShareLog(object sender, RoutedEventArgs e)
        {
            string text = ReadLog();
            var manager = DataTransferManager.GetForCurrentView();
            TypedEventHandler<DataTransferManager, DataRequestedEventArgs> handler = null;
            handler = (s, args) =>
            {
                args.Request.Data.Properties.Title = "DeltaChat log";
                args.Request.Data.SetText(text);
                manager.DataRequested -= handler;
            };
            manager.DataRequested += handler;
            try { DataTransferManager.ShowShareUI(); } catch (Exception) { }
        }

        void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            var lang = _language.SelectedItem as Strings.Language;
            if (lang == null || lang.Tag == Strings.Current) return;
            Strings.Apply(lang.Tag);
            App.ReloadInterface();
        }

        void UpdateBackgroundState()
        {
            _backgroundState.Text = (BackgroundWork.LastResult ?? "-") +
                (BackgroundWork.IsRunningContinuously ? " · " + Strings.Get("BackgroundHeld") : "") +
                (BackgroundWork.IsRegistered ? " · " + Strings.Get("BackgroundRegistered") : "");
        }

        // The controls autosave as they change; Save is now a plain "done" that persists a
        // last time (in case a text box still had focus) and goes back.
        async void OnSave(object sender, RoutedEventArgs e)
        {
            Persist();
            await BackgroundWork.ApplyAsync();
            UpdateBackgroundState();

            var lang = _language.SelectedItem as Strings.Language;
            if (lang != null && lang.Tag != Strings.Current)
            {
                Strings.Apply(lang.Tag);
                App.ReloadInterface();
                return;
            }
            if (Frame.CanGoBack) Frame.GoBack();
        }

        async void OnSendSetupMessage(object sender, RoutedEventArgs e)
        {
            string code = App.Context.InitiateKeyTransfer();
            if (code == null) return;
            App.Context.Interrupt();
            var dialog = new ContentDialog
            {
                Title = Strings.Get("SettingsSendSetup"),
                Content = new TextBlock { Text = Strings.Get("SetupSentText") + "\n\n" + code, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontSize = 16 },
                PrimaryButtonText = Strings.Get("QrCopy"),
                SecondaryButtonText = "OK",
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                var pkg = new DataPackage();
                pkg.SetText(code);
                Clipboard.SetContent(pkg);
            }
        }

        async void OnImportKey(object sender, RoutedEventArgs e)
        {
            var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 160, PlaceholderText = "-----BEGIN PGP PRIVATE KEY BLOCK-----" };
            var pass = new PasswordBox { PlaceholderText = Strings.Get("KeyPassphrase"), Margin = new Thickness(0, 6, 0, 0) };
            var dialog = new ContentDialog
            {
                Title = Strings.Get("SettingsImportKey"),
                Content = new StackPanel { Children = { new TextBlock { Text = Strings.Get("ImportKeyText"), TextWrapping = TextWrapping.Wrap }, box, pass } },
                PrimaryButtonText = Strings.Get("Import"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            bool ok = App.Context.ImportSelfSecretKey(box.Text, pass.Password);
            _fingerprint.Text = DcContext.FormatFingerprint(App.Context.SelfFingerprint);
            _log.Text = (ok ? Strings.Get("KeyImported") : Strings.Get("KeyImportFailed") + " " + Session.LastError) + "\n" + _log.Text;
        }

        async void OnExportKey(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = Strings.Get("SettingsExportKey"),
                Content = new TextBlock { Text = Strings.Get("ExportKeyWarning"), TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = Strings.Get("QrCopy"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var pkg = new DataPackage();
            pkg.SetText(App.Context.ExportSelfSecretKeyArmored());
            Clipboard.SetContent(pkg);
        }

        async void OnSignOut(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = Strings.Get("SignOutTitle"),
                Content = Strings.Get("SignOutConfirm"),
                PrimaryButtonText = Strings.Get("SignOutTitle"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            BackgroundWork.Unregister();
            BackgroundWork.End();
            Toasts.ClearAll();
            Tiles.Clear();
            Session.Reset();
            Frame.Navigate(typeof(LoginPage));
            Frame.BackStack.Clear();
            App.UpdateBackButton(Frame);
        }
    }
}
