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

// What the lists bind to: a row of the chat list and a message bubble, each a flat set of
// properties computed once from the context's objects so that XAML needs no converters
// that reach back into the library.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using DeltaChat.Core;
using DeltaChat.Core.Model;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace DeltaChat.W10M.Platform
{
    public class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        // An empty name means "everything"; null is not allowed across the WinRT boundary.
        protected void Changed(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name ?? string.Empty));
        }
    }

    public sealed class ChatRow : Observable
    {
        public uint ChatId { get; private set; }
        public string Title { get; private set; }
        public string Preview { get; private set; }
        public DateTime Time { get; private set; }
        public int UnreadCount { get; private set; }
        public bool HasUnread { get { return UnreadCount > 0; } }
        public bool IsRequest { get; private set; }
        public bool IsGroup { get; private set; }
        public bool IsProtected { get; private set; }
        public bool IsMuted { get; private set; }
        public bool IsBlocked { get; private set; }
        public bool IsPinned { get; private set; }
        public string Initial { get; private set; }
        public Brush AvatarBrush { get; private set; }
        public ImageSource AvatarImage { get; private set; }
        public bool HasAvatarImage { get { return AvatarImage != null; } }

        public static ChatRow From(DcContext ctx, ChatlistItem item)
        {
            var r = new ChatRow();
            r.Update(ctx, item);
            return r;
        }

        public void Update(DcContext ctx, ChatlistItem item)
        {
            ChatId = item.ChatId;
            Title = ctx.GetChatName(item.ChatId);
            IsRequest = item.Chat.IsContactRequest;
            IsGroup = item.Chat.IsGroup;
            IsProtected = item.Chat.IsProtected;
            IsMuted = item.Chat.IsMuted;
            IsBlocked = item.Chat.Blocked == Blocked.Manually;
            IsPinned = item.Chat.Visibility == ChatVisibility.Pinned;
            UnreadCount = item.FreshCount;
            Msg m = item.LastMsg;
            if (m != null)
            {
                string who = "";
                if (IsGroup && !m.IsInfo)
                {
                    if (m.IsOutgoing) who = Strings.Get("You") + ": ";
                    else { var c = ctx.GetContact(m.FromId); if (c != null) who = c.DisplayName + ": "; }
                }
                Preview = who + Toasts.Preview(m);
                Time = m.Timestamp;
            }
            else
            {
                Preview = IsRequest ? Strings.Get("ContactRequest") : "";
                Time = item.Chat.Created;
            }
            Initial = Avatars.InitialOf(Title);
            AvatarBrush = Avatars.BrushFor(Title);
            AvatarImage = Avatars.Load(ctx, ctx.GetChatAvatar(item.ChatId));
            Changed(null);
        }
    }

    public sealed class MessageRow : Observable
    {
        public uint MsgId { get; private set; }
        public Msg Msg { get; private set; }
        public bool Out { get; private set; }
        public bool IsInfo { get; private set; }
        public bool ShowSender { get; private set; }
        public string SenderName { get; private set; }
        public string Body { get; private set; }
        public bool HasBody { get { return !string.IsNullOrEmpty(Body); } }
        public string Quote { get; private set; }
        public bool HasQuote { get { return !string.IsNullOrEmpty(Quote); } }
        public DateTime Time { get; private set; }
        public string StateGlyph { get; private set; }
        public bool IsEncrypted { get; private set; }
        public bool IsFailed { get; private set; }
        public string Error { get; private set; }
        public bool HasImage { get; private set; }
        public ImageSource Image { get; private set; }
        public bool HasFile { get; private set; }
        public string FileLabel { get; private set; }
        // Voice and audio messages play in the app; the bubble shows a play/pause control
        // instead of the generic file icon.
        public bool IsAudio { get; private set; }
        public bool HasPlainFile { get { return HasFile && !IsAudio; } }
        bool _playing;
        public bool IsPlaying { get { return _playing; } set { if (_playing != value) { _playing = value; Changed("IsPlaying"); Changed("PlayGlyph"); } } }
        public string PlayGlyph { get { return _playing ? "" : ""; } }   // pause / play (Segoe MDL2)
        public string Reactions { get; private set; }
        public bool HasReactions { get { return !string.IsNullOrEmpty(Reactions); } }
        public bool IsSetupMessage { get; private set; }
        public bool IsForwarded { get; private set; }

        public static MessageRow From(DcContext ctx, Msg m, bool inGroup)
        {
            var r = new MessageRow();
            r.Update(ctx, m, inGroup);
            return r;
        }

        // Milliseconds as m:ss, for a voice/audio length.
        public static string FormatDuration(int ms)
        {
            int total = (ms + 500) / 1000;
            return (total / 60) + ":" + (total % 60).ToString("00");
        }

        public void Update(DcContext ctx, Msg m, bool inGroup)
        {
            Msg = m;
            MsgId = m.Id;
            Out = m.IsOutgoing;
            IsInfo = m.IsInfo;
            IsSetupMessage = m.IsSetupMessage;
            IsForwarded = m.IsForwarded;
            ShowSender = inGroup && !m.IsOutgoing && !m.IsInfo;
            if (ShowSender)
            {
                var c = ctx.GetContact(m.FromId);
                SenderName = c == null ? "" : c.DisplayName;
            }
            Body = m.Text ?? "";
            Quote = m.QuoteText;
            Time = m.Timestamp;
            IsEncrypted = m.IsEncrypted;
            IsFailed = m.State == MsgState.OutFailed;
            Error = m.Error;
            switch (m.State)
            {
                case MsgState.OutPending: StateGlyph = ""; break;         // clock
                case MsgState.OutDelivered: StateGlyph = ""; break;       // check
                case MsgState.OutMdnRcvd: StateGlyph = ""; break;   // two checks: read
                case MsgState.OutFailed: StateGlyph = ""; break;          // error
                default: StateGlyph = ""; break;
            }
            HasFile = m.HasFile && !m.IsSetupMessage;
            IsAudio = HasFile && (m.ViewType == ViewType.Voice || m.ViewType == ViewType.Audio);
            IsPlaying = false;
            HasImage = false;
            Image = null;
            if (HasFile && (m.ViewType == ViewType.Image || m.ViewType == ViewType.Gif || m.ViewType == ViewType.Sticker))
            {
                Image = Avatars.Load(ctx, m.File);
                HasImage = Image != null;
            }
            if (HasFile)
            {
                string size = m.FileBytes > 1024 * 1024 ? (m.FileBytes / (1024.0 * 1024)).ToString("0.0") + " MB"
                    : m.FileBytes > 1024 ? (m.FileBytes / 1024) + " KB" : m.FileBytes + " B";
                string kind;
                switch (m.ViewType)
                {
                    case ViewType.Voice: kind = Strings.Get("PreviewVoice"); break;
                    case ViewType.Audio: kind = Strings.Get("PreviewAudio"); break;
                    case ViewType.Video: kind = Strings.Get("PreviewVideo"); break;
                    default: kind = ""; break;
                }
                // Voice/audio: show the kind and how long it plays; a file name is not useful.
                if (IsAudio)
                    FileLabel = (kind.Length > 0 ? kind : Strings.Get("PreviewAudio")) + (m.Duration > 0 ? " · " + FormatDuration(m.Duration) : "");
                else
                    FileLabel = (kind.Length > 0 ? kind + " · " : "") + (m.FileName ?? m.File) + " (" + size + ")";
            }
            if (m.Reactions != null && m.Reactions.Count > 0)
            {
                var counts = new Dictionary<string, int>();
                foreach (var kv in m.Reactions)
                {
                    int n;
                    counts.TryGetValue(kv.Value, out n);
                    counts[kv.Value] = n + 1;
                }
                var sb = new StringBuilder();
                foreach (var kv in counts)
                {
                    if (sb.Length > 0) sb.Append("  ");
                    sb.Append(kv.Key);
                    if (kv.Value > 1) sb.Append(' ').Append(kv.Value);
                }
                Reactions = sb.ToString();
            }
            else Reactions = "";
            Changed(null);
        }
    }

    /// <summary>Round coloured initials, and pictures from the blob directory.</summary>
    public static class Avatars
    {
        static readonly string[] Palette = { "#FF2A9D8F", "#FFE76F51", "#FF264653", "#FFE9A23B", "#FF6A4C93", "#FF1982C4", "#FF8AC926", "#FFC1121F" };
        static readonly Dictionary<string, WeakReference<BitmapImage>> cache = new Dictionary<string, WeakReference<BitmapImage>>();

        public static string InitialOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            foreach (char c in name)
                if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
            return name.Substring(0, 1);
        }

        public static Brush BrushFor(string name)
        {
            int h = 0;
            foreach (char c in name ?? "") h = h * 31 + c;
            string hex = Palette[(h & 0x7FFFFFFF) % Palette.Length];
            byte a = Convert.ToByte(hex.Substring(1, 2), 16), r = Convert.ToByte(hex.Substring(3, 2), 16),
                 g = Convert.ToByte(hex.Substring(5, 2), 16), b = Convert.ToByte(hex.Substring(7, 2), 16);
            return new SolidColorBrush(Windows.UI.Color.FromArgb(a, r, g, b));
        }

        public static ImageSource Load(DcContext ctx, string blob)
        {
            if (string.IsNullOrEmpty(blob)) return null;
            string path = ctx.BlobPath(blob);
            try
            {
                if (!File.Exists(path)) return null;
                WeakReference<BitmapImage> wr;
                BitmapImage img;
                if (cache.TryGetValue(path, out wr) && wr.TryGetTarget(out img)) return img;
                img = new BitmapImage();
                // Decode small: a chat is a scrolling list on a phone with little memory.
                img.DecodePixelWidth = 480;
                // Feed the bytes as a stream rather than a file:// Uri. A Uri built from a
                // LocalState path fails to load in a UWP app when the name has spaces or
                // non-ASCII characters - which user-picked (sent) images keep, unlike the
                // hash-named blobs of received images - so sent pictures showed blank.
                byte[] bytes = File.ReadAllBytes(path);
                // Do NOT wrap this in a using: disposing the AsStreamForWrite() wrapper also
                // disposes the InMemoryRandomAccessStream, leaving SetSource a dead stream
                // (which is why images loaded blank). Write, flush, rewind, hand it over.
                var stream = new InMemoryRandomAccessStream();
                Stream w = stream.AsStreamForWrite();
                w.Write(bytes, 0, bytes.Length);
                w.Flush();
                stream.Seek(0);
                img.SetSource(stream);
                cache[path] = new WeakReference<BitmapImage>(img);
                return img;
            }
            catch (Exception ex) { Session.Note("Could not show image " + blob + ": " + ex.Message); return null; }
        }
    }
}
