// SChat for Windows 10 Mobile - a SChat client built on the Miranda NG SChat protocol.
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

// The chat list: dc_get_chatlist, kept current from the events the plugin's server thread
// switches on (MSGS_CHANGED, INCOMING_MSG, CHAT_MODIFIED ...).
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using SChat.Core;
using SChat.Core.Model;
using SChat.W10M.Platform;
using Windows.ApplicationModel;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Input;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed partial class MainPage : Page
    {
        public ObservableCollection<ChatRow> Chats { get; private set; }
        bool _archived;
        DispatcherTimer _refresh;

        public MainPage()
        {
            InitializeComponent();
            Chats = new ObservableCollection<ChatRow>();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            App.ForegroundChatId = 0;
            _archived = e.Parameter as string == "archived";
            Session.Event += OnEvent;
            Reload();
            UpdateConnectivity();
            Updater.CheckAndPromptAsync();
            // Times in the list ("5 min ago" style labels) move on their own.
            _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            _refresh.Tick += (s, a) => Reload();
            _refresh.Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Session.Event -= OnEvent;
            if (_refresh != null) _refresh.Stop();
        }

        void OnEvent(DcEvent ev)
        {
            switch (ev.Id)
            {
                case DcEventId.MsgsChanged:
                case DcEventId.IncomingMsg:
                case DcEventId.MsgDelivered:
                case DcEventId.MsgFailed:
                case DcEventId.MsgRead:
                case DcEventId.MsgDeleted:
                case DcEventId.MsgsNoticed:
                case DcEventId.ChatModified:
                case DcEventId.ChatDeleted:
                case DcEventId.ChatlistChanged:
                case DcEventId.ChatlistItemChanged:
                case DcEventId.ContactsChanged:
                    Reload();
                    break;
                case DcEventId.ConnectivityChanged:
                case DcEventId.ImapConnected:
                    UpdateConnectivity();
                    break;
                case DcEventId.Error:
                    _status.Text = ev.Text;
                    break;
                case DcEventId.Warning:
                    _status.Text = ev.Text;
                    break;
            }
        }

        void UpdateConnectivity()
        {
            Color c;
            switch (App.Context.Connectivity)
            {
                case Connectivity.Connected: c = Color.FromArgb(255, 0x8A, 0xC9, 0x26); break;
                case Connectivity.Working: case Connectivity.Connecting: c = Color.FromArgb(255, 0xE9, 0xA2, 0x3B); break;
                default: c = Color.FromArgb(255, 0x9E, 0x9E, 0x9E); break;
            }
            _connectivity.Fill = new SolidColorBrush(c);
            _busy.IsActive = App.Context.Connectivity == Connectivity.Working;
            if (App.Context.Connectivity == Connectivity.Connected) _status.Text = "";
        }

        void Reload()
        {
            var ctx = App.Context;
            List<ChatlistItem> items = ctx.GetChatlist(_archived, null);
            // Rows are reused where possible so the list does not jump on every event.
            var existing = new Dictionary<uint, ChatRow>();
            foreach (var r in Chats) existing[r.ChatId] = r;
            var fresh = new List<ChatRow>();
            foreach (var item in items)
            {
                ChatRow row;
                if (existing.TryGetValue(item.ChatId, out row)) row.Update(ctx, item);
                else row = ChatRow.From(ctx, item);
                fresh.Add(row);
            }
            bool same = fresh.Count == Chats.Count;
            for (int i = 0; same && i < fresh.Count; i++) same = ReferenceEquals(fresh[i], Chats[i]);
            if (!same)
            {
                Chats.Clear();
                foreach (var r in fresh) Chats.Add(r);
            }
            _empty.Visibility = Chats.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Tiles.UpdateBadge();
        }

        void OnChatClick(object sender, ItemClickEventArgs e)
        {
            var row = e.ClickedItem as ChatRow;
            if (row != null) Frame.Navigate(typeof(ChatPage), row.ChatId);
        }

        void OnChatHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState != HoldingState.Started) return;
            ShowChatMenu(sender as FrameworkElement);
        }

        void OnChatRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            ShowChatMenu(sender as FrameworkElement);
        }

        void ShowChatMenu(FrameworkElement element)
        {
            var row = element == null ? null : element.DataContext as ChatRow;
            if (row == null) return;
            var ctx = App.Context;
            var chat = ctx.GetChat(row.ChatId);
            if (chat == null) return;
            var menu = new MenuFlyout();

            if (chat.IsContactRequest)
            {
                menu.Items.Add(Item(Strings.Get("MenuAccept"), () => ctx.AcceptChat(chat.Id)));
                menu.Items.Add(Item(Strings.Get("MenuBlock"), () => ctx.BlockChat(chat.Id)));
            }
            menu.Items.Add(Item(chat.Visibility == ChatVisibility.Pinned ? Strings.Get("MenuUnpin") : Strings.Get("MenuPin"),
                () => ctx.SetChatVisibility(chat.Id, chat.Visibility == ChatVisibility.Pinned ? ChatVisibility.Normal : ChatVisibility.Pinned)));
            menu.Items.Add(Item(chat.IsMuted ? Strings.Get("MenuUnmute") : Strings.Get("MenuMute"), () => ctx.SetChatMuted(chat.Id, !chat.IsMuted)));
            // Block/unblock a 1:1 contact right from the list, like mute/unmute.
            if (!row.IsGroup && !chat.IsContactRequest)
                menu.Items.Add(Item(row.IsBlocked ? Strings.Get("MenuUnblock") : Strings.Get("MenuBlock"),
                    () => { if (row.IsBlocked) ctx.UnblockChat(chat.Id); else ctx.BlockChat(chat.Id); }));
            menu.Items.Add(Item(chat.Visibility == ChatVisibility.Archived ? Strings.Get("MenuUnarchive") : Strings.Get("MenuArchive"),
                () => ctx.SetChatVisibility(chat.Id, chat.Visibility == ChatVisibility.Archived ? ChatVisibility.Normal : ChatVisibility.Archived)));
            menu.Items.Add(Item(Strings.Get("MenuDeleteChat"), async () =>
            {
                var dialog = new ContentDialog
                {
                    Title = Strings.Get("MenuDeleteChat"),
                    Content = Strings.Format("DeleteChatConfirm", row.Title),
                    PrimaryButtonText = Strings.Get("Delete"),
                    SecondaryButtonText = Strings.Get("Cancel"),
                };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary) ctx.DeleteChat(chat.Id);
            }));
            menu.ShowAt(element);
        }

        static MenuFlyoutItem Item(string text, Action action)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += (s, e) => action();
            return item;
        }

        void OnNewChat(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(NewChatPage)); }
        void OnQr(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(QrPage)); }
        void OnSettings(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(SettingsPage)); }
        void OnArchived(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(MainPage), "archived"); }

        // Leave the app. Pending changes are written first; background fetching (if enabled)
        // keeps working, so this only closes the window, it does not sign out.
        void OnExit(object sender, RoutedEventArgs e)
        {
            try { App.Context.Flush(); } catch (Exception) { }
            Application.Current.Exit();
        }

        void OnRefresh(object sender, RoutedEventArgs e)
        {
            App.Context.StartIo();
            App.Context.Interrupt();
            _status.Text = Strings.Get("Refreshing");
        }

        async void OnAbout(object sender, RoutedEventArgs e)
        {
            var v = Package.Current.Id.Version;
            var ctx = App.Context;
            string text = "SChat for Windows 10 Mobile " + v.Major + "." + v.Minor + "." + v.Build + "\n" +
                Strings.Get("AboutText") + "\n\n" +
                ctx.SelfAddr + "\n" + Strings.Get("Fingerprint") + ":\n" + DcContext.FormatFingerprint(ctx.SelfFingerprint) + "\n\n" +
                Strings.Get("AboutBackground") + ": " + (BackgroundWork.LastResult ?? "-") + "\n" +
                Strings.Get("AboutWakeups") + ": " + BackgroundWork.Wakeups + (BackgroundWork.LastWakeup.Year > 2000 ? " (" + BackgroundWork.LastWakeup.ToString("HH:mm") + ")" : "") + "\n" +
                Strings.Get("AboutOutbox") + ": " + ctx.PendingJobCount;
            var dialog = new ContentDialog
            {
                Title = "SChat",
                Content = new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true } },
                PrimaryButtonText = "OK",
            };
            await dialog.ShowAsync();
        }
    }
}
