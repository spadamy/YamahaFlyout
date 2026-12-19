using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace YamahaFlyout
{
    /// <summary>
    /// Ultra-lightweight, zero-reflection JSON parser & writer for small config and Yamaha YXC payloads.
    /// Eliminates System.Runtime.Serialization and System.Xml assemblies completely.
    /// </summary>
    internal static class MiniJson
    {
        public static Dictionary<string, object> ParseObject(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int idx = 0;
            object val = ParseValue(json, ref idx);
            return val as Dictionary<string, object>;
        }

        public static string GetString(Dictionary<string, object> obj, string key, string fallback)
        {
            if (obj == null) return fallback;
            object v;
            if (obj.TryGetValue(key, out v) && v != null)
            {
                return v.ToString();
            }
            return fallback;
        }

        public static int GetInt(Dictionary<string, object> obj, string key, int fallback)
        {
            if (obj == null) return fallback;
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return fallback;
            if (v is double) return (int)Math.Round((double)v);
            if (v is long) return (int)(long)v;
            int parsed;
            return int.TryParse(v.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
        }

        public static double GetDouble(Dictionary<string, object> obj, string key, double fallback)
        {
            if (obj == null) return fallback;
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return fallback;
            if (v is double) return (double)v;
            if (v is long) return (double)(long)v;
            double parsed;
            return double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
        }

        public static bool GetBool(Dictionary<string, object> obj, string key, bool fallback)
        {
            if (obj == null) return fallback;
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            bool parsed;
            return bool.TryParse(v.ToString(), out parsed) ? parsed : fallback;
        }

        public static Dictionary<string, object> GetObject(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return null;
            object v;
            if (obj.TryGetValue(key, out v)) return v as Dictionary<string, object>;
            return null;
        }

        public static List<object> GetArray(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return null;
            object v;
            if (obj.TryGetValue(key, out v)) return v as List<object>;
            return null;
        }

        public static string EscapeString(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        private static void SkipWs(string s, ref int i)
        {
            int len = s.Length;
            while (i < len)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') i++;
                else break;
            }
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseDict(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' && i + 4 <= s.Length && s.Substring(i, 4) == "true") { i += 4; return true; }
            if (c == 'f' && i + 5 <= s.Length && s.Substring(i, 5) == "false") { i += 5; return false; }
            if (c == 'n' && i + 4 <= s.Length && s.Substring(i, 4) == "null") { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        private static Dictionary<string, object> ParseDict(string s, ref int i)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            i++; // skip '{'
            int len = s.Length;
            while (i < len)
            {
                SkipWs(s, ref i);
                if (i >= len) break;
                if (s[i] == '}') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                if (s[i] != '"') break;
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i < len && s[i] == ':') i++;
                object val = ParseValue(s, ref i);
                dict[key] = val;
            }
            return dict;
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            var list = new List<object>();
            i++; // skip '['
            int len = s.Length;
            while (i < len)
            {
                SkipWs(s, ref i);
                if (i >= len) break;
                if (s[i] == ']') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                list.Add(ParseValue(s, ref i));
            }
            return list;
        }

        private static string ParseString(string s, ref int i)
        {
            i++; // skip '"'
            var sb = new StringBuilder();
            int len = s.Length;
            while (i < len)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c == '\\' && i < len)
                {
                    char esc = s[i++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 <= len)
                            {
                                int code;
                                if (int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                {
                                    sb.Append((char)code);
                                }
                                i += 4;
                            }
                            break;
                        default: sb.Append(esc); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static object ParseNumber(string s, ref int i)
        {
            int start = i;
            int len = s.Length;
            bool isFloat = false;
            while (i < len)
            {
                char c = s[i];
                if ((c >= '0' && c <= '9') || c == '-' || c == '+') { i++; }
                else if (c == '.' || c == 'e' || c == 'E') { isFloat = true; i++; }
                else break;
            }
            string num = s.Substring(start, i - start);
            if (!isFloat)
            {
                long l;
                if (long.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
            }
            double d;
            if (double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return 0.0;
        }
    }
}
