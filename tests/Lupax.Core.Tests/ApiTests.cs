using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Lupax.Core.Tests;

public class FakeProtector : ISecretProtector
{
    public byte[] Protect(byte[] d) => new byte[] { 1 }.Concat(d.Select(b => (byte)(b ^ 0x5A))).ToArray();
    public byte[] Unprotect(byte[] d) => d.Skip(1).Select(b => (byte)(b ^ 0x5A)).ToArray();
}

[Collection("mock")]
public class ApiTests
{
    readonly MockServer M;
    public ApiTests(MockServer m) { M = m; }

    LupaxApi NewApi(string pw = "geheim123") => new(new Credentials { Email = "chris@example.org", Password = pw }, M.Base);

    static string Iso(DateTimeOffset d) => Format.LupaxDate(d);
    static string Z(DateTimeOffset d) => d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- Anmeldung

    [Fact]
    public async Task Login_ReturnsJwt()
    {
        M.Reset();
        var api = NewApi();
        var tok = await api.Login();
        Assert.Equal(3, tok.Split('.').Length);
        Assert.Equal(tok, api.Creds.Token);
        var log = M.Log();
        Assert.Equal("POST", (string)log[0]!["method"]!);
        Assert.Equal("/v1/auth/login", (string)log[0]!["path"]!);
        Assert.Equal("""{"email":"chris@example.org","password":"geheim123"}""", log[0]!["body"]!.ToJsonString());
    }

    [Fact]
    public async Task Login_WrongPassword_Throws401()
    {
        M.Reset();
        var e = await Assert.ThrowsAsync<LupaxException>(() => NewApi("falsch").Login());
        Assert.Equal(401, e.Status);
        Assert.Equal("Anmeldung fehlgeschlagen", e.Message);
        Assert.Equal("invalid-credentials", e.Slug);
    }

    [Fact]
    public async Task Login_JsonWithoutJwt_Fails()
    {
        M.Reset(new JsonObject { ["loginResponse"] = "json" });
        var e = await Assert.ThrowsAsync<LupaxException>(() => NewApi().Login());
        Assert.Equal(200, e.Status);
    }

    [Fact]
    public async Task Api_RelogsOn401_WithStaleToken()
    {
        M.Reset();
        var api = NewApi();
        api.Creds.Token = "a.b.c"; // abgelaufen
        int saved = 0; api.CredentialsChanged += () => saved++;
        var st = await api.FetchStatus();
        Assert.False(st.StampedIn);
        var paths = M.Log().Select(x => (string)x!["path"]!).ToArray();
        Assert.Equal(new[] { "/v1/work-schedule/current", "/v1/auth/login", "/v1/work-schedule/current" }, paths);
        Assert.NotEqual("a.b.c", api.Creds.Token);
        Assert.Equal(1, saved);
    }

    [Fact]
    public async Task Offline_ThrowsStatus0()
    {
        var api = new LupaxApi(new Credentials { Email = "a", Password = "b" }, "http://127.0.0.1:1/api");
        var e = await Assert.ThrowsAsync<LupaxException>(() => api.FetchStatus());
        Assert.Equal(0, e.Status);
        Assert.Equal("keine Verbindung", LupaxApi.DescribeError(e));
    }

    // ---------------------------------------------------------------- Status

    [Theory]
    [InlineData("null")]
    [InlineData("404")]
    [InlineData("empty")]
    public async Task Status_NotStampedIn(string mode)
    {
        M.Reset(new JsonObject { ["currentMode"] = mode });
        var st = await NewApi().FetchStatus();
        Assert.False(st.StampedIn);
    }

