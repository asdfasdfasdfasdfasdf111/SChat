// SChat W10M — 动态的评论 / 回复（GET comments → POST comment）。
using System;
using System.Collections.Generic;
using SChat.Core;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed partial class CommentsPage : Page
    {
        int _postId;

        public CommentsPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is int) _postId = (int)e.Parameter;
            LoadAsync();
        }

        void OnBack(object sender, RoutedEventArgs e) { if (Frame.CanGoBack) Frame.GoBack(); }

        static Brush Res(string key) { return (Brush)Application.Current.Resources[key]; }

        async void LoadAsync()
        {
            _status.Text = "载入中…";
            List<ScPostComment> list = await ScApi.CommentsAsync(_postId);
            _list.Children.Clear();
            _status.Text = list.Count == 0 ? "还没有回复，来说一句。" : "";
            foreach (ScPostComment c in list)
            {
                var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };
                sp.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrEmpty(c.Username) ? "匿名" : c.Username,
                    FontSize = 15,
                    Foreground = Res("AccentBrush")
                });
                sp.Children.Add(new TextBlock
                {
                    Text = c.Text,
                    FontSize = 17,
                    Foreground = Res("TextBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
                if (c.CreatedAt.Length >= 16)
                    sp.Children.Add(new TextBlock
                    {
                        Text = c.CreatedAt.Substring(0, 16),
                        FontSize = 12,
                        Foreground = Res("DimBrush")
                    });
                _list.Children.Add(sp);
            }
        }

        void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) OnSend(sender, null);
        }

        async void OnSend(object sender, RoutedEventArgs e)
        {
            string text = (_input.Text ?? "").Trim();
            if (text.Length == 0) return;
            _input.Text = "";
            _status.Text = "发送中…";
            bool ok = await ScApi.CommentAsync(_postId, text);
            if (!ok) { _status.Text = "发送失败"; if (_input.Text == "") _input.Text = text; return; }
            LoadAsync();
        }
    }
}
