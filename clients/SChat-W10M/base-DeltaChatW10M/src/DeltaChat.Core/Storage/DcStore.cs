// DeltaChat for Windows 10 Mobile - a Delta Chat client built on the Miranda NG DeltaChat protocol.
// Copyright (C) 2026
//
// This program is free software; you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation; either version 2 of the License, or (at your option) any later
// version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program; see the LICENSE file. If not, see <https://www.gnu.org/licenses/>.

// Where deltachat-core has SQLite, this has JSON files under the data directory: one per
// table, messages one file per chat, attachments and keys as files in blobs/. Everything
// is held in memory and written back when it changes, coalesced so that a burst of
// incoming messages is one write per file, not one per message. A file is written to a
// temporary name and renamed into place, so a phone losing power mid-write keeps the
// previous version.
//
// All access goes through the owner's lock (DcContext.Sync); the store itself does not
// synchronise.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeltaChat.Core.Model;

namespace DeltaChat.Core.Storage
{
    public sealed class DcStore
    {
        public readonly string Dir;
        public readonly string BlobDir;

        public Dictionary<string, string> Config = new Dictionary<string, string>();
        public Dictionary<uint, Contact> Contacts = new Dictionary<uint, Contact>();
        public Dictionary<uint, Chat> Chats = new Dictionary<uint, Chat>();
        public Dictionary<uint, List<Msg>> MsgsByChat = new Dictionary<uint, List<Msg>>();
        public Dictionary<uint, Msg> Msgs = new Dictionary<uint, Msg>();
        public Dictionary<string, Peerstate> Peerstates = new Dictionary<string, Peerstate>(StringComparer.OrdinalIgnoreCase);
        public List<Token> Tokens = new List<Token>();
        public List<SmtpJob> SmtpJobs = new List<SmtpJob>();

        readonly Dictionary<string, uint> byRfcMsgId = new Dictionary<string, uint>(StringComparer.Ordinal);
        readonly HashSet<string> dirty = new HashSet<string>();
        readonly object saveLock = new object();
        Timer saveTimer;
        public Action<string> Log;

        public DcStore(string dir)
        {
            Dir = dir;
            BlobDir = Path.Combine(dir, "blobs");
        }

        // ---------------------------------------------------------------- load
        public void Load()
        {
            Directory.CreateDirectory(Dir);
            Directory.CreateDirectory(BlobDir);
            Directory.CreateDirectory(Path.Combine(Dir, "msgs"));

            Config = new Dictionary<string, string>();
            Dictionary<string, object> cfg = ReadObject("config.json");
            if (cfg != null) foreach (KeyValuePair<string, object> kv in cfg) if (kv.Value is string) Config[kv.Key] = (string)kv.Value;
            Contacts = new Dictionary<uint, Contact>();
            foreach (Dictionary<string, object> o in ReadList("contacts.json")) { Contact c = JsonModel.Contact(o); Contacts[c.Id] = c; }
            Chats = new Dictionary<uint, Chat>();
            foreach (Dictionary<string, object> o in ReadList("chats.json")) { Chat c = JsonModel.Chat(o); Chats[c.Id] = c; }
            Peerstates = new Dictionary<string, Peerstate>(StringComparer.OrdinalIgnoreCase);
            foreach (Dictionary<string, object> o in ReadList("peerstates.json")) { Peerstate p = JsonModel.Peerstate(o); Peerstates[p.Addr] = p; }
            Tokens = new List<Token>();
            foreach (Dictionary<string, object> o in ReadList("tokens.json")) Tokens.Add(JsonModel.Token(o));
            SmtpJobs = new List<SmtpJob>();
            foreach (Dictionary<string, object> o in ReadList("smtp_jobs.json")) SmtpJobs.Add(JsonModel.SmtpJob(o));

            MsgsByChat = new Dictionary<uint, List<Msg>>();
            Msgs = new Dictionary<uint, Msg>();
            byRfcMsgId.Clear();
            foreach (Chat c in Chats.Values)
            {
                List<Msg> list = new List<Msg>();
                foreach (Dictionary<string, object> o in ReadList(MsgFile(c.Id))) list.Add(JsonModel.Msg(o));
                MsgsByChat[c.Id] = list;
                foreach (Msg m in list) Index(m);
            }
            // Messages of the trash chat (deleted locally, remembered so a server copy
            // is not downloaded again).
            List<Msg> trash = new List<Msg>();
            foreach (Dictionary<string, object> o in ReadList(MsgFile(ChatId.Trash))) trash.Add(JsonModel.Msg(o));
            MsgsByChat[ChatId.Trash] = trash;
            foreach (Msg m in trash) Index(m);

            EnsureSpecialContacts();
        }

