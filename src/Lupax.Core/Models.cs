using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Lupax.Core;

/// <summary>Fehler mit HTTP-Status (0 = keine Verbindung bzw. lokaler Fehler) wie mkErr() im Widget.</summary>
public class LupaxException : Exception
{
    public int Status { get; }
    public string? Slug { get; }
    public LupaxException(string message, int status, string? slug = null, Exception? inner = null) : base(message, inner)
    {
        Status = status;
        Slug = slug;
    }
}

/// <summary>Zugangsdaten zur Laufzeit (Passwort nur im Speicher; auf der Platte nur verschlüsselt).</summary>
public class Credentials
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string Token { get; set; } = "";
    public string OrgId { get; set; } = "";
}

/// <summary>Stempelstatus wie normalizeCurrent() im Widget.</summary>
public class StampStatus
{
    public bool StampedIn { get; set; }
    public string? Id { get; set; }
    public string? Organization { get; set; }
    public DateTimeOffset? DateIn { get; set; }
    /// <summary>Timer-Start: date_in + Pausen, damit (jetzt - Since) die Netto-Zeit ergibt.</summary>
    public DateTimeOffset? Since { get; set; }
    public bool OnBreak { get; set; }
    public double NetMs { get; set; }
    public bool Old { get; set; }
    public DateTimeOffset ServerTime { get; set; }

    /// <summary>Rohantwort von /current (für Gehen), wird nicht gespeichert.</summary>
    [JsonIgnore] public JsonObject? Raw { get; set; }

    /// <summary>Aktuelle Netto-Arbeitszeit: läuft lokal weiter, während einer Pause eingefroren.</summary>
    public double LiveNetMs(DateTimeOffset now)
    {
        if (!StampedIn) return 0;
        if (OnBreak || Since == null) return NetMs;
        return Math.Max(0, (now - Since.Value).TotalMilliseconds);
    }
}

public class WeekEntry
{
    public string? Id { get; set; }
    /// <summary>Organisation der Buchung (für Detail-API).</summary>
    public string? OrganizationId { get; set; }
    public DateTimeOffset DateIn { get; set; }
    public DateTimeOffset? DateOut { get; set; }
    public double? NetMs { get; set; }
    public double? BreakMs { get; set; }
}

/// <summary>Pause innerhalb einer Arbeitsbuchung (Web-App: breaks[]).</summary>
public class BreakEntry
{
    public string? Id { get; set; }
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset? End { get; set; }
    public double DurationMs => End != null ? Math.Max(0, (End.Value - Start).TotalMilliseconds) : 0;
}

/// <summary>Vollständige Arbeitsbuchung für Tagesdetail (Web-App Arbeitsübersicht).</summary>
public class WorkScheduleDetail
{
    public string Id { get; set; } = "";
    public string OrganizationId { get; set; } = "";
    public DateTimeOffset DateIn { get; set; }
    public DateTimeOffset? DateOut { get; set; }
    public string Comment { get; set; } = "";
    public string? ProjectTitle { get; set; }
    public long? ProjectId { get; set; }
    public List<BreakEntry> Breaks { get; set; } = new();
    /// <summary>Roh-JSON der Buchung (für Save/End mit entries[]).</summary>
    public System.Text.Json.Nodes.JsonObject? Raw { get; set; }
    public double BreakMs => Breaks.Where(b => b.End != null).Sum(b => b.DurationMs);
    public double GrossMs(DateTimeOffset now)
    {
        var end = DateOut ?? now;
        return Math.Max(0, (end - DateIn).TotalMilliseconds);
    }
    public double NetMs(DateTimeOffset now) => Math.Max(0, GrossMs(now) - BreakMs);
}

