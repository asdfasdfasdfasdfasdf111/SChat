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

// Incoming messages as toasts, one per chat, replaced rather than stacked. They are raised
// by the running app - in the foreground, in the always-on mode, or by the periodic
// background wake-up (Platform/BackgroundWork.cs).
using System;
using DeltaChat.Core.Model;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace DeltaChat.W10M.Platform
{
    public static class Toasts
    {
        public static void Show(uint chatId, string who, string body, bool sound)
        {
            try
            {
                var xml = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText02);
                var texts = xml.GetElementsByTagName("text");
                texts[0].AppendChild(xml.CreateTextNode(who ?? ""));
                texts[1].AppendChild(xml.CreateTextNode(body ?? ""));

                var toastNode = (XmlElement)xml.SelectSingleNode("/toast");
                if (toastNode != null) toastNode.SetAttribute("launch", "chat=" + chatId);
                if (!sound)
                {
                    var audio = xml.CreateElement("audio");
                    audio.SetAttribute("silent", "true");
                    if (toastNode != null) toastNode.AppendChild(audio);
                }
                var toast = new ToastNotification(xml);
                toast.Tag = TagFor(chatId);
                ToastNotificationManager.CreateToastNotifier().Show(toast);
            }
            catch (Exception) { }
        }

        public static void Clear(uint chatId)
        {
            try { ToastNotificationManager.History.Remove(TagFor(chatId)); }
            catch (Exception) { }
        }

        public static void ClearAll()
        {
            try { ToastNotificationManager.History.Clear(); }
            catch (Exception) { }
        }

        static string TagFor(uint chatId) { return chatId.ToString(); }

        /// <summary>The text, or the kind of attachment when there is none.</summary>
        public static string Preview(Msg m)
        {
            if (m == null) return "";
            if (m.IsSetupMessage) return Strings.Get("PreviewSetupMessage");
            string text = (m.Text ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            if (m.HasFile)
            {
                string kind;
                switch (m.ViewType)
                {
                    case ViewType.Image: case ViewType.Gif: kind = Strings.Get("PreviewImage"); break;
                    case ViewType.Sticker: kind = Strings.Get("PreviewSticker"); break;
                    case ViewType.Voice: kind = Strings.Get("PreviewVoice"); break;
                    case ViewType.Audio: kind = Strings.Get("PreviewAudio"); break;
                    case ViewType.Video: kind = Strings.Get("PreviewVideo"); break;
                    default: kind = Strings.Get("PreviewFile") + (m.FileName != null ? " " + m.FileName : ""); break;
                }
                return text.Length > 0 ? kind + " – " + text : kind;
            }
            return text;
        }
    }
}
