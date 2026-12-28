using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Moosek
{
    /// <summary>
    /// JSON minimo, in lettura e scrittura. Le librerie esistenti pesano più di tutto Moosek; qui servono solo testi piccoli.
    /// Un percorso assente restituisce un valore vuoto, mai un errore: i servizi online cambiano spesso qualche campo.
    /// </summary>
    internal sealed class Json
    {
        private static readonly Json Missing = new Json(null);
        private const int MaxDepth = 64;

        private readonly object? _value;
        private Json(object? value) => _value = value;

        public bool IsMissing => _value == null;
        public string Text => _value as string ?? "";
        public double Number => _value is double d ? d : 0;
        public bool True => _value is bool b && b;
        public IEnumerable<Json> Items => _value as List<Json> ?? Enumerable.Empty<Json>();
        public IEnumerable<KeyValuePair<string, Json>> Fields => _value as Dictionary<string, Json> ?? Enumerable.Empty<KeyValuePair<string, Json>>();
        public Json this[string key] => _value is Dictionary<string, Json> d && d.TryGetValue(key, out var v) ? v : Missing;
        public Json this[int index] => _value is List<Json> l && index >= 0 && index < l.Count ? l[index] : Missing;

        /// <exception cref="FormatException">Il testo non è JSON valido.</exception>
        public static Json Parse(string text)
        {
            int at = 0;
            var value = ReadValue(text, ref at, 0);
            SkipSpace(text, ref at);
            if (at != text.Length) throw Broken(at);
            return value;
        }

        private static Json ReadValue(string s, ref int at, int depth)
        {
            if (depth > MaxDepth) throw Broken(at);
            SkipSpace(s, ref at);
            if (at >= s.Length) throw Broken(at);
            switch (s[at])
            {
                case '{':
                    var fields = new Dictionary<string, Json>();
                    at++;
                    if (Accept(s, ref at, '}')) return new Json(fields);
                    do
                    {
                        SkipSpace(s, ref at);
                        string key = ReadString(s, ref at);
                        if (!Accept(s, ref at, ':')) throw Broken(at);
                        fields[key] = ReadValue(s, ref at, depth + 1);
                    } while (Accept(s, ref at, ','));
                    if (!Accept(s, ref at, '}')) throw Broken(at);
                    return new Json(fields);
                case '[':
                    var items = new List<Json>();
                    at++;
                    if (Accept(s, ref at, ']')) return new Json(items);
                    do items.Add(ReadValue(s, ref at, depth + 1)); while (Accept(s, ref at, ','));
                    if (!Accept(s, ref at, ']')) throw Broken(at);
                    return new Json(items);
                case '"': return new Json(ReadString(s, ref at));
                case 't': return Word(s, ref at, "true", true);
                case 'f': return Word(s, ref at, "false", false);
                case 'n': return Word(s, ref at, "null", null);
                default:
                    int start = at;
                    while (at < s.Length && (char.IsDigit(s[at]) || "+-.eE".IndexOf(s[at]) >= 0)) at++;
                    if (!double.TryParse(s.Substring(start, at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                        throw Broken(start);
                    return new Json(number);
            }
        }

        private static string ReadString(string s, ref int at)
        {
            if (at >= s.Length || s[at] != '"') throw Broken(at);
            int start = ++at;
            while (at < s.Length && s[at] != '"' && s[at] != '\\') at++;
            if (at < s.Length && s[at] == '"') return s.Substring(start, at++ - start); // caso normale, senza sequenze di escape
            var text = new StringBuilder(s, start, at - start, Math.Max(32, at - start + 64));
            while (at < s.Length)
            {
                char c = s[at++];
                if (c == '"') return text.ToString();
                if (c != '\\') { text.Append(c); continue; }
                if (at >= s.Length) break;
                switch (s[at++])
                {
                    case 'n': text.Append('\n'); break;
                    case 't': text.Append('\t'); break;
                    case 'r': text.Append('\r'); break;
                    case 'b': text.Append('\b'); break;
                    case 'f': text.Append('\f'); break;
                    case 'u':
                        if (at + 4 > s.Length || !ushort.TryParse(s.Substring(at, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort code))
                            throw Broken(at);
                        text.Append((char)code);
                        at += 4;
                        break;
                    default: text.Append(s[at - 1]); break; // \" \\ \/
                }
            }
            throw Broken(at);
        }

        private static Json Word(string s, ref int at, string word, object? value)
        {
            if (string.CompareOrdinal(s, at, word, 0, word.Length) != 0) throw Broken(at);
            at += word.Length;
            return new Json(value);
        }

        private static bool Accept(string s, ref int at, char expected)
        {
            SkipSpace(s, ref at);
            if (at >= s.Length || s[at] != expected) return false;
            at++;
            return true;
        }

        private static void SkipSpace(string s, ref int at)
        {
            while (at < s.Length && (s[at] == ' ' || s[at] == '\n' || s[at] == '\r' || s[at] == '\t')) at++;
        }

        private static FormatException Broken(int at) => new FormatException("JSON non valido alla posizione " + at);

        /// <summary>Accetta testi, numeri, vero/falso, null, dizionari ed elenchi.</summary>
        public static string Write(object? value)
        {
            var text = new StringBuilder();
            WriteValue(text, value, 0);
            return text.ToString();
        }

        private static void WriteValue(StringBuilder text, object? value, int depth)
        {
            switch (value)
            {
                case null: text.Append("null"); break;
                case string s: WriteString(text, s); break;
                case bool b: text.Append(b ? "true" : "false"); break;
                case IDictionary<string, object?> fields:
                    text.Append('{');
                    WriteAll(text, fields, depth, f => { WriteString(text, f.Key); text.Append(": "); WriteValue(text, f.Value, depth + 1); });
                    text.Append('}');
                    break;
                case System.Collections.IEnumerable items:
                    text.Append('[');
                    WriteAll(text, items.Cast<object?>(), depth, i => WriteValue(text, i, depth + 1));
                    text.Append(']');
                    break;
                default: text.Append(Convert.ToString(value, CultureInfo.InvariantCulture)); break;
            }
        }

        private static void WriteAll<T>(StringBuilder text, IEnumerable<T> items, int depth, Action<T> write)
        {
            bool first = true;
            foreach (var item in items)
            {
                text.Append(first ? "\n" : ",\n").Append(' ', (depth + 1) * 2);
                first = false;
                write(item);
            }
            if (!first) text.Append('\n').Append(' ', depth * 2);
        }

        private static void WriteString(StringBuilder text, string value)
        {
            text.Append('"');
            foreach (char c in value)
                switch (c)
                {
                    case '"': text.Append("\\\""); break;
                    case '\\': text.Append("\\\\"); break;
                    case '\n': text.Append("\\n"); break;
                    case '\r': text.Append("\\r"); break;
                    case '\t': text.Append("\\t"); break;
                    default:
                        if (c < ' ') text.Append("\\u").Append(((int)c).ToString("x4"));
                        else text.Append(c);
                        break;
                }
            text.Append('"');
        }
    }
}
