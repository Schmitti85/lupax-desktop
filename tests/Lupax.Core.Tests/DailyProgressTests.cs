using System.Text.Json.Nodes;
using Lupax.Core;

namespace Lupax.Core.Tests;

public class DailyProgressTests
{
    static readonly TimeSpan Tz = TimeSpan.FromHours(1);

    [Fact]
    public void ResolveTarget_ApiBeatsSetting()
    {
        Assert.Equal(480, DailyProgress.ResolveTargetMinutes(null, 480));
        Assert.Equal(450, DailyProgress.ResolveTargetMinutes(null, 450));
        Assert.Equal(420, DailyProgress.ResolveTargetMinutes(420, 480));
        Assert.Equal(480, DailyProgress.ResolveTargetMinutes(0, 480)); // 0 = ungültig → Setting
        Assert.Equal(60, DailyProgress.ResolveTargetMinutes(30, 480)); // geklemmt auf Min
    }

    [Fact]
    public void CoerceToMinutes_HoursAndMinutes()
    {
        Assert.Equal(480, DailyProgress.CoerceToMinutes(JsonValue.Create(8)));
        Assert.Equal(450, DailyProgress.CoerceToMinutes(JsonValue.Create(7.5)));
        Assert.Equal(480, DailyProgress.CoerceToMinutes(JsonValue.Create(480)));
        Assert.Equal(360, DailyProgress.CoerceToMinutes(JsonValue.Create("6")));
        Assert.Null(DailyProgress.CoerceToMinutes(JsonValue.Create(0)));
        Assert.Null(DailyProgress.CoerceToMinutes(null));
    }

    [Fact]
    public void TryExtractTarget_FromAccountSummaryAndCurrent()
    {
        var acc = JsonNode.Parse("""{"summary":{"daily_hours":7.5,"overtime":[{"value":1}]}}""")!;
        var a = DailyProgress.TryExtractTarget(acc);
        Assert.Equal(450, a?.Minutes);
        Assert.Equal("summary.daily_hours", a?.Field);

        var accSoll = JsonNode.Parse("""{"settings":{"soll_minutes":420}}""")!;
        Assert.Equal(420, DailyProgress.TryExtractTargetMinutes(accSoll));
        Assert.Equal("settings.soll_minutes", DailyProgress.TryExtractTarget(accSoll)?.Field);

        var current = JsonNode.Parse("""{"id":1,"date_in":"2026-12-15T08:00:00+01:00","target":8}""")!;
        Assert.Equal(480, DailyProgress.TryExtractTargetMinutes(current));

        var empty = JsonNode.Parse("""{"summary":{"overtime":[{"value":3.5}]}}""")!;
        Assert.Null(DailyProgress.TryExtractTargetMinutes(empty));
    }

    [Fact]
    public void TodayNetMs_Closed_Running_Breaks()
    {
        var now = new DateTimeOffset(2026, 12, 15, 12, 0, 0, Tz);
        var week = new WeekData
        {
            Key = "2026-12-14",
            Rows =
            [
                // gestern – ignorieren
                new WeekEntry { Id = "y", DateIn = new DateTimeOffset(2026, 12, 14, 9, 0, 0, Tz), DateOut = new DateTimeOffset(2026, 12, 14, 17, 0, 0, Tz), NetMs = 8 * 3600000 },
                // heute geschlossen 08:00–10:00 = 2 h
                new WeekEntry { Id = "a", DateIn = new DateTimeOffset(2026, 12, 15, 8, 0, 0, Tz), DateOut = new DateTimeOffset(2026, 12, 15, 10, 0, 0, Tz), NetMs = 2 * 3600000, BreakMs = 0 },
                // heute offen ab 11:00, 30 min Pause in BreakMs
                new WeekEntry { Id = "b", DateIn = new DateTimeOffset(2026, 12, 15, 11, 0, 0, Tz), DateOut = null, BreakMs = 30 * 60000 },
            ],
        };
        var status = new StampStatus
        {
            StampedIn = true,
            Id = "b",
            DateIn = week.Rows[2].DateIn,
            Since = new DateTimeOffset(2026, 12, 15, 11, 30, 0, Tz), // Netto läuft ab After-Pause
            NetMs = 30 * 60000,
            OnBreak = false,
        };
        // closed 2h + live 30 min (12:00 - 11:30) = 2.5 h
        Assert.Equal(2.5 * 3600000, DailyProgress.TodayNetMs(week, status, now), 0);

        // Pause: LiveNetMs friert ein
        status.OnBreak = true;
        status.NetMs = 30 * 60000;
        Assert.Equal(2.5 * 3600000, DailyProgress.TodayNetMs(week, status, now), 0);
    }

