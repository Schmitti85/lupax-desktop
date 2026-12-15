using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lupax.Core;

/// <summary>Verschlüsselung für Passwort und Token (unter Windows: DPAPI, Benutzerbereich).</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

public class AppSettings
{
    public string Email { get; set; } = "";
    /// <summary>Passwort, verschlüsselt (Base64). Niemals im Klartext.</summary>
    public string? PasswordProtected { get; set; }
    /// <summary>Lupax-Token, verschlüsselt (Base64).</summary>
    public string? TokenProtected { get; set; }
    public string OrgId { get; set; } = "";
    public bool AlwaysOnTop { get; set; }
    /// <summary>Kompaktmodus: Wochenansicht ausblenden, Fenster niedriger. Standard aus (fehlendes Feld = false).</summary>
    public bool CompactMode { get; set; }
    /// <summary>Soll-Arbeitszeit pro Tag in Minuten (Standard 480 = 8 h), falls die API kein Tagesziel liefert.</summary>
    public int DailyTargetMinutes { get; set; } = DailyProgress.DefaultTargetMinutes;
    /// <summary>Darstellung: "system" (Standard, folgt Windows), "light" oder "dark".</summary>
    public string ThemeMode { get; set; } = "system";
    /// <summary>
    /// App-Akzentfarbe als „#RRGGBB“. null/fehlend = Windows-Akzentfarbe (wie bisher).
    /// </summary>
    public string? AccentColor { get; set; }
    /// <summary>Zuletzt gewählte eigene Farben für den ColorDialog (Hex-Liste).</summary>
    public List<string>? CustomAccentColors { get; set; }
    /// <summary>
    /// Glas-Design-Intensität 0–100 (0 = aus / deckend). Fehlendes Feld = 0.
    /// </summary>
    public int GlassIntensity { get; set; } = GlassEffect.DefaultIntensity;
    /// <summary>Einmal täglich beim Start still nach Updates suchen (Popup nur, wenn es eins gibt).</summary>
    public bool AutoUpdateCheck { get; set; } = true;
    /// <summary>Datum (yyyy-MM-dd) der letzten automatischen Update-Prüfung.</summary>
    public string? LastUpdateCheck { get; set; }
    /// <summary>Nur für Tests: andere API-Adresse (z. B. http://127.0.0.1:18791/api). Leer = Lupax.</summary>
    public string? ApiBase { get; set; }
    /// <summary>Zuletzt gezogene Fensterposition (auch ohne „Immer im Vordergrund“; fehlend = Standard unten rechts).</summary>
    public int? WindowLeft { get; set; }
    public int? WindowTop { get; set; }
    /// <summary>DeviceName des Monitors zur gespeicherten Position (optional, für Multi-Monitor).</summary>
    public string? WindowScreen { get; set; }
    /// <summary>Fenster beim Start zeigen (wenn es beim Beenden angeheftet und offen war).</summary>
    public bool ShowWindowOnStart { get; set; }
}

public class AppCache
{
    public StampStatus? Status { get; set; }
    public string? Overtime { get; set; }
    public long? SavedAt { get; set; }
    public Dictionary<string, WeekData> Weeks { get; set; } = new();
    /// <summary>Aus der API erkanntes Tages-Soll (Minuten); null = nicht vorhanden.</summary>
    public int? ApiDailyTargetMinutes { get; set; }
    /// <summary>Welches API-Feld das Soll lieferte (z. B. summary.daily_hours).</summary>
    public string? ApiDailyTargetField { get; set; }
}

/// <summary>Einstellungen, Zugangsdaten (verschlüsselt) und Cache in einem Ordner, z. B. %APPDATA%\Lupax Desktop.</summary>
public class AppStore
{
    public string Dir { get; }
    readonly ISecretProtector _protector;
    readonly object _lock = new();
    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public AppSettings Settings { get; private set; } = new();
    public AppCache Cache { get; private set; } = new();

    string SettingsPath => Path.Combine(Dir, "settings.json");
    string CachePath => Path.Combine(Dir, "cache.json");

    public AppStore(string dir, ISecretProtector protector)
    {
        Dir = dir;
        _protector = protector;
        Directory.CreateDirectory(dir);
        Settings = ReadJson<AppSettings>(SettingsPath) ?? new AppSettings();
        Settings.GlassIntensity = GlassEffect.Clamp(Settings.GlassIntensity);
        Cache = ReadJson<AppCache>(CachePath) ?? new AppCache();
        Cache.Weeks ??= new();
    }

    static T? ReadJson<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8), JsonOpts) : null; }
        catch { return null; }
    }

    void WriteJson(string path, object obj)
    {
        lock (_lock)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(obj, obj.GetType(), JsonOpts), new UTF8Encoding(false));
            File.Move(tmp, path, true);
        }
    }

    public void SaveSettings() { try { WriteJson(SettingsPath, Settings); } catch { } }

    public void SaveCache()
    {
        try
        {
            var cutoff = Format.Ymd(Js.Now().AddDays(-400));
            Cache.Weeks = Cache.Weeks.Where(kv => string.CompareOrdinal(kv.Key, cutoff) >= 0 && kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value);
            WriteJson(CachePath, Cache);
        }
        catch { }
    }

    public string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        return Convert.ToBase64String(_protector.Protect(Encoding.UTF8.GetBytes(plain)));
    }

    public string Unprotect(string? b64)
    {
        if (string.IsNullOrEmpty(b64)) return "";
        try { return Encoding.UTF8.GetString(_protector.Unprotect(Convert.FromBase64String(b64))); }
        catch { return ""; }
    }

    public Credentials? LoadCredentials()
    {
        var pw = Unprotect(Settings.PasswordProtected);
        if (string.IsNullOrEmpty(Settings.Email) || string.IsNullOrEmpty(pw)) return null;
        return new Credentials { Email = Settings.Email, Password = pw, Token = Unprotect(Settings.TokenProtected), OrgId = Settings.OrgId ?? "" };
    }

    public void SaveCredentials(Credentials c)
    {
        Settings.Email = c.Email;
        Settings.PasswordProtected = Protect(c.Password);
        Settings.TokenProtected = Protect(c.Token);
        Settings.OrgId = c.OrgId ?? "";
        SaveSettings();
    }

    /// <summary>Alle Wochen und den Status verwerfen (z. B. nach Wechsel des Kontos).</summary>
    public void ClearCache()
    {
        Cache = new AppCache();
        SaveCache();
    }
}
