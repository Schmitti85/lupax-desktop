using System.Globalization;
using System.Text.Json.Nodes;

namespace Lupax.Core;

/// <summary>
/// Tagesfortschritt: Soll-Arbeitszeit (API oder Einstellung) und Balken-/Tooltip-Berechnung.
/// </summary>
public static class DailyProgress
{
    public const int DefaultTargetMinutes = 480; // 8 h
    public const int MinTargetMinutes = 60;
    public const int MaxTargetMinutes = 24 * 60;

    /// <summary>Voreinstellungen für das Tray-Menü (Minuten).</summary>
    public static readonly int[] PresetMinutes = { 360, 420, 450, 480, 510, 540 }; // 6 / 7 / 7,5 / 8 / 8,5 / 9 h

    public static int ClampTargetMinutes(int minutes) =>
        Math.Clamp(minutes <= 0 ? DefaultTargetMinutes : minutes, MinTargetMinutes, MaxTargetMinutes);

    /// <summary>
    /// API-Soll (falls erkannt) schlägt die Einstellung; sonst DailyTargetMinutes.
    /// </summary>
    public static int ResolveTargetMinutes(int? apiMinutes, int settingMinutes)
    {
        if (apiMinutes is int a && a > 0) return ClampTargetMinutes(a);
        return ClampTargetMinutes(settingMinutes);
    }

    /// <summary>
    /// Sucht in API-JSON nach Soll/Tagesziel (Minuten). Bekannte Schlüssel u. a. target, soll, plan, should, hours_per_day.
    /// Stundenwerte (&lt; 24) werden in Minuten umgerechnet.
    /// </summary>
    public static int? TryExtractTargetMinutes(params JsonNode?[] roots)
    {
        var found = TryExtractTarget(roots);
        return found?.Minutes;
    }

    /// <summary>Wie TryExtractTargetMinutes, inkl. Feldpfad (z. B. summary.daily_hours).</summary>
    public static (int Minutes, string Field)? TryExtractTarget(params JsonNode?[] roots)
    {
        foreach (var root in roots)
        {
            var hit = FindTarget(root, 0, "");
            if (hit != null) return (ClampTargetMinutes(hit.Value.Minutes), hit.Value.Field);
        }
        return null;
    }

