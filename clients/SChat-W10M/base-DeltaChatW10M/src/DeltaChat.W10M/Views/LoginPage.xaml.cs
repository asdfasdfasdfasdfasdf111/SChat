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

// Signing in: the plugin's account dialog (address, password, and the IMAP/SMTP servers
// when guessing is not enough), plus the two code forms current Delta Chat uses -
// DCACCOUNT, which creates a chatmail account with one request, and DCLOGIN, which carries
// complete credentials.
using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core;
using DeltaChat.Core.Net;
using DeltaChat.W10M.Platform;
using Windows.ApplicationModel.DataTransfer;
using Windows.Data.Json;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace DeltaChat.W10M.Views
{
    public sealed partial class LoginPage : Page
    {
        CancellationTokenSource _configuring;

        public LoginPage()
        {
            InitializeComponent();
            foreach (var box in new[] { _imapSecurity, _smtpSecurity })
            {
                box.Items.Add(Strings.Get("SecurityAutomatic"));
                box.Items.Add("SSL/TLS");
                box.Items.Add("STARTTLS");
                box.Items.Add(Strings.Get("SecurityPlain"));
                box.SelectedIndex = 0;
            }
            var ctx = App.Context;
            _addr.Text = ctx.GetConfig("addr") ?? "";
            _imapHost.Text = ctx.GetConfig("mail_server") ?? "";
            _smtpHost.Text = ctx.GetConfig("send_server") ?? "";
            Session.Event += OnEvent;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            string code = e.Parameter as string;
            if (!string.IsNullOrEmpty(code) && IsCode(code))
            {
                _code.Text = code;
                _code.Visibility = _useCode.Visibility = Visibility.Visible;
                var ignore = UseCodeAsync(code);
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Session.Event -= OnEvent;
        }

        static bool IsCode(string t)
        {
            return t.StartsWith("dcaccount:", StringComparison.OrdinalIgnoreCase) || t.StartsWith("dclogin:", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("DCBACKUP", StringComparison.OrdinalIgnoreCase);
        }

        void OnEvent(DcEvent ev)
        {
            if (ev.Id == DcEventId.ImexProgress)
            {
                if (ev.Data1 == 0) _status.Text = Strings.Get("LoginTransferFailed") + " " + (Session.LastError ?? "");
                else if (ev.Data1 < 800) _status.Text = Strings.Get("LoginTransferReceiving") + " " + (ev.Data1 / 8) + "%";
                else if (ev.Data1 < 1000) _status.Text = Strings.Get("LoginTransferImporting");
                return;
            }
            if (ev.Id == DcEventId.ConfigureProgress)
            {
                if (ev.Data1 == 0) _status.Text = ev.Text ?? Strings.Get("LoginFailed");
                else if (ev.Data1 < 1000) _status.Text = Strings.Get("LoginConnecting") + " " + (ev.Data1 / 10) + "%";
            }
            else if (ev.Id == DcEventId.Info && ev.Text != null && ev.Text.StartsWith("Trying"))
                _status.Text = ev.Text;
            else if (ev.Id == DcEventId.Warning || ev.Id == DcEventId.Error)
                _status.Text = ev.Text;
        }

        // The whole log, for when the one-line status is not enough to tell what went wrong.
        async void OnStatusTapped(object sender, TappedRoutedEventArgs e)
        {
            var sb = new System.Text.StringBuilder();
            lock (Session.Log)
                for (int i = Math.Max(0, Session.Log.Count - 80); i < Session.Log.Count; i++) sb.AppendLine(Session.Log[i]);
            if (sb.Length == 0) return;
            var dialog = new ContentDialog
            {
                Title = Strings.Get("MenuDetails"),
                Content = new ScrollViewer
                {
                    MaxHeight = 400,
                    Content = new TextBlock { Text = sb.ToString(), TextWrapping = TextWrapping.Wrap, FontSize = 12, IsTextSelectionEnabled = true },
                },
                PrimaryButtonText = Strings.Get("QrCopy"),
                SecondaryButtonText = "OK",
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                var pkg = new Windows.ApplicationModel.DataTransfer.DataPackage();
                pkg.SetText(sb.ToString());
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
            }
        }

        void OnAdvancedToggled(object sender, RoutedEventArgs e)
        {
            _advanced.Visibility = _advancedToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        async void OnSignIn(object sender, RoutedEventArgs e)
        {
            var ctx = App.Context;
            string addr = _addr.Text.Trim();
            if (addr.Length == 0 || _password.Password.Length == 0)
            {
                _status.Text = Strings.Get("LoginNeedBoth");
                return;
            }
            ctx.SetConfig("addr", addr);
            ctx.SetConfig("mail_pw", _password.Password);
            ctx.SetConfig("mail_server", Blank(_imapHost.Text));
            ctx.SetConfig("mail_user", Blank(_imapUser.Text));
            ctx.SetConfig("mail_port", Blank(_imapPort.Text) ?? "0");
            ctx.SetConfig("mail_security", SecurityOf(_imapSecurity));
            ctx.SetConfig("send_server", Blank(_smtpHost.Text));
            ctx.SetConfig("send_user", Blank(_smtpUser.Text));
            ctx.SetConfig("send_pw", Blank(_smtpPassword.Password));
            ctx.SetConfig("send_port", Blank(_smtpPort.Text) ?? "0");
            ctx.SetConfig("send_security", SecurityOf(_smtpSecurity));
            await ConfigureAsync();
        }

        static string Blank(string s) { return string.IsNullOrWhiteSpace(s) ? null : s.Trim(); }

        static string SecurityOf(ComboBox box)
        {
            switch (box.SelectedIndex)
            {
                case 1: return ((int)SocketSecurity.Ssl).ToString();
                case 2: return ((int)SocketSecurity.StartTls).ToString();
                case 3: return ((int)SocketSecurity.Plain).ToString();
                default: return "0";
            }
        }

        async Task ConfigureAsync()
        {
            if (_configuring != null) return;
            _configuring = new CancellationTokenSource();
            _busy.IsActive = true;
            _signIn.IsEnabled = _useCode.IsEnabled = false;
            _status.Text = Strings.Get("LoginConnecting");
            try
            {
                bool ok = await App.Context.ConfigureAsync(_configuring.Token);
                if (ok)
                {
                    App.Context.StartIo();
                    var arranging = BackgroundWork.ApplyAsync();
                    Frame.Navigate(typeof(MainPage));
                    Frame.BackStack.Clear();
                    App.UpdateBackButton(Frame);
                }
            }
            catch (Exception ex) { _status.Text = ex.Message; }
            finally
            {
                _busy.IsActive = false;
                _signIn.IsEnabled = _useCode.IsEnabled = true;
                _configuring = null;
            }
        }

        // "Add second device": the whole account comes over the Wi-Fi from the device that
        // showed the code; afterwards this is a signed-in phone like any other.
        async Task ReceiveBackupAsync(string code)
        {
            if (_configuring != null) return;
            _configuring = new CancellationTokenSource();
            _busy.IsActive = true;
            _signIn.IsEnabled = _useCode.IsEnabled = false;
            _status.Text = Strings.Get("LoginTransferring");
            try
            {
                bool ok = await App.Context.ReceiveBackupAsync(code, new DatagramUdpSocketFactory(), _configuring.Token);
                if (ok)
                {
                    App.Context.StartIo();
                    var arranging = BackgroundWork.ApplyAsync();
                    Frame.Navigate(typeof(MainPage));
                    Frame.BackStack.Clear();
                    App.UpdateBackButton(Frame);
                }
            }
            catch (Exception ex)
            {
                _status.Text = Strings.Get("LoginTransferFailed") + " " + ex.Message;
                _busy.IsActive = false;
                _signIn.IsEnabled = _useCode.IsEnabled = true;
                _configuring = null;
                await ShowTransferLogAsync();
                return;
            }
            finally
            {
                _busy.IsActive = false;
                _signIn.IsEnabled = _useCode.IsEnabled = true;
                _configuring = null;
            }
        }

        // The transfer is finicky and Settings (where logging is turned on) is unreachable
        // before an account exists, so on a failed "add second device" the captured log is
        // shown here to read or copy - it is always recorded during first-run.
        async Task ShowTransferLogAsync()
        {
            var sb = new StringBuilder();
            lock (Session.Log)
                for (int i = Math.Max(0, Session.Log.Count - 80); i < Session.Log.Count; i++) sb.AppendLine(Session.Log[i]);
            string text = sb.Length > 0 ? sb.ToString() : "(no log)";
            var box = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                FontFamily = new Windows.UI.Xaml.Media.FontFamily("Consolas"),
                FontSize = 11,
                Height = 320,
            };
            var dialog = new ContentDialog
            {
                Title = Strings.Get("LoginTransferLogTitle"),
                Content = new ScrollViewer { Content = box },
                PrimaryButtonText = Strings.Get("MenuCopy"),
                SecondaryButtonText = "OK",
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                try { var pkg = new DataPackage(); pkg.SetText(text); Clipboard.SetContent(pkg); } catch (Exception) { }
            }
        }

        void OnScanCode(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(QrScanPage), "login");
        }

        async void OnPasteCode(object sender, RoutedEventArgs e)
        {
            _code.Visibility = _useCode.Visibility = Visibility.Visible;
            try
            {
                var content = Clipboard.GetContent();
                if (content.Contains(StandardDataFormats.Text))
                {
                    string t = (await content.GetTextAsync()).Trim();
                    if (IsCode(t)) _code.Text = t;
                }
            }
            catch (Exception) { }
        }

        async void OnUseCode(object sender, RoutedEventArgs e)
        {
            await UseCodeAsync(_code.Text.Trim());
        }

        async Task UseCodeAsync(string code)
        {
            var ctx = App.Context;
            if (code.StartsWith("DCBACKUP", StringComparison.OrdinalIgnoreCase))
            {
                await ReceiveBackupAsync(code);
                return;
            }
            if (code.StartsWith("dclogin:", StringComparison.OrdinalIgnoreCase))
            {
                if (!ctx.ApplyLoginQr(code)) { _status.Text = Strings.Get("LoginBadCode"); return; }
                _addr.Text = ctx.GetConfig("addr") ?? "";
                await ConfigureAsync();
                return;
            }
            if (!code.StartsWith("dcaccount:", StringComparison.OrdinalIgnoreCase)) { _status.Text = Strings.Get("LoginBadCode"); return; }

            // DCACCOUNT: one POST to the relay creates an address and a password.
            string url = code.Substring(10).Trim();
            _busy.IsActive = true;
            _status.Text = Strings.Get("LoginCreatingAccount");
            try
            {
                using (var http = new HttpClient())
                {
                    var response = await http.PostAsync(url, new StringContent(""));
                    string body = await response.Content.ReadAsStringAsync();
                    if (!response.IsSuccessStatusCode) throw new Exception(response.StatusCode + ": " + body);
                    JsonObject json = JsonObject.Parse(body);
                    string email = json.GetNamedString("email");
                    string password = json.GetNamedString("password");
                    ctx.SetConfig("addr", email);
                    ctx.SetConfig("mail_pw", password);
                    ctx.SetConfig("mail_server", null);
                    ctx.SetConfig("send_server", null);
                    _addr.Text = email;
                    _password.Password = password;
                }
            }
            catch (Exception ex)
            {
                _busy.IsActive = false;
                _status.Text = Strings.Get("LoginAccountFailed") + " " + ex.Message;
                return;
            }
            _busy.IsActive = false;
            await ConfigureAsync();
        }
    }
}
