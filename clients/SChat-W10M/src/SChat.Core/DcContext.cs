// SChat.Core — 「套壳」的核心：保留 DeltaChat.Core 的 DcContext 形状（Views 不用改），
// 底下换成 SChat 网关（ScApi）。
//
// 对象映射：
//   SChat conv        -> Chat           （kind: direct/group -> Single/Group）
//   SChat 消息        -> Msg            （kind text/photo/file/voice -> ViewType）
//   SChat 用户/好友   -> Contact        （Id 即 user_id；自己固定用 ContactId.Self=1）
//   SChat 未读数      -> ChatlistItem.FreshCount
//   SChat boot/poll   -> GetChatlist / GetChatMsgObjects / 事件流
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SChat.Core.Model;
using SChat.Core.Sync;

namespace SChat.Core
{
    public sealed class DcContext : IDisposable
    {
        // ── 状态 ────────────────────────────────────────────────
        readonly object _lock = new object();
        readonly string _dir;
        readonly string _blobDir;
        readonly Dictionary<string, string> _config = new Dictionary<string, string>();
        readonly Dictionary<uint, Chat> _chats = new Dictionary<uint, Chat>();
        readonly Dictionary<uint, List<Msg>> _msgs = new Dictionary<uint, List<Msg>>();
        readonly Dictionary<uint, Contact> _contacts = new Dictionary<uint, Contact>();
        readonly Dictionary<uint, int> _unread = new Dictionary<uint, int>();
        readonly Dictionary<uint, string> _drafts = new Dictionary<uint, string>();
        readonly HashSet<uint> _friendIds = new HashSet<uint>();   // boot.friends 里的才是真好友

        Contact _self;
        ScUser _me;
        long _since;
        bool _bootLoaded;
        bool _ioRunning;
        CancellationTokenSource _loopCts;
        Task _loopTask;
        Connectivity _connectivity = Connectivity.NotConnected;

        public event Action<DcEvent> Event;

        const string ConfigFile = "config.txt";
        const string TokenFile = "token.txt";

        public DcContext(string dataDir)
        {
            _dir = dataDir ?? ".";
            _blobDir = Path.Combine(_dir, "blobs");
            try
            {
                Directory.CreateDirectory(_dir);
                Directory.CreateDirectory(_blobDir);
            }
            catch { }
            ScApi.Log = delegate(string s) { Info(s); };
        }

        // ── 配置 ────────────────────────────────────────────────
        public string GetConfig(string key)
        {
            lock (_lock)
            {
                string v;
                if (_config.TryGetValue(key, out v)) return v;
            }
            switch (key)
            {
                case "mdns_enabled": return "0";
                case "e2ee_enabled": return "0";
                case "show_emails": return "0";
                case "bcc_self": return "0";
                case "delete_server_after": return "0";
                case "configured": return "0";
                case "displayname": return _me != null ? _me.Username : "";
                case "selfstatus": return "";
                default: return null;
            }
        }

        public int GetConfigInt(string key)
        {
            int n;
            string v = GetConfig(key);
            return v != null && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        public bool GetConfigBool(string key) { return GetConfigInt(key) != 0; }

        public void SetConfig(string key, string value)
        {
            lock (_lock)
            {
                if (value == null) _config.Remove(key);
                else _config[key] = value;
            }
            SaveConfig();
            if (key == "displayname" || key == "selfstatus")
                Emit(DcEventId.ContactsChanged, ContactId.Self, 0, null);
        }

        public void SetConfig(string key, int value)
        {
            SetConfig(key, value.ToString(CultureInfo.InvariantCulture));
        }

        void LoadConfig()
        {
            try
            {
                string p = Path.Combine(_dir, ConfigFile);
                if (!File.Exists(p)) return;
                foreach (string line in File.ReadAllLines(p))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    _config[line.Substring(0, eq)] = line.Substring(eq + 1);
                }
            }
            catch { }
            try
            {
                string p = Path.Combine(_dir, TokenFile);
                if (File.Exists(p)) ScApi.Token = File.ReadAllText(p).Trim();
            }
            catch { }
            // 记着自己的 user id：boot 还没回来（或回不来）的时候也要能认出「哪条是我发的」
            int mvid;
            if (int.TryParse(GetConfig("me_id"), out mvid) && mvid > 0)
                _me = new ScUser { Id = mvid };
        }