        void EnsureSpecialContacts()
        {
            if (!Contacts.ContainsKey(ContactId.Self))
            {
                Contacts[ContactId.Self] = new Contact { Id = ContactId.Self, Addr = "", Name = "", Origin = ContactOrigin.Internal };
                MarkDirty("contacts.json");
            }
            if (!Contacts.ContainsKey(ContactId.Info))
            {
                Contacts[ContactId.Info] = new Contact { Id = ContactId.Info, Addr = "info@localhost", Name = "Info", Origin = ContactOrigin.Internal };
                MarkDirty("contacts.json");
            }
            if (!Contacts.ContainsKey(ContactId.Device))
            {
                Contacts[ContactId.Device] = new Contact { Id = ContactId.Device, Addr = "device@localhost", Name = "Device Messages", Origin = ContactOrigin.Internal };
                MarkDirty("contacts.json");
            }
        }

        void Index(Msg m)
        {
            Msgs[m.Id] = m;
            if (!string.IsNullOrEmpty(m.RfcMsgId)) byRfcMsgId[m.RfcMsgId] = m.Id;
        }

        static string MsgFile(uint chatId) { return Path.Combine("msgs", chatId + ".json"); }

        object Read(string name)
        {
            string path = Path.Combine(Dir, name);
            try
            {
                if (!File.Exists(path)) return null;
                string json = File.ReadAllText(path, Encoding.UTF8);
                return Json.Parse(json);
            }
            catch (Exception e)
            {
                if (Log != null) Log("store: could not read " + name + ": " + e.GetBaseException());
                return null;
            }
        }

        Dictionary<string, object> ReadObject(string name) { return Read(name) as Dictionary<string, object>; }

        List<Dictionary<string, object>> ReadList(string name)
        {
            List<Dictionary<string, object>> r = new List<Dictionary<string, object>>();
            List<object> list = Read(name) as List<object>;
            if (list != null) foreach (object o in list) { Dictionary<string, object> d = o as Dictionary<string, object>; if (d != null) r.Add(d); }
            return r;
        }

        // ------------------------------------------------------------- config
        public string GetConfig(string key)
        {
            string v;
            return Config.TryGetValue(key, out v) ? v : null;
        }

        public void SetConfig(string key, string value)
        {
            if (value == null) Config.Remove(key);
            else Config[key] = value;
            MarkDirty("config.json");
        }

        // ---------------------------------------------------------------- ids
        uint NextId(string counter)
        {
            uint n;
            string s = GetConfig(counter);
            if (s == null || !uint.TryParse(s, out n)) n = 9;         // above the special ids
            n++;
            SetConfig(counter, n.ToString());
            return n;
        }

        public uint NextContactId() { return NextId("_next_contact_id"); }
        public uint NextChatId() { return NextId("_next_chat_id"); }
        public uint NextMsgId() { return NextId("_next_msg_id"); }
        public uint NextJobId() { return NextId("_next_job_id"); }

