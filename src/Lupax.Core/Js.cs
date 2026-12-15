using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lupax.Core;

/// <summary>
/// Kleine Helfer, die das Verhalten von JavaScript nachbilden (Number(), Wahrheitswerte, Math.round, new Date()),
/// damit die Logik genau wie im Scriptile-Widget arbeitet.
/// </summary>
public static class Js
{
    /// <summary>Aktuelle Zeit (für Tests austauschbar).</summary>
    public static Func<DateTimeOffset> Now = () => DateTimeOffset.Now;

    public static long NowMs => Now().ToUnixTimeMilliseconds();

    /// <summary>JS Math.round (halbe Werte nach oben).</summary>
    public static double Round(double v) => Math.Floor(v + 0.5);

    /// <summary>
    /// JS Number(obj[key]): fehlender Schlüssel -> NaN, null -> 0, Zahl -> Wert, Text -> geparst ("" -> 0), bool -> 1/0.
    /// </summary>
    public static double Num(JsonObject? obj, string key)
    {
        if (obj == null || !obj.TryGetPropertyValue(key, out var node)) return double.NaN;
        return Num(node, present: true);
    }

    public static double Num(JsonNode? node, bool present = true)
    {
        if (!present) return double.NaN;
        if (node == null) return 0;
        if (node is JsonValue v)
        {
            switch (v.GetValueKind())
            {
                case JsonValueKind.Number: return NumVal(v);
                case JsonValueKind.True: return 1;
                case JsonValueKind.False: return 0;
                case JsonValueKind.String:
                    var s = v.GetValue<string>().Trim();
                    if (s.Length == 0) return 0;
                    return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN;
            }
        }
        return double.NaN;
    }

    static double NumVal(JsonValue v)
    {
        if (v.TryGetValue<double>(out var d)) return d;
        return double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : double.NaN;
    }

    public static bool IsFinite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);

    /// <summary>JS-Wahrheitswert eines JSON-Werts.</summary>
    public static bool Truthy(JsonNode? node)
    {
        if (node == null) return false;
        if (node is JsonObject || node is JsonArray) return true;
        if (node is JsonValue v)
        {
            switch (v.GetValueKind())
            {
                case JsonValueKind.Number: { var d = NumVal(v); return d != 0 && !double.IsNaN(d); }
                case JsonValueKind.String: return v.GetValue<string>().Length > 0;
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Null: return false;
            }
        }
        return true;
    }

    public static JsonNode? Get(JsonNode? node, string key)
        => node is JsonObject o && o.TryGetPropertyValue(key, out var v) ? v : null;

    /// <summary>JS String(v) für einfache Werte (für Vergleiche von IDs).</summary>
    public static string Str(JsonNode? node)
    {
        if (node == null) return "null";
        if (node is JsonValue v)
        {
            switch (v.GetValueKind())
            {
                case JsonValueKind.String: return v.GetValue<string>();
                case JsonValueKind.Number:
                    var d = NumVal(v);
                    return d.ToString("R", CultureInfo.InvariantCulture);
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
            }
        }
        return node.ToJsonString();
    }

    /// <summary>Wie toDate() im Widget: Leerzeichen durch "T" ersetzen, ohne Zeitzone = lokale Zeit.</summary>
    public static DateTimeOffset? ToDate(JsonNode? node)
    {
        if (!Truthy(node)) return null;
        string s;
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String) s = v.GetValue<string>();
        else if (node is JsonValue n && n.GetValueKind() == JsonValueKind.Number) return DateTimeOffset.FromUnixTimeMilliseconds((long)NumVal(n)).ToLocalTime();
        else return null;
        return ParseDate(s);
    }

    public static DateTimeOffset? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var idx = s.IndexOf(' ');
        if (idx >= 0) s = s.Substring(0, idx) + "T" + s.Substring(idx + 1);
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d)) return d;
        return null;
    }

    public static JsonNode? Clone(JsonNode? n) => n?.DeepClone();
}
