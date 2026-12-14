// SChat W10M — 聊天页（SChat 样式：气泡 + 输入栏）。
// 数据走 SChat.Core 的 DcContext（GetChatMsgObjects / SendMsg / MarkseenMsgs），
// 界面结构只有 3 行：标题栏、消息 ListView、输入栏 —— 没有旧端那几层容器判断。
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using SChat.Core;
using SChat.Core.Model;
using SChat.W10M.Platform;
using Windows.System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed class BubbleRow
    {
        public uint MsgId;
        public string Body = "";
        public string TimeText = "";
        public string Quote = "";
        public bool HasQuote { get { return !string.IsNullOrEmpty(Quote); } }
        public string SenderName = "";
        public bool ShowSender;
        public HorizontalAlignment Align;
        public Brush BubbleBrush;
        public Brush TextBrush;
        public Brush TimeBrush;
    }

    public sealed partial class ChatPage : Page
    {
        public ObservableCollection<BubbleRow> Rows { get; } = new ObservableCollection<BubbleRow>();

        uint _chatId;
        Chat _chat;
        DispatcherTimer _refresh;
        long _sig = -1;          // 上一次渲染的签名（最后一条 id + 条数）：没变就不重建，避免抖动

        static readonly Brush MineBubble = new SolidColorBrush(Color.FromArgb(255, 0x1B, 0xA1, 0xE2));
        static readonly Brush TheirBubble = new SolidColorBrush(Color.FromArgb(255, 0x1F, 0x1F, 0x1F));
        static readonly Brush WhiteText = new SolidColorBrush(Colors.White);
        static readonly Brush MineTime = new SolidColorBrush(Color.FromArgb(204, 255, 255, 255));
        static readonly Brush TheirTime = new SolidColorBrush(Color.FromArgb(255, 0x86, 0x86, 0x8B));

        public ChatPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _chatId = e.Parameter is uint ? (uint)e.Parameter : 0;
            App.ForegroundChatId = _chatId;
            _chat = App.Context.GetChat(_chatId);
            if (_chat == null) { if (Frame.CanGoBack) Frame.GoBack(); return; }
            _title.Text = _chat.Name;
            _subtitle.Text = _chat.IsGroup ? "群聊" : "单聊";
            Session.Event += OnEvent;
            Reload(true);
            _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _refresh.Tick += (s, a) => Reload(false);
            _refresh.Start();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            Session.Event -= OnEvent;
            if (_refresh != null) _refresh.Stop();
            App.ForegroundChatId = 0;
        }

        void OnEvent(DcEvent ev)
        {
            if (ev.ChatId != 0 && ev.ChatId != _chatId) return;
            switch (ev.Id)
            {
                case DcEventId.IncomingMsg:
                case DcEventId.MsgsChanged:
                case DcEventId.MsgDelivered:
                case DcEventId.MsgFailed:
                case DcEventId.MsgRead:
                case DcEventId.MsgDeleted:
                case DcEventId.ChatModified:
                case DcEventId.ContactsChanged:
                    Reload(false);
                    break;
                case DcEventId.ChatDeleted:
                    if (Frame.CanGoBack) Frame.GoBack();
                    break;
                case DcEventId.Error:
                case DcEventId.Warning:
                    _status.Text = ev.Text;
                    break;
            }
        }

        static string BodyOf(Msg m)
        {
            string t = m.Text ?? "";
            switch (m.ViewType)
            {
                case ViewType.Image: return t != "" ? t : "[图片]";
                case ViewType.Voice:
                case ViewType.Audio: return t != "" ? t : "🎤 语音";
                case ViewType.File: return t != "" ? t : ("📎 " + ((m.FileName ?? "") != "" ? m.FileName : "文件"));
                case ViewType.Video: return t != "" ? t : "[视频]";
                default: return t;
            }
        }

        void Reload(bool scrollToEnd)
        {
            var ctx = App.Context;
            List<Msg> list = ctx.GetChatMsgObjects(_chatId);

            long sig = list.Count * 1000003L + (list.Count > 0 ? list[list.Count - 1].Id : 0);
            if (sig == _sig) { if (scrollToEnd) ScrollToEnd(); return; }
            _sig = sig;

            Rows.Clear();
            var seen = new List<uint>();
            foreach (Msg m in list)
            {
                if (m.IsInfo) continue;
                bool mine = m.IsOutgoing;
                var row = new BubbleRow
                {
                    MsgId = m.Id,
                    Body = BodyOf(m),
                    TimeText = m.Timestamp == DateTime.MinValue ? "" : m.Timestamp.ToLocalTime().ToString("HH:mm"),
                    SenderName = "",
                    ShowSender = false,
                    Align = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    BubbleBrush = mine ? MineBubble : TheirBubble,
                    TextBrush = WhiteText,
                    TimeBrush = mine ? MineTime : TheirTime
                };
                if (!string.IsNullOrEmpty(m.QuoteText))
                    row.Quote = "↩ " + m.QuoteText;
                if (!mine && _chat != null && _chat.IsGroup)
                {
                    var c = ctx.GetContact(m.FromId);
                    row.SenderName = c != null ? c.DisplayName : "";
                    row.ShowSender = row.SenderName != "";
                }
                Rows.Add(row);
                if (m.IsUnread) seen.Add(m.Id);
            }
            _status.Text = Rows.Count == 0 ? "还没有消息" : "";

            if (seen.Count > 0)
            {
                try { ctx.MarkseenMsgs(seen); } catch (Exception) { }
            }
            // 打开 / 发送 / 新消息都贴最底下（原来只对 scrollToEnd 才滚，轮询一来又被顶回最上面）
            ScrollToEnd();
        }

        void ScrollToEnd()
        {
            if (Rows.Count == 0) return;
            BubbleRow last = Rows[Rows.Count - 1];
            var ignore = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, delegate
            {
                try { _messages.ScrollIntoView(last, ScrollIntoViewAlignment.Default); } catch (Exception) { }
                try { _messages.UpdateLayout(); _messages.ScrollIntoView(Rows[Rows.Count - 1]); } catch (Exception) { }
            });
        }

        void OnBack(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack) Frame.GoBack();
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
            _sendBtn.IsEnabled = false;
            try
            {
                uint id = await Task.Run(() => App.Context.SendMsg(_chatId, new Msg { Text = text }));
                if (id == 0)
                {
                    _status.Text = "发送失败" + (string.IsNullOrEmpty(Session.LastError) ? "" : "：" + Session.LastError);
                    if (_input.Text == "") _input.Text = text;
                    return;
                }
                _status.Text = "";
                Reload(true);
            }
            catch (Exception ex)
            {
                _status.Text = "发送失败：" + ex.Message;
            }
            finally
            {
                _sendBtn.IsEnabled = true;
            }
        }
    }
}