        // ------------------------------------------------------------ objects
        public void PutContact(Contact c) { Contacts[c.Id] = c; MarkDirty("contacts.json"); }
        public void RemoveContact(uint id) { Contacts.Remove(id); MarkDirty("contacts.json"); }
        public void PutChat(Chat c)
        {
            Chats[c.Id] = c;
            if (!MsgsByChat.ContainsKey(c.Id)) MsgsByChat[c.Id] = new List<Msg>();
            MarkDirty("chats.json");
        }
        public void PutPeerstate(Peerstate p) { Peerstates[p.Addr] = p; MarkDirty("peerstates.json"); }
        public void TokensChanged() { MarkDirty("tokens.json"); }
        public void JobsChanged() { MarkDirty("smtp_jobs.json"); }

        public Peerstate GetPeerstate(string addr)
        {
            Peerstate p;
            return addr != null && Peerstates.TryGetValue(addr, out p) ? p : null;
        }

        public List<Msg> ChatMsgs(uint chatId)
        {
            List<Msg> list;
            if (!MsgsByChat.TryGetValue(chatId, out list)) MsgsByChat[chatId] = list = new List<Msg>();
            return list;
        }

        public void AddMsg(Msg m)
        {
            List<Msg> list = ChatMsgs(m.ChatId);
            // A message that arrives now sorts after what is already there, even if its
            // Date header is a little older (clock skew, second precision); only something
            // clearly from the past keeps its own place. deltachat-core's sort_timestamp.
            if (list.Count > 0 && m.SortTime == DateTime.MinValue)
            {
                DateTime last = list[list.Count - 1].Sort;
                if (m.Timestamp < last && m.Timestamp > last.AddHours(-24)) m.SortTime = last.AddMilliseconds(1);
            }
            int i = list.Count;
            while (i > 0 && list[i - 1].Sort > m.Sort) i--;
            list.Insert(i, m);
            Index(m);
            MarkDirty(MsgFile(m.ChatId));
        }

        public void MsgChanged(Msg m) { MarkDirty(MsgFile(m.ChatId)); }

        public void MoveMsg(Msg m, uint toChat)
        {
            ChatMsgs(m.ChatId).Remove(m);
            MarkDirty(MsgFile(m.ChatId));
            m.ChatId = toChat;
            AddMsg(m);
        }

        public void RemoveMsg(Msg m)
        {
            ChatMsgs(m.ChatId).Remove(m);
            Msgs.Remove(m.Id);
            if (!string.IsNullOrEmpty(m.RfcMsgId)) byRfcMsgId.Remove(m.RfcMsgId);
            MarkDirty(MsgFile(m.ChatId));
        }

        public void RemoveChat(Chat c)
        {
            List<Msg> list = ChatMsgs(c.Id);
            foreach (Msg m in list)
            {
                Msgs.Remove(m.Id);
                if (!string.IsNullOrEmpty(m.RfcMsgId)) byRfcMsgId.Remove(m.RfcMsgId);
            }
            MsgsByChat.Remove(c.Id);
            Chats.Remove(c.Id);
            MarkDirty("chats.json");
            string path = Path.Combine(Dir, MsgFile(c.Id));
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
        }

        public Msg GetMsg(uint id)
        {
            Msg m;
            return Msgs.TryGetValue(id, out m) ? m : null;
        }

        public Msg FindByRfcMsgId(string mid)
        {
            uint id;
            if (string.IsNullOrEmpty(mid) || !byRfcMsgId.TryGetValue(mid, out id)) return null;
            return GetMsg(id);
        }

        public void ReindexRfcMsgId(Msg m) { if (!string.IsNullOrEmpty(m.RfcMsgId)) byRfcMsgId[m.RfcMsgId] = m.Id; }

        // -------------------------------------------------------------- blobs
        public string BlobPath(string name) { return Path.Combine(BlobDir, name); }

        // Stores bytes under a unique name derived from the suggested one.
        public string WriteBlob(string suggestedName, byte[] data)
        {
            string safe = SafeName(suggestedName);
            string name = safe;
            int n = 1;
            while (File.Exists(BlobPath(name)))
            {
                string ext = Path.GetExtension(safe);
                string stem = safe.Substring(0, safe.Length - ext.Length);
                name = stem + "-" + (n++) + ext;
            }
            File.WriteAllBytes(BlobPath(name), data);
            return name;
        }