    [Fact]
    public async Task Status_StampedIn_WithBreaks_MatchesWidget()
    {
        var now = DateTimeOffset.Now;
        var ws = new JsonObject
        {
            ["id"] = 4711, ["date_in"] = Iso(now.AddHours(-3)), ["date_out"] = null, ["break"] = 15,
            ["breaks"] = new JsonArray(new JsonObject { ["id"] = 1, ["start"] = Iso(now.AddMinutes(-10)), ["end"] = null }),
            ["organization"] = 20, ["entries"] = new JsonArray(),
        };
        M.Reset(new JsonObject { ["current"] = ws });
        var st = await NewApi().FetchStatus();
        Assert.True(st.StampedIn);
        Assert.True(st.OnBreak);
        Assert.Equal("4711", st.Id);
        Assert.Equal("20", st.Organization);
        Assert.False(st.Old);
        // 3 h - 15 min - laufende 10 min = 2:35 h
        Assert.InRange(st.NetMs, (155 * 60 - 5) * 1000.0, (155 * 60 + 5) * 1000.0);
        Assert.Equal("2:35 h", Format.DurText(st.NetMs));
        Assert.NotNull(st.Raw);

        var fixedNow = now.ToUnixTimeMilliseconds();
        var cs = LupaxApi.NormalizeCurrent(ws, DateTimeOffset.FromUnixTimeMilliseconds(fixedNow));
        var js = WidgetRef.Run(M.RefDir, new JsonObject { ["cmd"] = "normalizeCurrent", ["ws"] = ws.DeepClone(), ["now"] = fixedNow })!;
        Assert.Equal((bool)js["stampedIn"]!, cs.StampedIn);
        Assert.Equal((bool)js["onBreak"]!, cs.OnBreak);
        Assert.Equal((bool)js["old"]!, cs.Old);
        Assert.Equal((double)js["netMs"]!, cs.NetMs, 0);
        Assert.Equal((string)js["dateIn"]!, Z(cs.DateIn!.Value));
        Assert.Equal((string)js["since"]!, Z(cs.Since!.Value));
    }

