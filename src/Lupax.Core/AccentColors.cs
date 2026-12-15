using System.Globalization;

namespace Lupax.Core;

/// <summary>
/// Akzentfarbe: Einstellungs-Serialisierung (#RRGGBB), Kontrasttext und Presets.
/// null / leer in settings = Windows-Akzentfarbe folgen.
/// </summary>
public static class AccentColors
{
    /// <summary>Voreinstellungen (Name, Hex) für das Auswahlmenü.</summary>
    public static readonly (string Name, string Hex)[] Presets =
    [
        ("Blau", "#0078D4"),
        ("Türkis", "#00B7C3"),
        ("Grün", "#10893E"),
        ("Lime", "#7FBA00"),
        ("Gelb", "#FFB900"),
        ("Orange", "#F7630C"),
        ("Rot", "#E81123"),
        ("Pink", "#E3008C"),
        ("Lila", "#8764B8"),
        ("Grau", "#69797E"),
        ("Petrol", "#0F766E"),
        ("Indigo", "#5B5FC7"),
    ];

    /// <summary>Normalisiert auf „#RRGGBB“ (Großbuchstaben) oder null bei ungültig/leer (= Windows).</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!TryParseRgb(value, out int r, out int g, out int b)) return null;
        return ToHex(r, g, b);
    }

    /// <summary>Parst „#RRGGBB“, „RRGGBB“ oder „#RGB“.</summary>
    public static bool TryParseRgb(string? value, out int r, out int g, out int b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var s = value.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 3)
        {
            // #RGB → #RRGGBB
            s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        }
        if (s.Length != 6) return false;
        if (!int.TryParse(s.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)) return false;
        if (!int.TryParse(s.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)) return false;
        if (!int.TryParse(s.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b)) return false;
        return true;
    }

    public static string ToHex(int r, int g, int b) =>
        "#" + r.ToString("X2", CultureInfo.InvariantCulture)
            + g.ToString("X2", CultureInfo.InvariantCulture)
            + b.ToString("X2", CultureInfo.InvariantCulture);

    /// <summary>true, wenn die Einstellung einer Preset-Farbe entspricht.</summary>
    public static bool IsPreset(string? hex) =>
        Normalize(hex) is string n && Presets.Any(p => string.Equals(p.Hex, n, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Textfarbe auf dem Akzent: Schwarz auf hellen, Weiß auf dunklen Flächen (YIQ-Helligkeit).
    /// </summary>
    public static bool UseDarkTextOn(int r, int g, int b) =>
        (r * 299 + g * 587 + b * 114) / 1000 >= 128;

    /// <summary>„#FFFFFF“ oder „#000000“ je nach Kontrast zum Hintergrund.</summary>
    public static string ContrastTextHex(int r, int g, int b) =>
        UseDarkTextOn(r, g, b) ? "#000000" : "#FFFFFF";

    public static string ContrastTextHex(string? accentHex)
    {
        if (!TryParseRgb(accentHex, out int r, out int g, out int b))
            return "#FFFFFF";
        return ContrastTextHex(r, g, b);
    }

    /// <summary>WCAG relative luminance (sRGB).</summary>
    public static double RelativeLuminance(int r, int g, int b)
    {
        static double Lin(int c)
        {
            double s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
    }

    /// <summary>
    /// ColorDialog.CustomColors (COLORREF BGR) ↔ Hex-Liste für settings.json.
    /// </summary>
    public static int[] ToColorDialogCustoms(IEnumerable<string?>? hexList)
    {
        var list = new List<int>();
        if (hexList != null)
        {
            foreach (var h in hexList)
            {
                if (!TryParseRgb(h, out int r, out int g, out int b)) continue;
                list.Add(r | (g << 8) | (b << 16)); // COLORREF
                if (list.Count >= 16) break;
            }
        }
        while (list.Count < 16) list.Add(0xFFFFFF);
        return list.ToArray();
    }

    public static List<string> FromColorDialogCustoms(int[]? customs)
    {
        var res = new List<string>();
        if (customs == null) return res;
        foreach (var c in customs)
        {
            int r = c & 0xFF, g = (c >> 8) & 0xFF, b = (c >> 16) & 0xFF;
            // Standard-Weiß-Slots überspringen
            if (r == 255 && g == 255 && b == 255) continue;
            var hex = ToHex(r, g, b);
            if (!res.Contains(hex, StringComparer.OrdinalIgnoreCase)) res.Add(hex);
        }
        return res;
    }
}
