using System;
using System.Collections.Generic;
using System.IO;
using System.IO.IsolatedStorage;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Phone.Controls;

namespace SChat
{
    /// <summary>
    /// 内核 + 插件 架构（按用户 2026-12-12 的设计要求）。
    ///
    /// 为什么要这么分：WP8.1 Silverlight **不能**在程序里安装 XAP，也不能热加载程序集。
    /// 所以「插件」不可能是新的 DLL，只能是**数据**：一份描述界面的 JSON。
    ///
    ///   · 内核（固定，住在 XAP 里）：网络、登录、原生控件库、本渲染器
    ///   · 插件（可更新，住在隔离存储里）：页面定义 JSON
    ///
    /// 于是更新插件 = 用新 JSON 覆盖隔离存储里的那一小段字节，
    /// 不重新装包、不重启、也不涉及热加载。这正是「内核加多个插件，
    /// 更新只需要重新写入那一部分存储」的落地形式。
    ///
    /// 插件格式（尽量小，够表达现有页面即可）：
    /// {
    ///   "version": 1,
    ///   "pages": [
    ///     { "id": "about", "title": "关于", "subtitle": "SChat",
    ///       "sections": [
    ///         { "type": "text",  "text": "说明文字", "size": "body", "color": "dim" },
    ///         { "type": "row",   "title": "标题", "subtitle": "副标题", "action": "open:settings" },
    ///         { "type": "button","text": "确定", "action": "back" },
    ///         { "type": "hairline" }
    ///       ] }
    ///   ]
    /// }
    /// </summary>
    public static class PluginHost
    {
        private const string PREF_PLUGINS = "schat_plugins";
        private const string PREF_PLUGIN_VER = "schat_plugins_ver";

        /// 内存里的插件定义
        public static Dictionary<string, PluginPage> Pages = new Dictionary<string, PluginPage>();
        public static int Version;

        public class PluginSection
        {
            public string type = "";
            public string text = "";
            public string title = "";
            public string subtitle = "";
            public string action = "";
            public string size = "";
            public string color = "";
        }

        public class PluginPage
        {
            public string id = "";
            public string title = "";
            public string subtitle = "";
            public List<PluginSection> sections = new List<PluginSection>();
        }

        // ---------------- 存取 ----------------

        /// 启动时从隔离存储读回插件（不需要网络）
        public static bool Load()
        {
            try
            {
                string raw;
                if (!IsolatedStorageSettings.ApplicationSettings.TryGetValue(PREF_PLUGINS, out raw) ||
                    string.IsNullOrEmpty(raw)) return false;
                int v = 0;
                IsolatedStorageSettings.ApplicationSettings.TryGetValue(PREF_PLUGIN_VER, out v);
                return Parse(raw, v);
            }
            catch { return false; }
        }

        /// 拉到新插件后写回 —— **这就是「只重新写入那一部分存储」**
        public static bool Save(string json, int version)
        {
            try
            {
                if (!Parse(json, version)) return false;
                IsolatedStorageSettings.ApplicationSettings[PREF_PLUGINS] = json;
                IsolatedStorageSettings.ApplicationSettings[PREF_PLUGIN_VER] = version;
                IsolatedStorageSettings.ApplicationSettings.Save();
                Api.Diag("plugin saved v" + version + " pages=" + Pages.Count);
                return true;
            }
            catch (Exception ex) { Api.Diag("plugin save failed: " + ex.Message); return false; }
        }

        /// 从服务端拉插件定义（action=plugins）
        public static void Refresh(Action<bool> done = null)
        {
            Api.Action("plugins", body =>
            {
                try
                {
                    var d = Json.ParseObject(body);
                    int v = Json.Int(d, "version");
                    if (v <= Version) { if (done != null) done(false); return; }
                    bool ok = Save(body, v);
                    if (done != null) done(ok);
                }
                catch (Exception ex)
                {
                    Api.Diag("plugin refresh parse failed: " + ex.Message);
                    if (done != null) done(false);
                }
            }, err => { Api.Diag("plugin refresh failed: " + err); if (done != null) done(false); });
        }

        private static bool Parse(string json, int version)
        {
            var d = Json.ParseObject(json);
            var pages = new Dictionary<string, PluginPage>();

            foreach (var o in Json.Arr(d, "pages"))
            {
                var po = o as Dictionary<string, object>;
                if (po == null) continue;
                var page = new PluginPage
                {
                    id = Json.Str(po, "id"),
                    title = Json.Str(po, "title"),
                    subtitle = Json.Str(po, "subtitle")
                };
                foreach (var so in Json.Arr(po, "sections"))
                {
                    var sx = so as Dictionary<string, object>;
                    if (sx == null) continue;
                    page.sections.Add(new PluginSection
                    {
                        type = Json.Str(sx, "type"),
                        text = Json.Str(sx, "text"),
                        title = Json.Str(sx, "title"),
                        subtitle = Json.Str(sx, "subtitle"),
                        action = Json.Str(sx, "action"),
                        size = Json.Str(sx, "size"),
                        color = Json.Str(sx, "color")
                    });
                }
                if (!string.IsNullOrEmpty(page.id)) pages[page.id] = page;
            }

            if (pages.Count == 0) return false;
            Pages = pages;
            Version = version;
            return true;
        }

        // ---------------- 渲染 ----------------

        /// 把插件页面渲染成 PhoneApplicationPage。
        /// **只用 Metro 原生构件**，和手写页面走同一套控件。
        public static PhoneApplicationPage Render(string pageId)
        {
            PluginPage def;
            if (!Pages.TryGetValue(pageId, out def)) return null;

            var body = new StackPanel();
            foreach (var sec in def.sections)
            {
                UIElement el = BuildSection(sec);
                if (el != null) body.Children.Add(el);
            }

            var page = Metro.Page(def.title, def.subtitle, body);
            page.Background = Metro.Bg;
            return page;
        }

        private static UIElement BuildSection(PluginSection sec)
        {
            switch (sec.type)
            {
                case "text":
                    return new TextBlock
                    {
                        Text = sec.text ?? "",
                        FontSize = SizeOf(sec.size),
                        Foreground = ColorOf(sec.color),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, Metro.Gap)
                    };

                case "hairline":
                    return Metro.Hairline();

                case "button":
                    return Metro.Button(sec.text, () => RunAction(sec.action));

                case "row":
                    return Metro.ListRow(sec.title, sec.subtitle, () => RunAction(sec.action));

                default:
                    return null;
            }
        }

        private static double SizeOf(string s)
        {
            switch (s)
            {
                case "titlexl": return Metro.TitleXl;
                case "title": return Metro.Title;
                case "headline": return Metro.Headline;
                case "caption": return Metro.Caption;
                case "micro": return Metro.Micro;
                case "tiny": return Metro.Tiny;
                default: return Metro.Body;
            }
        }

        private static Brush ColorOf(string s)
        {
            switch (s)
            {
                case "dim": return Metro.Dim;
                case "accent": return Metro.Accent;
                case "danger": return Metro.Danger;
                case "success": return Metro.Success;
                default: return Metro.Fg;
            }
        }

        /// 动作协议：open:<pageId> / back / refresh
        private static void RunAction(string action)
        {
            if (string.IsNullOrEmpty(action)) return;
            if (action == "back") { Nav.Back(); return; }
            if (action == "refresh") { Refresh(); return; }
            if (action.StartsWith("open:"))
            {
                var id = action.Substring(5);
                var page = Render(id);
                if (page != null) Nav.To(page);
            }
        }
    }
}