    static readonly HashSet<string> TargetKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "target_minutes", "targetMinutes", "daily_target_minutes", "dailyTargetMinutes",
        "soll_minutes", "sollMinutes", "should_minutes", "shouldMinutes",
        "plan_minutes", "planMinutes", "planned_minutes", "plannedMinutes",
        "daily_target", "dailyTarget", "target", "soll", "should", "plan", "planned",
        "hours_per_day", "hoursPerDay", "daily_hours", "dailyHours", "work_hours", "workHours",
        "target_hours", "targetHours", "soll_hours", "sollHours", "day_hours", "dayHours",
    };

    static (int Minutes, string Field)? FindTarget(JsonNode? node, int depth, string path)
    {
        if (node == null || depth > 6) return null;
        if (node is JsonObject obj)
        {
            foreach (var kv in obj)
            {
                if (TargetKeys.Contains(kv.Key))
                {
                    var m = CoerceToMinutes(kv.Value);
                    if (m != null) return (m.Value, string.IsNullOrEmpty(path) ? kv.Key : path + "." + kv.Key);
                }
            }
            // summary / settings / contract zuerst
            foreach (var prefer in new[] { "summary", "settings", "contract", "work_schedule", "workSchedule", "profile" })
            {
                if (obj.TryGetPropertyValue(prefer, out var child))
                {
                    var m = FindTarget(child, depth + 1, string.IsNullOrEmpty(path) ? prefer : path + "." + prefer);
                    if (m != null) return m;
                }
            }
            foreach (var kv in obj)
            {
                if (TargetKeys.Contains(kv.Key)) continue;
                if (kv.Key.Equals("overtime", StringComparison.OrdinalIgnoreCase)) continue;
                var m = FindTarget(kv.Value, depth + 1, string.IsNullOrEmpty(path) ? kv.Key : path + "." + kv.Key);
                if (m != null) return m;
            }
        }
        else if (node is JsonArray arr)
        {
            for (int i = 0; i < arr.Count; i++)
            {
                var m = FindTarget(arr[i], depth + 1, path + "[" + i + "]");
                if (m != null) return m;
            }
        }
        return null;
    }

    /// <summary>Zahl als Minuten: &lt; 24 → Stunden, sonst Minuten (1‥24·60).</summary>
    public static int? CoerceToMinutes(JsonNode? n)
    {
        if (n == null) return null;
        double v;
        if (n is JsonValue jv)
        {
            if (jv.TryGetValue<double>(out var d)) v = d;
            else if (jv.TryGetValue<int>(out var i)) v = i;
            else if (jv.TryGetValue<long>(out var l)) v = l;
            else if (jv.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) v = p;
            else return null;
        }
        else return null;
        if (!double.IsFinite(v) || v <= 0) return null;
        // typische Stunden (z. B. 7.5, 8)
        if (v <= 24) return (int)Js.Round(v * 60);
        if (v <= MaxTargetMinutes) return (int)Js.Round(v);
        return null;
    }

    /// <summary>Netto-Arbeitszeit des heutigen Tages (geschlossene + laufende Buchung).</summary>
    public static double TodayNetMs(WeekData? week, StampStatus? status, DateTimeOffset now)
    {
        var today = Format.Ymd(now);
        double sum = 0;
        bool sawOpen = false;
        if (week?.Rows != null)
        {
            foreach (var e in week.Rows)
            {
                if (Format.Ymd(e.DateIn) != today) continue;
                if (e.DateOut == null)
                {
                    sawOpen = true;
                    if (status != null && status.StampedIn &&
                        (string.IsNullOrEmpty(status.Id) || string.IsNullOrEmpty(e.Id) || status.Id == e.Id))
                        sum += status.LiveNetMs(now);
                    else if (e.BreakMs != null)
                        sum += Math.Max(0, (now - e.DateIn).TotalMilliseconds - e.BreakMs.Value);
                    else
                        sum += Math.Max(0, (now - e.DateIn).TotalMilliseconds);
                }
                else sum += e.NetMs ?? 0;
            }
        }
        // Laufende Buchung heute, aber noch nicht in der Wochenliste
        if (!sawOpen && status?.StampedIn == true && status.DateIn != null && Format.Ymd(status.DateIn.Value) == today)
            sum += status.LiveNetMs(now);
        return Math.Max(0, sum);
    }

    /// <summary>
    /// Fortschritt anzeigen: heute gebucht (oder noch eingestempelt). Ausblenden, wenn heute keine Buchung.
    /// </summary>
    public static bool ShowForToday(WeekData? week, StampStatus? status, DateTimeOffset now)
    {
        var today = Format.Ymd(now);
        if (status?.StampedIn == true && status.DateIn != null && Format.Ymd(status.DateIn.Value) == today)
            return true;
        if (week?.Rows == null) return false;
        return week.Rows.Any(e => Format.Ymd(e.DateIn) == today);
    }

    /// <summary>Tagesfortschritt für Balken, Farbe und Tooltip.</summary>
    public static ProgressSnapshot Compute(double workedMs, int targetMinutes)
    {
        int target = ClampTargetMinutes(targetMinutes);
        double targetMs = target * 60000.0;
        double worked = Math.Max(0, workedMs);
        double ratio = targetMs > 0 ? worked / targetMs : 0;
        bool over = worked >= targetMs;
        string tip = Format.HmShort(worked) + " h von " + Format.HmShort(targetMs) + " h";
        return new ProgressSnapshot(worked, target, ratio, over, tip);
    }

    /// <summary>
    /// Wochenzeilen-Balken: Primäranteil und Überstundenanteil (Summe ≤ 1, gekappt).
    /// Unter Soll: nur Primär = worked/target. Über Soll: volle Breite, split proportional.
    /// </summary>
    public static (double Primary, double Overtime) BarSegments(double workedMs, int targetMinutes)
    {
        int target = ClampTargetMinutes(targetMinutes);
        double targetMs = target * 60000.0;
        double worked = Math.Max(0, workedMs);
        if (targetMs <= 0 || worked <= 0) return (0, 0);
        double r = worked / targetMs;
        if (r <= 1) return (r, 0);
        // volle Breite: Primär = Soll/Ist, Rest = Überstunden
        double primary = 1.0 / r;
        return (primary, 1.0 - primary);
    }

    /// <summary>Füllstand 0‥1 für schmalen Tagesbalken (Überstunden → 1.0, Farbe separat).</summary>
    public static double DailyBarFill(double workedMs, int targetMinutes)
    {
        var s = Compute(workedMs, targetMinutes);
        return Math.Min(1.0, s.Ratio);
    }
}

/// <summary>Ergebnis der Fortschrittsberechnung.</summary>
public readonly record struct ProgressSnapshot(
    double WorkedMs,
    int TargetMinutes,
    double Ratio,
    bool OverTarget,
    string Tooltip);