    [Fact]
    public void Status_Old_And_BreakFromBreakList()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.Now.ToUnixTimeMilliseconds()).ToLocalTime();
        var ws = new JsonObject
        {
            ["id"] = 1, ["date_in"] = Iso(now.AddHours(-21)), ["date_out"] = null,
            ["breaks"] = new JsonArray(new JsonObject { ["start"] = Iso(now.AddHours(-20)), ["end"] = Iso(now.AddHours(-19.5)) }),
        };
        var cs = LupaxApi.NormalizeCurrent(ws, now);
        Assert.True(cs.Old);
        Assert.False(cs.OnBreak);
        Assert.Equal("20:30 h", Format.DurText(cs.NetMs));
        var js = WidgetRef.Run(M.RefDir, new JsonObject { ["cmd"] = "normalizeCurrent", ["ws"] = ws.DeepClone(), ["now"] = now.ToUnixTimeMilliseconds() })!;
        Assert.True((bool)js["old"]!);
        Assert.Equal((double)js["netMs"]!, cs.NetMs, 0);
    }

    // ---------------------------------------------------------------- Konto / Organisation

    [Fact]
    public async Task Account_OvertimeText()
    {
        M.Reset();
        var api = NewApi();
        var acc = await api.GetAccount();
        Assert.Equal("Konto +3:30 h", LupaxApi.OvertimeText(acc, "20"));
        var org = await api.ResolveOrg(acc);
        Assert.Equal("20", org.Id);
        Assert.Equal("20", api.Creds.OrgId);
        Assert.Equal("Testfirma", org.Title);
    }

    [Theory]
    [InlineData(-0.75, "20")]
    [InlineData(12.508, "20")]
    [InlineData(1.25, "99")]
    [InlineData(-0.0083, null)]
    public void OvertimeText_MatchesWidget(double value, string? orgId)
    {
        var acc = new JsonObject { ["summary"] = new JsonObject { ["overtime"] = new JsonArray(
            new JsonObject { ["organization_id"] = 99, ["company"] = new JsonObject { ["id"] = 1 }, ["value"] = 7 },
            new JsonObject { ["organization_id"] = 20, ["company"] = new JsonObject { ["id"] = 5 }, ["value"] = value }) } };
        var cs = LupaxApi.OvertimeText(acc, orgId);
        var js = WidgetRef.Run(M.RefDir, new JsonObject { ["cmd"] = "overtime", ["account"] = acc.DeepClone(), ["org"] = orgId == null ? null : new JsonObject { ["id"] = orgId } });
        Assert.Equal(js?.GetValue<string>(), cs);
    }

    [Fact]
    public async Task ResolveOrg_UsesStoredOrg_ElseLoggingOrg()
    {
        M.Reset(new JsonObject
        {
            ["orgs"] = JsonNode.Parse("""[{"id":10,"title":"A"},{"id":20,"title":"B","company":5},{"id":30,"title":"C"}]"""),
        });
        var api = NewApi();
        Assert.Equal("20", (await api.ResolveOrg(await api.GetAccount())).Id);
        api.Creds.OrgId = "30";
        Assert.Equal("30", (await api.ResolveOrg(null)).Id);
        api.Creds.OrgId = "77"; // gibt es nicht mehr
        Assert.Equal("10", (await api.ResolveOrg(null)).Id);
    }

    // ---------------------------------------------------------------- Stempeln: Request-Bodies wie das Widget

    static readonly System.Text.Json.JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly Regex IsoRx = new(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d[+-]\d\d:\d\d$");

    /// <summary>Zeitstempel "jetzt" (±3 min) durch &lt;now&gt; ersetzen, damit JS- und C#-Lauf vergleichbar sind.</summary>
    static JsonNode? NormalizeNow(JsonNode? n)
    {
        if (n is JsonObject o) { var r = new JsonObject(); foreach (var kv in o) r[kv.Key] = NormalizeNow(kv.Value); return r; }
        if (n is JsonArray a) { var r = new JsonArray(); foreach (var x in a) r.Add(NormalizeNow(x)); return r; }
        if (n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String)
        {
            var s = v.GetValue<string>();
            if (IsoRx.IsMatch(s) && Math.Abs((DateTimeOffset.Parse(s) - DateTimeOffset.Now).TotalMinutes) < 3) return "<now>";
        }
        return n?.DeepClone();
    }

    static string Msg(string m) => Regex.Replace(m, @"um \d\d:\d\d", "um <t>");

    async Task<(string jsLog, string csLog, string jsMsg, string csMsg)> CompareToggle(JsonObject patch)
    {
        M.Reset(patch);
        var js = WidgetRef.Run(M.RefDir, new JsonObject { ["cmd"] = "toggle", ["base"] = M.Base })!;
        var jsLog = NormalizeNow(M.Log())!.ToJsonString(Relaxed);
        M.Reset(patch);
        var r = await NewApi().Toggle();
        var csLog = NormalizeNow(M.Log())!.ToJsonString(Relaxed);
        return (jsLog, csLog, Msg((string)js["msg"]!), Msg(r.Message));
    }

    [Fact]
    public async Task ClockIn_RequestsMatchWidget()
    {
        var (jsLog, csLog, jsMsg, csMsg) = await CompareToggle(new JsonObject());
        Assert.Equal(jsLog, csLog);
        Assert.Equal(jsMsg, csMsg);
        Assert.Equal("Gekommen um <t>", csMsg);
        Assert.Contains("\"path\":\"/v1/organizations/20/work-schedule\"", csLog);
        Assert.Contains("{\"verify\":\"app\",\"date\":\"<now>\",\"date_ref\":\"<now>\",\"comment\":\"\",\"entry\":{\"type\":\"working\"},\"company\":5}", csLog);
    }

    [Fact]
    public async Task ClockIn_OrgWithoutCompany_OmitsCompany()
    {
        var (jsLog, csLog, jsMsg, csMsg) = await CompareToggle(new JsonObject { ["orgs"] = JsonNode.Parse("""[{"id":20,"title":"Testfirma"}]""") });
        Assert.Equal(jsLog, csLog);
        Assert.DoesNotContain("company\":", csLog.Replace("\"company\":{\"id\":5}", ""));
        Assert.Equal(jsMsg, csMsg);
    }

    static JsonObject OpenWs(DateTimeOffset now, JsonArray entries) => new()
    {
        ["id"] = 5001, ["date_in"] = Iso(now.AddHours(-3)), ["date_out"] = null, ["break"] = 15,
        ["breaks"] = new JsonArray(new JsonObject { ["id"] = 77, ["ws"] = 5001, ["start"] = Iso(now.AddMinutes(-10)), ["end"] = null }),
        ["break_suggestion"] = new JsonObject { ["start"] = Iso(now.AddHours(-2)), ["end"] = Iso(now.AddHours(-2).AddMinutes(30)), ["type"] = "auto" },
        ["entries"] = entries, ["comment"] = "Homeoffice – ü", ["workplace"] = 7, ["organization"] = 20, ["duration"] = 0,
    };

    [Fact]
    public async Task ClockOut_WithBreakSuggestionAndEntries_MatchesWidget()
    {
        var now = DateTimeOffset.Now;
        var entries = new JsonArray(
            new JsonObject { ["id"] = 2, ["start"] = Iso(now.AddHours(-3)), ["end"] = Iso(now.AddHours(-1)), ["project"] = 4, ["type"] = "working" },
            new JsonObject { ["id"] = 3, ["start"] = Iso(now.AddHours(-1)), ["end"] = null, ["project"] = 9, ["type"] = "working" });
        var (jsLog, csLog, jsMsg, csMsg) = await CompareToggle(new JsonObject { ["current"] = OpenWs(now, entries) });
        Assert.Equal(jsLog, csLog);
        Assert.Equal(jsMsg, csMsg);
        Assert.Equal("Gegangen um <t> – 2:35 h", csMsg);
        Assert.Contains("\"method\":\"PATCH\",\"path\":\"/v1/organizations/20/work-schedule-break/77\"", csLog);
        Assert.Contains("\"path\":\"/v1/organizations/20/work-schedule-break\"", csLog);
        Assert.Contains("\"path\":\"/v1/organizations/20/work-schedule/5001/end\"", csLog);
    }

    [Fact]
    public async Task ClockOut_WithoutEntries_NoWorkplace_MatchesWidget()
    {
        var now = DateTimeOffset.Now;
        var ws = OpenWs(now, new JsonArray());
        ws["workplace"] = 0; ws["breaks"] = new JsonArray(); ws["break_suggestion"] = null; ws.Remove("comment");
        var (jsLog, csLog, jsMsg, csMsg) = await CompareToggle(new JsonObject { ["current"] = ws });
        Assert.Equal(jsLog, csLog);
        Assert.Equal(jsMsg, csMsg);
        Assert.Contains("{\"verify\":\"app\",\"date\":\"<now>\",\"comment\":\"\",\"entries\":[]}", csLog);
    }

    [Fact]
    public async Task ClockOut_TwoOpenProjectEntries_Refuses_LikeWidget()
    {
        var now = DateTimeOffset.Now;
        var entries = new JsonArray(
            new JsonObject { ["id"] = 2, ["start"] = Iso(now.AddHours(-3)), ["end"] = null },
            new JsonObject { ["id"] = 3, ["start"] = Iso(now.AddHours(-1)), ["end"] = null });
        var (jsLog, csLog, jsMsg, csMsg) = await CompareToggle(new JsonObject { ["current"] = OpenWs(now, entries) });
        Assert.Equal(jsLog, csLog);
        Assert.Equal("Bitte in Lupax prüfen: offener Projekt-Eintrag", csMsg);
        Assert.Equal(jsMsg, csMsg);
        Assert.DoesNotContain("/end\"", csLog);
    }

    [Fact]
    public async Task ClockOut_OldBooking_Refuses_LikeWidget()
    {
        var now = DateTimeOffset.Now;
        var ws = OpenWs(now, new JsonArray());
        ws["date_in"] = Iso(now.AddHours(-21));
        var (jsLog, csLog, jsMsg, csMsg) = await CompareToggle(new JsonObject { ["current"] = ws });
        Assert.Equal(jsLog, csLog);
        Assert.Equal("Bitte in Lupax prüfen: Buchung älter als 20 h", csMsg);
        Assert.Equal(jsMsg, csMsg);
    }

    [Fact]
    public async Task Toggle_WrongLogin_Message()
    {
        M.Reset(new JsonObject { ["failLogin"] = true });
        var r = await NewApi().Toggle();
        Assert.False(r.Ok);
        Assert.True(r.AuthFailed);
        Assert.Equal("Nicht umgeschaltet: Anmeldung fehlgeschlagen", r.Message);
    }

    // ---------------------------------------------------------------- Woche

    static JsonObject E(int id, DateTime day, string i, string? o, int brk) => new() { ["id"] = id, ["date"] = Format.Ymd(day), ["in"] = i, ["out"] = o, ["break"] = brk };

    void CompareWeek(JsonNode data, string? orgId, string from, string to, long nowMs, StampStatus? status = null)
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(nowMs);
        var cs = WeekLogic.NormalizeWeek(data, orgId, from, to, now);
        var js = WidgetRef.Run(M.RefDir, new JsonObject { ["cmd"] = "normalizeWeek", ["data"] = data.DeepClone(), ["orgId"] = orgId, ["from"] = from, ["to"] = to, ["now"] = nowMs })!;
        Assert.Equal((string)js["key"]!, cs.Key);
        var jr = js["rows"]!.AsArray();
        Assert.Equal(jr.Count, cs.Rows.Count);
        for (int i = 0; i < jr.Count; i++)
        {
            Assert.Equal(Js.Str(jr[i]!["id"]), cs.Rows[i].Id);
            Assert.Equal((string)jr[i]!["dateIn"]!, Z(cs.Rows[i].DateIn));
            Assert.Equal(jr[i]!["dateOut"] == null ? null : (string)jr[i]!["dateOut"]!, cs.Rows[i].DateOut == null ? null : Z(cs.Rows[i].DateOut!.Value));
            if (jr[i]!["netMs"] == null) Assert.Null(cs.Rows[i].NetMs); else Assert.Equal((double)jr[i]!["netMs"]!, cs.Rows[i].NetMs!.Value, 3);
            Assert.Equal((double)jr[i]!["breakMs"]!, cs.Rows[i].BreakMs!.Value, 3);
        }
        if (js["weekWorkMs"] == null) Assert.Null(cs.WeekWorkMs); else Assert.Equal((double)js["weekWorkMs"]!, cs.WeekWorkMs!.Value, 3);
        Assert.Equal((bool)js["weekHasOpen"]!, cs.WeekHasOpen);

        // Anzeige-Zeilen (weekRows) mit der JS-Woche bzw. der C#-Woche
        var jsRows = WidgetRef.Run(M.RefDir, new JsonObject { ["cmd"] = "weekRows", ["week"] = js.DeepClone(), ["now"] = nowMs })!;
        var csRows = WeekLogic.WeekRows(cs, status, now);
        Assert.Equal((string)jsRows["title"]!, csRows.Title);
        var jrr = jsRows["rows"]!.AsArray();
        Assert.Equal(jrr.Count, csRows.Rows.Count);
        for (int i = 0; i < jrr.Count; i++)
        {
            var a = jrr[i]!; var b = csRows.Rows[i];
            Assert.Equal((string)a["label"]!, b.Label);
            Assert.Equal((string)a["times"]!, b.Times);
            Assert.Equal((string)a["brk"]!, b.Brk);
            Assert.Equal((string)a["dur"]!, b.Dur);
            Assert.Equal((bool)a["today"]!, b.Today);
            Assert.Equal((bool)a["future"]!, b.Future);
            Assert.Equal((bool)a["empty"]!, b.Empty);
            Assert.Equal((bool)a["open"]!, b.Open);
        }
    }

    [Fact]
    public async Task Week_Current_FromMock_MatchesWidget()
    {
        var now = DateTimeOffset.Now;
        M.Reset(new JsonObject { ["current"] = new JsonObject { ["id"] = 9001, ["date_in"] = Iso(now.AddHours(-2)), ["date_out"] = null, ["break"] = 0, ["breaks"] = new JsonArray(), ["organization"] = 20 } });
        var api = NewApi();
        var week = await api.FetchWeek("20", 0);
        var mon = Format.WeekMondayFor(0);
        Assert.Equal(Format.Ymd(mon), week.Key);
        Assert.True(week.WeekHasOpen);
        var raw = await api.Api("GET", "/v1/work-schedules?date_from=" + week.From + "&date_to=" + week.To);
        CompareWeek(raw!, "20", week.From, week.To, now.ToUnixTimeMilliseconds());
        var title = WeekLogic.WeekRows(week, null, now).Title;
        Assert.Matches(@"^KW \d+ · .+ · \d+:\d\d h$", title);
    }

    [Fact]
    public async Task Week_CrossMonth_MultiEntries_OtherOrga_MatchesWidget()
    {
        // Feste Woche über einen Monatswechsel: Mo 30.11.2026 – So 06.12.2026
        var mon = new DateTime(2026, 11, 30);
        var entries = new JsonArray(
            E(1, mon, "08:00", "16:30", 30),
            E(2, mon.AddDays(1), "08:30", "12:00", 0), E(3, mon.AddDays(1), "13:00", "17:45", 0),
            E(4, mon.AddDays(3), "07:15", "15:00", 45),
            E(5, mon.AddDays(5), "10:00", "12:10", 0),
            E(6, mon.AddDays(-1), "09:00", "11:00", 0),   // Sonntag davor (andere Woche)
            E(7, mon.AddDays(7), "09:00", "17:00", 30));  // Montag danach
        var extra = JsonNode.Parse("""{"99-1":{"orga_id":99,"weeks":{"2026-49":{"entries":[{"id":50,"date_in":"2026-12-02T08:00:00+01:00","date_out":"2026-12-02T13:00:00+01:00","duration":5,"break":0}],"work":5}}}}""")!;
        M.Reset(new JsonObject { ["monthEntries"] = entries, ["monthExtraOrgas"] = extra });
        var api = NewApi();
        var raw = await api.Api("GET", "/v1/work-schedules?date_from=2026-11-23&date_to=2026-12-13");
        var nowMs = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(1)).ToUnixTimeMilliseconds();
        CompareWeek(raw!, "20", "2026-11-30", "2026-12-06", nowMs);
        CompareWeek(raw!, null, "2026-11-30", "2026-12-06", nowMs);
        CompareWeek(raw!, "20", "2026-12-07", "2026-12-13", nowMs);
        var cs = WeekLogic.WeekRows(WeekLogic.NormalizeWeek(raw, "20", "2026-11-30", "2026-12-06", DateTimeOffset.FromUnixTimeMilliseconds(nowMs)), null, DateTimeOffset.FromUnixTimeMilliseconds(nowMs));
        Assert.Equal("KW 49 · 30. Nov – 06. Dez · 25:25 h", cs.Title);
        Assert.Equal(new[] { "Mo 30.11.", "Di 01.12.", "Mi 02.12.", "Do 03.12.", "Fr 04.12.", "Sa 05.12.", "So 06.12." }, cs.Rows.Select(r => r.Label));
        Assert.Equal(7, cs.Rows.Count);
        Assert.Equal("08:30–17:45", cs.Rows[1].Times);
        Assert.Equal("Pause 0:45", cs.Rows[3].Brk);
        Assert.Equal("–", cs.Rows[2].Times);
        Assert.False(cs.Rows[5].Empty); // Sa mit Buchung
        Assert.True(cs.Rows[6].Empty);  // So leer, aber trotzdem angezeigt
        Assert.Equal("–", cs.Rows[6].Times);
    }

    [Fact]
    public void WeekRows_AlwaysSevenDays_WeekendInTotals()
    {
        // Mo 07.12.2026 – So 13.12.2026; Freitag + Samstag + Sonntag mit Buchung
        var mon = new DateTime(2026, 12, 7);
        var now = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.FromHours(1));
        var week = new WeekData
        {
            Key = Format.Ymd(mon), From = Format.Ymd(mon), To = Format.Ymd(mon.AddDays(6)),
            Rows =
            [
                new WeekEntry { Id = "1", DateIn = new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.FromHours(1)), DateOut = new DateTimeOffset(2026, 12, 11, 17, 0, 0, TimeSpan.FromHours(1)), NetMs = 8 * 3600000, BreakMs = 0 },
                new WeekEntry { Id = "2", DateIn = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(1)), DateOut = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.FromHours(1)), NetMs = 2 * 3600000, BreakMs = 0 },
                new WeekEntry { Id = "3", DateIn = new DateTimeOffset(2026, 12, 13, 11, 0, 0, TimeSpan.FromHours(1)), DateOut = new DateTimeOffset(2026, 12, 13, 14, 30, 0, TimeSpan.FromHours(1)), NetMs = 3.5 * 3600000, BreakMs = 0 },
            ],
        };
        var disp = WeekLogic.WeekRows(week, null, now);
        Assert.Equal(7, disp.Rows.Count);
        Assert.Equal(new[] { "Mo 07.12.", "Di 08.12.", "Mi 09.12.", "Do 10.12.", "Fr 11.12.", "Sa 12.12.", "So 13.12." }, disp.Rows.Select(r => r.Label));
        Assert.True(disp.Rows[0].Empty);
        Assert.False(disp.Rows[4].Empty);
        Assert.False(disp.Rows[5].Empty);
        Assert.False(disp.Rows[6].Empty);
        Assert.Equal("2:00", disp.Rows[5].Dur);
        Assert.Equal("3:30", disp.Rows[6].Dur);
        // Summe = Fr 8h + Sa 2h + So 3:30h
        Assert.Equal((8 + 2 + 3.5) * 3600000, disp.SumMs, 0);
        Assert.Equal("KW 50 · 07.–13. Dez · 13:30 h", disp.Title);
        Assert.Equal(Format.Ymd(mon), week.From);
        Assert.Equal(Format.Ymd(mon.AddDays(6)), week.To);
    }

    [Fact]
    public void FormatDayTimes_Running_Finished_And_Multiple()
    {
        var tz = TimeSpan.FromHours(1);
        var open = new WeekEntry { Id = "1", DateIn = new DateTimeOffset(2026, 12, 15, 8, 34, 0, tz), DateOut = null };
        Assert.Equal("seit 08:34", WeekLogic.FormatDayTimes(new[] { open }));

        var closed = new WeekEntry
        {
            Id = "2",
            DateIn = new DateTimeOffset(2026, 12, 15, 8, 34, 0, tz),
            DateOut = new DateTimeOffset(2026, 12, 15, 16, 10, 0, tz),
            NetMs = 7.5 * 3600000,
        };
        Assert.Equal("08:34–16:10", WeekLogic.FormatDayTimes(new[] { closed }));

        var a = new WeekEntry { Id = "a", DateIn = new DateTimeOffset(2026, 12, 15, 8, 30, 0, tz), DateOut = new DateTimeOffset(2026, 12, 15, 12, 0, 0, tz), NetMs = 3.5 * 3600000 };
        var b = new WeekEntry { Id = "b", DateIn = new DateTimeOffset(2026, 12, 15, 13, 0, 0, tz), DateOut = new DateTimeOffset(2026, 12, 15, 17, 45, 0, tz), NetMs = 4.75 * 3600000 };
        Assert.Equal("08:30–17:45", WeekLogic.FormatDayTimes(new[] { a, b })); // alle zu: Spanne

        var c = new WeekEntry { Id = "c", DateIn = new DateTimeOffset(2026, 12, 15, 13, 0, 0, tz), DateOut = null };
        Assert.Equal("08:30–12:00, seit 13:00", WeekLogic.FormatDayTimes(new[] { a, c }));
    }

    [Fact]
    public void WeekRows_RunningShowsSeit_And_CloseOpenEntries_UpdatesTimes()
    {
        var tz = TimeSpan.FromHours(1);
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, tz); // Di
        var mon = Format.WeekMondayFor(0, now);
        var week = new WeekData
        {
            Key = Format.Ymd(mon), From = Format.Ymd(mon), To = Format.Ymd(mon.AddDays(6)),
            Rows =
            [
                new WeekEntry { Id = "9", DateIn = new DateTimeOffset(2026, 12, 15, 8, 34, 0, tz), DateOut = null, BreakMs = 0 },
            ],
            WeekHasOpen = true,
        };
        var status = new StampStatus { StampedIn = true, Id = "9", DateIn = week.Rows[0].DateIn, Since = week.Rows[0].DateIn, NetMs = 0 };
        var disp = WeekLogic.WeekRows(week, status, now);
        var today = disp.Rows.Single(r => r.Today);
        Assert.True(today.Open);
        Assert.Equal("seit 08:34", today.Times);
        Assert.True(today.Dur != "–"); // läuft mit (LiveNet)

        var end = new DateTimeOffset(2026, 12, 15, 16, 10, 0, tz);
        WeekLogic.CloseOpenEntries(week, end, "9");
        Assert.False(week.WeekHasOpen);
        Assert.Equal(end, week.Rows[0].DateOut);
        var after = WeekLogic.WeekRows(week, new StampStatus { StampedIn = false }, now);
        Assert.Equal("08:34–16:10", after.Rows.Single(r => r.Today).Times);
        Assert.False(after.Rows.Single(r => r.Today).Open);
    }

    [Fact]
    public void WeekRange_And_FetchParams_AreMonToSun()
    {
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(1)); // Di
        var (mon, sun) = Format.WeekRange(now);
        Assert.Equal(new DateTime(2026, 12, 14), mon.Date); // Mo
        Assert.Equal(new DateTime(2026, 12, 20), sun.Date); // So
        Assert.Equal(DayOfWeek.Monday, mon.DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, sun.DayOfWeek);
        var key = Format.Ymd(Format.WeekMondayFor(0, now));
        Assert.Equal("2026-12-14", key);
        Assert.Equal("2026-12-20", Format.Ymd(Format.ParseYmd(key).AddDays(6)));
    }

    [Fact]
    public async Task FetchWeeks_OneRequest_ThreeWeeks()
    {
        M.Reset();
        var api = NewApi();
        var got = await api.FetchWeeks("20", new[] { -1, -2, 0 });
        Assert.Equal(new[] { -2, -1, 0 }, got.Keys.OrderBy(x => x));
        Assert.Equal(1, M.Log().Count(x => (string)x!["path"]! == "/v1/work-schedules"));
        Assert.Equal(Format.Ymd(Format.WeekMondayFor(-1)), got[-1].Key);
    }

    [Fact]
    public void LupaxDate_MatchesWidget_SummerAndWinter()
    {
        foreach (var ms in new[] { new DateTimeOffset(2026, 7, 1, 6, 5, 9, TimeSpan.Zero).ToUnixTimeMilliseconds(), new DateTimeOffset(2026, 12, 15, 7, 5, 9, TimeSpan.Zero).ToUnixTimeMilliseconds() })
        {
            var js = WidgetRef.Run(M.RefDir, new JsonObject { ["cmd"] = "lupaxDate", ["now"] = ms })!.GetValue<string>();
            Assert.Equal(js, Format.LupaxDate(DateTimeOffset.FromUnixTimeMilliseconds(ms)));
        }
    }
}
