using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>
    /// A small JSON reader and writer. The SDK ships its own so that it never clashes with whatever
    /// JSON library (and version) the host game uses. Objects parse to Dictionary&lt;string, object&gt;,
    /// arrays to List&lt;object&gt;, numbers to double.
    /// </summary>
    internal static class Json
    {
        public static object Parse(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            var parser = new Parser(json);
            parser.SkipWhitespace();
            var value = parser.ReadValue();
            parser.SkipWhitespace();
            if (!parser.AtEnd) throw parser.Error("unexpected trailing characters");
            return value;
        }

        public static bool TryParseObject(string json, out Dictionary<string, object> obj)
        {
            obj = null;
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                obj = Parse(json) as Dictionary<string, object>;
                return obj != null;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public static bool TryParseArray(string json, out List<object> list)
        {
            list = null;
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                list = Parse(json) as List<object>;
                return list != null;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public static string Serialize(object value)
        {
            var sb = new StringBuilder(128);
            Write(sb, value);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object value)
        {
            switch (value)
            {
                case null:
                    sb.Append("null");
                    return;
                case string s:
                    WriteString(sb, s);
                    return;
                case bool b:
                    sb.Append(b ? "true" : "false");
                    return;
                case char c:
                    WriteString(sb, c.ToString());
                    return;
                case Enum e:
                    WriteString(sb, e.ToString());
                    return;
                case DateTime dt:
                    WriteString(sb, dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
                    return;
                case float f:
                    WriteDouble(sb, f);
                    return;
                case double d:
                    WriteDouble(sb, d);
                    return;
                case decimal m:
                    sb.Append(m.ToString(CultureInfo.InvariantCulture));
                    return;
                case sbyte _:
                case byte _:
                case short _:
                case ushort _:
                case int _:
                case uint _:
                case long _:
                case ulong _:
                    sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                    return;
                case IDictionary dict:
                {
                    sb.Append('{');
                    var first = true;
                    foreach (DictionaryEntry entry in dict)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                        sb.Append(':');
                        Write(sb, entry.Value);
                    }
                    sb.Append('}');
                    return;
                }
                case IEnumerable items:
                {
                    sb.Append('[');
                    var first = true;
                    foreach (var item in items)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Write(sb, item);
                    }
                    sb.Append(']');
                    return;
                }
                default:
                    WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
                    return;
            }
        }

        private static void WriteDouble(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
            else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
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
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class Parser
        {
            private readonly string s;
            private int i;

            public Parser(string s) => this.s = s;

            public bool AtEnd => i >= s.Length;
            private char Peek => i < s.Length ? s[i] : '\0';

            public FormatException Error(string message) => new FormatException($"Invalid JSON: {message} at position {i}");

            public void SkipWhitespace()
            {
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            }

            public object ReadValue()
            {
                if (AtEnd) throw Error("unexpected end of input");
                var c = s[i];
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                        throw Error($"unexpected character '{c}'");
                }
            }

            private void Expect(string word)
            {
                if (i + word.Length > s.Length || string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
                    throw Error($"expected '{word}'");
                i += word.Length;
            }

            private Dictionary<string, object> ReadObject()
            {
                var obj = new Dictionary<string, object>();
                i++; // {
                SkipWhitespace();
                if (Peek == '}') { i++; return obj; }
                while (true)
                {
                    SkipWhitespace();
                    if (Peek != '"') throw Error("expected a property name");
                    var key = ReadString();
                    SkipWhitespace();
                    if (Peek != ':') throw Error("expected ':'");
                    i++;
                    SkipWhitespace();
                    obj[key] = ReadValue();
                    SkipWhitespace();
                    if (Peek == ',') { i++; continue; }
                    if (Peek == '}') { i++; return obj; }
                    throw Error("expected ',' or '}'");
                }
            }

            private List<object> ReadArray()
            {
                var list = new List<object>();
                i++; // [
                SkipWhitespace();
                if (Peek == ']') { i++; return list; }
                while (true)
                {
                    SkipWhitespace();
                    list.Add(ReadValue());
                    SkipWhitespace();
                    if (Peek == ',') { i++; continue; }
                    if (Peek == ']') { i++; return list; }
                    throw Error("expected ',' or ']'");
                }
            }

            private string ReadString()
            {
                i++; // opening quote
                var sb = new StringBuilder();
                while (true)
                {
                    if (AtEnd) throw Error("unterminated string");
                    var c = s[i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (AtEnd) throw Error("unterminated escape");
                    var e = s[i++];
                    switch (e)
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
                            if (i + 4 > s.Length ||
                                !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                                throw Error("bad unicode escape");
                            sb.Append((char)code);
                            i += 4;
                            break;
                        default:
                            throw Error($"bad escape '\\{e}'");
                    }
                }
            }

            private double ReadNumber()
            {
                var start = i;
                if (Peek == '-') i++;
                while (i < s.Length && "0123456789+-.eE".IndexOf(s[i]) >= 0) i++;
                var token = s.Substring(start, i - start);
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    throw Error($"bad number '{token}'");
                return d;
            }
        }
    }

    /// <summary>Typed, forgiving accessors for parsed JSON objects.</summary>
    internal static class JsonObjectExtensions
    {
        public static string Str(this Dictionary<string, object> d, string key, string fallback = null) =>
            d != null && d.TryGetValue(key, out var v) && v is string s ? s : fallback;

        public static double Num(this Dictionary<string, object> d, string key, double fallback = 0) =>
            d != null && d.TryGetValue(key, out var v) && v is double n ? n : fallback;

        public static int Int(this Dictionary<string, object> d, string key, int fallback = 0) =>
            d != null && d.TryGetValue(key, out var v) && v is double n ? (int)Math.Round(n) : fallback;

        public static bool Bool(this Dictionary<string, object> d, string key, bool fallback = false) =>
            d != null && d.TryGetValue(key, out var v) && v is bool b ? b : fallback;

        public static Dictionary<string, object> Obj(this Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;

        public static List<object> Arr(this Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) ? v as List<object> : null;

        public static DateTime? Date(this Dictionary<string, object> d, string key)
        {
            var s = d.Str(key);
            if (s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
                return dt;
            return null;
        }
    }
}
