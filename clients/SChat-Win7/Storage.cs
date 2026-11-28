using System;
using System.Collections.Generic;
using System.IO;

namespace SChat.Win7;

/// <summary>
/// 本地状态。
///
/// WinUI 版用的是 UWP 的 ApplicationData.LocalSettings —— 那套 API 在 Win7 / 桌面 WPF
/// 里根本不存在（它不是 .NET Framework 的一部分）。所以这里换成
/// `%LOCALAPPDATA%\SChat\settings.ini` 这种最土也最稳的形式：
/// 一行一个 `key=value`，读写都是全量覆盖，几 KB 的数据不需要数据库也不需要锁。
///
/// 语义与 WinUI 版一致：**已读位置必须落地**，否则重启后历史消息又被当成未读。
/// </summary>
public static class Storage
{
    static readonly object Gate = new();
    static Dictionary<string, string>? _map;

    static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SChat");

    static string FilePath => Path.Combine(Dir, "settings.ini");

    static Dictionary<string, string> Map
    {
        get
        {
            if (_map != null) return _map;
            var m = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath))
                    {
                        var i = line.IndexOf('=');
                        if (i <= 0) continue;
                        m[line.Substring(0, i)] = line.Substring(i + 1);
                    }
            }
            catch { /* 读不出来就当空 */ }
            _map = m;
            return m;
        }
    }

    static long GetLong(string key)
    {
        lock (Gate)
        {
            return Map.TryGetValue(key, out var v) && long.TryParse(v, out var n) ? n : 0L;
        }
    }

    static void SetLong(string key, long value)
    {
        lock (Gate)
        {
            Map[key] = value.ToString();
            Flush();
        }
    }

    static void Flush()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var lines = new List<string>();
            foreach (var kv in Map) lines.Add(kv.Key + "=" + kv.Value);
            // 先写临时文件再替换：断电/崩溃时不会留下半截 ini
            var tmp = FilePath + ".tmp";
            File.WriteAllLines(tmp, lines);
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(tmp, FilePath);
        }
        catch { /* 落盘失败不影响本次运行 */ }
    }

    /// <summary>这个会话读到哪条消息 id；0 = 从来没读过。</summary>
    public static long LastRead(int convId) => GetLong("read_" + convId);

    public static void SetLastRead(int convId, long msgId) => SetLong("read_" + convId, msgId);

    /// <summary>全局同步游标：只拉比它新的。</summary>
    public static long SyncCursor
    {
        get => GetLong("sync_cursor");
        set => SetLong("sync_cursor", value);
    }

    /// <summary>上次登录的账号名，用来回填登录框。</summary>
    public static string LastAccount
    {
        get { lock (Gate) { return Map.TryGetValue("account", out var v) ? v : ""; } }
        set { lock (Gate) { Map["account"] = value ?? ""; Flush(); } }
    }
}
