using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// Mały czytnik i pisarz JSON dla plików etapów (JsonUtility z Unity nie zapisuje słowników ani dowolnych wartości).
/// Wartości po odczycie: Dictionary&lt;string, object&gt; (obiekt), List&lt;object&gt; (lista), string, double, bool albo null.
/// Zapis jest czytelny dla człowieka: krótkie obiekty i listy liczb w jednej linii, reszta z wcięciami.
/// </summary>
public static class StageJson
{
    // ------------------------------------------------------------------
    //  Budowanie i odczyt wartości
    // ------------------------------------------------------------------

    /// <summary>Nowy obiekt JSON z par klucz, wartość (kolejność zostaje zachowana).</summary>
    public static Dictionary<string, object> Obj(params object[] keysAndValues)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i + 1 < keysAndValues.Length; i += 2)
            d[(string)keysAndValues[i]] = keysAndValues[i + 1];
        return d;
    }

    public static List<object> Arr(params object[] items) { return new List<object>(items); }

    public static Dictionary<string, object> AsObj(object v) { return v as Dictionary<string, object>; }
    public static List<object> AsList(object v) { return v as List<object>; }

    public static object Get(Dictionary<string, object> d, string key)
    {
        object v;
        return d != null && d.TryGetValue(key, out v) ? v : null;
    }

    public static string GetString(Dictionary<string, object> d, string key, string fallback = null)
    {
        var v = Get(d, key);
        return v is string s ? s : fallback;
    }

    public static double ToDouble(object v, double fallback = 0)
    {
        if (v is double d) return d;
        if (v is bool b) return b ? 1 : 0;
        if (v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return p;
        return fallback;
    }

    public static int ToInt(object v, int fallback = 0)
    {
        if (v is double d) return (int)Math.Round(d);
        if (v is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)) return p;
        return fallback;
    }

    public static float ToFloat(object v, float fallback = 0f) { return (float)ToDouble(v, fallback); }

    public static int GetInt(Dictionary<string, object> d, string key, int fallback = 0)
    {
        var v = Get(d, key);
        return v == null ? fallback : ToInt(v, fallback);
    }

    public static float GetFloat(Dictionary<string, object> d, string key, float fallback = 0f)
    {
        var v = Get(d, key);
        return v == null ? fallback : ToFloat(v, fallback);
    }

    public static bool GetBool(Dictionary<string, object> d, string key, bool fallback = false)
    {
        var v = Get(d, key);
        return v is bool b ? b : fallback;
    }

    // ------------------------------------------------------------------
    //  Zapis
    // ------------------------------------------------------------------

    private const int InlineLimit = 150;   // dłuższy obiekt / lista jest rozbijana na linie

    /// <summary>Tekst JSON. pretty = z wcięciami (plik etapu), bez = jedna linia (porównywanie wartości).</summary>
    public static string Write(object value, bool pretty = true)
    {
        var sb = new StringBuilder(1024);
        if (pretty) WritePretty(sb, value, 0);
        else WriteCompact(sb, value);
        return sb.ToString();
    }

    private static void WriteCompact(StringBuilder sb, object v)
    {
        if (v == null) { sb.Append("null"); return; }
        if (v is string s) { WriteString(sb, s); return; }
        if (v is bool b) { sb.Append(b ? "true" : "false"); return; }
        if (v is Dictionary<string, object> d)
        {
            sb.Append('{');
            bool first = true;
            foreach (var kv in d)
            {
                if (!first) sb.Append(", ");
                first = false;
                WriteString(sb, kv.Key);
                sb.Append(": ");
                WriteCompact(sb, kv.Value);
            }
            sb.Append('}');
            return;
        }
        if (v is List<object> l)
        {
            sb.Append('[');
            for (int i = 0; i < l.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                WriteCompact(sb, l[i]);
            }
            sb.Append(']');
            return;
        }
        WriteNumber(sb, v);
    }

    private static bool IsSimple(object v)
    {
        return !(v is Dictionary<string, object>) && !(v is List<object>);
    }

    private static bool AllSimple(List<object> l)
    {
        for (int i = 0; i < l.Count; i++)
            if (!IsSimple(l[i])) return false;
        return true;
    }

    /// <summary>Obiekt bez zagnieżdżonych obiektów: same wartości proste albo listy wartości prostych.</summary>
    private static bool IsFlatObject(Dictionary<string, object> d)
    {
        foreach (var kv in d)
        {
            if (IsSimple(kv.Value)) continue;
            if (kv.Value is List<object> l && AllSimple(l)) continue;
            return false;
        }
        return true;
    }

    private static void WritePretty(StringBuilder sb, object v, int indent)
    {
        if (IsSimple(v)) { WriteCompact(sb, v); return; }

        // w jednej linii: lista samych liczb / napisów (np. rząd kafelków) i „płaski” obiekt (np. jeden rząd mapy)
        if (v is List<object> simpleList && AllSimple(simpleList)) { WriteCompact(sb, v); return; }
        if (indent > 0 && v is Dictionary<string, object> flat && IsFlatObject(flat)) { WriteCompact(sb, v); return; }
        int start = sb.Length;
        WriteCompact(sb, v);
        if (sb.Length - start <= InlineLimit && indent > 0) return;
        sb.Length = start;

        if (v is Dictionary<string, object> d)
        {
            sb.Append("{\n");
            int n = 0;
            foreach (var kv in d)
            {
                Indent(sb, indent + 1);
                WriteString(sb, kv.Key);
                sb.Append(": ");
                WritePretty(sb, kv.Value, indent + 1);
                if (++n < d.Count) sb.Append(',');
                sb.Append('\n');
            }
            Indent(sb, indent);
            sb.Append('}');
            return;
        }

        var l = (List<object>)v;
        sb.Append("[\n");
        for (int i = 0; i < l.Count; i++)
        {
            Indent(sb, indent + 1);
            WritePretty(sb, l[i], indent + 1);
            if (i + 1 < l.Count) sb.Append(',');
            sb.Append('\n');
        }
        Indent(sb, indent);
        sb.Append(']');
    }

    private static void Indent(StringBuilder sb, int n) { sb.Append(' ', n * 2); }

    private static void WriteNumber(StringBuilder sb, object v)
    {
        switch (v)
        {
            case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
            case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
            case float f: sb.Append(FloatText(f)); return;
            case double d: sb.Append(DoubleText(d)); return;
            default:
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
                return;
        }
    }

    /// <summary>Liczba float zapisana najkrócej, ale tak, żeby po odczycie dała dokładnie tę samą wartość.</summary>
    public static string FloatText(float f)
    {
        if (float.IsNaN(f) || float.IsInfinity(f)) return "0";
        if (f == Math.Floor(f) && Math.Abs(f) < 1e9f) return ((long)f).ToString(CultureInfo.InvariantCulture);
        return f.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string DoubleText(double d)
    {
        if (double.IsNaN(d) || double.IsInfinity(d)) return "0";
        if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
        return d.ToString("R", CultureInfo.InvariantCulture);
    }

    private static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    // ------------------------------------------------------------------
    //  Odczyt
    // ------------------------------------------------------------------

    /// <summary>Zamienia tekst JSON na wartości. Rzuca FormatException z numerem znaku, gdy tekst jest uszkodzony.</summary>
    public static object Parse(string json)
    {
        if (json == null) throw new FormatException("Pusty plik.");
        int pos = 0;
        if (json.Length > 0 && json[0] == '\uFEFF') pos = 1;   // znacznik BOM na początku pliku
        object v = ReadValue(json, ref pos);
        SkipSpace(json, ref pos);
        if (pos < json.Length) throw Error(json, pos, "nieoczekiwany tekst po zakończeniu danych");
        return v;
    }

    private static FormatException Error(string s, int pos, string what)
    {
        int line = 1;
        for (int i = 0; i < pos && i < s.Length; i++) if (s[i] == '\n') line++;
        return new FormatException("Błąd w pliku JSON (linia " + line + "): " + what + ".");
    }

    private static void SkipSpace(string s, ref int pos)
    {
        while (pos < s.Length)
        {
            char c = s[pos];
            if (c == ' ' || c == '\n' || c == '\r' || c == '\t') pos++;
            else break;
        }
    }

    private static object ReadValue(string s, ref int pos)
    {
        SkipSpace(s, ref pos);
        if (pos >= s.Length) throw Error(s, pos, "plik urywa się w połowie");
        char c = s[pos];
        if (c == '{') return ReadObject(s, ref pos);
        if (c == '[') return ReadList(s, ref pos);
        if (c == '"') return ReadString(s, ref pos);
        if (c == 't' && Match(s, pos, "true")) { pos += 4; return true; }
        if (c == 'f' && Match(s, pos, "false")) { pos += 5; return false; }
        if (c == 'n' && Match(s, pos, "null")) { pos += 4; return null; }
        return ReadNumber(s, ref pos);
    }

    private static bool Match(string s, int pos, string word)
    {
        return string.CompareOrdinal(s, pos, word, 0, word.Length) == 0;
    }

    private static Dictionary<string, object> ReadObject(string s, ref int pos)
    {
        var d = new Dictionary<string, object>();
        pos++;   // {
        SkipSpace(s, ref pos);
        if (pos < s.Length && s[pos] == '}') { pos++; return d; }
        while (true)
        {
            SkipSpace(s, ref pos);
            if (pos >= s.Length || s[pos] != '"') throw Error(s, pos, "oczekiwano nazwy pola w cudzysłowie");
            string key = ReadString(s, ref pos);
            SkipSpace(s, ref pos);
            if (pos >= s.Length || s[pos] != ':') throw Error(s, pos, "oczekiwano dwukropka po nazwie pola „" + key + "”");
            pos++;
            d[key] = ReadValue(s, ref pos);
            SkipSpace(s, ref pos);
            if (pos >= s.Length) throw Error(s, pos, "brak zamykającej klamry }");
            if (s[pos] == ',') { pos++; continue; }
            if (s[pos] == '}') { pos++; return d; }
            throw Error(s, pos, "oczekiwano przecinka albo klamry }");
        }
    }

    private static List<object> ReadList(string s, ref int pos)
    {
        var l = new List<object>();
        pos++;   // [
        SkipSpace(s, ref pos);
        if (pos < s.Length && s[pos] == ']') { pos++; return l; }
        while (true)
        {
            l.Add(ReadValue(s, ref pos));
            SkipSpace(s, ref pos);
            if (pos >= s.Length) throw Error(s, pos, "brak zamykającego nawiasu ]");
            if (s[pos] == ',') { pos++; continue; }
            if (s[pos] == ']') { pos++; return l; }
            throw Error(s, pos, "oczekiwano przecinka albo nawiasu ]");
        }
    }

    private static string ReadString(string s, ref int pos)
    {
        pos++;   // "
        StringBuilder sb = null;
        int start = pos;
        while (pos < s.Length)
        {
            char c = s[pos];
            if (c == '"')
            {
                string result = sb == null ? s.Substring(start, pos - start) : sb.Append(s, start, pos - start).ToString();
                pos++;
                return result;
            }
            if (c == '\\')
            {
                if (sb == null) sb = new StringBuilder();
                sb.Append(s, start, pos - start);
                pos++;
                if (pos >= s.Length) break;
                char e = s[pos];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (pos + 4 >= s.Length) throw Error(s, pos, "urwany znak \\u");
                        sb.Append((char)int.Parse(s.Substring(pos + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        pos += 4;
                        break;
                    default: sb.Append(e); break;   // \" \\ \/
                }
                pos++;
                start = pos;
                continue;
            }
            pos++;
        }
        throw Error(s, pos, "brak zamykającego cudzysłowu");
    }

    private static object ReadNumber(string s, ref int pos)
    {
        int start = pos;
        while (pos < s.Length)
        {
            char c = s[pos];
            if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') pos++;
            else break;
        }
        if (pos == start) throw Error(s, pos, "nieznana wartość");
        if (!double.TryParse(s.Substring(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            throw Error(s, start, "niepoprawna liczba");
        return d;
    }
}
