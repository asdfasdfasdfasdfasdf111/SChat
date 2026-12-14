// SChat W10M — 好友申请：收到的申请逐条 接受 / 拒绝（POST accept / decline）。
using System;
using System.Collections.Generic;
using SChat.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed partial class RequestsPage : Page
    {
        public RequestsPage() { InitializeComponent(); }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            LoadAsync();
        }

        void OnBack(object sender, RoutedEventArgs e) { if (Frame.CanGoBack) Frame.GoBack(); }

        static Brush Res(string key) { return (Brush)Application.Current.Resources[key]; }

        async void LoadAsync()
        {
            _status.Text = "载入中…";
            List<ScFriendReq> list = await ScApi.RequestsAsync();
            _list.Children.Clear();
            _status.Text = list.Count == 0 ? "暂无好友申请。" : "";
            foreach (ScFriendReq r in list) _list.Children.Add(Row(r));
        }

        FrameworkElement Row(ScFriendReq r)
        {
            var g = new Grid { Margin = new Thickness(0, 12, 0, 12) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(r.Username) ? ("用户 #" + r.FromId) : r.Username,
                FontSize = 20,
                Foreground = Res("TextBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (!string.IsNullOrEmpty(r.Note))
                sp.Children.Add(new TextBlock
                {
                    Text = r.Note,
                    FontSize = 14,
                    Foreground = Res("DimBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
            Grid.SetColumn(sp, 0);
            g.Children.Add(sp);

            var accept = new Button
            {
                Content = "接受", Height = 44, FontSize = 17,
                Background = Res("AccentBrush"), Foreground = new SolidColorBrush(Windows.UI.Colors.White),
                BorderThickness = new Thickness(0), Padding = new Thickness(16, 0, 16, 0),
                MinWidth = 0
            };
            accept.Click += async delegate
            {
                accept.IsEnabled = false;
                await ScApi.AnswerRequestAsync(r.Id, true);
                LoadAsync();
            };
            Grid.SetColumn(accept, 1);
            g.Children.Add(accept);

            var decline = new Button
            {
                Content = "拒绝", Height = 44, FontSize = 17,
                Foreground = Res("TextBrush"), BorderThickness = new Thickness(0),
                Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(8, 0, 0, 0), MinWidth = 0
            };
            decline.Click += async delegate
            {
                decline.IsEnabled = false;
                await ScApi.AnswerRequestAsync(r.Id, false);
                LoadAsync();
            };
            Grid.SetColumn(decline, 2);
            g.Children.Add(decline);

            return g;
        }
    }
}
