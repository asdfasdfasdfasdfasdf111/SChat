using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Text.Json.Nodes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI;

namespace SChat;

public sealed partial class ChatPage : Page
{
    static readonly Color Accent = Color.FromArgb(255, 27, 161, 226);
    static readonly Color Panel = Color.FromArgb(255, 31, 31, 31);
    static readonly Color Subtle = Color.FromArgb(255, 154, 154, 154);
    static readonly Color Dim = Color.FromArgb(255, 107, 107, 107);

    int _conv;
    /// <summary>给外部（轮询判断"这条是不是当前正开着的会话"）用。</summary>
    public int ConvId => _conv;

    string _title = "";
    bool _group;
    string _bg = "";
    Windows.Media.Capture.MediaCapture? _mic;
    Windows.Storage.StorageFile? _voiceFile;
    readonly List<Msg> _msgs = new();
    bool _loaded;
    string? _loadError;
    /// <summary>正在引用的那条消息（0 = 没在引用）。</summary>
    Msg? _quote;
    /// <summary>语音播放器：整个页面共用一个，避免每条消息都 new 一个 MediaPlayer。</summary>
    Windows.Media.Playback.MediaPlayer? _player;
    bool _noMoreHistory;

    public ChatPage() { InitializeComponent(); }

    protected override async void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is ChatArgs a)
        {
            _conv = a.ConvId; _title = a.Title; _group = a.IsGroup; _bg = a.Bg;
            ApplyBackground();
            TitleText.Text = _title;
            SubTitle.Text = _group ? "群聊" : "消息";
            MentionBtn.Visibility = _group ? Visibility.Visible : Visibility.Collapsed;
            // 单聊也要能进「信息」：备注名/拉黑/举报/删好友都在 GroupInfoPage 里
            InfoBtn.Visibility = Visibility.Visible;
            InfoBtn.Content = "信息";
        }
        await Reload();
    }

    /// <summary>会话背景：#RRGGBB 纯色，或图片路径；空就用黑色。</summary>
    void ApplyBackground()
    {
        if (_bg.StartsWith("#"))
        {
            try
            {
                var hex = _bg.TrimStart('#');
                var r = Convert.ToByte(hex.Substring(0, 2), 16);
                var g = Convert.ToByte(hex.Substring(2, 2), 16);
                var b = Convert.ToByte(hex.Substring(4, 2), 16);
                Background = new SolidColorBrush(Color.FromArgb(255, r, g, b));
            }
            catch { }
        }
        else if (_bg.Length > 0)
        {
            Background = new ImageBrush { ImageSource = new BitmapImage(new Uri(Api.Absolute(_bg))), Stretch = Stretch.UniformToFill };
        }
    }

    private async void Title_Holding(object sender, Microsoft.UI.Xaml.Input.HoldingRoutedEventArgs e)
    {
        // 长按标题 = 换聊天背景（和 Android 版一致的操作）
        var colors = new[] { "", "#1A1A1A", "#101C2B", "#10241C", "#1E1428", "#0E1A26" };
        var names = new[] { "默认", "深灰", "深蓝", "墨绿", "暗紫", "夜空蓝" };
        var panel = new StackPanel { Spacing = 8 };
        var dlg = new ContentDialog
        {
            Title = "聊天背景", CloseButtonText = "取消", Content = panel, XamlRoot = XamlRoot
        };
        for (int i = 0; i < names.Length; i++)
        {
            var idx = i;
            var preview = new Border
            {
                Height = 44,
                Background = new SolidColorBrush(colors[idx].Length == 0 ? Colors.Black : ParseHex(colors[idx])),
                Child = new TextBlock { Text = names[idx], Foreground = new SolidColorBrush(Colors.White), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }
            };
            preview.Tapped += async (_, _) =>
            {
                dlg.Hide();
                await Api.SetBg(_conv, colors[idx]);
                _bg = colors[idx];
                ApplyBackground();
            };
            panel.Children.Add(preview);
        }
        await dlg.ShowAsync();
    }

    static Color ParseHex(string hex)
    {
        var h = hex.TrimStart('#');
        return Color.FromArgb(255,
            Convert.ToByte(h.Substring(0, 2), 16),
            Convert.ToByte(h.Substring(2, 2), 16),
            Convert.ToByte(h.Substring(4, 2), 16));
    }

    /// <summary>拉一次服务端（首屏和轮询都走这里），并按「已读到哪条」更新本地已读位置。</summary>
    public async Task Reload()
    {
        // 先把本地库里的历史铺上去：断网也能翻，不用干等网络
        if (_msgs.Count == 0)
        {
            var local = MessageStore.LoadMessages(_conv);
            if (local.Count > 0)
            {
                _msgs.AddRange(local);
                _msgs.Sort((a, b) => a.Id.CompareTo(b.Id));
                Render();
            }
        }

        // 首屏从 0 拉（要历史），之后只拉增量
        var since = _loaded ? Storage.SyncCursor : 0L;
        _loaded = true;
        var fresh = await Api.Sync(since);
        if (fresh is null)
        {
            // 没拉到 ≠ 没有消息。以前两者都是「还没有消息」，后端一 500 全都看不见。
            _loadError = Api.LastSyncError ?? "消息拉取失败";
            Render();
            return;
        }
        Apply(fresh);
    }

    /// <summary>
    /// 把已经拉到手的消息并进来。
    ///
    /// MainPage 的轮询本来就会拉一次 sync，以前它拉完又调 Render 走 Reload()，
    /// 等于每轮发两次一模一样的请求 —— 在这台主机上白白多等一秒多。
    /// 现在轮询把结果直接灌进来。
    /// </summary>
    public void Absorb(List<Msg> fresh) => Apply(fresh);

    /// <summary>被撤回的消息 id。sync 会过滤掉 deleted 的行，所以只能靠 action=recalls 这份清单。</summary>
    readonly HashSet<long> _recalled = new();

    async Task SyncRecalls()
    {
        try
        {
            var ids = await Api.Recalls(_conv);
            if (ids.Count == _recalled.Count && ids.All(_recalled.Contains)) return;   // 没变化就别重画
            _recalled.Clear();
            foreach (var id in ids) { _recalled.Add(id); MessageStore.MarkRecalled(id); }
            Render();
        }
        catch { /* 撤回清单拉不到不该影响聊天 */ }
    }

    void Apply(List<Msg> fresh)
    {
        _loadError = null;
        foreach (var m in fresh)
            if (_msgs.All(x => x.Id != m.Id)) _msgs.Add(m);
        if (fresh.Count > 0) Storage.SyncCursor = Math.Max(Storage.SyncCursor, fresh.Max(m => m.Id));

        _msgs.Sort((a, b) => a.Id.CompareTo(b.Id));
        MessageStore.SaveMessages(fresh);      // 落盘，下次启动/断网都能看到
        Render();

        // 只要人在这个会话里，看到的最新一条就是「已读」——落盘，重启不会又被当成未读
        var newest = _msgs.Where(m => m.ConvId == _conv).Select(m => m.Id).DefaultIfEmpty(0).Max();
        if (newest > Storage.LastRead(_conv)) Storage.SetLastRead(_conv, newest);

        // 撤回是「已经发出去的消息变没了」，只能靠清单补，sync 不会带过来
        _ = SyncRecalls();
    }

    void Render()
    {
        MsgBox.Children.Clear();
        var mine = _msgs.Where(m => m.ConvId == _conv).ToList();
        if (mine.Count == 0)
        {
            if (_loadError is null)
            {
                MsgBox.Children.Add(new TextBlock
                {
                    Text = "还没有消息", Foreground = new SolidColorBrush(Dim), FontSize = 15, Margin = new Thickness(0, 20, 0, 0)
                });
            }
            else
            {
                MsgBox.Children.Add(new TextBlock
                {
                    Text = "载入失败", Foreground = new SolidColorBrush(Subtle), FontSize = 19,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0)
                });
                MsgBox.Children.Add(new TextBlock
                {
                    Text = _loadError, Foreground = new SolidColorBrush(Dim), FontSize = 12,
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 320,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0)
                });
                var retry = new Button
                {
                    Content = "重试", Margin = new Thickness(0, 12, 0, 0),
                    Background = new SolidColorBrush(Accent), Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                    BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center
                };
                retry.Click += async (_, _) => { _loaded = false; await Reload(); };
                MsgBox.Children.Add(retry);
            }
            return;
        }
        string day = "";
        foreach (var m in mine)
        {
            if (m.Day.Length > 0 && m.Day != day)
            {
                day = m.Day;
                MsgBox.Children.Add(new TextBlock
                {
                    Text = day, FontSize = 11, Foreground = new SolidColorBrush(Dim),
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 4)
                });
            }
            MsgBox.Children.Add(Bubble(m));
        }
        Scroll.ChangeView(null, Scroll.ScrollableHeight, null);
    }

    UIElement Bubble(Msg m)
    {
        if (_recalled.Contains(m.Id))
        {
            return new TextBlock
            {
                Text = (m.Mine ? "你" : m.Username) + " 撤回了一条消息",
                FontSize = 12, Foreground = new SolidColorBrush(Dim),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 2)
            };
        }

        var stack = new StackPanel { Spacing = 3 };
        if (_group && !m.Mine && m.Kind != "system")
            stack.Children.Add(new TextBlock { Text = m.Username, FontSize = 11, Foreground = new SolidColorBrush(Subtle) });

        var body = new Border
        {
            Background = new SolidColorBrush(m.Mine ? Accent : Panel),
            Padding = new Thickness(13, 9, 13, 9),
            HorizontalAlignment = m.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = 300
        };
        var inner = new StackPanel { Spacing = 4 };
        if (m.QuoteId > 0 && (m.QuoteText.Length > 0 || m.QuoteWho.Length > 0))
        {
            inner.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)),
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(8, 4, 8, 4),
                Child = new TextBlock
                {
                    Text = (m.QuoteWho.Length > 0 ? m.QuoteWho + "：" : "") + m.QuoteText,
                    FontSize = 12,
                    MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255))
                }
            });
        }
        if (m.Kind == "photo" && m.FilePath.Length > 0)
            inner.Children.Add(new Image { Source = new BitmapImage(new Uri(Api.Absolute(m.FilePath))), MaxHeight = 220 });
        else if (m.Kind == "file" && m.FilePath.Length > 0)
            inner.Children.Add(new TextBlock { Text = "📎 " + (m.FileName.Length > 0 ? m.FileName : "文件"), Foreground = new SolidColorBrush(Colors.White) });
        else if (m.Kind == "voice" && m.FilePath.Length > 0)
        {
            // 语音要带登录态下载回来才能播：直接把 URL 丢给浏览器没用（会拿到挑战页）。
            var play = new Button
            {
                Content = "▶ 语音",
                FontSize = 13,
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Colors.White),
                Padding = new Thickness(10, 4, 10, 4)
            };
            var path = m.FilePath;
            play.Click += async (_, _) => await PlayVoice(play, path);
            inner.Children.Add(play);
        }
        else if (m.Text.Length > 0)
            inner.Children.Add(new TextBlock
            {
                Text = m.Text, TextWrapping = TextWrapping.Wrap, FontSize = 15,
                Foreground = new SolidColorBrush(m.Mine ? Colors.White : Colors.White)
            });
        inner.Children.Add(new TextBlock
        {
            Text = m.Time, FontSize = 10,
            Foreground = new SolidColorBrush(m.Mine ? Color.FromArgb(190, 255, 255, 255) : Dim)
        });
        body.Child = inner;
        // 右键菜单：撤回（仅自己）/ 引用 / 转发 / 复制
        if (m.Kind != "system")
        {
            var menu = new MenuFlyout();
            if (m.Mine)
            {
                var recall = new MenuFlyoutItem { Text = "撤回" };
                recall.Click += async (_, _) =>
                {
                    await Api.Recall(m.Id);
                    await Reload();
                };
                menu.Items.Add(recall);
            }
            var quote = new MenuFlyoutItem { Text = "引用" };
            quote.Click += (_, _) => SetQuote(m);
            menu.Items.Add(quote);
            var fwd = new MenuFlyoutItem { Text = "转发" };
            fwd.Click += async (_, _) => await ForwardDialog(m);
            menu.Items.Add(fwd);
            if (m.Text.Length > 0)
            {
                var copy = new MenuFlyoutItem { Text = "复制" };
                copy.Click += (_, _) =>
                {
                    try
                    {
                        var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                        dp.SetText(m.Text);
                        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                    }
                    catch { }
                };
                menu.Items.Add(copy);
            }
            body.ContextFlyout = menu;
        }
        stack.Children.Add(body);
        return stack;
    }


    // ---------------- 语音播放 ----------------
    /// <summary>下载带登录态的文件到临时目录再播（直接把 URL 交给播放器会拿到挑战页）。</summary>
    async Task PlayVoice(Button btn, string path)
    {
        var old = btn.Content;
        btn.IsEnabled = false;
        btn.Content = "…";
        try
        {
            var bytes = await Api.DownloadBytes(path);
            if (bytes is null || bytes.Length == 0) { btn.Content = "语音下载失败"; return; }
            var name = "voice_" + Math.Abs(path.GetHashCode()).ToString() + ".m4a";
            var tmp = await Windows.Storage.ApplicationData.Current.TemporaryFolder.CreateFileAsync(
                name, Windows.Storage.CreationCollisionOption.ReplaceExisting);
            await Windows.Storage.FileIO.WriteBytesAsync(tmp, bytes);
            _player ??= new Windows.Media.Playback.MediaPlayer();
            _player.Source = Windows.Media.Core.MediaSource.CreateFromStorageFile(tmp);
            _player.Play();
            btn.Content = old;
        }
        catch { btn.Content = "播放失败"; }
        finally { btn.IsEnabled = true; }
    }

    // ---------------- 引用 / 转发 ----------------
    void SetQuote(Msg m)
    {
        _quote = m;
        QuoteText.Text = (m.Mine ? "你" : m.Username) + "：" +
                         (m.Text.Length > 0 ? m.Text : "[非文字消息]");
        QuoteBar.Visibility = Visibility.Visible;
        Draft.Focus(FocusState.Programmatic);
    }

    private void QuoteCancel_Click(object sender, RoutedEventArgs e)
    {
        _quote = null;
        QuoteBar.Visibility = Visibility.Collapsed;
    }

    /// <summary>转发：按原类型重走一遍发送链路（只在本地插一条对方是收不到的，安卓那边就是坑）。</summary>
    async Task ForwardDialog(Msg m)
    {
        var convs = await Api.Chats();
        var panel = new StackPanel { Spacing = 4 };
        var dlg = new ContentDialog { Title = "转发到", CloseButtonText = "取消", Content = panel, XamlRoot = XamlRoot };
        var any = false;
        foreach (var c in convs)
        {
            if (c.Id == _conv) continue;
            any = true;
            var target = c.Id;
            var row = new Button
            {
                Content = c.Title.Length > 0 ? c.Title : ("会话 #" + c.Id),
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(12, 8, 12, 8)
            };
            row.Click += async (_, _) =>
            {
                dlg.Hide();
                await Api.Send(target, m.Kind, m.Text, m.FilePath, m.FileName, m.FileSize);
            };
            panel.Children.Add(row);
        }
        if (!any) panel.Children.Add(new TextBlock { Text = "没有别的会话可转发", FontSize = 13 });
        await dlg.ShowAsync();
    }

    // ---------------- 往上翻更早的历史 ----------------
    private async void Older_Click(object sender, RoutedEventArgs e)
    {
        if (_noMoreHistory || _msgs.Count == 0) return;
        OlderBtn.Content = "加载中…";
        var oldest = _msgs.Min(x => x.Id);
        var older = await Api.SyncBefore(oldest);
        if (older is null || older.Count == 0)
        {
            _noMoreHistory = true;
            OlderBtn.Content = "没有更早的消息了";
            return;
        }
        var added = 0;
        foreach (var m in older.OrderBy(x => x.Id))
            if (_msgs.All(x => x.Id != m.Id)) { _msgs.Insert(0, m); added++; }
        _msgs.Sort((a, b) => a.Id.CompareTo(b.Id));
        OlderBtn.Content = added > 0 ? "更早的消息" : "没有更早的消息了";
        if (added == 0) _noMoreHistory = true;
        Render();
    }

    // ---------------- @ 提醒 ----------------
    private async void Mention_Click(object sender, RoutedEventArgs e)
    {
        var info = await Api.ConvInfo(_conv);
        var panel = new StackPanel { Spacing = 4 };
        var dlg = new ContentDialog { Title = "@ 谁", CloseButtonText = "取消", Content = panel, XamlRoot = XamlRoot };
        var count = 0;
        foreach (var mem in info?.Members ?? new List<Api.Member>())
        {
            if (mem.Id == Api.MyId) continue;
            count++;
            var name = mem.Name;
            var row = new Button
            {
                Content = (mem.Admin ? "★ " : "") + name,
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(12, 8, 12, 8)
            };
            row.Click += (_, _) =>
            {
                dlg.Hide();
                Draft.Text = Draft.Text + "@" + name + " ";
                Draft.Focus(FocusState.Programmatic);
            };
            panel.Children.Add(row);
        }
        if (count == 0) panel.Children.Add(new TextBlock { Text = "群里还没有别人", FontSize = 13 });
        await dlg.ShowAsync();
    }

    /// <summary>会话信息：群管理和单聊操作都在 GroupInfoPage 里。</summary>
    private void Info_Click(object sender, RoutedEventArgs e)
        => Frame.Navigate(typeof(GroupInfoPage), new ChatArgs(_conv, _title, _group, _bg));

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(MainPage));
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        var text = Draft.Text.Trim();
        if (text.Length == 0) return;
        Draft.Text = "";
        var r = await Api.Send(_conv, "text", text, quoteId: _quote?.Id ?? 0);
        _quote = null;
        QuoteBar.Visibility = Visibility.Collapsed;
        var node = r?["message"];
        if (node != null)
        {
            var m = new Msg(node["id"]?.GetValue<long>() ?? 0, _conv, Api.MyId, Api.MyName, "text",
                            text, "", 0, "", node["created_at"]?.GetValue<string>() ?? "");
            _msgs.Add(m);
            Storage.SetLastRead(_conv, m.Id);
            Storage.SyncCursor = Math.Max(Storage.SyncCursor, m.Id);
            Render();
        }
    }

    private async void Attach_Click(object sender, RoutedEventArgs e)
    {
        var pick = new ContentDialog
        {
            Title = "发送", XamlRoot = XamlRoot,
            PrimaryButtonText = "图片", SecondaryButtonText = "文件", CloseButtonText = "语音"
        };
        var choice = await pick.ShowAsync();
        if (choice == ContentDialogResult.Primary) await PickAndSend(true);
        else if (choice == ContentDialogResult.Secondary) await PickAndSend(false);
        else await ToggleVoice();
    }

    private async Task PickAndSend(bool imageOnly)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        if (imageOnly)
        {
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".png");
        }
        else picker.FileTypeFilter.Add("*");

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;

        var up = await Api.Upload(file);
        if (up is null) return;

        // 同一 WiFi 时，同时在本机开个直连口子，对端就不用从服务器拉
        var p2p = await PeerServer.ServeAsync(file);
        var isImage = imageOnly || file.ContentType.StartsWith("image/");
        var r = await Api.Send(_conv, isImage ? "photo" : "file", "",
                               up.Value.path, file.Name, up.Value.size, p2p ?? "");
        if (r?["message"] != null) await Reload();
    }

    /// <summary>点一次开始录，再点一次停下并发出去。</summary>
    private async Task ToggleVoice()
    {
        if (_mic == null)
        {
            try
            {
                _mic = new Windows.Media.Capture.MediaCapture();
                await _mic.InitializeAsync(new Windows.Media.Capture.MediaCaptureInitializationSettings
                {
                    StreamingCaptureMode = Windows.Media.Capture.StreamingCaptureMode.Audio
                });
                _voiceFile = await Windows.Storage.ApplicationData.Current.TemporaryFolder
                    .CreateFileAsync("voice.m4a", Windows.Storage.CreationCollisionOption.GenerateUniqueName);
                var profile = Windows.Media.MediaProperties.MediaEncodingProfile.CreateM4a(
                    Windows.Media.MediaProperties.AudioEncodingQuality.Medium);
                await _mic.StartRecordToStorageFileAsync(profile, _voiceFile);
                TitleText.Text = "● 录音中…（再点一下＋结束）";
            }
            catch
            {
                _mic = null;
                TitleText.Text = _title;
                var tip = new ContentDialog
                {
                    Title = "录不了音", Content = "系统没给麦克风权限，或者这台机器没有录音设备。",
                    CloseButtonText = "知道了", XamlRoot = XamlRoot
                };
                await tip.ShowAsync();
            }
            return;
        }

        try
        {
            await _mic.StopRecordAsync();
            _mic.Dispose();
            _mic = null;
            TitleText.Text = _title;

            var file = _voiceFile;
            _voiceFile = null;
            if (file == null) return;
            var up = await Api.Upload(file);
            if (up is null) return;
            var p2p = await PeerServer.ServeAsync(file);
            var r = await Api.Send(_conv, "voice", "", up.Value.path, "voice.mp4", up.Value.size, p2p ?? "");
            if (r?["message"] != null) await Reload();
        }
        catch
        {
            _mic = null;
            TitleText.Text = _title;
        }
    }
}
