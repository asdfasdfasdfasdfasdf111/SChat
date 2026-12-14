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
        public string Relation = "";   // friend / requested / incoming / ""

        public bool ShowAdd { get { return string.IsNullOrEmpty(Relation) || Relation == "none"; } }
        public bool ShowLabel { get { return !ShowAdd; } }
        public string RelationText
        {
            get
            {
                if (Relation == "friend") return "好友";
                if (Relation == "requested") return "已申请";
                if (Relation == "incoming") return "待你处理";
                return "";
            }
        }
    }

    public sealed partial class NewChatPage : Page
    {
        public ObservableCollection<PersonVm> Results { get; } = new ObservableCollection<PersonVm>();

        public NewChatPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter as string == "add") _title.Text = "加好友";
        }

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
                    Subtitle = "#" + u.Id,
                    Initial = Avatars.InitialOf(u.Username),
                    AvatarBrush = Avatars.BrushFor(u.Username),
                    Relation = u.Relation ?? ""
                });
            }
            _status.Text = Results.Count == 0 ? "找不到这个用户" : "";
        }

        async void OnAddFriend(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null) return;
            uint id = 0;
            if (btn.Tag is uint) id = (uint)btn.Tag;
            else uint.TryParse(Convert.ToString(btn.Tag), out id);
            if (id == 0) return;
            btn.IsEnabled = false;
            _status.Text = "发送申请中…";
            bool ok = await ScApi.RequestFriendAsync((int)id);
            _status.Text = ok ? "好友申请已发出" : "发送失败";
            OnSearch(sender, null);
        }

        async void OnPick(object sender, ItemClickEventArgs e)
        {
            var row = e.ClickedItem as PersonVm;
            if (row == null) return;
            if (row.ShowAdd)
            {
                // 还不是好友：点一下就是发好友申请（不能直接开聊）
                _status.Text = "发送申请中…";
                bool ok = await ScApi.RequestFriendAsync((int)row.Id);
                _status.Text = ok ? "好友申请已发出" : "发送失败";
                OnSearch(sender, null);
                return;
            }
            if (row.Relation == "requested")
            {
                _status.Text = "已申请，等对方同意";
                return;
            }
            _status.Text = "正在打开会话…";
            uint chatId = App.Context.CreateChatByContactId(row.Id);
            if (chatId != 0) Frame.Navigate(typeof(ChatPage), chatId);
            else _status.Text = "打不开这个会话";
        }
    }
}
