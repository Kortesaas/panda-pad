using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PandaPad.Core.Storage
{
    /// <summary>
    /// Minimal, strict JSON reader/writer (RFC 8259) so PandaPad.exe has no library
    /// dependencies. Objects map to Dictionary&lt;string, object?&gt;, arrays to
    /// List&lt;object?&gt;, numbers to double, plus string, bool and null.
    /// </summary>
    public static class Json
    {
        public sealed class JsonException : FormatException
        {
            public JsonException(string message, int position) : base($"{message} (at character {position})") { }
        }

        // ------------------------------------------------------------ parse
        public static object? Parse(string text)
        {
            int i = 0;
            SkipWs(text, ref i);
            object? value = ParseValue(text, ref i, 0);
            SkipWs(text, ref i);
            if (i != text.Length)
                throw new JsonException("Unexpected trailing content", i);
            return value;
        }

        private static object? ParseValue(string s, ref int i, int depth)
        {
            if (depth > 64)
                throw new JsonException("Nesting too deep", i);
            if (i >= s.Length)
                throw new JsonException("Unexpected end", i);
            char c = s[i];
            switch (c)
            {
                case '{': return ParseObject(s, ref i, depth);
                case '[': return ParseArray(s, ref i, depth);
                case '"': return ParseString(s, ref i);
                case 't': Expect(s, ref i, "true"); return true;
                case 'f': Expect(s, ref i, "false"); return false;
                case 'n': Expect(s, ref i, "null"); return null;
                default:
                    if (c == '-' || (c >= '0' && c <= '9'))
                        return ParseNumber(s, ref i);
                    throw new JsonException($"Unexpected character '{c}'", i);
            }
        }

        private static Dictionary<string, object?> ParseObject(string s, ref int i, int depth)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            i++; // {
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return result; }
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"')
                    throw new JsonException("Expected property name", i);
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':')
                    throw new JsonException("Expected ':'", i);
                i++;
                SkipWs(s, ref i);
                result[key] = ParseValue(s, ref i, depth + 1);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return result; }
                throw new JsonException("Expected ',' or '}'", i);
            }
        }

        private static List<object?> ParseArray(string s, ref int i, int depth)
        {
            var result = new List<object?>();
            i++; // [
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return result; }
            while (true)
            {
                SkipWs(s, ref i);
                result.Add(ParseValue(s, ref i, depth + 1));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return result; }
                throw new JsonException("Expected ',' or ']'", i);
            }
        }

        private static string ParseString(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++; // opening quote
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"')
                    return sb.ToString();
                if (c == '\\')
                {
                    if (i >= s.Length) break;
                    char e = s[i++];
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
                            if (i + 4 > s.Length) throw new JsonException("Bad unicode escape", i);
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            i += 4;
                            break;
                        default: throw new JsonException($"Bad escape '\\{e}'", i);
                    }
                }
                else if (c < 0x20)
                {
                    throw new JsonException("Control character in string", i);
                }
                else
                {
                    sb.Append(c);
                }
            }
            throw new JsonException("Unterminated string", i);
        }

        private static double ParseNumber(string s, ref int i)
        {
            int start = i;
            if (s[i] == '-') i++;
            while (i < s.Length && "0123456789.eE+-".IndexOf(s[i]) >= 0) i++;
            if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                throw new JsonException("Bad number", start);
            return d;
        }

        private static void Expect(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
                throw new JsonException($"Expected '{word}'", i);
            i += word.Length;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r' || s[i] == '﻿'))
                i++;
        }

        // ------------------------------------------------------------ write
        public static string Write(object? value, bool indent = true)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, indent, 0);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object? value, bool indent, int level)
        {
            switch (value)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case string str: WriteString(sb, str); break;
                case int n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case long n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case IDictionary<string, object?> obj:
                {
                    if (obj.Count == 0) { sb.Append("{}"); break; }
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in obj)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        NewLine(sb, indent, level + 1);
                        WriteString(sb, kv.Key);
                        sb.Append(indent ? ": " : ":");
                        WriteValue(sb, kv.Value, indent, level + 1);
                    }
                    NewLine(sb, indent, level);
                    sb.Append('}');
                    break;
                }
                case System.Collections.IEnumerable list:
                {
                    sb.Append('[');
                    bool first = true;
                    foreach (var item in list)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        NewLine(sb, indent, level + 1);
                        WriteValue(sb, item, indent, level + 1);
                    }
                    if (!first) NewLine(sb, indent, level);
                    sb.Append(']');
                    break;
                }
                default:
                    if (value is IConvertible conv)
                        sb.Append(conv.ToDouble(CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture));
                    else
                        throw new ArgumentException($"Cannot serialize {value.GetType().Name}");
                    break;
            }
        }

        private static void NewLine(StringBuilder sb, bool indent, int level)
        {
            if (!indent) return;
            sb.Append('\n');
            sb.Append(' ', level * 2);
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ------------------------------------------------------------ helpers for readers
        public static Dictionary<string, object?> AsObject(object? o, string what) =>
            o as Dictionary<string, object?> ?? throw new FormatException($"'{what}' must be an object.");

        public static string? GetString(this Dictionary<string, object?> o, string key) =>
            o.TryGetValue(key, out var v) ? v as string : null;

        public static double? GetNumber(this Dictionary<string, object?> o, string key) =>
            o.TryGetValue(key, out var v) && v is double d ? d : null;

        public static int GetInt(this Dictionary<string, object?> o, string key, int fallback, int min, int max)
        {
            var d = o.GetNumber(key);
            if (d == null || double.IsNaN(d.Value)) return fallback;
            if (d.Value < min || d.Value > max || Math.Abs(d.Value - Math.Round(d.Value)) > 1e-9)
                throw new FormatException($"'{key}' must be a whole number between {min} and {max}.");
            return (int)Math.Round(d.Value);
        }

        public static bool? GetBool(this Dictionary<string, object?> o, string key) =>
            o.TryGetValue(key, out var v) && v is bool b ? b : null;
    }
}
