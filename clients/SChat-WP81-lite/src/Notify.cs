using System;
using System.Collections.Generic;
using System.IO.IsolatedStorage;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Phone.Shell;

namespace SChat
{
    /// <summary>
    /// 新消息提醒。
    ///
    /// 两件事分清楚：
    ///   1) **前台横幅**：应用在前台时，页面顶部滑下一条横幅（安卓 IncomingBanner 的对应物）。
    ///      这个一定会显示，是主力。
    ///   2) **ShellToast**：系统级 toast。WP8.1 里它主要给后台任务用，
    ///      前台时部分固件不显示 —— 所以不能只靠它。
    ///
    /// 真正的「应用被杀掉也能收到」需要 ScheduledTaskAgent（后台代理）+ 服务端推送，
    /// WP8.1 支持，但要单独的程序集与清单注册，不在本次范围内。
    ///
    /// 轮询预算（这条是底线，不是建议）：
    ///   历史上 15 秒常驻心跳 = 8640 次/天/设备，把 InfinityFree 打到两次暂停。
    ///   所以这里做退避：活跃 20s → 空闲 60s → 120s → 封顶 210s；失败 300s。
    ///   目标 ≤1500 次/天/设备。
    /// </summary>
    public static class Notify
    {
        private const string P_NOTIFY = "notify_enabled";
        private const string P_SOUND = "notify_sound";
        private const string P_CURSOR = "notify_cursor";

        private static readonly DispatcherTimer _timer = new DispatcherTimer();
        private static int _intervalSec = 20;
        private static int _idleTicks;
        private static bool _running;
        private static bool _busy;

        /// 当前打开的会话（在里面就不弹这条会话的提醒）
        public static int OpenConv = 0;

        /// 前台横幅的宿主。ChatListPage 启动时挂上来，离开时置 null。
        public static Panel BannerHost;

        // ---------------- 设置 ----------------
        public static bool Enabled
        {
            get { try { bool v; return IsolatedStorageSettings.ApplicationSettings.TryGetValue(P_NOTIFY, out v) ? v : true; } catch { return true; } }
            set { Set(P_NOTIFY, value); }
        }

        public static bool Sound
        {
            get { try { bool v; return IsolatedStorageSettings.ApplicationSettings.TryGetValue(P_SOUND, out v) ? v : true; } catch { return true; } }
            set { Set(P_SOUND, value); }
        }

        private static void Set(string key, object v)
        {
            try
            {
                IsolatedStorageSettings.ApplicationSettings[key] = v;
                IsolatedStorageSettings.ApplicationSettings.Save();
            }
            catch { }
        }

        private static long Cursor
        {
            get { try { long v; return IsolatedStorageSettings.ApplicationSettings.TryGetValue(P_CURSOR, out v) ? v : 0; } catch { return 0; } }
            set { Set(P_CURSOR, value); }
        }

        // ---------------- 启停 ----------------
        public static void Start()
        {
            if (_running) return;
            _running = true;
            _intervalSec = 20;
            _idleTicks = 0;
            _timer.Interval = TimeSpan.FromSeconds(_intervalSec);
            _timer.Tick += (s, e) => Tick();
            _timer.Start();
            Tick(); // 立刻来一次，别等 20 秒
        }

        public static void Stop()
        {
            _running = false;
            _timer.Stop();
        }

