using System.Text.Json.Nodes;

namespace Lupax.Core.Tests;

/// <summary>Kommen mit Startzeit: Request wie die Lupax-Web-App („Arbeit starten“ mit geänderter Uhrzeit).</summary>
[Collection("mock")]
public class StartTimeTests
{
    readonly MockServer M;
    public StartTimeTests(MockServer m) { M = m; }

    static readonly System.Text.Json.JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    LupaxApi NewApi() => new(new Credentials { Email = "chris@example.org", Password = "geheim123" }, M.Base);

    static DateTimeOffset StartToday(DateTimeOffset now)
    {
        // 90 Minuten vorher, aber nicht vor 00:00 heute
        var s = Format.TruncMinute(now.AddMinutes(-90));
        return s.Date < now.LocalDateTime.Date ? new DateTimeOffset(now.LocalDateTime.Date, now.Offset) : s;
    }

    [Fact]
    public async Task ClockInAt_RequestMatchesWebApp()
    {
        M.Reset();
        var now = DateTimeOffset.Now;
        var start = StartToday(now);
        var t0 = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var r = await NewApi().ClockInAt(start);
        var t1 = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        Assert.True(r.Ok, r.Message);
        Assert.Equal("Gekommen um " + Format.Hm(start), r.Message);
        Assert.True(r.Status!.StampedIn);
        Assert.Equal(start, r.Status.DateIn);
        var post = M.Log().Single(x => (string)x!["method"]! == "POST" && ((string)x["path"]!).EndsWith("/work-schedule"))!;
        Assert.Equal("/v1/organizations/20/work-schedule", (string)post["path"]!);
        var body = post["body"]!.AsObject();
        // date_ref = jetzt (Sekunden können zwischen t0 und t1 liegen) -> vergleichen gegen beide Referenzen
        var refs = new[] { t0, t1 }.Select(t => WidgetRef.Run(M.RefDir, new JsonObject
        {
            ["cmd"] = "webClockInBody", ["org"] = 20, ["company"] = 5,
            ["start"] = start.ToUnixTimeMilliseconds(), ["ref"] = Js.ParseDate((string)body["date_ref"]!)!.Value.ToUnixTimeMilliseconds(),
        })!).ToArray();
        Assert.Equal((string)refs[0]["path"]!, (string)post["path"]!);
        Assert.Equal(refs[0]["body"]!.ToJsonString(), body.ToJsonString());
        Assert.Equal(Format.LupaxDate(start), (string)body["date"]!);
        var dateRef = Js.ParseDate((string)body["date_ref"]!)!.Value.ToUnixTimeMilliseconds();
        Assert.InRange(dateRef, t0 - 1000, t1 + 1000);
        Assert.Matches("""^\{"verify":"app","date":"[^"]+:00\+\d\d:00","date_ref":"[^"]+","comment":"","entry":\{"type":"working"\},"company":5\}$""", body.ToJsonString(Relaxed));
    }

    [Fact]
    public async Task ClockInAt_AlreadyStampedIn_DoesNotClockOut()
    {
        var now = DateTimeOffset.Now;
        M.Reset(new JsonObject { ["current"] = new JsonObject { ["id"] = 1, ["date_in"] = Format.LupaxDate(now.AddHours(-1)), ["date_out"] = null, ["break"] = 0, ["organization"] = 20 } });
        var r = await NewApi().ClockInAt(StartToday(now));
        Assert.False(r.Ok);
        Assert.StartsWith("Bereits eingestempelt seit ", r.Message);
        Assert.DoesNotContain(M.Log(), x => (string)x!["method"]! == "POST" && ((string)x["path"]!).Contains("work-schedule"));
    }

    [Fact]
    public async Task ClockInAt_Future_Refuses()
    {
        M.Reset();
        var r = await NewApi().ClockInAt(DateTimeOffset.Now.AddMinutes(5));
        // Kurz vor Mitternacht wäre +5 min morgen -> andere Meldung, beides ist eine Ablehnung
        Assert.False(r.Ok);
        Assert.StartsWith("Nicht eingestempelt: Die Startzeit", r.Message);
        Assert.Empty(M.Log());
    }

