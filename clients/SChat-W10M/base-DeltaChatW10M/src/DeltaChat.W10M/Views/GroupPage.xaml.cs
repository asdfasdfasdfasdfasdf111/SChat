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

// A group's members and name: dc_get_chat_contacts, dc_add_contact_to_chat,
// dc_remove_contact_from_chat, dc_set_chat_name, and the group invite QR.
using System;
using System.Collections.Generic;
using DeltaChat.Core;
using DeltaChat.Core.Model;
using DeltaChat.W10M.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Input;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace DeltaChat.W10M.Views
{
    public sealed partial class GroupPage : Page
    {
        uint _chatId;

        public GroupPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _chatId = e.Parameter is uint ? (uint)e.Parameter : 0;
            Session.Event += OnEvent;
            Reload();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Session.Event -= OnEvent;
        }

        void OnEvent(DcEvent ev)
        {
            if (ev.Id == DcEventId.ChatModified || ev.Id == DcEventId.ContactsChanged) Reload();
        }

        void Reload()
        {
            var ctx = App.Context;
            var chat = ctx.GetChat(_chatId);
            if (chat == null) { if (Frame.CanGoBack) Frame.GoBack(); return; }
            _title.Text = chat.Name;
            if (_name.FocusState == FocusState.Unfocused) _name.Text = chat.Name;
            _info.Text = (chat.IsProtected ? Strings.Get("GroupVerifiedInfo") : ctx.ChatIsEncrypted(_chatId) ? Strings.Get("Encrypted") : Strings.Get("GroupPartlyUnencrypted"))
                + (chat.SelfInGroup ? "" : " · " + Strings.Get("GroupLeft"));
            var list = new List<Contact>();
            foreach (uint id in chat.Members) { var c = ctx.GetContact(id); if (c != null) list.Add(c); }
            _members.ItemsSource = list;
            _add.IsEnabled = chat.SelfInGroup;
        }

        void OnSaveName(object sender, RoutedEventArgs e)
        {
            App.Context.SetChatName(_chatId, _name.Text);
            Reload();
        }

        async void OnAddMember(object sender, RoutedEventArgs e)
        {
            var ctx = App.Context;
            var chat = ctx.GetChat(_chatId);
            var candidates = new List<Contact>();
            foreach (uint id in ctx.GetContacts(null))
            {
                if (chat.Members.Contains(id)) continue;
                var c = ctx.GetContact(id);
                if (c == null) continue;
                if (chat.IsProtected && !c.IsVerified) continue;
                candidates.Add(c);
            }
            var list = new ListView { SelectionMode = ListViewSelectionMode.Multiple, MaxHeight = 300 };
            foreach (var c in candidates) list.Items.Add(c.DisplayName + " <" + c.Addr + ">");
            var addr = new TextBox { PlaceholderText = Strings.Get("NewChatQueryPlaceholder"), Margin = new Thickness(0, 8, 0, 0) };
            var dialog = new ContentDialog
            {
                Title = Strings.Get("GroupAddMember"),
                Content = new StackPanel { Children = { list, addr } },
                PrimaryButtonText = Strings.Get("Add"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            foreach (int i in SelectedIndices(list)) ctx.AddContactToChat(_chatId, candidates[i].Id);
            if (DeltaChat.Core.Mime.MailAddress.IsValid(addr.Text.Trim()))
            {
                uint id = ctx.CreateContact("", addr.Text.Trim());
                if (id != 0 && !ctx.AddContactToChat(_chatId, id)) _info.Text = Session.LastError;
            }
            Reload();
        }

        static IEnumerable<int> SelectedIndices(ListView list)
        {
            for (int i = 0; i < list.Items.Count; i++)
                if (list.SelectedItems.Contains(list.Items[i])) yield return i;
        }

        void OnInvite(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(QrPage), _chatId); }

        void OnOpenChat(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(ChatPage), _chatId); }

        async void OnLeave(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = Strings.Get("GroupLeave"),
                Content = Strings.Get("GroupLeaveConfirm"),
                PrimaryButtonText = Strings.Get("GroupLeave"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            App.Context.RemoveContactFromChat(_chatId, ContactId.Self);
            Reload();
        }

        void OnMemberHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == HoldingState.Started) ShowMemberMenu(sender as FrameworkElement);
        }

        void OnMemberRightTapped(object sender, RightTappedRoutedEventArgs e) { ShowMemberMenu(sender as FrameworkElement); }

        void ShowMemberMenu(FrameworkElement el)
        {
            var c = el == null ? null : el.DataContext as Contact;
            if (c == null || c.Id == ContactId.Self) return;
            var menu = new MenuFlyout();
            var remove = new MenuFlyoutItem { Text = Strings.Get("GroupRemoveMember") };
            remove.Click += (s, a) => { App.Context.RemoveContactFromChat(_chatId, c.Id); Reload(); };
            menu.Items.Add(remove);
            var chatWith = new MenuFlyoutItem { Text = Strings.Get("GroupChatWith") };
            chatWith.Click += (s, a) => { uint id = App.Context.CreateChatByContactId(c.Id); if (id != 0) Frame.Navigate(typeof(ChatPage), id); };
            menu.Items.Add(chatWith);
            menu.ShowAt(el);
        }
    }
}
