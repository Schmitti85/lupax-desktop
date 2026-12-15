using System.Text.Json.Nodes;

namespace Lupax.Core.Tests;

/// <summary>Pause starten/beenden: Requests wie die Lupax-Web-App (Dialog „Pause starten“/„Pause beenden“).</summary>
[Collection("mock")]
public class BreakTests
{
    readonly MockServer M;
    public BreakTests(MockServer m) { M = m; }

    LupaxApi NewApi() => new(new Credentials { Email = "chris@example.org", Password = "geheim123" }, M.Base);
    static string Iso(DateTimeOffset d) => Format.LupaxDate(d);

    static JsonObject OpenWs(DateTimeOffset now, JsonArray breaks) => new()
    {
        ["id"] = 5001, ["date_in"] = Iso(now.AddHours(-3)), ["date_out"] = null, ["break"] = 0,
        ["breaks"] = breaks, ["entries"] = new JsonArray(), ["organization"] = 20,
    };

    JsonNode WebBody(JsonObject props, long nowMs)
        => WidgetRef.Run(M.RefDir, new JsonObject { ["cmd"] = "webBreakBody", ["props"] = props, ["now"] = nowMs })!;

    static JsonObject[] Calls(JsonArray log, string method) =>
        log.Where(x => (string)x!["method"]! == method && ((string)x["path"]!).Contains("work-schedule-break")).Select(x => x!.AsObject()).ToArray();

    [Fact]
    public async Task StartBreak_RequestMatchesWebApp()
    {
        var now = DateTimeOffset.Now;
        M.Reset(new JsonObject { ["current"] = OpenWs(now, new JsonArray()) });
        var t0 = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var r = await NewApi().ToggleBreak();
        var t1 = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        Assert.True(r.Ok, r.Message);
        Assert.Matches(@"^Pause seit \d\d:\d\d$", r.Message);
        Assert.True(r.Status!.OnBreak);
        var posts = Calls(M.Log(), "POST");
        Assert.Single(posts);
        Assert.Equal("/v1/organizations/20/work-schedule-break", (string)posts[0]["path"]!);
        var body = posts[0]["body"]!.ToJsonString();
        var props = new JsonObject { ["type"] = "startBreak", ["organization"] = 20, ["workSchedule"] = 5001 };
        var e0 = WebBody(props.DeepClone().AsObject(), t0).ToJsonString();
        var e1 = WebBody(props.DeepClone().AsObject(), t1).ToJsonString();
        Assert.Contains(body, new[] { e0, e1 });
        Assert.Matches("""^\{"organization":20,"ws":5001,"start":"\d{4}-\d\d-\d\dT\d\d:\d\d:00\.000Z"\}$""", body);
    }

    [Fact]
    public async Task EndBreak_RequestMatchesWebApp()
    {
        var now = DateTimeOffset.Now;
        var start = now.AddMinutes(-30);
        var brk = new JsonObject { ["id"] = 77, ["ws"] = 5001, ["start"] = Iso(start), ["end"] = null };
        M.Reset(new JsonObject { ["current"] = OpenWs(now, new JsonArray(brk)) });
        var t0 = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var r = await NewApi().ToggleBreak();
        var t1 = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        Assert.True(r.Ok, r.Message);
        Assert.Equal("Pause beendet – 0:30 h", r.Message);
        Assert.False(r.Status!.OnBreak);
        Assert.Empty(Calls(M.Log(), "POST"));
        var patches = Calls(M.Log(), "PATCH");
        Assert.Single(patches);
        Assert.Equal("/v1/organizations/20/work-schedule-break/77", (string)patches[0]["path"]!);
        var body = patches[0]["body"]!.ToJsonString();
        var props = new JsonObject { ["type"] = "endBreak", ["id"] = 77, ["organization"] = 20, ["workSchedule"] = 5001, ["start"] = start.ToUnixTimeMilliseconds() };
        var e0 = WebBody(props.DeepClone().AsObject(), t0).ToJsonString();
        var e1 = WebBody(props.DeepClone().AsObject(), t1).ToJsonString();
        Assert.Contains(body, new[] { e0, e1 });
        Assert.Matches("""^\{"id":77,"organization":20,"ws":5001,"start":"[^"]+:00\.000Z","end":"[^"]+:00\.000Z"\}$""", body);
    }

