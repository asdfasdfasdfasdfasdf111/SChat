using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace SChat
{
    // 极简 JSON 读写：WP8.1 自带 DataContractJsonSerializer 对 snake_case/动态字段太别扭，
    // 这里只做本项目契约需要的那点解析，避免引第三方库。
    public static class Json
    {
        public static Dictionary<string, object> ParseObject(string s)
        {
            int i = 0;
            return (Dictionary<string, object>)ParseValue(s, ref i);
        }

        public static List<object> ParseArray(string s)
        {
            int i = 0;
            return (List<object>)ParseValue(s, ref i);
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseObj(s, ref i);
            if (c == '[') return ParseArr(s, ref i);
            if (c == '"') return ParseStr(s, ref i);
            if (c == 't') { i += 4; return true; }
            if (c == 'f') { i += 5; return false; }
            if (c == 'n') { i += 4; return null; }
            return ParseNum(s, ref i);
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static Dictionary<string, object> ParseObj(string s, ref int i)
        {
            var d = new Dictionary<string, object>();
            i++; // {
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return d; }
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                string k = ParseStr(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ':') i++;
                d[k] = ParseValue(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; break; }
                break;
            }
            return d;
        }

        private static List<object> ParseArr(string s, ref int i)
        {
            var l = new List<object>();
            i++; // [
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return l; }
            while (i < s.Length)
            {
                l.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; break; }
                break;
            }
            return l;
        }

        private static string ParseStr(string s, ref int i)
        {
            if (i < s.Length && s[i] == '"')
            {
                i++;
                var sb = new StringBuilder();
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        i++;
                        char e = s[i];
                        switch (e)
                        {
                            case 'n': sb.Append('\n'); break;
                            case 't': sb.Append('\t'); break;
                            case 'r': sb.Append('\r'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'u':
                                if (i + 4 < s.Length)
                                {
                                    int code = Convert.ToInt32(s.Substring(i + 1, 4), 16);
                                    sb.Append((char)code);
                                    i += 4;
                                }
                                break;
                            default: sb.Append(e); break;
                        }
                        i++;
                    }
                    else sb.Append(s[i++]);
                }
                i++; // closing "
                return sb.ToString();
            }
            // 非字符串（数字/null）也允许
            int start = i;
            while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']') i++;
            return s.Substring(start, i - start).Trim();
        }

        private static object ParseNum(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            string t = s.Substring(start, i - start);
            double d;
            if (double.TryParse(t, out d)) return d;
            return 0d;
        }

        public static string Esc(string v)
        {
            if (v == null) return "";
            var sb = new StringBuilder();
            foreach (char c in v)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u" + ((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? v.ToString() : "";
        }

        public static int Int(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return 0;
            double dd;
            return double.TryParse(v.ToString(), out dd) ? (int)dd : 0;
        }

        public static long Long(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return 0;
            double dd;
            return double.TryParse(v.ToString(), out dd) ? (long)dd : 0;
        }
    }

    public static class Api
    {
        public const string Base = "https://h-plus.gt.tc/touch.php";
        public static string Token = "";

        public static void Get(string query, Action<string> ok, Action<string> fail)
        {
            var req = (HttpWebRequest)WebRequest.Create(Base + "?action=" + query);
            req.Method = "GET";
            req.UserAgent = "SChat-WP81/4.7";
            if (!string.IsNullOrEmpty(Token)) req.Headers["X-SChat-Token"] = Token;
            req.BeginGetResponse(ar =>
            {
                try
                {
                    using (var resp = (HttpWebResponse)req.EndGetResponse(ar))
                    using (var sr = new StreamReader(resp.GetResponseStream()))
                    {
                        string body = sr.ReadToEnd();
                        if (ok != null) ok(body);
                    }
                }
                catch (Exception ex)
                {
                    if (fail != null) fail(ex.Message);
                }
            }, null);
        }

        public static void Post(string query, string json, Action<string> ok, Action<string> fail)
        {
            var req = (HttpWebRequest)WebRequest.Create(Base + "?action=" + query);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.UserAgent = "SChat-WP81/4.7";
            if (!string.IsNullOrEmpty(Token)) req.Headers["X-SChat-Token"] = Token;
            var bytes = Encoding.UTF8.GetBytes(json);
            req.BeginGetRequestStream(ar =>
            {
                try
                {
                    using (var st = req.EndGetRequestStream(ar)) st.Write(bytes, 0, bytes.Length);
                    req.BeginGetResponse(ar2 =>
                    {
                        try
                        {
                            using (var resp = (HttpWebResponse)req.EndGetResponse(ar2))
                            using (var sr = new StreamReader(resp.GetResponseStream()))
                            {
                                string body = sr.ReadToEnd();
                                if (ok != null) ok(body);
                            }
                        }
                        catch (Exception ex) { if (fail != null) fail(ex.Message); }
                    }, null);
                }
                catch (Exception ex) { if (fail != null) fail(ex.Message); }
            }, null);
        }

        // 登录：与 Android 一致，走 auth_token 拿 token
        public static void Login(string user, string pass, Action<Session> ok, Action<string> fail)
        {
            string body = "{\"username\":\"" + Json.Esc(user) + "\",\"pass_hash\":\"" + Json.Esc(pass) + "\"}";
            Post("auth_token", body, json =>
            {
                try
                {
                    var d = Json.ParseObject(json);
                    if (Json.Str(d, "ok") == "true" || Json.Str(d, "token") != "")
                    {
                        Token = Json.Str(d, "token");
                        var s = new Session { token = Token, user_id = Json.Int(d, "user_id"), nickname = Json.Str(d, "nickname") };
                        if (ok != null) ok(s);
                    }
                    else if (fail != null) fail("账号或密码不对");
                }
                catch (Exception ex) { if (fail != null) fail(ex.Message); }
            }, fail);
        }
    }
}