    [Fact]
    public void ValidateStart_Rules()
    {
        var now = new DateTimeOffset(2026, 12, 15, 10, 7, 30, TimeSpan.FromHours(1));
        Assert.Null(LupaxApi.ValidateStart(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.FromHours(1)), now));
        Assert.Null(LupaxApi.ValidateStart(new DateTimeOffset(2026, 12, 15, 10, 7, 0, TimeSpan.FromHours(1)), now));
        Assert.Equal("Die Startzeit liegt in der Zukunft.", LupaxApi.ValidateStart(new DateTimeOffset(2026, 12, 15, 10, 8, 0, TimeSpan.FromHours(1)), now));
        Assert.Equal("Die Startzeit muss heute liegen.", LupaxApi.ValidateStart(new DateTimeOffset(2026, 12, 14, 23, 59, 0, TimeSpan.FromHours(1)), now));
    }

    [Fact]
    public void ClockInBody_WithoutStart_Unchanged()
    {
        var org = new Organization { Id = "20", HasCompany = true, Company = 5 };
        var now = new DateTimeOffset(2026, 12, 15, 10, 7, 30, TimeSpan.FromHours(1));
        Assert.Equal("""{"verify":"app","date":"2026-12-15T10:07:30+01:00","date_ref":"2026-12-15T10:07:30+01:00","comment":"","entry":{"type":"working"},"company":5}""",
            LupaxApi.ClockInBody(org, now).ToJsonString(Relaxed));
        Assert.Equal("""{"verify":"app","date":"2026-12-15T08:30:00+01:00","date_ref":"2026-12-15T10:07:30+01:00","comment":"","entry":{"type":"working"},"company":5}""",
            LupaxApi.ClockInBody(org, now, new DateTimeOffset(2026, 12, 15, 8, 30, 0, TimeSpan.FromHours(1))).ToJsonString(Relaxed));
    }

    [Fact]
    public void ClockInBody_WithProject_MatchesWebApp()
    {
        var org = new Organization { Id = "20", HasCompany = true, Company = 5 };
        var now = new DateTimeOffset(2026, 12, 15, 10, 7, 30, TimeSpan.FromHours(1));
        var start = new DateTimeOffset(2026, 12, 15, 8, 30, 0, TimeSpan.FromHours(1));
        Assert.Equal("""{"verify":"app","date":"2026-12-15T08:30:00+01:00","date_ref":"2026-12-15T10:07:30+01:00","comment":"","entry":{"type":"working","project":501},"company":5}""",
            LupaxApi.ClockInBody(org, now, start, 501).ToJsonString(Relaxed));
    }

    [Fact]
    public async Task ClockInAt_WithProject_SendsEntryProject()
    {
        M.Reset();
        var now = DateTimeOffset.Now;
        var start = StartToday(now);
        var r = await NewApi().ClockInAt(start, 501);
        Assert.True(r.Ok, r.Message);
        var post = M.Log().Single(x => (string)x!["method"]! == "POST" && ((string)x["path"]!).EndsWith("/work-schedule"))!;
        var body = post["body"]!.AsObject();
        Assert.Equal(501, (long)body["entry"]!["project"]!);
        Assert.Equal("working", (string)body["entry"]!["type"]!);
        Assert.Equal(Format.LupaxDate(start), (string)body["date"]!);
    }

    [Fact]
    public async Task FetchClockInProjects_And_PreferDispo()
    {
        M.Reset();
        var projects = await NewApi().FetchClockInProjects(DateTimeOffset.Now);
        Assert.Contains(projects, p => p.Id == 501 && p.FromDispo);
        Assert.Contains(projects, p => p.Id == 601 && !p.FromDispo);
        var pref = LupaxApi.PreferDispoProjectId(projects, DateTimeOffset.Now);
        Assert.True(pref is 501 or 502);
        var get = M.Log().Single(x => (string)x!["method"]! == "GET" && ((string)x["path"]!).Contains("/staffs/current/projects/date/"));
        Assert.Contains("/v1/organizations/20/staffs/current/projects/date/", (string)get!["path"]!);
    }

    [Fact]
    public async Task FetchClockInProjects_Empty_WhenNone()
    {
        M.Reset(new JsonObject { ["projectGroups"] = new JsonArray() });
        var projects = await NewApi().FetchClockInProjects(DateTimeOffset.Now);
        Assert.Empty(projects);
        Assert.Null(LupaxApi.PreferDispoProjectId(projects, DateTimeOffset.Now));
    }
}
