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

// The plugin's two QR menu items on one page: "Copy QR to chat with me"
// (dc_get_securejoin_qr, here also drawn as a code) and "Add chat using QR code"
// (dc_check_qr / dc_join_securejoin). With a chat id it is that group's invite instead.
using System;
using System.Threading.Tasks;
using DeltaChat.Core;
using DeltaChat.Core.Sync;
using DeltaChat.W10M.Platform;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using ZXing;
using ZXing.Common;

namespace DeltaChat.W10M.Views
{
    public sealed partial class QrPage : Page
    {
        string _qr = "";
        uint _groupChatId;

        public QrPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            Session.Event += OnEvent;
            if (e.Parameter is uint) _groupChatId = (uint)e.Parameter;
            string incoming = e.Parameter as string;

            var ctx = App.Context;
            if (_groupChatId != 0)
            {
                var chat = ctx.GetChat(_groupChatId);
                _title.Text = chat == null ? "" : chat.Name;
                _myIntro.Text = Strings.Get("QrGroupIntro");
            }
            _qr = ctx.GetSecurejoinQr(_groupChatId) ?? "";
            _qrText.Text = _qr;
            RenderQr(_qr);

            // Arrived through an openpgp4fpr:/dcaccount: link, or from the scanner.
            if (!string.IsNullOrEmpty(incoming))
            {
                _code.Text = incoming;
                var ignore = UseAsync(incoming);
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Session.Event -= OnEvent;
        }

        void OnEvent(DcEvent ev)
        {
            if (ev.Id == DcEventId.SecurejoinJoinerProgress)
            {
                var c = App.Context.GetContact((uint)ev.Data1);
                string who = c == null ? "" : c.DisplayName;
                if (ev.Data2 == 1000) _status.Text = Strings.Format("JoinDone", who);
                else if (ev.Data2 == 0) _status.Text = Strings.Get("JoinFailed") + " " + Session.LastError;
                else _status.Text = Strings.Format("JoinProgress", who, ev.Data2 / 10);
            }
            else if (ev.Id == DcEventId.SecurejoinInviterProgress)
            {
                var c = App.Context.GetContact((uint)ev.Data1);
                string who = c == null ? "" : c.DisplayName;
                _status.Text = ev.Data2 == 1000 ? Strings.Format("InviteDone", who) : Strings.Format("InviteProgress", who, ev.Data2 / 10);
            }
            else if (ev.Id == DcEventId.Error) _status.Text = ev.Text;
        }

        void RenderQr(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                // Margin is the quiet zone in modules: the QR spec wants 4, and a too-small
                // zone (we used 1) makes some phone cameras fail or misread when scanning a
                // screen - the "please scan again" that never completes. Error correction M
                // adds resilience to glare/moire on a screen.
                var options = new EncodingOptions { Width = 600, Height = 600, Margin = 4 };
                options.Hints[ZXing.EncodeHintType.ERROR_CORRECTION] = ZXing.QrCode.Internal.ErrorCorrectionLevel.M;
                var writer = new BarcodeWriter { Format = BarcodeFormat.QR_CODE, Options = options };
                _qrImage.Source = writer.Write(text);
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        void OnCopy(object sender, RoutedEventArgs e)
        {
            var pkg = new DataPackage();
            pkg.SetText(_qr);
            Clipboard.SetContent(pkg);
            _status.Text = Strings.Get("Copied");
        }

        void OnShare(object sender, RoutedEventArgs e)
        {
            var manager = DataTransferManager.GetForCurrentView();
            TypedEventHandler<DataTransferManager, DataRequestedEventArgs> handler = null;
            handler = (s, args) =>
            {
                args.Request.Data.Properties.Title = "DeltaChat";
                args.Request.Data.SetText(_qr);
                manager.DataRequested -= handler;
            };
            manager.DataRequested += handler;
            DataTransferManager.ShowShareUI();
        }

        void OnOpenCamera(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(QrScanPage), "join"); }

        async void OnPaste(object sender, RoutedEventArgs e)
        {
            try
            {
                var content = Clipboard.GetContent();
                if (content.Contains(StandardDataFormats.Text)) _code.Text = (await content.GetTextAsync()).Trim();
            }
            catch (Exception) { }
        }

        async void OnUse(object sender, RoutedEventArgs e) { await UseAsync(_code.Text.Trim()); }

        async Task UseAsync(string code)
        {
            var ctx = App.Context;
            QrInfo info = ctx.CheckQr(code);
            switch (info.State)
            {
                case QrInfo.AskVerifyContact:
                case QrInfo.AskVerifyGroup:
                    {
                        string question = info.State == QrInfo.AskVerifyGroup
                            ? Strings.Format("JoinGroupQuestion", info.GrpName, info.Address)
                            : Strings.Format("JoinContactQuestion", info.Name.Length > 0 ? info.Name + " (" + info.Address + ")" : info.Address);
                        var dialog = new ContentDialog { Title = Strings.Get("QrDialogTitle"), Content = question, PrimaryButtonText = Strings.Get("Yes"), SecondaryButtonText = Strings.Get("Cancel") };
                        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                        uint chat = ctx.JoinSecurejoin(code);
                        if (chat == 0) { _status.Text = Strings.Get("JoinFailed") + " " + Session.LastError; return; }
                        _status.Text = Strings.Get("JoinStarted");
                        Frame.Navigate(typeof(ChatPage), chat);
                        break;
                    }
                case QrInfo.Addr:
                    {
                        uint id = ctx.CreateContact("", info.Address);
                        uint chat = id == 0 ? 0 : ctx.CreateChatByContactId(id);
                        if (chat != 0) Frame.Navigate(typeof(ChatPage), chat);
                        break;
                    }
                case QrInfo.FprOk:
                    _status.Text = Strings.Format("FingerprintMatches", info.Address);
                    break;
                case QrInfo.FprMismatch:
                    _status.Text = Strings.Format("FingerprintMismatch", info.Address);
                    break;
                case QrInfo.FprWithoutAddr:
                    _status.Text = Strings.Get("Fingerprint") + ": " + info.Text1;
                    break;
                case QrInfo.Account:
                case QrInfo.Login:
                    _status.Text = Strings.Get("QrIsAccountCode");
                    break;
                case QrInfo.Url:
                    _status.Text = info.Text1;
                    break;
                default:
                    _status.Text = Strings.Get("QrNotUnderstood") + " " + info.Text1;
                    break;
            }
        }
    }
}
