// SChat W10M — 会话/登录态（ApplicationData.LocalSettings 持久化）。
using System;
using System.Collections.Generic;
using Windows.Storage;

namespace SChat.W10M
{
    public static class AppState
    {
        private const string K_TOKEN = "schat_token";
        private const string K_THEME = "theme.dark";
        private const string K_DIAG = "diag_log";
        private const string K_SKIP = "updater_skip_code";

        public static string Token = "";
        public static User Me;
        public static readonly Dictionary<int, string> Remarks = new Dictionary<int, string>();
        public static readonly HashSet<int> Blocks = new HashSet<int>();

        public static bool HasToken { get { return !string.IsNullOrEmpty(Token); } }

        private static ApplicationDataContainer Store
        {
            get { return ApplicationData.Current.LocalSettings; }
        }

        public static void Load()
        {
            try
            {
                object v;
                if (Store.Values.TryGetValue(K_TOKEN, out v) && v != null) Token = v.ToString();
                if (Store.Values.TryGetValue(K_DIAG, out v) && v != null)
                {
                    if (v is bool) Diag.Verbose = (bool)v;
                    else Diag.Verbose = Convert.ToInt32(v) != 0;
                }
            }
            catch { }
        }

        public static void SaveToken(string token)
        {
            Token = token ?? "";
            try { Store.Values[K_TOKEN] = Token; } catch { }
        }

        public static void Logout()
        {
            Token = "";
            Me = null;
            Remarks.Clear();
            Blocks.Clear();
            try { Store.Values.Remove(K_TOKEN); } catch { }
        }

        public static bool IsDark
        {
            get
            {
                try
                {
                    object v;
                    if (Store.Values.TryGetValue(K_THEME, out v) && v != null) return Convert.ToInt32(v) != 0;
                }
                catch { }
                return true;
            }
            set { try { Store.Values[K_THEME] = value ? 1 : 0; } catch { } }
        }

        public static int SkippedUpdateCode
        {
            get
            {
                try
                {
                    object v;
                    if (Store.Values.TryGetValue(K_SKIP, out v) && v != null) return Convert.ToInt32(v);
                }
                catch { }
                return 0;
            }
            set { try { Store.Values[K_SKIP] = value; } catch { } }
        }
    }
}
