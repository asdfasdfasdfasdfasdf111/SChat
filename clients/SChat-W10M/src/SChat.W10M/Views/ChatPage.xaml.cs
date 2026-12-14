// SChat W10M — 聊天页（消息列表 + 输入栏 + 轮询）。
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed class MessageRow
    {
        public int MsgId;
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
        public ObservableCollection<MessageRow> Messages { get; } = new ObservableCollection<MessageRow>();

        private ChatPageArgs _args;
        private DispatcherTimer _timer;
        private long _since;
        private bool _busy;
        private readonly Dictionary<int, Msg> _seen = new Dictionary<int, Msg>();

        private static readonly Brush MineBubble = new SolidColorBrush(Color.FromArgb(255, 0x1B, 0xA1, 0xE2));
        private static readonly Brush TheirBubble = new SolidColorBrush(Color.FromArgb(255, 0x1F, 0x1F, 0x1F));
        private static readonly Brush WhiteText = new SolidColorBrush(Colors.White);
        private static readonly Brush MineTime = new SolidColorBrush(Color.FromArgb(204, 255, 255, 255));
        private static readonly Brush TheirTime = new SolidColorBrush(Color.FromArgb(255, 0x86, 0x86, 0x8B));

        public ChatPage()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _args = e.Parameter as ChatPageArgs;
            if (_args == null) _args = new ChatPageArgs();
            _title.Text = string.IsNullOrEmpty(_args.Title) ? ("会话 " + _args.ConvId) : _args.Title;
            _subtitle.Text = _args.Kind == "group" ? "群聊" : "单聊";
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            Diag.Log("ChatPage loaded conv=" + _args.ConvId);
            await LoadHistory();

            if (_timer == null)
            {
                _timer = new DispatcherTimer();
                _timer.Interval = TimeSpan.FromSeconds(4);
                _timer.Tick += OnTick;
            }
            _timer.Start();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_timer != null) _timer.Stop();
        }

        private async Task LoadHistory()
        {
            _status.Text = "载入中…";
            PollData p = await ScApi.Poll(0, _args.ConvId);
            if (p == null)
            {
                _status.Text = "载入失败";
                return;
            }
            _status.Text = "";
            foreach (Msg m in p.Messages)
            {
                if (m.conv_id != _args.ConvId) continue;
                AddMsg(m);
            }
            ApplyRecalls(p.Recalled);
            MarkRead();
        }

        private void MarkRead()
        {
            try { ScApi.Read(_args.ConvId); } catch { }
        }

        private void AddMsg(Msg m)
        {
            if (m.msg_id > 0 && _seen.ContainsKey(m.msg_id)) return;
            if (m.msg_id > _since) _since = m.msg_id;
            if (m.msg_id > 0) _seen[m.msg_id] = m;

            bool mine = m.Mine();
            var row = new MessageRow
            {
                MsgId = m.msg_id,
                Body = m.DisplayText(),
                TimeText = m.created_at.Length >= 16 ? m.created_at.Substring(11, 5) : m.created_at,
                SenderName = mine ? "" : (m.from_name != "" ? m.from_name : ("用户 " + m.from_id)),
                ShowSender = !mine && _args.Kind == "group",
                Align = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                BubbleBrush = mine ? MineBubble : TheirBubble,
                TextBrush = WhiteText,
                TimeBrush = mine ? MineTime : TheirTime
            };
            if (m.quote_id > 0 && !string.IsNullOrEmpty(m.quote_text))
            {
                row.Quote = "↩ " + (string.IsNullOrEmpty(m.quote_who) ? "" : m.quote_who + "：") + m.quote_text;
            }
            Messages.Add(row);
            try { _messages.ScrollIntoView(row); } catch { }
        }

        private void ApplyRecalls(List<int> ids)
        {
            if (ids == null || ids.Count == 0) return;
            for (int i = Messages.Count - 1; i >= 0; i--)
            {
                if (ids.Contains(Messages[i].MsgId)) Messages.RemoveAt(i);
            }
        }

        private async void OnTick(object sender, object e)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                await PollOnce();
            }
            catch (Exception ex) { Diag.Crash("ChatPage.OnTick", ex); }
            finally { _busy = false; }
        }

        private async Task PollOnce()
        {
            PollData p = await ScApi.Poll(_since, _args.ConvId);
            if (p == null) return;
            bool any = false;
            foreach (Msg m in p.Messages)
            {
                if (m.conv_id != _args.ConvId) continue;
                if (!_seen.ContainsKey(m.msg_id)) { AddMsg(m); any = true; }
            }
            ApplyRecalls(p.Recalled);
            if (any) MarkRead();
        }

        private void OnBack(object sender, RoutedEventArgs e)
        {
            Nav.Back();
        }

        private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) OnSend(sender, null);
        }

        private async void OnSend(object sender, RoutedEventArgs e)
        {
            string text = (_input.Text ?? "").Trim();
            if (text.Length == 0) return;
            _input.Text = "";
            _sendBtn.IsEnabled = false;
            try
            {
                SendResult r = await ScApi.Send(_args.ConvId, text);
                if (!r.Ok)
                {
                    _status.Text = "发送失败：" + (r.Error == "" ? "未知错误" : r.Error);
                    if (_input.Text == "") _input.Text = text;
                    return;
                }
                _status.Text = "";
                await PollOnce();
            }
            catch (Exception ex)
            {
                Diag.Crash("ChatPage.OnSend", ex);
                _status.Text = "发送失败";
            }
            finally { _sendBtn.IsEnabled = true; }
        }
    }
}
