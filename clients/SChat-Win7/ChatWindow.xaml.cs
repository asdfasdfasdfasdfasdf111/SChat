using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SChat.Win7;

public partial class ChatWindow : Window
{
    static readonly Color Accent = Color.FromRgb(0x1B, 0xA1, 0xE2);
    static readonly Color Panel = Color.FromRgb(0x1F, 0x1F, 0x1F);
    static readonly Color Subtle = Color.FromRgb(0x9A, 0x9A, 0x9A);
    static readonly Color Dim = Color.FromRgb(0x6B, 0x6B, 0x6B);

    readonly Conv _conv;
    readonly Dictionary<int, List<Msg>> _cache;
    readonly DispatcherTimer _poll = new();
    int _busy;

    public ChatWindow(Conv conv, Dictionary<int, List<Msg>> cache)
    {
        InitializeComponent();
        _conv = conv;
        _cache = cache;
        Title = conv.Display;
        TitleText.Text = conv.Display;
        SubTitle.Text = conv.IsGroup ? "群聊" : "消息";

        Loaded += async (_, _) => { await Reload(); _poll.Start(); };
        _poll.Interval = TimeSpan.FromSeconds(3);
        _poll.Tick += async (_, _) => await Reload();
        Closed += (_, _) => _poll.Stop();
    }

    async Task Reload()
    {
        if (System.Threading.Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var t0 = DateTime.UtcNow;
            // 本地缓存先上屏：进来不该是空白
            Render();

            var since = _cache.TryGetValue(_conv.Id, out var mine) && mine.Count > 0
                ? mine.Max(m => m.Id)
                : 0L;
            var fresh = await Api.Sync(since);
            if (fresh is null) return;

            var changed = false;
            if (!_cache.TryGetValue(_conv.Id, out var list)) _cache[_conv.Id] = list = new List<Msg>();
            foreach (var m in fresh)
            {
                if (list.All(x => x.Id != m.Id)) { list.Add(m); changed = true; }
            }
            if (changed)
            {
                list.Sort((a, b) => a.Id.CompareTo(b.Id));
                Render();
                // 已经看到最新一条了，把已读位置落下 —— 否则重启又全变未读
                Storage.SetLastRead(_conv.Id, list.Max(m => m.Id));
            }

            var spent = (DateTime.UtcNow - t0).TotalMilliseconds;
            _poll.Interval = TimeSpan.FromMilliseconds(Math.Min(20000, Math.Max(3000, spent * 2)));
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _busy, 0);
        }
    }

    void Render()
    {
        MsgBox.Children.Clear();
        if (!_cache.TryGetValue(_conv.Id, out var mine) || mine.Count == 0)
        {
            MsgBox.Children.Add(new TextBlock
            {
                Text = "还没有消息", Foreground = new SolidColorBrush(Dim), FontSize = 15,
                Margin = new Thickness(0, 24, 0, 0),
            });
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
                    Text = day, Foreground = new SolidColorBrush(Dim), FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 14, 0, 6),
                });
            }
            MsgBox.Children.Add(Bubble(m));
        }
        Scroll.ScrollToEnd();
    }

    /// <summary>
    /// 气泡：自己发的填强调色，别人的填 #1F1F1F，直角无圆角 —— 和 Android / WinUI 两端同一套规则。
    /// </summary>
    UIElement Bubble(Msg m)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };

        if (_conv.IsGroup && !m.Mine && m.Kind != "system")
            stack.Children.Add(new TextBlock
            {
                Text = m.Username, Foreground = new SolidColorBrush(Subtle), FontSize = 11,
                Margin = new Thickness(2, 0, 0, 2),
            });

        var body = new Border
        {
            Background = new SolidColorBrush(m.Mine ? Accent : Panel),
            Padding = new Thickness(12, 8, 12, 8),
            MaxWidth = 360,
            HorizontalAlignment = m.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };
        body.Child = new TextBlock
        {
            Text = TextOf(m), Foreground = Brushes.White, FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
        };
        stack.Children.Add(body);
        stack.Children.Add(new TextBlock
        {
            Text = m.Time, Foreground = new SolidColorBrush(Dim), FontSize = 10,
            HorizontalAlignment = m.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(2, 2, 2, 0),
        });
        return stack;
    }

    static string TextOf(Msg m) => m.Kind switch
    {
        "photo" => "[图片]",
        "file" => "[文件] " + m.FileName,
        "voice" => "[语音]",
        _ => m.Text,
    };

    // ---------------- 发送 ----------------
    async void Send_Click(object sender, RoutedEventArgs e) => await DoSend();

    async void Draft_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await DoSend(); }
    }

    async Task DoSend()
    {
        var text = Draft.Text.Trim();
        if (text.Length == 0) return;
        Draft.Text = "";
        Send.IsEnabled = false;
        try
        {
            var r = await Api.Send(_conv.Id, "text", text);
            if (_cache.TryGetValue(_conv.Id, out var list))
            {
                var id = r?["id"]?.GetValue<long>() ?? 0;
                if (id > 0)
                {
                    list.Add(new Msg(id, _conv.Id, Api.MyId, Api.MyName, "text", text,
                        "", 0, "", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));
                    list.Sort((a, b) => a.Id.CompareTo(b.Id));
                    Storage.SetLastRead(_conv.Id, list.Max(m => m.Id));
                }
            }
            Render();
        }
        finally
        {
            Send.IsEnabled = true;
            Draft.Focus();
        }
    }

    void Back_Click(object sender, RoutedEventArgs e) => Close();
}
