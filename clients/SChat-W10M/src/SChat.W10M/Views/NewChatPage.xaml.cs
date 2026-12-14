// SChat W10M — 新消息：按用户名找人（ScApi.FindAsync），点一下 start 并进聊天页。
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using SChat.Core;
using SChat.Core.Model;
using SChat.W10M.Platform;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed class PersonVm
    {
        public uint Id;
        public string Name = "";
        public string Subtitle = "";
        public string Initial = "?";
        public Brush AvatarBrush;
    }

    public sealed partial class NewChatPage : Page
    {
        public ObservableCollection<PersonVm> Results { get; } = new ObservableCollection<PersonVm>();

        public NewChatPage() { InitializeComponent(); }

        void OnBack(object sender, RoutedEventArgs e) { if (Frame.CanGoBack) Frame.GoBack(); }

        void OnQueryKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) OnSearch(sender, null);
        }

        async void OnSearch(object sender, RoutedEventArgs e)
        {
            string q = (_query.Text ?? "").Trim();
            if (q.Length == 0) return;
            _status.Text = "搜索中…";
            List<ScUser> users = await ScApi.FindAsync(q);
            Results.Clear();
            foreach (ScUser u in users)
            {
                Results.Add(new PersonVm
                {
                    Id = (uint)u.Id,
                    Name = u.Username,
                    Subtitle = "",
                    Initial = Avatars.InitialOf(u.Username),
                    AvatarBrush = Avatars.BrushFor(u.Username)
                });
            }
            _status.Text = Results.Count == 0 ? "找不到这个用户" : "";
        }

        void OnPick(object sender, ItemClickEventArgs e)
        {
            var row = e.ClickedItem as PersonVm;
            if (row == null) return;
            _status.Text = "正在打开会话…";
            uint chatId = App.Context.CreateChatByContactId(row.Id);
            if (chatId != 0) Frame.Navigate(typeof(ChatPage), chatId);
            else _status.Text = "打不开这个会话";
        }
    }
}
