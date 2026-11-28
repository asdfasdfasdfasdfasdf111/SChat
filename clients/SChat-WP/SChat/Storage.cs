using Windows.Storage;

namespace SChat;

/// <summary>
/// 本地状态。**已读位置必须落地**——这是「重启后已读又被刷成未读」那个 bug 的根：
/// 之前靠内存里的未读计数，一重启就归零，历史消息又被当成新的。
/// 现在按「每个会话读到哪条消息 id」记，未读数只算 id 大于它的。
/// </summary>
public static class Storage
{
    static ApplicationDataContainer S => ApplicationData.Current.LocalSettings;

    public static long LastRead(int convId) =>
        S.Values.TryGetValue($"read_{convId}", out var v) && v is long l ? l : 0L;

    public static void SetLastRead(int convId, long msgId) => S.Values[$"read_{convId}"] = msgId;

    /// <summary>全局同步游标：只拉比它新的，避免每次把整段历史重拉一遍。</summary>
    public static long SyncCursor
    {
        get => S.Values.TryGetValue("sync_cursor", out var v) && v is long l ? l : 0L;
        set => S.Values["sync_cursor"] = value;
    }

    // ---------------- 免打扰 / 置顶（本地偏好，和 Android 的 toggleMute / togglePin 对齐）----------------
    public static bool Muted(int convId) =>
        S.Values.TryGetValue($"mute_{convId}", out var v) && v is bool b && b;

    public static void SetMuted(int convId, bool on) => S.Values[$"mute_{convId}"] = on;

    public static bool Pinned(int convId) =>
        S.Values.TryGetValue($"pin_{convId}", out var v) && v is bool b && b;

    public static void SetPinned(int convId, bool on) => S.Values[$"pin_{convId}"] = on;
}