/// <summary>Wochenliste wie normalizeWeek() im Widget.</summary>
public class WeekData
{
    public string Key { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public List<WeekEntry> Rows { get; set; } = new();
    public double? WeekWorkMs { get; set; }
    public bool WeekHasOpen { get; set; }
    public long FetchedAt { get; set; }
}

public class DayRow
{
    public string Label { get; set; } = "";
    /// <summary>YYYY-MM-DD des Tages (lokal).</summary>
    public string DayKey { get; set; } = "";
    public bool Today { get; set; }
    public bool Future { get; set; }
    public bool Empty { get; set; }
    public bool Open { get; set; }
    public string Times { get; set; } = "–";
    public string Brk { get; set; } = "";
    public string Dur { get; set; } = "–";
    /// <summary>Netto-ms des Tages (inkl. laufender Buchung); für Fortschrittsbalken.</summary>
    public double NetMs { get; set; }
    /// <summary>Buchungs-IDs dieses Tages (Reihenfolge chronologisch).</summary>
    public List<string> EntryIds { get; set; } = new();
}

public class WeekDisplay
{
    public List<DayRow> Rows { get; set; } = new();
    public double SumMs { get; set; }
    public string Title { get; set; } = "";
}

public class Organization
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>Feld "company" der Organisation (roh, für den Kommen-Aufruf).</summary>
    [JsonIgnore] public JsonNode? Company { get; set; }
    public bool HasCompany { get; set; }
    public override string ToString() => string.IsNullOrEmpty(Title) ? "Organisation " + Id : Title;
}

/// <summary>Projekt-Option für den Dialog „Arbeit starten“ (Web-App SearchProject).</summary>
public class ProjectOption
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public DateTimeOffset? DateStart { get; set; }
    /// <summary>Aus Gruppe type=dispos (Dispositionen) – für Autofill.</summary>
    public bool FromDispo { get; set; }
    public override string ToString() => string.IsNullOrEmpty(Title) ? "Projekt " + Id : Title;

    public static IReadOnlyList<ProjectOption> ParseGroups(JsonNode? data)
    {
        var list = new List<ProjectOption>();
        if (data is not JsonArray groups) return list;
        foreach (var g in groups)
        {
            if (g is not JsonObject go) continue;
            bool dispo = string.Equals(Js.Str(Js.Get(go, "type")), "dispos", StringComparison.OrdinalIgnoreCase);
            if (Js.Get(go, "projects") is not JsonArray projects) continue;
            foreach (var p in projects)
            {
                if (p is not JsonObject po) continue;
                var idN = Js.Get(po, "id");
                if (idN == null) continue;
                long id = idN is JsonValue jv && jv.TryGetValue<long>(out var lid) ? lid
                    : long.TryParse(Js.Str(idN), out var pid) ? pid : 0;
                if (id == 0) continue;
                list.Add(new ProjectOption
                {
                    Id = id,
                    Title = Js.Str(Js.Get(po, "title")),
                    DateStart = Js.ToDate(Js.Get(po, "date_start")),
                    FromDispo = dispo,
                });
            }
        }
        return list;
    }
}

/// <summary>Zustand für die Anzeige, wie loadState() im Widget.</summary>
public class AppState
{
    public bool NeedsSetup { get; set; }
    public StampStatus? Status { get; set; }
    public string? Overtime { get; set; }
    public bool Offline { get; set; }
    public bool AuthFailed { get; set; }
    public string? Error { get; set; }
    public long? SavedAt { get; set; }
    /// <summary>Tages-Soll in Minuten (API oder Einstellung), für Fortschritt.</summary>
    public int DailyTargetMinutes { get; set; } = DailyProgress.DefaultTargetMinutes;
    /// <summary>true, wenn das Soll aus der API kommt (nicht aus der Einstellung).</summary>
    public bool DailyTargetFromApi { get; set; }
    /// <summary>API-Feldname, falls erkannt (nur Info/Diagnose).</summary>
    public string? DailyTargetSource { get; set; }
}

public class ToggleResult
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public StampStatus? Status { get; set; }
    public bool AuthFailed { get; set; }
}