    [Fact]
    public async Task EndBreak_UnderOneMinute_Refuses()
    {
        var now = DateTimeOffset.Now;
        var brk = new JsonObject { ["id"] = 77, ["start"] = Iso(Format.TruncMinute(now)), ["end"] = null };
        M.Reset(new JsonObject { ["current"] = OpenWs(now, new JsonArray(brk)) });
        var r = await NewApi().ToggleBreak();
        if (Format.TruncMinute(DateTimeOffset.Now) == Format.TruncMinute(now))
        {
            Assert.False(r.Ok);
            Assert.StartsWith("Pause läuft erst seit weniger als einer Minute", r.Message);
            Assert.Empty(Calls(M.Log(), "PATCH"));
        }
    }

    [Fact]
    public async Task Break_NotStampedIn_Refuses()
    {
        M.Reset();
        var r = await NewApi().ToggleBreak();
        Assert.False(r.Ok);
        Assert.Equal("Pause nicht möglich: nicht eingestempelt", r.Message);
        Assert.Empty(Calls(M.Log(), "POST"));
    }

    [Fact]
    public async Task Break_OldBooking_Refuses()
    {
        var now = DateTimeOffset.Now;
        var ws = OpenWs(now, new JsonArray());
        ws["date_in"] = Iso(now.AddHours(-21));
        M.Reset(new JsonObject { ["current"] = ws });
        var r = await NewApi().ToggleBreak();
        Assert.False(r.Ok);
        Assert.Equal("Bitte in Lupax prüfen: Buchung älter als 20 h", r.Message);
    }

    [Fact]
    public async Task Break_WrongLogin_Message()
    {
        M.Reset(new JsonObject { ["failLogin"] = true });
        var r = await NewApi().ToggleBreak();
        Assert.False(r.Ok);
        Assert.True(r.AuthFailed);
        Assert.Equal("Pause nicht gestartet: Anmeldung fehlgeschlagen", r.Message);
    }

    [Fact]
    public async Task Service_ToggleBreak_UpdatesCachedStatus()
    {
        var now = DateTimeOffset.Now;
        M.Reset(new JsonObject { ["current"] = OpenWs(now, new JsonArray()) });
        var dir = Path.Combine(Path.GetTempPath(), "lupax-test-" + Guid.NewGuid().ToString("N"));
        var svc = new LupaxService(new AppStore(dir, new FakeProtector()), M.Base);
        Assert.Null(await svc.SetCredentials("chris@example.org", "geheim123"));
        var r = await svc.ToggleBreak();
        Assert.True(r.Ok, r.Message);
        Assert.True(svc.Store.Cache.Status!.OnBreak);
        // Gehen während der Pause: beendet zuerst die laufende Pause (PATCH), dann /end – wie im Widget
        M.ClearLog();
        var g = await svc.Toggle();
        Assert.True(g.Ok, g.Message);
        Assert.Single(Calls(M.Log(), "PATCH"));
    }

    [Fact]
    public void WebDate_Format()
    {
        var d = new DateTimeOffset(2026, 12, 15, 12, 0, 37, 512, TimeSpan.FromHours(1));
        Assert.Equal("2026-12-15T11:00:00.000Z", Format.WebDate(d));
        var s = new DateTimeOffset(2026, 7, 1, 8, 5, 59, TimeSpan.FromHours(2));
        Assert.Equal("2026-07-01T06:05:00.000Z", Format.WebDate(s));
    }
}
