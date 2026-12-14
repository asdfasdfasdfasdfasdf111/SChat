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

// One chat: dc_get_chat_msgs on the way in, dc_send_msg on the way out, dc_markseen_msgs
// for what is on screen, and the long-press menu - reply, react, forward, copy, delete,
// resend, details.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using DeltaChat.Core;
using DeltaChat.Core.Model;
using DeltaChat.W10M.Platform;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Input;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace DeltaChat.W10M.Views
{
    public sealed partial class ChatPage : Page
    {
        public ObservableCollection<MessageRow> Messages { get; private set; }

        uint _chatId;
        Chat _chat;
        uint _quoteMsgId;
        bool _draftDirty;
        VoiceRecorder _recorder;
        const int MaxRecordSeconds = 60;   // a voice message is capped at one minute
        DispatcherTimer _recordTimer;
        Windows.Media.Playback.MediaPlayer _player;
        MessageRow _playingRow;
        VoiceRecording _pendingVoice;
        Windows.Storage.StorageFile _previewFile;
        Windows.Media.Playback.MediaPlayer _previewPlayer;
        Windows.Media.Capture.MediaCapture _camera;
        byte[] _capturedJpeg;
        bool _cameraActive;

        public ChatPage()
        {
            InitializeComponent();
            Messages = new ObservableCollection<MessageRow>();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _chatId = e.Parameter is uint ? (uint)e.Parameter : 0;
            App.ForegroundChatId = _chatId;
            Toasts.Clear(_chatId);
            Session.Event += OnEvent;
            _chat = App.Context.GetChat(_chatId);
            if (_chat == null) { Frame.GoBack(); return; }
            _input.Text = _chat.Draft ?? "";
            UpdateHeader();
            Reload(true);
            MarkSeen();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Session.Event -= OnEvent;
            App.ForegroundChatId = 0;
            if (_draftDirty) App.Context.SetDraft(_chatId, _input.Text);
            StopPlayer();
            StopPreviewPlayer();
            StopTimer();
            if (_recorder != null) { _recorder.Cancel(); _recorder = null; }
            ClearPreview();
            var stopping = StopCameraAsync();
        }

        void OnEvent(DcEvent ev)
        {
            if (ev.Id == DcEventId.ChatDeleted && ev.ChatId == _chatId) { if (Frame.CanGoBack) Frame.GoBack(); return; }
            bool mine = ev.ChatId == _chatId || ev.ChatId == 0;
            switch (ev.Id)
            {
                case DcEventId.IncomingMsg:
                    if (mine) { Reload(true); MarkSeen(); }
                    break;
                case DcEventId.MsgsChanged:
                case DcEventId.MsgDelivered:
                case DcEventId.MsgFailed:
                case DcEventId.MsgRead:
                case DcEventId.MsgDeleted:
                case DcEventId.ReactionsChanged:
                    if (mine) Reload(ev.Id == DcEventId.MsgsChanged);
                    break;
                case DcEventId.ChatModified:
                case DcEventId.ContactsChanged:
                    _chat = App.Context.GetChat(_chatId);
                    if (_chat != null) { UpdateHeader(); Reload(false); }
                    break;
                case DcEventId.Error:
                    _status.Text = ev.Text;
                    break;
            }
        }

        void UpdateHeader()
        {
            var ctx = App.Context;
            _title.Text = ctx.GetChatName(_chatId);
            string sub;
            if (_chat.IsGroup)
                sub = Strings.Format("GroupMembers", _chat.Members.Count) + (_chat.IsProtected ? " · " + Strings.Get("Verified") : ctx.ChatIsEncrypted(_chatId) ? " · " + Strings.Get("Encrypted") : "");
            else if (_chat.IsProtected) sub = Strings.Get("VerifiedContact");
            else if (ctx.ChatIsEncrypted(_chatId)) sub = Strings.Get("Encrypted");
            else
            {
                var c = _chat.Members.Count > 0 ? ctx.GetContact(_chat.Members[0]) : null;
                sub = (c != null ? c.Addr + " · " : "") + Strings.Get("NotEncrypted");
            }
            _subtitle.Text = sub;
            _requestBar.Visibility = _chat.IsContactRequest ? Visibility.Visible : Visibility.Collapsed;
            bool canSend = _chat.CanSend;
            _input.IsEnabled = _send.IsEnabled = _attach.IsEnabled = canSend;
            if (!canSend) _status.Text = Strings.Get("CannotSend");
        }

        // The chat's overflow menu, opened from the small (...) button in the header. Built
        // in code so it shows exactly the right items for this chat (group vs contact, mute
        // vs unmute); anchored to the button so only the dots open it - not a full-width bar.
        void OnChatMenu(object sender, RoutedEventArgs e)
        {
            if (_chat == null) return;
            var menu = new MenuFlyout();
            if (_chat.IsGroup)
                menu.Items.Add(MenuItem(Strings.Get("MenuGroupInfo"), () => OnGroupInfo(null, null)));
            else
                menu.Items.Add(MenuItem(Strings.Get("MenuContactInfo"), () => OnContactInfo(null, null)));
            menu.Items.Add(MenuItem(_chat.IsMuted ? Strings.Get("MenuUnmute") : Strings.Get("MenuMute"), () => OnMuteToggle(null, null)));
            menu.Items.Add(MenuItem(Strings.Get("ChatClearTitle"), () => OnClearChat(null, null)));
            // Blocking is a per-contact action; a group is left, not blocked.
            if (!_chat.IsGroup)
            {
                if (_chat.Blocked == Blocked.Manually)
                    menu.Items.Add(MenuItem(Strings.Get("MenuUnblock"), () => { App.Context.UnblockChat(_chatId); _chat = App.Context.GetChat(_chatId); UpdateHeader(); }));
                else
                    menu.Items.Add(MenuItem(Strings.Get("MenuBlock"), async () => await BlockContactAsync()));
            }
            menu.ShowAt(_menuButton);
        }

        void Reload(bool scrollToEnd)
        {
            var ctx = App.Context;
            List<Msg> msgs = ctx.GetChatMsgObjects(_chatId);
            var existing = new Dictionary<uint, MessageRow>();
            foreach (var r in Messages) existing[r.MsgId] = r;
            bool inGroup = _chat != null && _chat.IsGroup;
            var fresh = new List<MessageRow>();
            foreach (var m in msgs)
            {
                MessageRow row;
                if (existing.TryGetValue(m.Id, out row)) row.Update(ctx, m, inGroup);
                else row = MessageRow.From(ctx, m, inGroup);
                fresh.Add(row);
            }
            bool same = fresh.Count == Messages.Count;
            for (int i = 0; same && i < fresh.Count; i++) same = ReferenceEquals(fresh[i], Messages[i]);
            if (!same)
            {
                // Appending keeps the scroll position; anything else rebuilds.
                if (fresh.Count > Messages.Count && fresh.Take(Messages.Count).SequenceEqual(Messages))
                    for (int i = Messages.Count; i < fresh.Count; i++) Messages.Add(fresh[i]);
                else
                {
                    Messages.Clear();
                    foreach (var r in fresh) Messages.Add(r);
                }
            }
            if (scrollToEnd && Messages.Count > 0) _messages.ScrollIntoView(Messages[Messages.Count - 1]);
        }

        void MarkSeen()
        {
            var ids = new List<uint>();
            foreach (var r in Messages) if (r.Msg.IsUnread) ids.Add(r.MsgId);
            if (ids.Count > 0) App.Context.MarkseenMsgs(ids);
            Tiles.UpdateBadge();
        }

        // -------------------------------------------------------------- send
        void OnInputChanged(object sender, TextChangedEventArgs e) { _draftDirty = true; }

        void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) { OnSend(sender, e); e.Handled = true; }
        }

        void OnSend(object sender, RoutedEventArgs e)
        {
            string text = _input.Text.Trim();
            if (text.Length == 0) return;
            var m = new Msg { Text = text, QuoteMsgId = _quoteMsgId };
            uint id = App.Context.SendMsg(_chatId, m);
            if (id == 0) { _status.Text = Session.LastError; return; }
            _input.Text = "";
            _draftDirty = true;
            OnCancelContext(null, null);
            App.Context.SetDraft(_chatId, "");
            Reload(true);
        }

        async void OnAttach(object sender, RoutedEventArgs e)
        {
            var menu = new MenuFlyout();
            menu.Items.Add(MenuItem(Strings.Get("AttachCamera"), () => StartCameraAsync()));
            menu.Items.Add(MenuItem(Strings.Get("AttachImage"), () => AttachAsync(() => Files.PickAttachmentAsync(true))));
            menu.Items.Add(MenuItem(Strings.Get("AttachFile"), () => AttachAsync(() => Files.PickAttachmentAsync(false))));
            menu.ShowAt(_attach);
            await Task.CompletedTask;
        }

        async void AttachAsync(Func<Task<Msg>> pick)
        {
            try
            {
                Msg m = await pick();
                if (m == null) return;
                Send(m);
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        // ------------------------------------------------------- in-app camera
        async void StartCameraAsync()
        {
            if (_cameraActive) return;
            try
            {
                _camera = new Windows.Media.Capture.MediaCapture();
                await _camera.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings
                {
                    StreamingCaptureMode = Windows.Media.Capture.StreamingCaptureMode.Video
                });
                _preview.Source = _camera;
                _photoPreview.Source = null;
                _photoPreview.Visibility = Visibility.Collapsed;
                _preview.Visibility = Visibility.Visible;
                _cameraLiveBar.Visibility = Visibility.Visible;
                _cameraConfirmBar.Visibility = Visibility.Collapsed;
                _cameraOverlay.Visibility = Visibility.Visible;
                await _camera.StartPreviewAsync();
                _cameraActive = true;
            }
            catch (UnauthorizedAccessException) { _status.Text = Strings.Get("CameraDenied"); await StopCameraAsync(); }
            catch (Exception) { _status.Text = Strings.Get("CameraFailed"); await StopCameraAsync(); }
        }

        // Takes the still, freezes it, and offers confirm/retake. The message is only sent
        // when the user confirms.
        async void OnShutter(object sender, RoutedEventArgs e)
        {
            if (!_cameraActive || _camera == null) return;
            try
            {
                using (var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                {
                    await _camera.CapturePhotoToStreamAsync(Windows.Media.MediaProperties.ImageEncodingProperties.CreateJpeg(), stream);
                    stream.Seek(0);
                    var bytes = new byte[stream.Size];
                    await stream.ReadAsync(bytes.AsBuffer(), (uint)stream.Size, Windows.Storage.Streams.InputStreamOptions.None);
                    _capturedJpeg = bytes;
                }
                var bmp = new Windows.UI.Xaml.Media.Imaging.BitmapImage();
                var show = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                var w = show.AsStreamForWrite();
                w.Write(_capturedJpeg, 0, _capturedJpeg.Length);
                w.Flush();
                show.Seek(0);
                bmp.SetSource(show);
                _photoPreview.Source = bmp;
                try { await _camera.StopPreviewAsync(); } catch (Exception) { }
                _preview.Visibility = Visibility.Collapsed;
                _photoPreview.Visibility = Visibility.Visible;
                _cameraLiveBar.Visibility = Visibility.Collapsed;
                _cameraConfirmBar.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        async void OnRetake(object sender, RoutedEventArgs e)
        {
            _capturedJpeg = null;
            _photoPreview.Source = null;
            _photoPreview.Visibility = Visibility.Collapsed;
            _preview.Visibility = Visibility.Visible;
            _cameraConfirmBar.Visibility = Visibility.Collapsed;
            _cameraLiveBar.Visibility = Visibility.Visible;
            try { if (_camera != null) await _camera.StartPreviewAsync(); } catch (Exception) { }
        }

        async void OnConfirmPhoto(object sender, RoutedEventArgs e)
        {
            byte[] jpeg = _capturedJpeg;
            await StopCameraAsync();
            if (jpeg == null || jpeg.Length == 0) return;
            try
            {
                string name = "photo_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg";
                string blob = App.Context.SaveBlob(name, jpeg);
                Send(new Msg { File = blob, FileName = name, FileMime = "image/jpeg", FileBytes = jpeg.Length, ViewType = ViewType.Image });
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        async void OnCancelCamera(object sender, RoutedEventArgs e) { await StopCameraAsync(); }

        async Task StopCameraAsync()
        {
            _cameraActive = false;
            _cameraOverlay.Visibility = Visibility.Collapsed;
            _capturedJpeg = null;
            _photoPreview.Source = null;
            _preview.Source = null;
            if (_camera != null)
            {
                try { await _camera.StopPreviewAsync(); } catch (Exception) { }
                try { _camera.Dispose(); } catch (Exception) { }
                _camera = null;
            }
        }

        // Sends a message the user has just composed with the current text/quote attached.
        void Send(Msg m)
        {
            m.Text = _input.Text.Trim();
            m.QuoteMsgId = _quoteMsgId;
            uint id = App.Context.SendMsg(_chatId, m);
            if (id == 0) { _status.Text = Session.LastError; return; }
            _input.Text = "";
            OnCancelContext(null, null);
            Reload(true);
        }

        // ------------------------------------------------------- voice messages
        async void OnMic(object sender, RoutedEventArgs e)
        {
            if (_recorder != null) return;
            _recorder = new VoiceRecorder();
            try { await _recorder.StartAsync(); }
            catch (UnauthorizedAccessException) { _recorder = null; _status.Text = Strings.Get("MicDenied"); return; }
            catch (Exception) { _recorder = null; _status.Text = Strings.Get("RecordFailed"); return; }
            _inputRow.Visibility = Visibility.Collapsed;
            _recordRow.Visibility = Visibility.Visible;
            _recordTime.Text = "0:00";
            _recordTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _recordTimer.Tick += (s, a) =>
            {
                var t = _recorder == null ? TimeSpan.Zero : _recorder.Elapsed;
                _recordTime.Text = ((int)t.TotalMinutes) + ":" + t.Seconds.ToString("00");
                // A voice message is capped at one minute; stopping here shows the preview
                // just as tapping stop would.
                if (t.TotalSeconds >= MaxRecordSeconds) OnStopRecord(null, null);
            };
            _recordTimer.Start();
        }

        // Stop ends the recording and shows the preview bar; the message is only sent when
        // the user confirms it there.
        async void OnStopRecord(object sender, RoutedEventArgs e)
        {
            StopTimer();
            if (_recorder == null) { EndRecordingUi(); return; }
            VoiceRecording rec;
            try { rec = await _recorder.StopAsync(); }
            catch (Exception ex) { _recorder = null; _status.Text = ex.Message; EndRecordingUi(); return; }
            _recorder = null;
            if (rec == null) { EndRecordingUi(); return; }   // too short to be a message
            _pendingVoice = rec;
            try
            {
                _previewFile = await Windows.Storage.ApplicationData.Current.TemporaryFolder.CreateFileAsync("preview.m4a", Windows.Storage.CreationCollisionOption.GenerateUniqueName);
                await Windows.Storage.FileIO.WriteBytesAsync(_previewFile, rec.Data);
            }
            catch (Exception) { }
            _previewInfo.Text = Strings.Get("PreviewVoice") + " · " + MessageRow.FormatDuration(rec.DurationMs);
            _recordRow.Visibility = Visibility.Collapsed;
            _previewRow.Visibility = Visibility.Visible;
        }

        void OnCancelRecord(object sender, RoutedEventArgs e)
        {
            StopTimer();
            EndRecordingUi();
            if (_recorder != null) { _recorder.Cancel(); _recorder = null; }
        }

        void OnSendVoice(object sender, RoutedEventArgs e)
        {
            StopPreviewPlayer();
            VoiceRecording rec = _pendingVoice;
            ClearPreview();
            if (rec == null) return;
            try
            {
                string blob = App.Context.SaveBlob(rec.FileName, rec.Data);
                Send(new Msg { File = blob, FileName = rec.FileName, FileMime = rec.Mime, FileBytes = rec.Data.Length, ViewType = ViewType.Voice, Duration = rec.DurationMs });
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        void OnDiscardVoice(object sender, RoutedEventArgs e)
        {
            StopPreviewPlayer();
            ClearPreview();
        }

        // Plays the just-recorded clip so it can be checked; a second tap stops it.
        void OnPreviewPlay(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_previewPlayer != null) { StopPreviewPlayer(); return; }
                if (_previewFile == null) return;
                _previewPlayer = new Windows.Media.Playback.MediaPlayer();
                _previewPlayer.Source = Windows.Media.Core.MediaSource.CreateFromStorageFile(_previewFile);
                _previewPlayBtn.Content = "";   // pause glyph
                _previewPlayer.MediaEnded += (s, a) => App.OnUi(StopPreviewPlayer);
                _previewPlayer.Play();
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        void StopPreviewPlayer()
        {
            if (_previewPlayer != null) { try { _previewPlayer.Pause(); _previewPlayer.Dispose(); } catch (Exception) { } _previewPlayer = null; }
            _previewPlayBtn.Content = "";       // play glyph
        }

        async void ClearPreview()
        {
            _pendingVoice = null;
            _previewRow.Visibility = Visibility.Collapsed;
            _inputRow.Visibility = Visibility.Visible;
            if (_previewFile != null) { var f = _previewFile; _previewFile = null; try { await f.DeleteAsync(); } catch (Exception) { } }
        }

        void StopTimer() { if (_recordTimer != null) { _recordTimer.Stop(); _recordTimer = null; } }

        void EndRecordingUi()
        {
            _recordRow.Visibility = Visibility.Collapsed;
            _previewRow.Visibility = Visibility.Collapsed;
            _inputRow.Visibility = Visibility.Visible;
        }

        void OnCancelContext(object sender, RoutedEventArgs e)
        {
            _quoteMsgId = 0;
            _contextBar.Visibility = Visibility.Collapsed;
        }

        // --------------------------------------------------------- requests
        void OnAccept(object sender, RoutedEventArgs e)
        {
            App.Context.AcceptChat(_chatId);
            _chat = App.Context.GetChat(_chatId);
            UpdateHeader();
        }

        void OnBlock(object sender, RoutedEventArgs e)
        {
            App.Context.BlockChat(_chatId);
            if (Frame.CanGoBack) Frame.GoBack();
        }

        // Block from the (...) menu, with a confirmation: the contact is blocked and their
        // messages stop arriving. Unblock lives in Settings > blocked contacts.
        async Task BlockContactAsync()
        {
            var dialog = new ContentDialog
            {
                Title = Strings.Get("MenuBlock"),
                Content = Strings.Format("BlockContactConfirm", _title.Text),
                PrimaryButtonText = Strings.Get("MenuBlock"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            App.Context.BlockChat(_chatId);
            if (Frame.CanGoBack) Frame.GoBack();
        }

        // ------------------------------------------------------------ menu
        void OnMessageHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState != HoldingState.Started) return;
            ShowMessageMenu(sender as FrameworkElement);
        }

        void OnMessageRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            ShowMessageMenu(sender as FrameworkElement);
        }

        void ShowMessageMenu(FrameworkElement element)
        {
            var row = element == null ? null : element.DataContext as MessageRow;
            if (row == null || row.IsInfo) return;
            var ctx = App.Context;
            var menu = new MenuFlyout();
            if (_chat.CanSend)
            {
                menu.Items.Add(MenuItem(Strings.Get("MenuReply"), () =>
                {
                    _quoteMsgId = row.MsgId;
                    _contextKind.Text = Strings.Get("ReplyingTo");
                    _contextText.Text = Toasts.Preview(row.Msg);
                    _contextBar.Visibility = Visibility.Visible;
                    _input.Focus(FocusState.Programmatic);
                }));
                var react = new MenuFlyoutSubItem { Text = Strings.Get("MenuReact") };
                foreach (string emoji in new[] { "👍", "❤", "😂", "😮", "😢", "🙏" })
                {
                    string r = emoji;
                    react.Items.Add(MenuItem(r, () => ctx.SendReaction(row.MsgId, r)));
                }
                react.Items.Add(MenuItem(Strings.Get("MenuRemoveReaction"), () => ctx.SendReaction(row.MsgId, "")));
                menu.Items.Add(react);
            }
            if (row.HasBody)
                menu.Items.Add(MenuItem(Strings.Get("MenuCopy"), () =>
                {
                    var pkg = new DataPackage();
                    pkg.SetText(row.Body);
                    Clipboard.SetContent(pkg);
                }));
            if (row.HasFile)
                menu.Items.Add(MenuItem(Strings.Get("MenuSaveAs"), async () => await Files.SaveAsAsync(row.Msg)));
            menu.Items.Add(MenuItem(Strings.Get("MenuForward"), () => Frame.Navigate(typeof(NewChatPage), "forward:" + row.MsgId)));
            if (row.IsFailed)
                menu.Items.Add(MenuItem(Strings.Get("MenuResend"), () => ctx.ResendMsg(row.MsgId)));
            if (row.Out && row.HasBody && !row.HasFile)
                menu.Items.Add(MenuItem(Strings.Get("MenuEdit"), async () => await EditAsync(row)));
            menu.Items.Add(MenuItem(Strings.Get("MenuDelete"), () => ctx.DeleteMsgs(new[] { row.MsgId })));
            if (row.Out)
                menu.Items.Add(MenuItem(Strings.Get("MenuDeleteForAll"), () => ctx.DeleteMsgsForAll(new[] { row.MsgId })));
            menu.Items.Add(MenuItem(Strings.Get("MenuDetails"), async () => await ShowDetailsAsync(row)));
            menu.ShowAt(element);
        }

        static MenuFlyoutItem MenuItem(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (s, e) => action();
            return item;
        }

        async Task EditAsync(MessageRow row)
        {
            var box = new TextBox { Text = row.Body, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true };
            var dialog = new ContentDialog
            {
                Title = Strings.Get("MenuEdit"),
                Content = box,
                PrimaryButtonText = Strings.Get("Save"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) App.Context.SendEdit(row.MsgId, box.Text);
        }

        async Task ShowDetailsAsync(MessageRow row)
        {
            var ctx = App.Context;
            var m = row.Msg;
            var c = ctx.GetContact(m.FromId);
            string text = Strings.Get("From") + ": " + (c == null ? "?" : c.DisplayName + " <" + c.Addr + ">") + "\n" +
                Strings.Get("Sent") + ": " + m.Timestamp.ToLocalTime().ToString("g") + "\n" +
                Strings.Get("Received") + ": " + m.TimestampRcvd.ToLocalTime().ToString("g") + "\n" +
                Strings.Get("State") + ": " + m.State + "\n" +
                Strings.Get("Encrypted") + ": " + (m.IsEncrypted ? Strings.Get("Yes") + (m.IsSigned ? " (" + Strings.Get("SignatureValid") + ")" : " (" + Strings.Get("SignatureUnknown") + ")") : Strings.Get("No")) + "\n" +
                "Message-ID: " + m.RfcMsgId +
                (string.IsNullOrEmpty(m.Error) ? "" : "\n" + Strings.Get("Error") + ": " + m.Error);
            var dialog = new ContentDialog
            {
                Title = Strings.Get("MenuDetails"),
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                PrimaryButtonText = "OK",
            };
            await dialog.ShowAsync();
        }

        async void OnAttachmentTapped(object sender, TappedRoutedEventArgs e)
        {
            var el = sender as FrameworkElement;
            var row = el == null ? null : el.DataContext as MessageRow;
            if (row == null) return;
            // Voice and audio messages play in place, and the button becomes a pause; tapping
            // again stops. Everything else opens in whatever app handles its type.
            if (row.IsAudio)
                TogglePlay(row);
            else
                await Files.OpenAsync(row.Msg);
        }

        async void TogglePlay(MessageRow row)
        {
            try
            {
                bool wasPlayingThis = _player != null && _playingRow == row;
                StopPlayer();
                if (wasPlayingThis) return;
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(App.Context.BlobPath(row.Msg.File));
                _player = new Windows.Media.Playback.MediaPlayer();
                _player.Source = Windows.Media.Core.MediaSource.CreateFromStorageFile(file);
                _playingRow = row;
                row.IsPlaying = true;
                _player.MediaEnded += (s, a) => App.OnUi(() => { if (_playingRow == row) StopPlayer(); });
                _player.Play();
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        void StopPlayer()
        {
            if (_player != null) { try { _player.Pause(); _player.Dispose(); } catch (Exception) { } _player = null; }
            if (_playingRow != null) { _playingRow.IsPlaying = false; _playingRow = null; }
        }

        async void OnSetupImport(object sender, RoutedEventArgs e)
        {
            var el = sender as FrameworkElement;
            var row = el == null ? null : el.DataContext as MessageRow;
            if (row == null) return;
            var box = new TextBox { PlaceholderText = "0000-0000-0000-0000-0000-0000-0000-0000-0000", InputScope = new InputScope() };
            box.InputScope.Names.Add(new InputScopeName(InputScopeNameValue.Number));
            var dialog = new ContentDialog
            {
                Title = Strings.Get("SetupCodeTitle"),
                Content = new StackPanel { Children = { new TextBlock { Text = Strings.Get("SetupCodeText"), TextWrapping = TextWrapping.Wrap }, box } },
                PrimaryButtonText = "OK",
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            bool ok = App.Context.ContinueKeyTransfer(row.MsgId, box.Text);
            _status.Text = ok ? Strings.Get("SetupImported") : Strings.Get("SetupFailed") + " " + Session.LastError;
        }

        // ------------------------------------------------------------ misc
        void OnTitleTapped(object sender, TappedRoutedEventArgs e)
        {
            if (_chat.IsGroup) OnGroupInfo(sender, e); else OnContactInfo(sender, e);
        }

        void OnGroupInfo(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(GroupPage), _chatId); }

        async void OnContactInfo(object sender, RoutedEventArgs e)
        {
            var ctx = App.Context;
            var c = _chat.Members.Count > 0 ? ctx.GetContact(_chat.Members[0]) : null;
            if (c == null) return;
            var name = new TextBox { Text = c.Name, PlaceholderText = c.AuthName.Length > 0 ? c.AuthName : c.Addr, Header = Strings.Get("ContactName") };
            string fp = ctx.ContactFingerprint(c.Id);
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = c.Addr, IsTextSelectionEnabled = true });
            if (!string.IsNullOrEmpty(c.Status)) panel.Children.Add(new TextBlock { Text = c.Status, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), FontStyle = Windows.UI.Text.FontStyle.Italic });
            panel.Children.Add(new TextBlock { Text = c.IsVerified ? Strings.Get("VerifiedContact") : ctx.ContactHasKey(c.Id) ? Strings.Get("Encrypted") : Strings.Get("NotEncrypted"), Margin = new Thickness(0, 6, 0, 0) });
            if (fp.Length > 0) panel.Children.Add(new TextBlock { Text = Strings.Get("Fingerprint") + ":\n" + DcContext.FormatFingerprint(fp), FontFamily = new Windows.UI.Xaml.Media.FontFamily("Consolas"), FontSize = 12, IsTextSelectionEnabled = true, Margin = new Thickness(0, 6, 0, 0) });
            panel.Children.Add(name);
            // Two buttons only: CloseButtonText arrived in 16299, which no phone has.
            var block = new CheckBox { Content = Strings.Get("MenuBlock"), Margin = new Thickness(0, 6, 0, 0) };
            panel.Children.Add(block);
            var dialog = new ContentDialog
            {
                Title = c.DisplayName,
                Content = new ScrollViewer { Content = panel },
                PrimaryButtonText = Strings.Get("Save"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary) return;
            ctx.SetContactName(c.Id, name.Text);
            if (block.IsChecked == true) { ctx.BlockContact(c.Id, true); if (Frame.CanGoBack) Frame.GoBack(); return; }
            UpdateHeader();
        }

        void OnMuteToggle(object sender, RoutedEventArgs e)
        {
            App.Context.SetChatMuted(_chatId, !_chat.IsMuted);
        }

        async void OnClearChat(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = Strings.Get("ChatClearTitle"),
                Content = Strings.Get("ChatClearText"),
                PrimaryButtonText = Strings.Get("Delete"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            App.Context.DeleteMsgs(App.Context.GetChatMsgs(_chatId));
        }
    }
}