    [Fact]
    public void TodayNetMs_RunningOnlyFromStatus_WhenWeekMissing()
    {
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, Tz);
        var status = new StampStatus
        {
            StampedIn = true,
            Id = "9",
            DateIn = new DateTimeOffset(2026, 12, 15, 8, 0, 0, Tz),
            Since = new DateTimeOffset(2026, 12, 15, 8, 0, 0, Tz),
            NetMs = 0,
        };
        Assert.Equal(2 * 3600000, DailyProgress.TodayNetMs(null, status, now), 0);
        Assert.True(DailyProgress.ShowForToday(null, status, now));
        Assert.False(DailyProgress.ShowForToday(null, new StampStatus { StampedIn = false }, now));
    }

    [Fact]
    public void Compute_Overtime_And_Tooltip()
    {
        var under = DailyProgress.Compute(4 * 3600000, 480);
        Assert.False(under.OverTarget);
        Assert.Equal(0.5, under.Ratio, 5);
        Assert.Equal("4:00 h von 8:00 h", under.Tooltip);
        Assert.Equal(0.5, DailyProgress.DailyBarFill(4 * 3600000, 480), 5);

        var over = DailyProgress.Compute(9 * 3600000, 480);
        Assert.True(over.OverTarget);
        Assert.Equal(1.125, over.Ratio, 5);
        Assert.Equal(1.0, DailyProgress.DailyBarFill(9 * 3600000, 480), 5);
        Assert.Equal("9:00 h von 8:00 h", over.Tooltip);
    }

    [Fact]
    public void BarSegments_Under_And_Over()
    {
        var (p0, o0) = DailyProgress.BarSegments(0, 480);
        Assert.Equal(0, p0);
        Assert.Equal(0, o0);

        var (p1, o1) = DailyProgress.BarSegments(4 * 3600000, 480);
        Assert.Equal(0.5, p1, 5);
        Assert.Equal(0, o1);

        var (p2, o2) = DailyProgress.BarSegments(8 * 3600000, 480);
        Assert.Equal(1.0, p2, 5);
        Assert.Equal(0, o2);

        // 10 h bei 8 h Soll → primary 0.8, OT 0.2
        var (p3, o3) = DailyProgress.BarSegments(10 * 3600000, 480);
        Assert.Equal(0.8, p3, 5);
        Assert.Equal(0.2, o3, 5);
        Assert.Equal(1.0, p3 + o3, 5);
    }

    [Fact]
    public void WeekRows_ExposeNetMs_ForBars()
    {
        var now = new DateTimeOffset(2026, 12, 15, 12, 0, 0, Tz);
        var mon = Format.WeekMondayFor(0, now);
        var week = new WeekData
        {
            Key = Format.Ymd(mon),
            From = Format.Ymd(mon),
            To = Format.Ymd(mon.AddDays(6)),
            Rows =
            [
                new WeekEntry
                {
                    Id = "1",
                    DateIn = new DateTimeOffset(2026, 12, 15, 8, 0, 0, Tz),
                    DateOut = new DateTimeOffset(2026, 12, 15, 12, 0, 0, Tz),
                    NetMs = 4 * 3600000,
                    BreakMs = 0,
                },
            ],
        };
        var disp = WeekLogic.WeekRows(week, null, now);
        var today = disp.Rows.Single(r => r.Today);
        Assert.Equal(4 * 3600000, today.NetMs, 0);
        Assert.Equal("4:00", today.Dur);
    }
}