        public byte[] ReadBlob(string name)
        {
            try { return File.ReadAllBytes(BlobPath(name)); }
            catch (Exception) { return null; }
        }

        public void DeleteBlob(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            try { File.Delete(BlobPath(name)); } catch (Exception) { }
        }

        public static string SafeName(string name)
        {
            if (string.IsNullOrEmpty(name)) name = "file";
            name = Path.GetFileName(name.Replace('\\', '/'));
            StringBuilder sb = new StringBuilder();
            foreach (char c in name)
            {
                if (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_' || c == ' ') sb.Append(c);
                else sb.Append('_');
            }
            string s = sb.ToString().Trim();
            if (s.Length == 0 || s == "." || s == "..") s = "file";
            if (s.Length > 80) s = s.Substring(s.Length - 80);
            return s;
        }

        // --------------------------------------------------------------- save
        public void MarkDirty(string file)
        {
            lock (saveLock)
            {
                dirty.Add(file);
                if (saveTimer == null) saveTimer = new Timer(_ => Flush(), null, 700, Timeout.Infinite);
                else saveTimer.Change(700, Timeout.Infinite);
            }
        }

        // Writes everything that changed. Safe to call from any thread; callers that
        // mutate collections concurrently must hold the context lock while doing so, and
        // Flush takes the same lock via FlushUnder.
        public Action<Action> FlushUnder;

        public void Flush()
        {
            if (FlushUnder != null) FlushUnder(FlushNow);
            else FlushNow();
        }

        void FlushNow()
        {
            List<string> files;
            lock (saveLock)
            {
                if (dirty.Count == 0) return;
                files = new List<string>(dirty);
                dirty.Clear();
            }
            foreach (string f in files)
            {
                try { WriteFile(f); }
                catch (Exception e)
                {
                    if (Log != null) Log("store: could not write " + f + ": " + e.GetBaseException());
                    lock (saveLock) dirty.Add(f);
                }
            }
        }

        void WriteFile(string f)
        {
            object data;
            switch (f)
            {
                case "config.json":
                    {
                        Dictionary<string, object> o = new Dictionary<string, object>();
                        foreach (KeyValuePair<string, string> kv in Config) o[kv.Key] = kv.Value;
                        data = o;
                        break;
                    }
                case "contacts.json": { List<object> l = new List<object>(); foreach (Contact c in Contacts.Values) l.Add(JsonModel.Of(c)); data = l; break; }
                case "chats.json": { List<object> l = new List<object>(); foreach (Chat c in Chats.Values) l.Add(JsonModel.Of(c)); data = l; break; }
                case "peerstates.json": { List<object> l = new List<object>(); foreach (Peerstate p in Peerstates.Values) l.Add(JsonModel.Of(p)); data = l; break; }
                case "tokens.json": { List<object> l = new List<object>(); foreach (Token t in Tokens) l.Add(JsonModel.Of(t)); data = l; break; }
                case "smtp_jobs.json": { List<object> l = new List<object>(); foreach (SmtpJob j in SmtpJobs) l.Add(JsonModel.Of(j)); data = l; break; }
                default:
                    {
                        string stem = Path.GetFileNameWithoutExtension(f);
                        uint chatId;
                        if (!f.StartsWith("msgs", StringComparison.Ordinal) || !uint.TryParse(stem, out chatId)) return;
                        List<Msg> list;
                        if (!MsgsByChat.TryGetValue(chatId, out list)) return;
                        List<object> l = new List<object>();
                        foreach (Msg m in list) l.Add(JsonModel.Of(m));
                        data = l;
                        break;
                    }
            }
            string json = Json.Serialize(data);
            string path = Path.Combine(Dir, f);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        // Removes everything: used when the account is deleted.
        public void Wipe()
        {
            try { Directory.Delete(Dir, true); } catch (Exception) { }
        }
    }
}
