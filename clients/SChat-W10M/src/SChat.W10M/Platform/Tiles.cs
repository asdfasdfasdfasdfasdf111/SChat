// SChat for Windows 10 Mobile - a SChat client built on the Miranda NG SChat protocol.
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

// The number on the tile and the lock screen: how many chats have fresh messages,
// counting only chats that are neither muted, archived nor requests (the same filter
// as dc_get_fresh_msgs). One chat with ten unread messages counts as one.
using System;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace SChat.W10M.Platform
{
    public static class Tiles
    {
        static int _last = -1;

        public static void UpdateBadge()
        {
            // 数字没变就别碰磁贴 API（每次 CreateBadgeUpdaterForApplication 都要过一次 WinRT，
            // 在开机那一帧连续调会看得见卡）；真变了也丢到后台线程去做。
            int n = 0;
            try { n = Session.HasContext ? Session.Context.GetFreshChatCount() : 0; }
            catch (Exception) { }
            if (n == _last) return;
            _last = n;
            Task.Run(delegate
            {
                try
                {
                    var updater = BadgeUpdateManager.CreateBadgeUpdaterForApplication();
                    if (n <= 0) { updater.Clear(); return; }
                    XmlDocument xml = BadgeUpdateManager.GetTemplateContent(BadgeTemplateType.BadgeNumber);
                    var el = (XmlElement)xml.SelectSingleNode("/badge");
                    el.SetAttribute("value", n.ToString());
                    updater.Update(new BadgeNotification(xml));
                }
                catch (Exception) { }
            });
        }

        public static void Clear()
        {
            try { BadgeUpdateManager.CreateBadgeUpdaterForApplication().Clear(); }
            catch (Exception) { }
        }
    }
}
