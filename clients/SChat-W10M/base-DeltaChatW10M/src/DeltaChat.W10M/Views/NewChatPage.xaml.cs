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

// Starting a chat: the contact list (dc_get_contacts), an address typed in (the plugin's
// search-by-e-mail path: dc_create_contact then dc_create_chat_by_contact_id), a new group,
// or the QR route. Also the target picker when forwarding a message.
using System;
using System.Collections.Generic;
using DeltaChat.Core;
using DeltaChat.Core.Mime;
using DeltaChat.Core.Model;
using DeltaChat.W10M.Platform;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Input;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;

namespace DeltaChat.W10M.Views
{
    public sealed partial class NewChatPage : Page
    {
        uint _forwardMsgId;

        public NewChatPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            string p = e.Parameter as string;
            if (p != null && p.StartsWith("forward:")) uint.TryParse(p.Substring(8), out _forwardMsgId);
            if (_forwardMsgId != 0)
            {
                _title.Text = Strings.Get("ForwardTitle");
                _actions.Visibility = Visibility.Collapsed;
                _hint.Text = Strings.Get("ForwardHint");
                ShowChats();
            }
            else ShowContacts("");
        }

        void ShowContacts(string query)
        {
            var ctx = App.Context;
            var list = new List<Contact>();
            foreach (uint id in ctx.GetContacts(query)) { var c = ctx.GetContact(id); if (c != null) list.Add(c); }
            _contacts.ItemsSource = list;
        }

        // When forwarding, the list holds chats rather than contacts.
        sealed class ChatTarget
        {
            public uint ChatId;
            public string DisplayName { get; set; }
            public string Addr { get; set; }
            public bool IsVerified { get; set; }
        }

        void ShowChats()
        {
            var ctx = App.Context;
            var list = new List<ChatTarget>();
            foreach (var item in ctx.GetChatlist(false, null))
            {
                if (!item.Chat.CanSend || item.Chat.IsContactRequest) continue;
                list.Add(new ChatTarget { ChatId = item.ChatId, DisplayName = ctx.GetChatName(item.ChatId), Addr = item.Chat.IsGroup ? Strings.Get("Group") : "", IsVerified = item.Chat.IsProtected });
            }
            _contacts.ItemsSource = list;
        }

        void OnQueryChanged(object sender, TextChangedEventArgs e)
        {
            string q = _query.Text.Trim();
            if (_forwardMsgId == 0) ShowContacts(q);
            _createByAddr.Visibility = _forwardMsgId == 0 && MailAddress.IsValid(q) && App.Context.LookupContactIdByAddr(q) == 0
                ? Visibility.Visible : Visibility.Collapsed;
            _createByAddr.Content = Strings.Format("NewChatWith", q);
        }

        void OnCreateByAddress(object sender, RoutedEventArgs e)
        {
            var ctx = App.Context;
            uint id = ctx.CreateContact("", _query.Text.Trim());
            if (id == 0) return;
            OpenContact(id);
        }

        void OpenContact(uint contactId)
        {
            uint chat = App.Context.CreateChatByContactId(contactId);
            if (chat == 0) return;
            Frame.Navigate(typeof(ChatPage), chat);
            // Coming back should land on the list, not here.
            if (Frame.BackStack.Count >= 2) Frame.BackStack.RemoveAt(Frame.BackStack.Count - 1);
        }

        void OnContactClick(object sender, ItemClickEventArgs e)
        {
            var c = e.ClickedItem as Contact;
            if (c != null) { OpenContact(c.Id); return; }
            var t = e.ClickedItem as ChatTarget;
            if (t != null && _forwardMsgId != 0)
            {
                App.Context.ForwardMsgs(new[] { _forwardMsgId }, t.ChatId);
                Frame.Navigate(typeof(ChatPage), t.ChatId);
                if (Frame.BackStack.Count >= 2) Frame.BackStack.RemoveAt(Frame.BackStack.Count - 1);
            }
        }

        void OnContactHolding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.HoldingState == HoldingState.Started) ShowContactMenu(sender as FrameworkElement);
        }

        void OnContactRightTapped(object sender, RightTappedRoutedEventArgs e) { ShowContactMenu(sender as FrameworkElement); }

        void ShowContactMenu(FrameworkElement el)
        {
            var c = el == null ? null : el.DataContext as Contact;
            if (c == null) return;
            var menu = new MenuFlyout();
            var block = new MenuFlyoutItem { Text = Strings.Get("MenuBlock") };
            block.Click += (s, a) => { App.Context.BlockContact(c.Id, true); ShowContacts(_query.Text.Trim()); };
            menu.Items.Add(block);
            var del = new MenuFlyoutItem { Text = Strings.Get("MenuDeleteContact") };
            del.Click += (s, a) => { App.Context.DeleteContact(c.Id); ShowContacts(_query.Text.Trim()); };
            menu.Items.Add(del);
            menu.ShowAt(el);
        }

        async void OnNewGroup(object sender, RoutedEventArgs e)
        {
            var name = new TextBox { PlaceholderText = Strings.Get("GroupNamePlaceholder") };
            var verified = new CheckBox { Content = Strings.Get("GroupVerified"), Margin = new Thickness(0, 8, 0, 0) };
            var dialog = new ContentDialog
            {
                Title = Strings.Get("NewChatGroup"),
                Content = new StackPanel { Children = { name, verified } },
                PrimaryButtonText = Strings.Get("Create"),
                SecondaryButtonText = Strings.Get("Cancel"),
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || name.Text.Trim().Length == 0) return;
            uint chat = App.Context.CreateGroupChat(verified.IsChecked == true, name.Text.Trim());
            Frame.Navigate(typeof(GroupPage), chat);
            if (Frame.BackStack.Count >= 2) Frame.BackStack.RemoveAt(Frame.BackStack.Count - 1);
        }

        void OnScan(object sender, RoutedEventArgs e) { Frame.Navigate(typeof(QrPage)); }
    }
}
