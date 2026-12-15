using System.Globalization;

namespace Lupax.Core;

/// <summary>Datums- und Zeitformate wie im Scriptile-Widget.</summary>
public static class Format
{
    public const int MaxBackWeeks = 52;
    public static readonly string[] MonthShort = { "Jan", "Feb", "Mär", "Apr", "Mai", "Jun", "Jul", "Aug", "Sep", "Okt", "Nov", "Dez" };
    public static readonly string[] Weekdays = { "So", "Mo", "Di", "Mi", "Do", "Fr", "Sa" };

    static string P2(int n) => n.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>HH:mm in lokaler Zeit.</summary>
    public static string Hm(DateTimeOffset d)
    {
        var l = d.ToLocalTime();
        return P2(l.Hour) + ":" + P2(l.Minute);
    }

    /// <summary>"3:12 h" (gerundete Minuten).</summary>
    public static string DurText(double ms) => HmShort(ms) + " h";

    /// <summary>"3:12" (gerundete Minuten).</summary>
    public static string HmShort(double ms)
    {
        var m = (long)Math.Max(0, Js.Round(ms / 60000));
        return (m / 60).ToString(CultureInfo.InvariantCulture) + ":" + P2((int)(m % 60));
    }

    /// <summary>Live-Zeit "h:mm:ss".</summary>
    public static string Hms(double ms)
    {
        var s = (long)Math.Max(0, Math.Floor(ms / 1000));
        long h = s / 3600, m = (s % 3600) / 60, sec = s % 60;
        return h.ToString(CultureInfo.InvariantCulture) + ":" + P2((int)m) + ":" + P2((int)sec);
    }

    /// <summary>Datum im Format der Lupax-Web-App: YYYY-MM-DDTHH:mm:ss±HH:MM (lokale Zeit mit Offset).</summary>
    public static string LupaxDate(DateTimeOffset d)
    {
        var l = d.ToLocalTime();
        return l.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss", CultureInfo.InvariantCulture) + l.ToString("zzz", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Zeitpunkt wie die Lupax-Web-App ihn im Pausen-Dialog schickt: Uhrzeit auf volle Minuten (Formularfeld HH:MM),
    /// als JavaScript-Date serialisiert (Date.toJSON, UTC), z. B. "2026-12-15T11:00:00.000Z".
    /// </summary>
    public static string WebDate(DateTimeOffset d)
    {
        var m = TruncMinute(d);
        return m.UtcDateTime.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>Auf volle Minute (lokale Zeit) abschneiden.</summary>
    public static DateTimeOffset TruncMinute(DateTimeOffset d)
    {
        var l = d.ToLocalTime();
        return new DateTimeOffset(l.Year, l.Month, l.Day, l.Hour, l.Minute, 0, l.Offset);
    }

    public static string Ymd(DateTime d) => d.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture);
    public static string Ymd(DateTimeOffset d) => Ymd(d.ToLocalTime().DateTime);

    public static DateTime ParseYmd(string s) => DateTime.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Montag und Sonntag der Woche, in der "now" liegt (lokale Zeit).</summary>
    public static (DateTime Mon, DateTime Sun) WeekRange(DateTimeOffset now)
    {
        var d = now.ToLocalTime().Date;
        var back = ((int)d.DayOfWeek + 6) % 7;
        var mon = d.AddDays(-back);
        return (mon, mon.AddDays(6));
    }

    /// <summary>Montag der Woche mit Abstand "offset" (0 = aktuell, -1 = Vorwoche).</summary>
    public static DateTime WeekMondayFor(int offset, DateTimeOffset? now = null)
        => WeekRange(now ?? Js.Now()).Mon.AddDays(7 * offset);

    public static int ClampOffset(int n) => n > 0 ? 0 : Math.Max(-MaxBackWeeks, n);

    public static int IsoWeekNumber(DateTime d) => ISOWeek.GetWeekOfYear(d);
}