        void SaveConfig()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                lock (_lock)
                {
                    foreach (var kv in _config)
                        sb.Append(kv.Key).Append('=').Append((kv.Value ?? "").Replace("\n", " ")).Append('\n');
                }
                File.WriteAllText(Path.Combine(_dir, ConfigFile), sb.ToString());
                File.WriteAllText(Path.Combine(_dir, TokenFile), ScApi.Token ?? "");
            }
            catch { }
        }

        public bool IsConfigured
        {
            get { return GetConfigInt("configured") != 0 && !string.IsNullOrEmpty(ScApi.Token); }
        }

        public string SelfAddr
        {
            get
            {
                if (_me != null && !string.IsNullOrEmpty(_me.Username)) return _me.Username;
                string a = GetConfig("configured_addr");
                if (!string.IsNullOrEmpty(a)) return a;
                return GetConfig("addr") ?? "";
            }
        }

        /// <summary>SChat 没有 OpenPGP 指纹。保留接口（页面里显示为空白）。</summary>
        public string SelfFingerprint { get { return ""; } }

        public bool HasSelfKey { get { return false; } }

        public static string FormatFingerprint(string fp)
        {
            if (string.IsNullOrEmpty(fp)) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < fp.Length; i += 4)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(fp, i, Math.Min(4, fp.Length - i));
            }
            return sb.ToString();
        }

        // ── 生命周期 ─────────────────────────────────────────────
        public bool Open()
        {
            LoadConfig();
            // boot 交给 StartIo 的 LoopAsync（只跑一次）；这里不再另开一份，
            // 否则启动时会有两个 boot 并发，互相抢 _lock。
            return true;
        }

        public void Dispose() { StopIo(); }

        public void Flush() { SaveConfig(); }

        public void DeleteAllData()
        {
            StopIo();
            lock (_lock)
            {
                _chats.Clear();
                _msgs.Clear();
                _contacts.Clear();
                _unread.Clear();
                _drafts.Clear();
                _self = null;
                _me = null;
                _config.Clear();
                _since = 0;
                _bootLoaded = false;
            }
            ScApi.Token = "";
            try
            {
                if (Directory.Exists(_dir))
                {
                    foreach (string f in Directory.GetFiles(_dir)) { try { File.Delete(f); } catch { } }
                    if (Directory.Exists(_blobDir))
                        foreach (string f in Directory.GetFiles(_blobDir)) { try { File.Delete(f); } catch { } }
                }
            }
            catch { }
        }

        // ── 登录（ConfigureAsync）───────────────────────────────
        public async Task<bool> ConfigureAsync(CancellationToken ct)
        {
            string addr = (GetConfig("addr") ?? "").Trim();
            string pw = GetConfig("mail_pw") ?? "";
            if (addr.Length == 0 || pw.Length == 0)
            {
                Error("请填写账号和密码");
                Emit(DcEventId.ConfigureProgress, 0, 0, "请填写账号和密码");
                return false;
            }
            Emit(DcEventId.ConfigureProgress, 200, 0, null);
            ScLoginResult r = await ScApi.LoginAsync(addr, pw).ConfigureAwait(false);
            if (!r.Ok)
            {
                string err = string.IsNullOrEmpty(r.Error) ? "登录失败" : r.Error;
                Error(err);
                Emit(DcEventId.ConfigureProgress, 0, 0, err);
                return false;
            }
            _me = r.User;
            _self = MakeSelf(r.User);
            if (_me != null) SetConfig("me_id", _me.Id.ToString(CultureInfo.InvariantCulture));
            SetConfig("configured", "1");
            SetConfig("configured_addr", addr);
            bool ok = await LoadBootAsync().ConfigureAwait(false);
            if (!ok)
            {
                Error("登录成功但载入数据失败");
                Emit(DcEventId.ConfigureProgress, 0, 0, "登录成功但载入数据失败");
                return false;
            }
            Emit(DcEventId.ConfigureProgress, 1000, 0, null);
            Emit(DcEventId.ChatlistChanged, 0, 0, null);
            return true;
        }

        public Task<bool> ConfigureWithCredentialsAsync(string addr, string password, CancellationToken ct)
        {
            SetConfig("addr", addr);
            SetConfig("mail_pw", password);
            return ConfigureAsync(ct);
        }

        public bool ApplyLoginQr(string qr) { return false; }
        public string InitiateKeyTransfer() { return ""; }
        public bool ContinueKeyTransfer(uint msgId, string setupCode) { return false; }
        public bool ImportSelfSecretKey(string armoredOrBase64, string passphrase) { return false; }
        public string ExportSelfSecretKeyArmored() { return ""; }
        public string ExportSelfPublicKeyArmored() { return ""; }
        public static string NormalizeSetupCode(string s) { return s ?? ""; }

        // ── IO（轮询）──────────────────────────────────────────
        public void StartIo()
        {
            lock (_lock)
            {
                if (_ioRunning) return;
                if (!IsConfigured) { Warn("StartIo: 还没登录"); return; }
                _ioRunning = true;
                _loopCts = new CancellationTokenSource();
                var ct = _loopCts.Token;
                _loopTask = Task.Run(() => LoopAsync(ct));
            }
        }

        public void StopIo()
        {
            CancellationTokenSource cts;
            lock (_lock)
            {
                _ioRunning = false;
                cts = _loopCts;
                _loopCts = null;
            }
            if (cts != null) { try { cts.Cancel(); } catch { } }
        }

        public bool IsIoRunning { get { lock (_lock) return _ioRunning; } }

        public Connectivity Connectivity { get { return _connectivity; } }

        public void Interrupt()
        {
            if (!IsConfigured) return;
            Task.Run(async delegate
            {
                try { await PollOnceAsync(CancellationToken.None).ConfigureAwait(false); }
                catch { }
            });
        }

        public async Task<bool> FetchOnceAsync(CancellationToken ct)
        {
            // 后台任务/唤醒也是一条新进程：先 boot 再 poll，别拿 _since = 0 去拉全量。
            if (!_bootLoaded && !await LoadBootAsync().ConfigureAwait(false)) return false;
            return await PollOnceAsync(ct).ConfigureAwait(false);
        }

        async Task LoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // 先 boot（带 me + 历史消息），boot 没成功之前绝不轮询：
                    // 之前只在一个 if 里 boot 一次，失败了就带着 _since=0 去 poll，
                    // 回来的整段历史都被当成新消息 → 重启后把所有已读消息重新通知一遍。
                    if (!_bootLoaded) await LoadBootAsync().ConfigureAwait(false);
                    else await PollOnceAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Note("loop: " + ex.Message); }
                try { await Task.Delay(3000, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }

        async Task<bool> PollOnceAsync(CancellationToken ct)
        {
            if (string.IsNullOrEmpty(ScApi.Token)) return false;
            bool initialFill = _since == 0;      // 第一轮 = 补历史，不是「新消息」，不能弹通知
            ScPollResult p = await ScApi.PollAsync(_since).ConfigureAwait(false);
            if (p == null) { SetConnectivity(Connectivity.NotConnected); return false; }
            if (!string.IsNullOrEmpty(p.Error)) { Note("poll: " + p.Error); return false; }
            SetConnectivity(Connectivity.Connected);
            if (ct.IsCancellationRequested) return true;

            var fresh = new List<Msg>();
            lock (_lock)
            {
                foreach (ScMsgInfo mi in p.Messages)
                {
                    if (mi.ConvId <= 0) continue;
                    if (HasMsgLocked(mi.Id)) continue;
                    Msg m = MsgFrom(mi);
                    AddMsgLocked(m);
                    fresh.Add(m);
                    if (mi.Id > _since) _since = mi.Id;
                }
                foreach (int rid in p.Recalled)
                {
                    RemoveMsgLocked(rid);
                }
                if (p.Chats != null) UpsertChatsLocked(p.Chats);
            }

            if (fresh.Count > 0)
            {
                // 新消息 → 顺带刷新会话（未读数/预览）
                if (p.Chats == null)
                {
                    var chats = await ScApi.ChatsAsync().ConfigureAwait(false);
                    if (chats != null) lock (_lock) UpsertChatsLocked(chats);
                }
                Emit(DcEventId.MsgsChanged, 0, 0, null);
                Emit(DcEventId.ChatlistChanged, 0, 0, null);
                if (!initialFill)
                {
                    foreach (Msg m in fresh)
                    {
                        if (m.IsOutgoing) continue;
                        if (m.IsInfo) continue;
                        Emit(DcEventId.IncomingMsg, (long)m.ChatId, (long)m.Id, null);
                    }
                }
            }
            return true;
        }

        void SetConnectivity(Connectivity c)
        {
            if (_connectivity == c) return;
            _connectivity = c;
            Emit(DcEventId.ConnectivityChanged, 0, 0, null);
        }

        // ── boot 载入 ───────────────────────────────────────────
        async Task<bool> LoadBootAsync()
        {
            ScBootResult b = await ScApi.BootAsync(_since).ConfigureAwait(false);
            if (b == null) return false;
            // 消息子查询失败时不要把「空列表」当成「没有新消息」：保留现有消息与游标，下轮再试
            if (!string.IsNullOrEmpty(b.MessagesError))
            {
                Note("boot messages_error: " + b.MessagesError);
                lock (_lock)
                {
                    foreach (ScChatInfo ci in b.Chats) UpsertChatLocked(ci);
                    _bootLoaded = true;
                }
                Emit(DcEventId.ChatlistChanged, 0, 0, null);
                return false;
            }
            lock (_lock)
            {
                if (b.Me != null)
                {
                    _me = b.Me;
                    _self = MakeSelf(b.Me);
                    _config["me_id"] = _me.Id.ToString(CultureInfo.InvariantCulture);
                }
                foreach (ScUser u in b.Friends)
                {
                    _friendIds.Add((uint)u.Id);
                    var c = new Contact
                    {
                        Id = (uint)u.Id,
                        Addr = u.Username ?? "",
                        AuthName = u.Username ?? "",
                        Name = b.Remarks.ContainsKey(u.Id) ? b.Remarks[u.Id] : "",
                        Avatar = u.Avatar ?? ""
                    };
                    _contacts[c.Id] = c;
                }
                foreach (var kv in b.Remarks) ApplyRemarkLocked(kv.Key, kv.Value);
                foreach (ScChatInfo ci in b.Chats) UpsertChatLocked(ci);
                foreach (ScMsgInfo mi in b.Messages)
                {
                    if (mi.ConvId <= 0) continue;
                    if (HasMsgLocked(mi.Id)) continue;
                    AddMsgLocked(MsgFrom(mi));
                    if (mi.Id > _since) _since = mi.Id;
                }
                _bootLoaded = true;
            }
            Emit(DcEventId.ChatlistChanged, 0, 0, null);
            return true;
        }

        Contact MakeSelf(ScUser u)
        {
            return new Contact
            {
                Id = ContactId.Self,
                Addr = u.Username ?? "",
                Name = u.Username ?? "",
                AuthName = u.Username ?? ""
            };
        }

        void ApplyRemarkLocked(int userId, string remark)
        {
            if (userId <= 0) return;
            Contact c;
            if (!_contacts.TryGetValue((uint)userId, out c))
            {
                c = new Contact { Id = (uint)userId, Addr = "" };
                _contacts[c.Id] = c;
            }
            c.Name = remark ?? "";
        }

        void UpsertChatsLocked(List<ScChatInfo> list)
        {
            foreach (ScChatInfo ci in list) UpsertChatLocked(ci);
        }

        void UpsertChatLocked(ScChatInfo ci)
        {
            if (ci == null || ci.Id <= 0) return;
            Chat c;
            if (!_chats.TryGetValue((uint)ci.Id, out c))
            {
                c = new Chat { Id = (uint)ci.Id };
                _chats[c.Id] = c;
            }
            c.Type = ci.Kind == "group" ? ChatType.Group : ChatType.Single;
            string name = ci.Title;
            if (string.IsNullOrEmpty(name))
                name = !string.IsNullOrEmpty(ci.PeerName) ? ci.PeerName : (ci.Kind == "group" ? ("群聊 " + ci.Id) : ("会话 " + ci.Id));
            c.Name = name;
            if (c.Created == default(DateTime)) c.Created = DateTime.Now;
            c.IsMuted = ci.Muted;
            if (ci.Pinned) c.Visibility = ChatVisibility.Pinned;
            else if (c.Visibility == ChatVisibility.Pinned) c.Visibility = ChatVisibility.Normal;
            c.Blocked = Blocked.Not;
            c.IsProtected = false;
            c.Members.Clear();
            foreach (int mid in ci.MemberIds)
            {
                uint id = (uint)mid;
                if (_me != null && mid == _me.Id) id = ContactId.Self;
                if (!c.Members.Contains(id)) c.Members.Add(id);
                if (id != ContactId.Self && !_contacts.ContainsKey(id))
                {
                    int idx = ci.MemberIds.IndexOf(mid);
                    string uname = idx >= 0 && idx < ci.MemberNames.Count ? ci.MemberNames[idx] : "";
                    _contacts[id] = new Contact { Id = id, Addr = uname, AuthName = uname, Name = "" };
                }
            }
            if (c.Type == ChatType.Group && !c.Members.Contains(ContactId.Self))
                c.Members.Add(ContactId.Self);
            if (c.Type == ChatType.Single && ci.PeerId > 0)
            {
                uint pid = (uint)ci.PeerId;
                if (!c.Members.Contains(pid)) c.Members.Add(pid);
                if (!_contacts.ContainsKey(pid))
                    _contacts[pid] = new Contact { Id = pid, Addr = ci.PeerName ?? "", AuthName = ci.PeerName ?? "", Name = "" };
            }
            _unread[(uint)ci.Id] = ci.Unread;
            if (!_msgs.ContainsKey((uint)ci.Id)) _msgs[(uint)ci.Id] = new List<Msg>();
            string d;
            if (_drafts.TryGetValue((uint)ci.Id, out d)) c.Draft = d;
        }

        // ── 数据对象映射 ─────────────────────────────────────────
        static DateTime ParseTime(string s)
        {
            DateTime dt;
            if (!string.IsNullOrEmpty(s) && DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                return dt;
            }
            return DateTime.MinValue;
        }

        Msg MsgFrom(ScMsgInfo mi)
        {
            bool mine = _me != null && mi.FromId == _me.Id;
            var m = new Msg();
            // Msg.Id 是 uint：SChat 的 msg_id 是 int（正数），直接用
            m.Id = (uint)mi.Id;
            m.ChatId = (uint)mi.ConvId;
            m.FromId = mine ? ContactId.Self : (uint)mi.FromId;
            m.Timestamp = ParseTime(mi.CreatedAt);
            m.SortTime = m.Timestamp;
            m.State = mine ? MsgState.OutDelivered : MsgState.InNoticed;
            m.Text = mi.Text ?? "";
            m.IsEncrypted = false;
            m.IsSigned = false;
            m.IsForwarded = false;
            m.IsInfo = mi.Kind == "system";
            m.QuoteText = mi.QuoteText ?? "";
            m.QuoteMsgId = (uint)(mi.QuoteId > 0 ? mi.QuoteId : 0);
            switch ((mi.Kind ?? "text").ToLowerInvariant())
            {
                case "photo":
                case "image": m.ViewType = ViewType.Image; break;
                case "voice":
                case "audio": m.ViewType = ViewType.Voice; break;
                case "file": m.ViewType = ViewType.File; break;
                case "video": m.ViewType = ViewType.Video; break;
                default: m.ViewType = ViewType.Text; break;
            }
            if (!string.IsNullOrEmpty(mi.FilePath))
            {
                m.File = mi.FilePath;
                m.FileName = mi.FileName ?? "";
                m.FileBytes = mi.FileSize;
                m.FileMime = "";
            }
            // 发言者名字（群聊里气泡上显示）——Contact 表来给
            return m;
        }

        bool HasMsgLocked(int id)
        {
            foreach (var kv in _msgs)
                if (SortedHas(kv.Value, (uint)id)) return true;
            return false;
        }

        Msg FindMsgLocked(int id)
        {
            foreach (var kv in _msgs)
            {
                foreach (Msg m in kv.Value) if (m.Id == (uint)id) return m;
            }
            return null;
        }

        void AddMsgLocked(Msg m)
        {
            List<Msg> list;
            if (!_msgs.TryGetValue(m.ChatId, out list))
            {
                list = new List<Msg>();
                _msgs[m.ChatId] = list;
            }
            // 绝大多数是「按 id 递增」地追加（boot/poll 都是）；只有乱序才排序。
            // 原来每加一条都 Sort 一遍 → O(n² log n)，几百条历史就能把 _lock 占住几秒，
            // 界面线程在 ReloadChats 里等锁 → 打开就卡 5 秒。
            if (list.Count == 0 || list[list.Count - 1].Id <= m.Id) { list.Add(m); return; }
            list.Add(m);
            list.Sort(delegate(Msg a, Msg b) { return a.Id.CompareTo(b.Id); });
        }

        static bool SortedHas(List<Msg> list, uint id)
        {
            int lo = 0, hi = list.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                uint v = list[mid].Id;
                if (v == id) return true;
                if (v < id) lo = mid + 1; else hi = mid - 1;
            }
            return false;
        }

        void RemoveMsgLocked(int id)
        {
            foreach (var kv in _msgs)
            {
                for (int i = kv.Value.Count - 1; i >= 0; i--)
                    if (kv.Value[i].Id == (uint)id) kv.Value.RemoveAt(i);
            }
        }

        // ── 会话 ────────────────────────────────────────────────
        public Chat GetChat(uint id)
        {
            lock (_lock)
            {
                Chat c;
                return _chats.TryGetValue(id, out c) ? c : null;
            }
        }

        public string GetChatName(uint chatId)
        {
            lock (_lock)
            {
                Chat c;
                return _chats.TryGetValue(chatId, out c) ? c.Name : "";
            }
        }

        public string GetChatAvatar(uint chatId) { return ""; }

        Msg LastMsgLocked(uint chatId)
        {
            List<Msg> list;
            if (!_msgs.TryGetValue(chatId, out list) || list.Count == 0) return null;
            return list[list.Count - 1];
        }

        public List<ChatlistItem> GetChatlist(bool archivedOnly, string query)
        {
            lock (_lock)
            {
                var outList = new List<ChatlistItem>();
                foreach (var kv in _chats)
                {
                    Chat c = kv.Value;
                    bool archived = c.Visibility == ChatVisibility.Archived;
                    if (archivedOnly != archived) continue;
                    if (!string.IsNullOrEmpty(query) &&
                        c.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Msg last = LastMsgLocked(c.Id);
                    int u;
                    _unread.TryGetValue(c.Id, out u);
                    outList.Add(new ChatlistItem
                    {
                        ChatId = c.Id,
                        Chat = c,
                        LastMsg = last,
                        LastMsgId = last != null ? last.Id : 0,
                        FreshCount = u
                    });
                }
                outList.Sort(delegate(ChatlistItem a, ChatlistItem b)
                {
                    bool pa = a.Chat.Visibility == ChatVisibility.Pinned;
                    bool pb = b.Chat.Visibility == ChatVisibility.Pinned;
                    if (pa != pb) return pa ? -1 : 1;
                    DateTime ta = a.LastMsg != null ? a.LastMsg.Timestamp : DateTime.MinValue;
                    DateTime tb = b.LastMsg != null ? b.LastMsg.Timestamp : DateTime.MinValue;
                    return tb.CompareTo(ta);
                });
                return outList;
            }
        }

        public bool HasArchivedChats()
        {
            lock (_lock) { return _chats.Values.Any(delegate(Chat c) { return c.Visibility == ChatVisibility.Archived; }); }
        }

        public void AcceptChat(uint chatId) { Emit(DcEventId.ChatModified, (long)chatId, 0, null); }

        public void BlockChat(uint chatId)
        {
            Chat c = GetChat(chatId);
            if (c == null || c.Type == ChatType.Group) return;
            uint peer = 0;
            foreach (uint m in c.Members) if (m != ContactId.Self) { peer = m; break; }
            if (peer == 0) return;
            RunAsync(ScApi.PostActionAsync("block", new Dictionary<string, object> { { "user_id", (int)peer }, { "on", true } }));
            lock (_lock) c.Blocked = Blocked.Manually;
            Emit(DcEventId.ChatModified, (long)chatId, 0, null);
        }

        public void UnblockChat(uint chatId)
        {
            Chat c = GetChat(chatId);
            if (c == null) return;
            uint peer = 0;
            foreach (uint m in c.Members) if (m != ContactId.Self) { peer = m; break; }
            if (peer != 0)
                RunAsync(ScApi.PostActionAsync("block", new Dictionary<string, object> { { "user_id", (int)peer }, { "on", false } }));
            lock (_lock) c.Blocked = Blocked.Not;
            Emit(DcEventId.ChatModified, (long)chatId, 0, null);
        }

        public void DeleteChat(uint chatId)
        {
            RunAsync(ScApi.PostActionAsync("deletechat", new Dictionary<string, object> { { "conv_id", (int)chatId } }));
            lock (_lock)
            {
                _chats.Remove(chatId);
                _msgs.Remove(chatId);
                _unread.Remove(chatId);
            }
            Emit(DcEventId.ChatDeleted, (long)chatId, 0, null);
            Emit(DcEventId.ChatlistChanged, 0, 0, null);
        }

        public void SetChatVisibility(uint chatId, ChatVisibility visibility)
        {
            Chat c = GetChat(chatId);
            if (c == null) return;
            lock (_lock) c.Visibility = visibility;
            if (visibility == ChatVisibility.Pinned)
                RunAsync(ScApi.PostActionAsync("pin", new Dictionary<string, object> { { "conv_id", (int)chatId }, { "on", true } }));
            else if (visibility == ChatVisibility.Normal)
                RunAsync(ScApi.PostActionAsync("pin", new Dictionary<string, object> { { "conv_id", (int)chatId }, { "on", false } }));
            Emit(DcEventId.ChatModified, (long)chatId, 0, null);
            Emit(DcEventId.ChatlistChanged, 0, 0, null);
        }

        public void SetChatMuted(uint chatId, bool muted)
        {
            Chat c = GetChat(chatId);
            if (c != null) lock (_lock) c.IsMuted = muted;
            RunAsync(ScApi.PostActionAsync("mute", new Dictionary<string, object> { { "conv_id", (int)chatId }, { "on", muted } }));
            Emit(DcEventId.ChatModified, (long)chatId, 0, null);
            Emit(DcEventId.ChatlistChanged, 0, 0, null);
        }

        public List<uint> GetChatContacts(uint chatId)
        {
            Chat c = GetChat(chatId);
            return c == null ? new List<uint>() : new List<uint>(c.Members);
        }

        public bool ChatCanSend(uint chatId)
        {
            Chat c = GetChat(chatId);
            return c == null || c.CanSend;
        }

        public bool ChatIsEncrypted(uint chatId) { return false; }

        public void SetDraft(uint chatId, string text)
        {
            lock (_lock)
            {
                _drafts[chatId] = text ?? "";
                Chat c;
                if (_chats.TryGetValue(chatId, out c)) c.Draft = text ?? "";
            }
        }

        public void MarknoticedChat(uint chatId)
        {
            lock (_lock) _unread[chatId] = 0;
            Emit(DcEventId.MsgRead, (long)chatId, 0, null);
            Emit(DcEventId.ChatlistChanged, 0, 0, null);
        }

        public uint CreateGroupChat(bool isProtected, string name)
        {
            int conv = Sync<int>(() => ScApi.GroupCreateAsync(name, ""));
            if (conv <= 0) { Error("创建群聊失败"); return 0; }
            RefreshChatsAsync();
            return (uint)conv;
        }

        public bool IsContactInChat(uint chatId, uint contactId)
        {
            Chat c = GetChat(chatId);
            return c != null && c.Members.Contains(contactId);
        }

        public bool AddContactToChat(uint chatId, uint contactId)
        {
            // SChat 网关目前没有「拉人进群」的 action（只有 group 创建时带 members）
            Error("SChat 暂不支持把联系人加入已有群");
            return false;
        }

        public bool RemoveContactFromChat(uint chatId, uint contactId)
        {
            if (contactId == ContactId.Self)
            {
                RunAsync(ScApi.PostActionAsync("leave", new Dictionary<string, object> { { "conv_id", (int)chatId } }));
                lock (_lock) { _chats.Remove(chatId); _msgs.Remove(chatId); }
                Emit(DcEventId.ChatDeleted, (long)chatId, 0, null);
                Emit(DcEventId.ChatlistChanged, 0, 0, null);
                return true;
            }
            Error("SChat 暂不支持把成员移出群");
            return false;
        }

        public bool SetChatName(uint chatId, string name)
        {
            bool ok = Sync<bool>(() => ScApi.PostActionAsync("rename", new Dictionary<string, object>
            {
                { "conv_id", (int)chatId },
                { "title", name ?? "" }
            }));
            if (ok)
            {
                Chat c = GetChat(chatId);
                if (c != null) lock (_lock) c.Name = name ?? "";
                Emit(DcEventId.ChatModified, (long)chatId, 0, null);
            }
            else Error("改名失败");
            return ok;
        }

        // ── 联系人 ──────────────────────────────────────────────
        public Contact GetContact(uint id)
        {
            lock (_lock)
            {
                if (id == ContactId.Self) return _self ?? (_self = new Contact { Id = ContactId.Self });
                Contact c;
                return _contacts.TryGetValue(id, out c) ? c : null;
            }
        }

        public uint LookupContactIdByAddr(string addr)
        {
            addr = (addr ?? "").Trim();
            if (addr.Length == 0) return 0;
            lock (_lock)
            {
                foreach (var kv in _contacts)
                {
                    if (string.Equals(kv.Value.Addr, addr, StringComparison.OrdinalIgnoreCase)) return kv.Key;
                }
            }
            return 0;
        }

        public uint CreateContact(string name, string addr)
        {
            addr = (addr ?? "").Trim();
            if (addr.Length == 0) return 0;
            uint existing = LookupContactIdByAddr(addr);
            if (existing > 0) return existing;

            // 用 SChat 的 find 找这个用户名
            var found = Sync<List<ScUser>>(() => ScApi.FindAsync(addr));
            ScUser hit = null;
            if (found != null)
            {
                foreach (ScUser u in found)
                    if (string.Equals(u.Username, addr, StringComparison.OrdinalIgnoreCase)) { hit = u; break; }
                if (hit == null && found.Count > 0) hit = found[0];
            }
            if (hit == null) { Error("找不到这个用户"); return 0; }
            lock (_lock)
            {
                _contacts[(uint)hit.Id] = new Contact
                {
                    Id = (uint)hit.Id,
                    Addr = hit.Username ?? addr,
                    AuthName = hit.Username ?? addr,
                    Name = name ?? ""
                };
                _friendIds.Add((uint)hit.Id);
            }
            return (uint)hit.Id;
        }

        /// <summary>是不是真好友（群聊不算；自己算）。</summary>
        public bool IsFriend(uint userId)
        {
            lock (_lock) return userId == ContactId.Self || _friendIds.Contains(userId);
        }

        public List<uint> GetContacts(string query)
        {
            lock (_lock)
            {
                var list = new List<uint>();
                foreach (var kv in _contacts)
                {
                    Contact c = kv.Value;
                    if (c.Id == ContactId.Self) continue;
                    if (!_friendIds.Contains(c.Id)) continue;      // 只在会话里出现过的路人，不算好友
                    if (!string.IsNullOrEmpty(query) &&
                        c.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    list.Add(c.Id);
                }
                list.Sort();
                return list;
            }
        }

        public List<uint> GetBlockedContacts() { return new List<uint>(); }

        public void SetContactName(uint id, string name)
        {
            Contact c = GetContact(id);
            if (c == null) return;
            lock (_lock) c.Name = name ?? "";
            RunAsync(ScApi.PostActionAsync("remark", new Dictionary<string, object>
            {
                { "target", (int)id },
                { "text", name ?? "" }
            }));
            Emit(DcEventId.ContactsChanged, (long)id, 0, null);
        }

        public void BlockContact(uint id, bool block)
        {
            Contact c = GetContact(id);
            if (c != null) lock (_lock) c.Blocked = block;
            RunAsync(ScApi.PostActionAsync("block", new Dictionary<string, object> { { "user_id", (int)id }, { "on", block } }));
            Emit(DcEventId.ContactsChanged, (long)id, 0, null);
        }

        public bool DeleteContact(uint id)
        {
            bool ok = Sync<bool>(() => ScApi.PostActionAsync("unfriend", new Dictionary<string, object> { { "user_id", (int)id } }));
            if (ok) { lock (_lock) { _contacts.Remove(id); _friendIds.Remove(id); } Emit(DcEventId.ContactsChanged, (long)id, 0, null); }
            else Error("删除联系人失败");
            return ok;
        }

        public bool ContactHasKey(uint id) { return false; }
        public string ContactFingerprint(uint id) { return ""; }

        // ── 消息 ────────────────────────────────────────────────
        public Msg GetMsg(uint id)
        {
            lock (_lock) { return FindMsgLocked((int)id); }
        }

        public List<uint> GetChatMsgs(uint chatId)
        {
            lock (_lock)
            {
                List<Msg> list;
                if (!_msgs.TryGetValue(chatId, out list)) return new List<uint>();
                return list.Select(delegate(Msg m) { return m.Id; }).ToList();
            }
        }

        public List<Msg> GetChatMsgObjects(uint chatId)
        {
            lock (_lock)
            {
                List<Msg> list;
                if (!_msgs.TryGetValue(chatId, out list)) return new List<Msg>();
                var copy = new List<Msg>(list);
                copy.Sort(delegate(Msg a, Msg b) { return a.Id.CompareTo(b.Id); });
                return copy;
            }
        }

        public int GetFreshMsgCnt(uint chatId)
        {
            lock (_lock)
            {
                List<Msg> list;
                if (!_msgs.TryGetValue(chatId, out list)) return 0;
                return list.Count(delegate(Msg m) { return m.IsUnread; });
            }
        }

        public List<uint> GetFreshMsgs() { return new List<uint>(); }

        public int GetFreshChatCount()
        {
            lock (_lock)
            {
                int n = 0;
                foreach (var kv in _chats)
                {
                    int u;
                    _unread.TryGetValue(kv.Key, out u);
                    if (u > 0 && !kv.Value.IsMuted && kv.Value.Visibility != ChatVisibility.Archived) n++;
                }
                return n;
            }
        }

        public uint SendTextMsg(uint chatId, string text)
        {
            return SendMsg(chatId, new Msg { Text = text });
        }

        public uint SendMsg(uint chatId, Msg m)
        {
            if (m == null) return 0;
            string text = m.Text ?? "";
            string kindOut = "text";
            string filePath = "";
            string fileName = "";
            long fileSize = 0;
            if (!string.IsNullOrEmpty(m.File))
            {
                // 附件：SChat 的 send 要 file_path（上传后的 /dl/blob/N）。
                // 目前先按文件名发一条文本占位，等上传链路接上再换。
                fileName = m.FileName ?? m.File;
                if (text.Length == 0) text = "[附件] " + fileName;
            }
            if (m.ViewType == ViewType.Image) kindOut = "image";
            else if (m.ViewType == ViewType.Voice || m.ViewType == ViewType.Audio) kindOut = "voice";
            else if (m.ViewType == ViewType.File) kindOut = "file";
            if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(m.File)) return 0;

            ScSendResult r = Sync<ScSendResult>(() =>
                ScApi.SendAsync((int)chatId, kindOut, text, filePath, fileName, fileSize, (int)m.QuoteMsgId));
            if (r == null || !r.Ok)
            {
                Error((r != null && !string.IsNullOrEmpty(r.Error)) ? r.Error : "发送失败");
                return 0;
            }
            try { Sync<bool>(() => PollOnceAsync(CancellationToken.None)); } catch { }
            Emit(DcEventId.MsgsChanged, (long)chatId, r.MsgId, null);
            return (uint)r.MsgId;
        }

        /// <summary>发附件（图片/文件）：filePath 是上传拿到的 /dl/blob/N。</summary>
        public uint SendMedia(uint chatId, string kind, string filePath, string fileName, long fileSize)
        {
            ScSendResult r = Sync<ScSendResult>(() =>
                ScApi.SendAsync((int)chatId, kind ?? "file", "", filePath, fileName, fileSize, 0));
            if (r == null || !r.Ok)
            {
                Error((r != null && !string.IsNullOrEmpty(r.Error)) ? r.Error : "发送失败");
                return 0;
            }
            try { Sync<bool>(() => PollOnceAsync(CancellationToken.None)); } catch { }
            Emit(DcEventId.MsgsChanged, (long)chatId, r.MsgId, null);
            return (uint)r.MsgId;
        }

        public void MarkseenMsgs(IList<uint> msgIds)
        {
            if (msgIds == null || msgIds.Count == 0) return;
            var chats = new HashSet<uint>();
            lock (_lock)
            {
                foreach (uint id in msgIds)
                {
                    Msg m = FindMsgLocked((int)id);
                    if (m == null) continue;
                    if (m.State == MsgState.InFresh || m.State == MsgState.InNoticed)
                    {
                        m.State = MsgState.InSeen;
                        chats.Add(m.ChatId);
                    }
                }
                foreach (uint cid in chats) _unread[cid] = 0;
            }
            foreach (uint cid in chats)
            {
                RunAsync(ScApi.PostActionAsync("read", new Dictionary<string, object> { { "conv_id", (int)cid } }));
            }
            Emit(DcEventId.MsgRead, 0, 0, null);
            Emit(DcEventId.ChatlistChanged, 0, 0, null);
        }

        public void DeleteMsgs(IList<uint> msgIds) { DeleteMsgsCore(msgIds); }
        public void DeleteMsgsForAll(IList<uint> msgIds) { DeleteMsgsCore(msgIds); }

        void DeleteMsgsCore(IList<uint> msgIds)
        {
            if (msgIds == null) return;
            foreach (uint id in msgIds)
            {
                bool ok = Sync<bool>(() => ScApi.PostActionAsync("recall", new Dictionary<string, object> { { "msg_id", (int)id } }));
                if (ok) lock (_lock) RemoveMsgLocked((int)id);
            }
            Emit(DcEventId.MsgDeleted, 0, 0, null);
            Emit(DcEventId.MsgsChanged, 0, 0, null);
        }

        public bool SendEdit(uint msgId, string newText) { return false; }
        public bool SendReaction(uint msgId, string reaction) { return false; }
        public void ForwardMsgs(IList<uint> msgIds, uint toChatId) { }
        public void ResendMsg(uint msgId) { }

        public int PendingJobCount { get { return 0; } }

        // ── 附件 / blob ─────────────────────────────────────────
        public string SaveBlob(string suggestedName, byte[] data)
        {
            string name = SanitizeName(suggestedName);
            try
            {
                File.WriteAllBytes(Path.Combine(_blobDir, name), data ?? new byte[0]);
            }
            catch (Exception ex) { Error("保存附件失败: " + ex.Message); }
            return name;
        }

        static string SanitizeName(string s)
        {
            if (string.IsNullOrEmpty(s)) s = "file";
            s = Path.GetFileName(s);
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        public string BlobPath(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            return Path.Combine(_blobDir, Path.GetFileName(name));
        }

        // ── SecureJoin / QR（SChat 没有这套，给空实现）──────────
        public string GetSecurejoinQr(uint chatId) { return ""; }

        public QrInfo CheckQr(string qr)
        {
            var info = new QrInfo();
            string s = (qr ?? "").Trim();
            if (s.Length == 0) { info.State = QrInfo.Error; info.Text1 = "空二维码"; return info; }
            if (s.StartsWith("u:")) { info.State = QrInfo.Addr; info.Address = s.Substring(2).Trim(); return info; }
            info.State = QrInfo.Addr;
            info.Address = s;
            return info;
        }

        public uint JoinSecurejoin(string qr) { return 0; }

        // ── 小工具 ──────────────────────────────────────────────
        void Note(string s) { Info(s); }

        void Info(string s) { Emit(DcEventId.Info, 0, 0, s); }
        void Warn(string s) { Emit(DcEventId.Warning, 0, 0, s); }
        void Error(string s) { Emit(DcEventId.Error, 0, 0, s); }

        void Emit(DcEventId id, long data1, long data2, string text)
        {
            Action<DcEvent> h = Event;
            if (h == null) return;
            try { h(new DcEvent(id, data1, data2, text)); }
            catch { }
        }

        void RunAsync(Task task)
        {
            Task.Run(async delegate
            {
                try { await task.ConfigureAwait(false); }
                catch (Exception ex) { Note("async: " + ex.Message); }
            });
        }

        static T Sync<T>(Func<Task<T>> f)
        {
            try { return Task.Run(f).GetAwaiter().GetResult(); }
            catch (Exception ex) { return default(T); }
        }

        void RefreshChatsAsync()
        {
            var list = Sync<List<ScChatInfo>>(() => ScApi.ChatsAsync());
            if (list == null) return;
            lock (_lock) UpsertChatsLocked(list);
            Emit(DcEventId.ChatlistChanged, 0, 0, null);
        }

        // ── 兼容老接口 ──────────────────────────────────────────
        public uint GetChatIdByContactId(uint contactId)
        {
            lock (_lock)
            {
                foreach (var kv in _chats)
                    if (kv.Value.Type == ChatType.Single && kv.Value.Members.Contains(contactId)) return kv.Key;
            }
            return 0;
        }

        public uint CreateChatByContactId(uint contactId)
        {
            if (contactId == 0) return 0;
            int conv = Sync<int>(() => ScApi.StartAsync((int)contactId));
            if (conv <= 0) { Error("打开会话失败"); return 0; }
            RefreshChatsAsync();
            return (uint)conv;
        }
    }
}
