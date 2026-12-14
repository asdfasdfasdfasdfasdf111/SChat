// SChat W10M — 聊天页。
//  · 增量渲染：前缀没变就只往后追加（不整页重建，不闪不跳）
//  · 乐观发送：点发送立刻上屏一条 pending，服务器回执后换成真消息
//  · 时间分隔：相邻消息隔得久就插一条居中的时间
//  · 附件：🖇 选文件 → 上传 → send；图片按 Uniform 等比显示
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using SChat.Core;
using SChat.Core.Model;
using SChat.W10M.Platform;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace SChat.W10M.Views
{
    public sealed class BubbleRow
    {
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
        public bool HasBubble = true;
        public bool IsSeparator;
        public bool HasBody = true;
        public ImageSource Picture;
        public bool HasPicture { get { return Picture != null; } }
        public string PictureUrl = "";
        public string FileUrl = "";
    }

    public sealed partial class ChatPage : Page
    {
        public ObservableCollection<BubbleRow> Rows { get; } = new ObservableCollection<BubbleRow>();

        uint _chatId;
        Chat _chat;
        DispatcherTimer _refresh;
        readonly List<uint> _shown = new List<uint>();   // 已渲染的服务器消息 id（按顺序）
        string _lastErr = "";
        DateTime _lastTime = DateTime.MinValue;

        static readonly Brush MineBubble = new SolidColorBrush(Color.FromArgb(255, 0x1B, 0xA1, 0xE2));
        static readonly Brush TheirBubble = new SolidColorBrush(Color.FromArgb(255, 0x1F, 0x1F, 0x1F));
        static readonly Brush WhiteText = new SolidColorBrush(Colors.White);
        static readonly Brush MineTime = new SolidColorBrush(Color.FromArgb(204, 255, 255, 255));
        static readonly Brush TheirTime = new SolidColorBrush(Color.FromArgb(255, 0x86, 0x86, 0x8B));

        public ChatPage() { InitializeComponent(); }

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
            Sync();
            _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            _refresh.Tick += (s, a) => Sync();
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
                    Sync();
                    break;
                case DcEventId.ChatDeleted:
                    if (Frame.CanGoBack) Frame.GoBack();
                    break;
                case DcEventId.Error:
                case DcEventId.Warning:
                    _lastErr = ev.Text ?? "";
                    _status.Text = _lastErr;
                    break;
            }
        }

        // ── 增量渲染 ────────────────────────────────────────
        void Sync()
        {
            var ctx = App.Context;
            List<Msg> all = ctx.GetChatMsgObjects(_chatId);
            var msgs = new List<Msg>();
            foreach (Msg m in all) if (!m.IsInfo) msgs.Add(m);

            bool appendOnly = msgs.Count >= _shown.Count;
            if (appendOnly)
                for (int i = 0; i < _shown.Count; i++)
                    if (msgs[i].Id != _shown[i]) { appendOnly = false; break; }

            var seen = new List<uint>();
            if (appendOnly)
            {
                for (int i = _shown.Count; i < msgs.Count; i++)
                {
                    AppendRow(msgs[i]);
                    if (msgs[i].IsUnread) seen.Add(msgs[i].Id);
                }
            }
            else
            {
                // 慢路径（撤回 / 删除 / 顺序变了）：不再 Clear 整页重画，
                // 按行打补丁 —— 只动中间真正变了的那几行。
                var desired = BuildRows(msgs);
                PatchRows(desired);
                _shown.Clear();
                foreach (Msg m in msgs)
                {
                    _shown.Add(m.Id);
                    if (m.IsUnread) seen.Add(m.Id);
                }
                _lastTime = msgs.Count > 0 ? msgs[msgs.Count - 1].Timestamp : DateTime.MinValue;
            }
            if (seen.Count > 0) { try { ctx.MarkseenMsgs(seen); } catch (Exception) { } }
            if (Rows.Count > 0) ScrollToEnd();
        }

        static BubbleRow SepRow(DateTime t)
        {
            return new BubbleRow
            {
                HasBubble = false, IsSeparator = true,
                Body = SepText(t), Align = HorizontalAlignment.Center
            };
        }

        BubbleRow RowFor(Msg m)
        {
            bool mine = m.IsOutgoing;
            DateTime t = m.Timestamp;

            string body;
            bool hasBody = true;
            ImageSource pic = null;
            string picUrl = "";
            string fileUrl = "";
            if (m.ViewType == ViewType.Image && !string.IsNullOrEmpty(m.File))
            {
                picUrl = ScApi.BlobUrl(m.File);
                try { pic = new BitmapImage(new Uri(picUrl)); } catch (Exception) { }
                body = m.Text ?? "";
                hasBody = body != "";
            }
            else if (m.ViewType == ViewType.File && !string.IsNullOrEmpty(m.File))
            {
                fileUrl = ScApi.BlobUrl(m.File);
                body = "📎 " + (string.IsNullOrEmpty(m.FileName) ? "文件" : m.FileName);
            }
            else if (m.ViewType == ViewType.Voice || m.ViewType == ViewType.Audio)
            {
                body = "🎤 语音";
            }
            else
            {
                body = m.Text ?? "";
            }

            var row = new BubbleRow
            {
                Body = body,
                HasBody = hasBody,
                Picture = pic,
                PictureUrl = picUrl,
                FileUrl = fileUrl,
                TimeText = t == DateTime.MinValue ? "" : t.ToString("HH:mm"),
                Align = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                BubbleBrush = mine ? MineBubble : TheirBubble,
                TextBrush = WhiteText,
                TimeBrush = mine ? MineTime : TheirTime
            };
            if (!string.IsNullOrEmpty(m.QuoteText)) row.Quote = "↩ " + m.QuoteText;
            if (!mine && _chat != null && _chat.IsGroup)
            {
                var c = App.Context.GetContact(m.FromId);
                row.SenderName = c != null ? c.DisplayName : "";
                row.ShowSender = row.SenderName != "";
            }
            return row;
        }

        void AppendRow(Msg m)
        {
            DateTime t = m.Timestamp;
            if (_lastTime == DateTime.MinValue || t == DateTime.MinValue ||
                Math.Abs((t - _lastTime).TotalMinutes) >= 5)
                Rows.Add(SepRow(t));
            if (t != DateTime.MinValue) _lastTime = t;
            Rows.Add(RowFor(m));
            _shown.Add(m.Id);
        }

        // 从零算一遍「应该长什么样」（含居中的时间分隔）
        List<BubbleRow> BuildRows(List<Msg> msgs)
        {
            var outp = new List<BubbleRow>();
            DateTime last = DateTime.MinValue;
            foreach (Msg m in msgs)
            {
                DateTime t = m.Timestamp;
                if (last == DateTime.MinValue || t == DateTime.MinValue ||
                    Math.Abs((t - last).TotalMinutes) >= 5)
                    outp.Add(SepRow(t));
                if (t != DateTime.MinValue) last = t;
                outp.Add(RowFor(m));
            }
            return outp;
        }

        static bool SameRow(BubbleRow a, BubbleRow b)
        {
            if (a == null || b == null) return a == b;
            return a.IsSeparator == b.IsSeparator && a.Body == b.Body && a.TimeText == b.TimeText &&
                   a.Align == b.Align && a.ShowSender == b.ShowSender && a.SenderName == b.SenderName &&
                   a.PictureUrl == b.PictureUrl && a.Quote == b.Quote && a.HasBody == b.HasBody &&
                   ReferenceEquals(a.BubbleBrush, b.BubbleBrush);
        }

        // 公共前后缀 + 只替换中间：没有全量 Clear，所以不会整页闪一下
        void PatchRows(List<BubbleRow> desired)
        {
            int n = Math.Min(Rows.Count, desired.Count);
            int head = 0;
            while (head < n && SameRow(Rows[head], desired[head])) head++;
            if (head == Rows.Count && Rows.Count == desired.Count) return;

            int rEnd = Rows.Count - 1, dEnd = desired.Count - 1;
            while (rEnd >= head && dEnd >= head && SameRow(Rows[rEnd], desired[dEnd])) { rEnd--; dEnd--; }

            for (int i = rEnd; i >= head; i--) Rows.RemoveAt(i);
            for (int i = head; i <= dEnd; i++) Rows.Insert(i, desired[i]);
        }

        static string SepText(DateTime t)
        {
            if (t == DateTime.MinValue) return "";
            DateTime now = DateTime.Now;
            if (t.Date == now.Date) return t.ToString("HH:mm");
            if (t.Date == now.Date.AddDays(-1)) return "昨天 " + t.ToString("HH:mm");
            if (t.Year == now.Year) return t.ToString("MM-dd HH:mm");
            return t.ToString("yyyy-MM-dd HH:mm");
        }

        void ScrollToEnd()
        {
            BubbleRow last = null;
            for (int i = Rows.Count - 1; i >= 0; i--) if (Rows[i].HasBubble) { last = Rows[i]; break; }
            if (last == null) last = Rows[Rows.Count - 1];
            BubbleRow target = last;
            var ignore = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, delegate
            {
                try { _messages.ScrollIntoView(target, ScrollIntoViewAlignment.Default); } catch (Exception) { }
            });
        }

        // ── 点图片看大图（捏合缩放），点文件用浏览器打开 ──────
        void OnMessageClick(object sender, ItemClickEventArgs e)
        {
            var row = e.ClickedItem as BubbleRow;
            if (row == null) return;
            if (row.HasPicture) OpenViewer(row.PictureUrl);
            else if (!string.IsNullOrEmpty(row.FileUrl)) OpenFile(row.FileUrl);
        }

        async void OpenFile(string url)
        {
            try { await Windows.System.Launcher.LaunchUriAsync(new Uri(url)); }
            catch (Exception) { _status.Text = "打不开这个文件"; }
        }

        void OpenViewer(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try
            {
                double sw = Window.Current.Bounds.Width, sh = Window.Current.Bounds.Height;
                if (sw <= 0) sw = 360;
                if (sh <= 0) sh = 640;

                var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0)) };

                var sv = new ScrollViewer
                {
                    ZoomMode = ZoomMode.Enabled,
                    MinZoomFactor = 0.5f,
                    MaxZoomFactor = 5f,
                    HorizontalScrollMode = ScrollMode.Auto,
                    VerticalScrollMode = ScrollMode.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Width = sw,
                    Height = sh
                };

                // Image 直接当 Content 会按像素原尺寸参与布局（比屏幕大 → 一开就停在左上角），
                // 包一层按视口定尺寸的 Grid，Image 在里面 Uniform 适配，缩放交给 ScrollViewer。
                var fit = new Grid { Width = sw, Height = sh };
                var img = new Image
                {
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                try
                {
                    var bi = new BitmapImage();
                    bi.DecodePixelWidth = 720;
                    bi.UriSource = new Uri(url, UriKind.Absolute);
                    img.Source = bi;
                }
                catch (Exception) { }
                fit.Children.Add(img);
                sv.Content = fit;
                shade.Children.Add(sv);

                var hint = new TextBlock
                {
                    Text = "双指缩放 · 点空白处关闭",
                    FontSize = 14,
                    Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 14, 0, 0),
                    IsHitTestVisible = false
                };
                shade.Children.Add(hint);

                var popup = new Popup { Child = shade };
                shade.Tapped += delegate { popup.IsOpen = false; };
                popup.IsOpen = true;
            }
            catch (Exception) { }
        }

        // ── 输入 / 发送 ─────────────────────────────────────
        void OnBack(object sender, RoutedEventArgs e) { if (Frame.CanGoBack) Frame.GoBack(); }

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

            // 乐观上屏：先放一条 pending，不等服务器
            var pend = new BubbleRow
            {
                Body = text,
                TimeText = DateTime.Now.ToString("HH:mm"),
                Align = HorizontalAlignment.Right,
                BubbleBrush = MineBubble,
                TextBrush = WhiteText,
                TimeBrush = MineTime
            };
            if (Rows.Count == 0 || _lastTime == DateTime.MinValue || Math.Abs((DateTime.Now - _lastTime).TotalMinutes) >= 5)
                Rows.Add(new BubbleRow { HasBubble = false, IsSeparator = true, Body = DateTime.Now.ToString("HH:mm"), Align = HorizontalAlignment.Center });
            Rows.Add(pend);
            ScrollToEnd();

            try
            {
                uint id = await Task.Run(() => App.Context.SendMsg(_chatId, new Msg { Text = text }));
                if (id == 0)
                {
                    Rows.Remove(pend);
                    _status.Text = "发送失败" + (string.IsNullOrEmpty(Session.LastError) ? "" : "：" + Session.LastError);
                    if (_input.Text == "") _input.Text = text;
                    return;
                }
            }
            catch (Exception ex)
            {
                Rows.Remove(pend);
                _status.Text = "发送失败：" + ex.Message;
                return;
            }
            finally { _sendBtn.IsEnabled = true; }

            Sync();                 // 服务器回执那条接进来
            Rows.Remove(pend);
            _status.Text = "";
        }

        // ── 附件 ───────────────────────────────────────────
        async void OnAttach(object sender, RoutedEventArgs e)
        {
            StorageFile f;
            try
            {
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add("*");
                f = await picker.PickSingleFileAsync();
            }
            catch (Exception) { return; }
            if (f == null) return;

            byte[] data;
            try
            {
                IBuffer buf = await FileIO.ReadBufferAsync(f);
                data = new byte[buf.Length];
                DataReader.FromBuffer(buf).ReadBytes(data);
            }
            catch (Exception ex) { _status.Text = "读取失败：" + ex.Message; return; }

            _status.Text = "上传中…";
            ScUploadResult up = await ScApi.UploadAttachmentAsync(data, f.Name);
            if (!up.Ok)
            {
                _status.Text = "上传失败" + (string.IsNullOrEmpty(up.Error) ? "" : "：" + up.Error);
                return;
            }
            bool image = IsImage(f.Name);
            _status.Text = "发送中…";
            string name = f.Name;
            _lastErr = "";
            uint id = await Task.Run(() => App.Context.SendMedia(_chatId, image ? "photo" : "file", up.Path, name, up.Size));
            _status.Text = id == 0 ? ("发送失败" + (_lastErr != "" ? "：" + _lastErr : "")) : "";
            if (id != 0) Sync();
        }

        static bool IsImage(string name)
        {
            string e = (name ?? "").ToLowerInvariant();
            return e.EndsWith(".png") || e.EndsWith(".jpg") || e.EndsWith(".jpeg") ||
                   e.EndsWith(".gif") || e.EndsWith(".bmp") || e.EndsWith(".webp");
        }
    }
}
