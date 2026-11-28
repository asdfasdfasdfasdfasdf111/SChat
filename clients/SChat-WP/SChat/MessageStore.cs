using Microsoft.Data.Sqlite;

namespace SChat;

/// <summary>
/// 本地消息库（SQLite）。对齐 Android 的 MessageStore。
///
/// 之前只有"同步游标"，消息全在内存里：关掉应用历史就没了，断网更是一条都看不到。
/// 现在每条拉到的消息都落盘，启动先读盘再补差量，断网也能翻历史。
/// 库在 %LOCALAPPDATA%\SChat\chat.db。
/// </summary>
public static class MessageStore
{
    static string _path = "";
    static bool _ready;

    static string DbPath
    {
        get
        {
            if (_path.Length > 0) return _path;
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SChat");
            Directory.CreateDirectory(dir);
            _path = Path.Combine(dir, "chat.db");
            return _path;
        }
    }

    static SqliteConnection Open()
    {
        var c = new SqliteConnection("Data Source=" + DbPath);
        c.Open();
        return c;
    }

    public static void Init()
    {
        if (_ready) return;
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS msgs(
  id INTEGER PRIMARY KEY, conv_id INTEGER, user_id INTEGER, username TEXT,
  kind TEXT, text TEXT, file_name TEXT, file_size INTEGER, file_path TEXT, created_at TEXT);
CREATE INDEX IF NOT EXISTS idx_msgs_conv ON msgs(conv_id, id);
CREATE TABLE IF NOT EXISTS convs(
  id INTEGER PRIMARY KEY, kind TEXT, title TEXT, peer_name TEXT, peer_avatar TEXT,
  last_text TEXT, last_at TEXT, owner_id TEXT, bg TEXT);
CREATE TABLE IF NOT EXISTS meta(k TEXT PRIMARY KEY, v TEXT);";
            cmd.ExecuteNonQuery();
            _ready = true;
        }
        catch
        {
            _ready = false;   // 库坏了也不能让应用起不来
        }
    }

    // ---------------------------------------------------------------- 消息
    public static List<Msg> LoadMessages(int convId, int limit = 400)
    {
        var list = new List<Msg>();
        if (!_ready) return list;
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT id, conv_id, user_id, username, kind, text, file_name, file_size, file_path, created_at
                                FROM msgs WHERE conv_id = $c ORDER BY id DESC LIMIT $n";
            cmd.Parameters.AddWithValue("$c", convId);
            cmd.Parameters.AddWithValue("$n", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new Msg(
                    r.GetInt64(0), r.GetInt32(1), r.GetInt32(2), r.GetString(3), r.GetString(4),
                    r.IsDBNull(5) ? "" : r.GetString(5),
                    r.IsDBNull(6) ? "" : r.GetString(6),
                    r.IsDBNull(7) ? 0 : r.GetInt64(7),
                    r.IsDBNull(8) ? "" : r.GetString(8),
                    r.IsDBNull(9) ? "" : r.GetString(9)));
        }
        catch { }
        list.Reverse();          // 读的时候按 id 倒序取最新 N 条，返回时正序
        return list;
    }

    public static void SaveMessages(IEnumerable<Msg> msgs)
    {
        if (!_ready) return;
        try
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"INSERT OR REPLACE INTO msgs
                (id, conv_id, user_id, username, kind, text, file_name, file_size, file_path, created_at)
                VALUES ($id,$conv,$uid,$name,$kind,$text,$fn,$fs,$fp,$at)";
            var p = new[]
            {
                cmd.Parameters.Add("$id", SqliteType.Integer),
                cmd.Parameters.Add("$conv", SqliteType.Integer),
                cmd.Parameters.Add("$uid", SqliteType.Integer),
                cmd.Parameters.Add("$name", SqliteType.Text),
                cmd.Parameters.Add("$kind", SqliteType.Text),
                cmd.Parameters.Add("$text", SqliteType.Text),
                cmd.Parameters.Add("$fn", SqliteType.Text),
                cmd.Parameters.Add("$fs", SqliteType.Integer),
                cmd.Parameters.Add("$fp", SqliteType.Text),
                cmd.Parameters.Add("$at", SqliteType.Text),
            };
            foreach (var m in msgs)
            {
                p[0].Value = m.Id;
                p[1].Value = m.ConvId;
                p[2].Value = m.UserId;
                p[3].Value = m.Username ?? "";
                p[4].Value = m.Kind ?? "text";
                p[5].Value = m.Text ?? "";
                p[6].Value = m.FileName ?? "";
                p[7].Value = m.FileSize;
                p[8].Value = m.FilePath ?? "";
                p[9].Value = m.CreatedAt ?? "";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        catch { }
    }

    /// <summary>撤回：直接把本地的正文清掉，重开也不会又变回来。</summary>
    public static void MarkRecalled(long msgId)
    {
        if (!_ready) return;
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE msgs SET text = '', kind = 'recalled' WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", msgId);
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    public static void ClearConv(int convId)
    {
        if (!_ready) return;
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM msgs WHERE conv_id = $c";
            cmd.Parameters.AddWithValue("$c", convId);
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    // ---------------------------------------------------------------- 会话
    public static List<Conv> LoadConvs()
    {
        var list = new List<Conv>();
        if (!_ready) return list;
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT id, kind, title, peer_name, peer_avatar, last_text, last_at, owner_id, bg
                                FROM convs ORDER BY last_at DESC";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new Conv(
                    r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8)));
        }
        catch { }
        return list;
    }

    public static void SaveConvs(IEnumerable<Conv> convs)
    {
        if (!_ready) return;
        try
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"INSERT OR REPLACE INTO convs
                (id, kind, title, peer_name, peer_avatar, last_text, last_at, owner_id, bg)
                VALUES ($id,$kind,$title,$pn,$pa,$lt,$la,$ow,$bg)";
            var p = new[]
            {
                cmd.Parameters.Add("$id", SqliteType.Integer),
                cmd.Parameters.Add("$kind", SqliteType.Text),
                cmd.Parameters.Add("$title", SqliteType.Text),
                cmd.Parameters.Add("$pn", SqliteType.Text),
                cmd.Parameters.Add("$pa", SqliteType.Text),
                cmd.Parameters.Add("$lt", SqliteType.Text),
                cmd.Parameters.Add("$la", SqliteType.Text),
                cmd.Parameters.Add("$ow", SqliteType.Text),
                cmd.Parameters.Add("$bg", SqliteType.Text),
            };
            foreach (var v in convs)
            {
                p[0].Value = v.Id;
                p[1].Value = v.Kind ?? "direct";
                p[2].Value = v.Title ?? "";
                p[3].Value = v.PeerName ?? "";
                p[4].Value = v.PeerAvatar ?? "";
                p[5].Value = v.LastText ?? "";
                p[6].Value = v.LastAt ?? "";
                p[7].Value = v.OwnerId ?? "";
                p[8].Value = v.Bg ?? "";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        catch { }
    }
}