        // ---------------- 轮询 ----------------
        private static void Tick()
        {
            if (_busy || !Enabled) return;
            _busy = true;

            // 桌面上的 poll 用 since 游标；带上 conv=0 表示全量
            Api.Action("poll&since=" + Cursor, body =>
            {
                _busy = false;
                var fresh = new List<Msg>();
                long maxId = Cursor;

                try
                {
                    var d = Json.ParseObject(body);
                    foreach (var o in Json.Arr(d, "messages"))
                    {
                        var m = o as Dictionary<string, object>;
                        if (m == null) continue;
                        var msg = Msg.FromJson(m);
                        if (msg.msg_id > maxId) maxId = msg.msg_id;
                        // 只提醒：别人的、比自己游标新的、不是系统消息
                        if (msg.msg_id > Cursor && !msg.Mine() && msg.kind != "system") fresh.Add(msg);
                    }
                }
                catch { }

                if (maxId > Cursor) Cursor = maxId;

                if (fresh.Count > 0)
                {
                    _idleTicks = 0;
                    SetInterval(20);
                    Raise(fresh);
                }
                else
                {
                    _idleTicks++;
                    // 20 → 60 → 120 → 210
                    if (_idleTicks == 3) SetInterval(60);
                    else if (_idleTicks == 8) SetInterval(120);
                    else if (_idleTicks >= 15) SetInterval(210);
                }
            }, err =>
            {
                _busy = false;
                // 失败退避：别连环猛试
                SetInterval(300);
            });
        }

        /// 轮询回调跑在后台线程，DispatcherTimer.Interval 必须回 UI 线程改，
        /// 否则抛 UnauthorizedAccessException: Invalid cross-thread access。
        private static void SetInterval(int sec)
        {
            if (sec == _intervalSec) return;
            _intervalSec = sec;
            var t = _timer;
            if (t == null) return;
            if (System.Windows.Deployment.Current.Dispatcher.CheckAccess())
                t.Interval = TimeSpan.FromSeconds(sec);
            else
                System.Windows.Deployment.Current.Dispatcher.BeginInvoke(() =>
                {
                    try { t.Interval = TimeSpan.FromSeconds(sec); } catch { }
                });
        }

        // ---------------- 提醒 ----------------
        private static void Raise(List<Msg> fresh)
        {
            // 当前正在看这个会话 → 不打扰
            var show = new List<Msg>();
            foreach (var m in fresh) if (m.conv_id != OpenConv) show.Add(m);
            if (show.Count == 0) return;

            string who = show[0].from_name;
            string text;
            if (show.Count == 1)
                text = (string.IsNullOrEmpty(who) ? "新消息" : who + "：") + show[0].DisplayText();
            else
                text = (string.IsNullOrEmpty(who) ? "" : who + " 等 ") + show.Count + " 条新消息";

            if (text.Length > 60) text = text.Substring(0, 60) + "…";

            // 1) 前台横幅（主力）
            ShowBanner(text, show[0]);
            // 2) 系统 toast（应用不在前台时的兜底；前台部分固件不显示属正常）
            ShowToast(text);

            if (Sound)
            {
                try { Microsoft.Devices.VibrateController.Default.Start(TimeSpan.FromMilliseconds(220)); }
                catch { }
            }
        }

        private static void ShowToast(string text)
        {
            try
            {
                var t = new ShellToast { Title = "SChat", Content = text };
                t.Show();
            }
            catch { }
        }

        /// 页面顶部滑下一条横幅，2.6 秒后收起。没有动画依赖，位移用 Margin 两步做。
        private static void ShowBanner(string text, Msg first)
        {
            var host = BannerHost;
            if (host == null) return;

            var bar = new Border
            {
                Background = Theme.Accent,
                CornerRadius = new CornerRadius(0, 0, 12, 12),
                Padding = new Thickness(14, 10, 14, 12),
                Margin = new Thickness(0),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = Theme.Caption + 1,
                    Foreground = Theme.Text,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.WordEllipsis,
                    MaxHeight = 54
                }
            };

            // 点横幅进会话
            var convId = first.conv_id;
            var title = first.from_name;
            bar.MouseLeftButtonUp += (s, e) =>
            {
                host.Children.Remove(bar);
                ChatThreadPage.ConvId = convId;
                ChatThreadPage.ConvTitle = string.IsNullOrEmpty(title) ? ("会话 " + convId) : title;
                Nav.To(new ChatThreadPage());
            };

            host.Children.Clear();
            host.Children.Add(bar);

            var life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
            life.Tick += (s, e) =>
            {
                life.Stop();
                host.Children.Remove(bar);
            };
            life.Start();
        }
    }
}
