using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Lupax.Core;

/// <summary>
/// Lupax-API, 1:1 aus dem Scriptile-Widget (Lupax-Widget-Scriptile.js) übernommen:
///   POST /v1/auth/login {email, password}                       -> JWT als Antworttext
///   GET  /v1/organizations                                      -> Liste der Organisationen
///   GET  /v1/account                                            -> summary.overtime (Arbeitszeitkonto)
///   GET  /v1/work-schedule/current                              -> laufende Buchung (date_out null) oder leer
///   POST /v1/organizations/{org}/work-schedule                  -> Kommen
///   POST /v1/organizations/{org}/work-schedule/{id}/end         -> Gehen
///   PATCH /v1/organizations/{org}/work-schedule-break/{id}      -> laufende Pause beenden (vor „Gehen“)
///   POST /v1/organizations/{org}/work-schedule-break            -> Pausen-Vorschlag übernehmen (vor „Gehen“)
///   GET  /v1/work-schedules?date_from=YYYY-MM-DD&amp;date_to=YYYY-MM-DD -> Wochenübersicht
///   GET  /v1/organizations/{org}/work-schedule/{id}              -> Buchungsdetail (Web-App)
///   DELETE /v1/organizations/{org}/work-schedule/{id}            -> Buchung löschen
///   DELETE /v1/organizations/{org}/work-schedule-break/{id}      -> Pause löschen
///   POST /v1/work-schedule-entries                               -> Projekt-Eintrag (nicht in 1.7.0 UI)
///   PATCH /v1/organizations/{org}/work-schedule-entries/{id}     -> Projekt-Eintrag ändern
/// </summary>
public class LupaxApi
{
    public const string DefaultBase = "https://api.lupax.org/api";

    /// <summary>Offene Buchung älter als 20 Stunden wird nicht automatisch beendet.</summary>
    public const int MaxOpenHours = 20;

    readonly HttpClient _http;
    public string BaseUrl { get; }
    public Credentials Creds { get; }

    /// <summary>Wird aufgerufen, wenn sich Token oder Organisation ändern (zum Speichern).</summary>
    public event Action? CredentialsChanged;

    public LupaxApi(Credentials creds, string? baseUrl = null, HttpClient? http = null)
    {
        Creds = creds;
        BaseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? DefaultBase : baseUrl!.Trim()).TrimEnd('/');
        _http = http ?? CreateHttpClient();
    }

    public static HttpClient CreateHttpClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("LupaxDesktop/1.0");
        return h;
    }

    // ------------------------------------------------------------ Server

    public static JsonNode? ParseBody(string? text)
    {
        if (text == null) return null;
        var t = text.Trim();
        if (t.Length == 0) return null;
        try { return JsonNode.Parse(t); }
        catch (JsonException) { return JsonValue.Create(t); }
    }

    public record RawResponse(int Status, JsonNode? Data);

    static readonly JsonSerializerOptions BodyJson = new() { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task<RawResponse> RawRequest(string method, string path, JsonNode? body, string? token, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), BaseUrl + path);
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        if (!string.IsNullOrEmpty(token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null)
        {
            var c = new ByteArrayContent(Encoding.UTF8.GetBytes(body.ToJsonString(BodyJson)));
            c.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            req.Content = c;
        }
        try
        {
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return new RawResponse((int)res.StatusCode, ParseBody(text));
        }
        catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException || e is IOException)
        {
            if (ct.IsCancellationRequested) throw;
            throw new LupaxException("keine Verbindung", 0, null, e);
        }
    }

    public static string ErrText(JsonNode? data, int status)
    {
        if (data is JsonObject o)
        {
            foreach (var k in new[] { "text", "message", "slug" })
                if (Js.Truthy(Js.Get(o, k))) return Js.Str(Js.Get(o, k));
        }
        if (data is JsonValue v && v.GetValueKind() == JsonValueKind.String)
        {
            var s = v.GetValue<string>();
            if (s.Length < 120 && !s.StartsWith('<')) return s;
        }
        return "HTTP " + status;
    }

    static string? SlugOf(JsonNode? data) => data is JsonObject o && Js.Truthy(Js.Get(o, "slug")) ? Js.Str(Js.Get(o, "slug")) : null;

    public async Task<string> Login(CancellationToken ct = default)
    {
        var body = new JsonObject { ["email"] = Creds.Email, ["password"] = Creds.Password };
        var r = await RawRequest("POST", "/v1/auth/login", body, null, ct).ConfigureAwait(false);
        string tok = "";
        if (r.Data is JsonObject o)
        {
            foreach (var k in new[] { "token", "accessToken", "access_token" })
                if (Js.Truthy(Js.Get(o, k))) { tok = Js.Get(o, k) is JsonValue tv && tv.GetValueKind() == JsonValueKind.String ? tv.GetValue<string>() : ""; break; }
        }
        else if (r.Data is JsonValue v && v.GetValueKind() == JsonValueKind.String) tok = v.GetValue<string>();
        tok = Regex.Replace(tok.Trim(), "^\"|\"$", "");
        if (r.Status < 200 || r.Status >= 300 || tok.Split('.').Length != 3)
        {
            if (r.Status == 0) throw new LupaxException("keine Verbindung", 0);
            var st = r.Status == 401 || r.Status == 403 || r.Status == 422 ? 401 : r.Status;
            throw new LupaxException("Anmeldung fehlgeschlagen", st, SlugOf(r.Data));
        }
        Creds.Token = tok;
        CredentialsChanged?.Invoke();
        return tok;
    }

    /// <summary>Aufruf mit Token. Bei 401 einmal neu anmelden (gespeichertes Passwort) und wiederholen.</summary>
    public async Task<JsonNode?> Api(string method, string path, JsonNode? body = null, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(Creds.Token)) await Login(ct).ConfigureAwait(false);
        var r = await RawRequest(method, path, body, Creds.Token, ct).ConfigureAwait(false);
        if (r.Status == 401)
        {
            await Login(ct).ConfigureAwait(false);
            r = await RawRequest(method, path, body, Creds.Token, ct).ConfigureAwait(false);
        }
        if (r.Status == 404 && path.EndsWith("work-schedule/current", StringComparison.Ordinal)) return null;
        if (r.Status < 200 || r.Status >= 300) throw new LupaxException(ErrText(r.Data, r.Status), r.Status, SlugOf(r.Data));
        return r.Data;
    }

    // ------------------------------------------------------------ Organisationen / Konto

    public static Organization ToOrg(JsonNode? n)
    {
        var o = n as JsonObject;
        var org = new Organization { Id = Js.Str(Js.Get(o, "id")) };
        var t = Js.Get(o, "title");
        org.Title = Js.Truthy(t) ? Js.Str(t) : "";
        if (o != null && o.TryGetPropertyValue("company", out var c)) { org.HasCompany = true; org.Company = c?.DeepClone(); }
        return org;
    }

    public async Task<List<Organization>> GetOrganizations(CancellationToken ct = default)
    {
        var d = await Api("GET", "/v1/organizations", null, ct).ConfigureAwait(false);
        JsonArray? arr = d as JsonArray ?? (Js.Get(d, "data") as JsonArray);
        return arr == null ? new List<Organization>() : arr.Select(ToOrg).ToList();
    }

    /// <summary>Organisation bestimmen: gespeicherte, sonst Organisation mit Zeiterfassung aus /v1/account, sonst die erste.</summary>
    public async Task<Organization> ResolveOrg(JsonNode? account, CancellationToken ct = default)
    {
        var orgs = await GetOrganizations(ct).ConfigureAwait(false);
        if (orgs.Count == 0) throw new LupaxException("Keine Organisation gefunden", 0);
        if (!string.IsNullOrEmpty(Creds.OrgId))
        {
            var hit = orgs.FirstOrDefault(o => o.Id == Creds.OrgId);
            if (hit != null) return hit;
        }
        Organization? pick = null;
        if (Js.Get(account, "work_schedule_logging_orgas") is JsonArray log && log.Count > 0)
        {
            var id = Js.Str(Js.Get(log[0], "id"));
            pick = orgs.FirstOrDefault(o => o.Id == id);
        }
        pick ??= orgs[0];
        Creds.OrgId = pick.Id;
        CredentialsChanged?.Invoke();
        return pick;
    }

    public async Task<JsonNode?> GetAccount(CancellationToken ct = default)
    {
        try { return await Api("GET", "/v1/account", null, ct).ConfigureAwait(false); }
        catch (LupaxException e) when (e.Status != 401) { return null; }
    }

    /// <summary>"Konto +3:30 h" bzw. "Konto −0:45 h".</summary>
    public static string? OvertimeText(JsonNode? account, string? orgId, JsonNode? orgCompany = null)
    {
        try
        {
            var list = Js.Get(Js.Get(account, "summary"), "overtime") as JsonArray;
            if (list == null || list.Count == 0) return null;
            JsonNode? hit = null;
            if (orgId != null)
            {
                hit = list.FirstOrDefault(x =>
                {
                    if (Js.Str(Js.Get(x, "organization_id")) != orgId) return false;
                    var comp = Js.Get(x, "company");
                    if (!Js.Truthy(comp) || orgCompany == null) return true;
                    return Js.Str(Js.Get(comp, "id")) == Js.Str(orgCompany);
                });
            }
            hit ??= list[0];
            var v = Js.Num(hit as JsonObject, "value");
            if (!Js.IsFinite(v)) return null;
            var sign = v < 0 ? "−" : "+";
            var m = (long)Js.Round(Math.Abs(v) * 60);
            return "Konto " + sign + (m / 60) + ":" + (m % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture) + " h";
        }
        catch { return null; }
    }

    // ------------------------------------------------------------ Status

    static double FinishedBreakMin(JsonObject ws, JsonArray breaks)
    {
        var min = Js.Num(ws, "break");
        if (!Js.IsFinite(min))
        {
            min = 0;
            foreach (var b in breaks)
            {
                if (b == null || !Js.Truthy(Js.Get(b, "end"))) continue;
                var e = Js.ToDate(Js.Get(b, "end")); var s = Js.ToDate(Js.Get(b, "start"));
                double diff = e != null && s != null ? (e.Value - s.Value).TotalMinutes : double.NaN;
                min += double.IsNaN(diff) ? double.NaN : Math.Max(0, diff);
            }
        }
        return min;
    }

    static JsonNode? RunningBreak(JsonArray breaks) => breaks.FirstOrDefault(b => b != null && !Js.Truthy(Js.Get(b, "end")));

    /// <summary>Antwort von /v1/work-schedule/current in einen Status umwandeln (normalizeCurrent).</summary>
    public static StampStatus NormalizeCurrent(JsonNode? wsNode, DateTimeOffset? nowArg = null)
    {
        var nowD = nowArg ?? Js.Now();
        if (wsNode is JsonValue sv && sv.GetValueKind() == JsonValueKind.String)
        {
            try { wsNode = JsonNode.Parse(sv.GetValue<string>()); } catch { wsNode = null; }
        }
        if (wsNode is JsonObject w0 && Js.Get(w0, "data") is JsonObject inner && !w0.ContainsKey("id")) wsNode = inner;
        var ws = wsNode as JsonObject;
        var open = ws != null && Js.Truthy(Js.Get(ws, "id")) && Js.Truthy(Js.Get(ws, "date_in")) && !Js.Truthy(Js.Get(ws, "date_out"));
        if (!open) return new StampStatus { StampedIn = false, ServerTime = nowD };
        var dateIn = Js.ToDate(Js.Get(ws, "date_in"));
        var breaks = Js.Get(ws, "breaks") as JsonArray ?? new JsonArray();
        var running = RunningBreak(breaks);
        var finished = FinishedBreakMin(ws!, breaks);
        double breakMs = double.IsNaN(finished) ? double.NaN : Math.Max(0, finished) * 60000;
        if (double.IsNaN(breakMs)) breakMs = 0; // JS: Math.max(0, NaN) = NaN; hier robust 0
        if (running != null) { var rs = Js.ToDate(Js.Get(running, "start")); if (rs != null) breakMs += Math.Max(0, (nowD - rs.Value).TotalMilliseconds); }
        var since = dateIn?.AddMilliseconds(breakMs);
        var net = dateIn != null ? Math.Max(0, (nowD - dateIn.Value).TotalMilliseconds - breakMs) : 0;
        return new StampStatus
        {
            StampedIn = true,
            Id = Js.Str(Js.Get(ws, "id")),
            Organization = ws!.TryGetPropertyValue("organization", out var org) && org != null ? Js.Str(org) : null,
            DateIn = dateIn,
            Since = since,
            OnBreak = running != null,
            NetMs = net,
            Old = dateIn != null && (nowD - dateIn.Value).TotalMilliseconds > MaxOpenHours * 3600000.0,
            ServerTime = nowD,
            Raw = ws,
        };
    }

    public async Task<StampStatus> FetchStatus(CancellationToken ct = default)
    {
        var ws = await Api("GET", "/v1/work-schedule/current", null, ct).ConfigureAwait(false);
        return NormalizeCurrent(ws);
    }

    // ------------------------------------------------------------ Stempeln

    /// <summary>Request-Body für „Kommen“, wie WorkScheduleService.create() der Web-App (undefined-Felder entfallen).</summary>
    /// <remarks>
    /// date = Startzeit, date_ref = Dialog-Zeitpunkt (jetzt). entry.type = "working";
    /// optional entry.project = Projekt-ID (wie SearchProject / autofill-with-first-dispo).
    /// </remarks>
    public static JsonObject ClockInBody(Organization org, DateTimeOffset now, DateTimeOffset? start = null, long? projectId = null)
    {
        var entry = new JsonObject { ["type"] = "working" };
        if (projectId is long pid) entry["project"] = pid;
        var body = new JsonObject
        {
            ["verify"] = "app",
            ["date"] = Format.LupaxDate(start ?? now),
            ["date_ref"] = Format.LupaxDate(now),
            ["comment"] = "",
            ["entry"] = entry,
        };
        if (org.HasCompany) body["company"] = org.Company?.DeepClone();
        return body;
    }

    public async Task<DateTimeOffset> ClockIn(CancellationToken ct = default, DateTimeOffset? start = null, long? projectId = null)
    {
        var acc = await GetAccount(ct).ConfigureAwait(false);
        var org = await ResolveOrg(acc, ct).ConfigureAwait(false);
        var now = Js.Now();
        await Api("POST", "/v1/organizations/" + Uri.EscapeDataString(org.Id) + "/work-schedule", ClockInBody(org, now, start, projectId), ct).ConfigureAwait(false);
        return start ?? now;
    }

    /// <summary>
    /// Projekte für „Arbeit starten“: GET …/staffs/current/projects/date/{YYYY-MM-DD}
    /// wie SearchProject.getGroupedProjects (Web-App).
    /// </summary>
    public async Task<IReadOnlyList<ProjectOption>> FetchClockInProjects(DateTimeOffset forDate, CancellationToken ct = default)
    {
        var acc = await GetAccount(ct).ConfigureAwait(false);
        var org = await ResolveOrg(acc, ct).ConfigureAwait(false);
        return await FetchClockInProjects(org.Id, forDate, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ProjectOption>> FetchClockInProjects(string orgId, DateTimeOffset forDate, CancellationToken ct = default)
    {
        var day = forDate.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var path = "/v1/organizations/" + Uri.EscapeDataString(orgId) + "/staffs/current/projects/date/" + Uri.EscapeDataString(day);
        JsonNode? data;
        try { data = await Api("GET", path, null, ct).ConfigureAwait(false); }
        catch (LupaxException e) when (e.Status == 404) { return Array.Empty<ProjectOption>(); }
        return ProjectOption.ParseGroups(data);
    }

    /// <summary>Wie autofill-with-first-dispo: erstes Projekt aus Gruppe type=dispos, sortiert nach Nähe von date_start zu jetzt.</summary>
    public static long? PreferDispoProjectId(IReadOnlyList<ProjectOption> projects, DateTimeOffset now)
    {
        var dispos = projects.Where(p => p.FromDispo).ToList();
        if (dispos.Count == 0) return null;
        return dispos
            .OrderBy(p => Math.Abs(((p.DateStart ?? now) - now).TotalMilliseconds))
            .Select(p => (long?)p.Id)
            .FirstOrDefault();
    }

    /// <summary>Startzeit prüfen: heute, ab 00:00, nicht in der Zukunft. Liefert null oder eine Fehlermeldung.</summary>
    public static string? ValidateStart(DateTimeOffset start, DateTimeOffset now)
    {
        var l = start.ToLocalTime();
        var n = now.ToLocalTime();
        if (l.Date != n.Date) return "Die Startzeit muss heute liegen.";
        if (Format.TruncMinute(l) > Format.TruncMinute(n)) return "Die Startzeit liegt in der Zukunft.";
        return null;
    }

    /// <summary>Kommen mit gewählter Startzeit und optionalem Projekt (nur wenn ausgestempelt; stempelt nie aus).</summary>
    public async Task<ToggleResult> ClockInAt(DateTimeOffset start, long? projectId = null, CancellationToken ct = default)
    {
        start = Format.TruncMinute(start);
        try
        {
            var err = ValidateStart(start, Js.Now());
            if (err != null) return new ToggleResult { Ok = false, Message = "Nicht eingestempelt: " + err };
            var before = await FetchStatus(ct).ConfigureAwait(false);
            if (before.StampedIn)
                return new ToggleResult { Ok = false, Message = "Bereits eingestempelt" + (before.DateIn != null ? " seit " + Format.Hm(before.DateIn.Value) : ""), Status = before };
            var at = await ClockIn(ct, start, projectId).ConfigureAwait(false);
            StampStatus? status = null;
            try { status = await FetchStatus(ct).ConfigureAwait(false); } catch (LupaxException) { }
            return new ToggleResult { Ok = true, Message = "Gekommen um " + Format.Hm(at), Status = status };
        }
        catch (LupaxException e)
        {
            var why = e.Status == 0 && !string.IsNullOrEmpty(e.Message) && e.Message != "keine Verbindung" ? e.Message : DescribeError(e);
            return new ToggleResult { Ok = false, Message = why.StartsWith("Bitte", StringComparison.Ordinal) ? why : "Nicht eingestempelt: " + why, AuthFailed = e.Status == 401 || e.Status == 403 };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new ToggleResult { Ok = false, Message = "Nicht eingestempelt: " + e.Message };
        }
    }

    /// <summary>Body für /work-schedule/{id}/end. Wirft bei offenem Projekt-Eintrag (außer dem neuesten).</summary>
    public static JsonObject ClockOutBody(JsonObject ws, DateTimeOffset now)
    {
        var src = (Js.Get(ws, "entries") as JsonArray)?.Select(e => e?.DeepClone()).ToList() ?? new List<JsonNode?>();
        // Neueste zuerst (stabil, wie Array.prototype.sort).
        var entries = src.Select((e, i) => (e, i))
            .OrderByDescending(x => Js.ToDate(Js.Get(x.e, "start"))?.ToUnixTimeMilliseconds() ?? 0)
            .ThenBy(x => x.i)
            .Select(x => x.e).ToList();
        for (int i = 0; i < entries.Count; i++)
        {
            var endNode = Js.Get(entries[i], "end");
            if (!Js.Truthy(endNode) && i != 0) throw new LupaxException("Bitte in Lupax prüfen: offener Projekt-Eintrag", 0);
        }
        var outEntries = new JsonArray();
        for (int i = 0; i < entries.Count; i++)
        {
            var t = entries[i] as JsonObject ?? new JsonObject();
            var hasEnd = t.TryGetPropertyValue("end", out var endN) && endN != null;
            if (!hasEnd)
            {
                if (i == 0) t["end"] = Format.LupaxDate(now);
                else t.Remove("end");
            }
            outEntries.Add(t);
        }
        var body = new JsonObject
        {
            ["verify"] = "app",
            ["date"] = Format.LupaxDate(now),
            ["comment"] = ws.TryGetPropertyValue("comment", out var cm) && cm != null ? cm.DeepClone() : "",
            ["entries"] = outEntries,
        };
        var wp = Js.Get(ws, "workplace");
        if (Js.Truthy(wp)) body["workplace"] = wp!.DeepClone();
        return body;
    }

    public async Task<DateTimeOffset> ClockOut(JsonObject ws, CancellationToken ct = default)
    {
        var org = Js.Get(ws, "organization");
        var orgStr = Js.Str(org);
        var now = Js.Now();
        var basePath = "/v1/organizations/" + Uri.EscapeDataString(orgStr);
        var breaks = Js.Get(ws, "breaks") as JsonArray ?? new JsonArray();
        var running = RunningBreak(breaks);
        if (running != null && Js.Truthy(Js.Get(running, "id")))
        {
            var rws = Js.Get(running, "ws");
            var patch = new JsonObject
            {
                ["id"] = Js.Get(running, "id")!.DeepClone(),
                ["organization"] = org?.DeepClone(),
                ["ws"] = rws != null ? rws.DeepClone() : Js.Get(ws, "id")?.DeepClone(),
                ["start"] = Js.Get(running, "start")?.DeepClone(),
                ["end"] = Format.LupaxDate(now),
            };
            if (running is JsonObject ro && !ro.ContainsKey("start")) patch.Remove("start");
            await Api("PATCH", basePath + "/work-schedule-break/" + Uri.EscapeDataString(Js.Str(Js.Get(running, "id"))), patch, ct).ConfigureAwait(false);
        }
        var sugg = Js.Get(ws, "break_suggestion");
        if (Js.Truthy(sugg))
        {
            var b = new JsonObject { ["organization"] = org?.DeepClone() };
            if (sugg is JsonObject so) foreach (var kv in so) b[kv.Key] = kv.Value?.DeepClone();
            try { await Api("POST", basePath + "/work-schedule-break", b, ct).ConfigureAwait(false); }
            catch (LupaxException e) when (e.Status != 401) { }
        }
        var body = ClockOutBody(ws, now);
        await Api("POST", basePath + "/work-schedule/" + Uri.EscapeDataString(Js.Str(Js.Get(ws, "id"))) + "/end", body, ct).ConfigureAwait(false);
        return now;
    }

    public static string DescribeError(Exception? e)
    {
        if (e == null) return "Fehler";
        if (e is LupaxException le)
        {
            if (le.Status == 401) return "Anmeldung fehlgeschlagen";
            if (le.Status == 0) return le.Message == "Keine Organisation gefunden" ? le.Message : "keine Verbindung";
            return string.IsNullOrEmpty(le.Message) ? "HTTP " + le.Status : le.Message;
        }
        return "keine Verbindung";
    }

    /// <summary>Stempelt um (Kommen bzw. Gehen), wie toggle() im Widget.</summary>
    public async Task<ToggleResult> Toggle(CancellationToken ct = default)
    {
        try
        {
            var before = await FetchStatus(ct).ConfigureAwait(false);
            string msg;
            if (!before.StampedIn)
            {
                var at = await ClockIn(ct).ConfigureAwait(false);
                msg = "Gekommen um " + Format.Hm(at);
            }
            else
            {
                var ws = before.Raw!;
                if (before.Old) return new ToggleResult { Ok = false, Message = "Bitte in Lupax prüfen: Buchung älter als " + MaxOpenHours + " h", Status = before };
                var at = await ClockOut(ws, ct).ConfigureAwait(false);
                var dateIn = Js.ToDate(Js.Get(ws, "date_in"));
                double net = dateIn != null ? (at - dateIn.Value).TotalMilliseconds : 0;
                var br = Js.Num(ws, "break");
                if (Js.IsFinite(br)) net -= br * 60000;
                var running = RunningBreak(Js.Get(ws, "breaks") as JsonArray ?? new JsonArray());
                if (running != null) { var rs = Js.ToDate(Js.Get(running, "start")); if (rs != null) net -= Math.Max(0, (at - rs.Value).TotalMilliseconds); }
                msg = "Gegangen um " + Format.Hm(at) + " – " + Format.DurText(net);
            }
            StampStatus? status = null;
            try { status = await FetchStatus(ct).ConfigureAwait(false); } catch (LupaxException) { }
            return new ToggleResult { Ok = true, Message = msg, Status = status };
        }
        catch (LupaxException e)
        {
            var why = e.Status == 0 && !string.IsNullOrEmpty(e.Message) && e.Message != "keine Verbindung" ? e.Message : DescribeError(e);
            return new ToggleResult { Ok = false, Message = why.StartsWith("Bitte", StringComparison.Ordinal) ? why : "Nicht umgeschaltet: " + why, AuthFailed = e.Status == 401 || e.Status == 403 };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new ToggleResult { Ok = false, Message = "Nicht umgeschaltet: " + e.Message };
        }
    }

    // ------------------------------------------------------------ Pause (wie die Lupax-Web-App)
    //
    // Quelle: Web-App-Bundle (app.lupax.org), HomePage.startBreak()/endBreak() öffnen den Dialog
    // „Pause starten“/„Pause beenden“; dessen getWorkScheduleBreakData() liefert
    //   { id, organization: <Organisation der Buchung>, ws: <Buchungs-ID>, start: <Date>, end: <Date> | undefined }
    // und WorkScheduleService.createBreak()/updateBreak() schicken das unverändert:
    //   POST  /v1/organizations/{org}/work-schedule-break        (Pause starten, ohne id/end)
    //   PATCH /v1/organizations/{org}/work-schedule-break/{id}   (Pause beenden, end = jetzt)
    // Die Zeiten kommen aus Formularfeldern (HH:MM), also volle Minuten, und werden als Date (UTC, ".000Z") serialisiert.

    /// <summary>Body für „Pause starten“ (Web-App: START_BREAK).</summary>
    public static JsonObject StartBreakBody(JsonObject ws, DateTimeOffset now) => new()
    {
        ["organization"] = Js.Get(ws, "organization")?.DeepClone(),
        ["ws"] = Js.Get(ws, "id")?.DeepClone(),
        ["start"] = Format.WebDate(now),
    };

    /// <summary>Body für „Pause beenden“ (Web-App: END_BREAK mit end = jetzt).</summary>
    public static JsonObject EndBreakBody(JsonObject ws, JsonNode running, DateTimeOffset now)
    {
        var start = Js.ToDate(Js.Get(running, "start")) ?? now;
        return new JsonObject
        {
            ["id"] = Js.Get(running, "id")?.DeepClone(),
            ["organization"] = Js.Get(ws, "organization")?.DeepClone(),
            ["ws"] = Js.Get(ws, "id")?.DeepClone(),
            ["start"] = Format.WebDate(start),
            ["end"] = Format.WebDate(now),
        };
    }

    /// <summary>Pause starten bzw. beenden, je nach aktuellem Status. Liefert Meldung und neuen Status.</summary>
    public async Task<ToggleResult> ToggleBreak(CancellationToken ct = default)
    {
        bool starting = true;
        try
        {
            var before = await FetchStatus(ct).ConfigureAwait(false);
            if (!before.StampedIn || before.Raw == null) return new ToggleResult { Ok = false, Message = "Pause nicht möglich: nicht eingestempelt", Status = before };
            if (before.Old) return new ToggleResult { Ok = false, Message = "Bitte in Lupax prüfen: Buchung älter als " + MaxOpenHours + " h", Status = before };
            var ws = before.Raw;
            var orgStr = Js.Str(Js.Get(ws, "organization"));
            var basePath = "/v1/organizations/" + Uri.EscapeDataString(orgStr) + "/work-schedule-break";
            var now = Js.Now();
            var running = RunningBreak(Js.Get(ws, "breaks") as JsonArray ?? new JsonArray());
            string msg;
            if (running == null)
            {
                await Api("POST", basePath, StartBreakBody(ws, now), ct).ConfigureAwait(false);
                msg = "Pause seit " + Format.Hm(Format.TruncMinute(now));
            }
            else
            {
                starting = false;
                if (!Js.Truthy(Js.Get(running, "id"))) return new ToggleResult { Ok = false, Message = "Bitte in Lupax prüfen: Pause ohne ID", Status = before };
                var start = Js.ToDate(Js.Get(running, "start"));
                var startMin = start != null ? Format.TruncMinute(start.Value) : (DateTimeOffset?)null;
                var endMin = Format.TruncMinute(now);
                // Die Web-App verlangt Ende nach Beginn (Minuten-Genauigkeit).
                if (startMin != null && endMin <= startMin) return new ToggleResult { Ok = false, Message = "Pause läuft erst seit weniger als einer Minute – bitte kurz warten", Status = before };
                await Api("PATCH", basePath + "/" + Uri.EscapeDataString(Js.Str(Js.Get(running, "id"))), EndBreakBody(ws, running, now), ct).ConfigureAwait(false);
                msg = "Pause beendet – " + Format.DurText(startMin != null ? (endMin - startMin.Value).TotalMilliseconds : 0);
            }
            StampStatus? status = null;
            try { status = await FetchStatus(ct).ConfigureAwait(false); } catch (LupaxException) { }
            return new ToggleResult { Ok = true, Message = msg, Status = status };
        }
        catch (LupaxException e)
        {
            var why = e.Status == 0 && !string.IsNullOrEmpty(e.Message) && e.Message != "keine Verbindung" ? e.Message : DescribeError(e);
            return new ToggleResult { Ok = false, Message = (starting ? "Pause nicht gestartet: " : "Pause nicht beendet: ") + why, AuthFailed = e.Status == 401 || e.Status == 403 };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new ToggleResult { Ok = false, Message = (starting ? "Pause nicht gestartet: " : "Pause nicht beendet: ") + e.Message };
        }
    }

    // ------------------------------------------------------------ Woche

    public async Task<WeekData> FetchWeek(string? orgId, int offset, CancellationToken ct = default)
    {
        var now = Js.Now();
        var mon = Format.WeekMondayFor(offset, now);
        string from = Format.Ymd(mon), to = Format.Ymd(mon.AddDays(6));
        var data = await Api("GET", "/v1/work-schedules?date_from=" + from + "&date_to=" + to, null, ct).ConfigureAwait(false);
        return WeekLogic.NormalizeWeek(data, orgId, from, to, now);
    }

    /// <summary>Mehrere Wochen (Abstände) in EINER Anfrage laden.</summary>
    public async Task<Dictionary<int, WeekData>> FetchWeeks(string? orgId, IEnumerable<int> offsets, CancellationToken ct = default)
    {
        var now = Js.Now();
        var offs = offsets.Distinct().OrderBy(x => x).ToList();
        var first = Format.WeekMondayFor(offs[0], now);
        var lastMon = Format.WeekMondayFor(offs[^1], now);
        string from = Format.Ymd(first), to = Format.Ymd(lastMon.AddDays(6));
        var data = await Api("GET", "/v1/work-schedules?date_from=" + from + "&date_to=" + to, null, ct).ConfigureAwait(false);
        var res = new Dictionary<int, WeekData>();
        foreach (var o in offs)
        {
            var mon = Format.WeekMondayFor(o, now);
            res[o] = WeekLogic.NormalizeWeek(data, orgId, Format.Ymd(mon), Format.Ymd(mon.AddDays(6)), now);
        }
        return res;
    }

    // ------------------------------------------------------------ Buchungsdetail / Bearbeiten (Web-App WorkScheduleService)

    /// <summary>GET /v1/organizations/{org}/work-schedule/{id}</summary>
    public async Task<WorkScheduleDetail> FetchWorkSchedule(string orgId, string id, CancellationToken ct = default)
    {
        var path = "/v1/organizations/" + Uri.EscapeDataString(orgId) + "/work-schedule/" + Uri.EscapeDataString(id);
        var data = await Api("GET", path, null, ct).ConfigureAwait(false);
        return ParseWorkScheduleDetail(data) ?? throw new LupaxException("Buchung nicht gefunden", 404);
    }

    public static WorkScheduleDetail? ParseWorkScheduleDetail(JsonNode? node)
    {
        if (node is JsonObject w0 && Js.Get(w0, "data") is JsonObject inner && !w0.ContainsKey("id")) node = inner;
        if (node is not JsonObject ws || !Js.Truthy(Js.Get(ws, "id"))) return null;
        var dateIn = Js.ToDate(Js.Get(ws, "date_in"));
        if (dateIn == null) return null;
        var breaks = new List<BreakEntry>();
        if (Js.Get(ws, "breaks") is JsonArray ba)
        {
            foreach (var b in ba)
            {
                if (b is not JsonObject bo) continue;
                var bs = Js.ToDate(Js.Get(bo, "start"));
                if (bs == null) continue;
                breaks.Add(new BreakEntry
                {
                    Id = Js.Truthy(Js.Get(bo, "id")) ? Js.Str(Js.Get(bo, "id")) : null,
                    Start = bs.Value,
                    End = Js.Truthy(Js.Get(bo, "end")) ? Js.ToDate(Js.Get(bo, "end")) : null,
                });
            }
        }
        breaks = breaks.OrderBy(b => b.Start).ToList();
        string? projectTitle = null;
        long? projectId = null;
        var proj = Js.Get(ws, "project") ?? (Js.Get(ws, "entries") as JsonArray)?.Select(e => Js.Get(e, "project")).FirstOrDefault(p => p != null);
        if (proj is JsonObject po)
        {
            projectTitle = Js.Str(Js.Get(po, "title"));
            if (Js.Get(po, "id") is JsonValue idv && idv.TryGetValue<long>(out var lid)) projectId = lid;
            else if (long.TryParse(Js.Str(Js.Get(po, "id")), out var pid)) projectId = pid;
        }
        else if (proj is JsonValue pv && pv.TryGetValue<long>(out var onlyId))
            projectId = onlyId;

        // Kommentar: Buchungs-comment, sonst erster Entry-comment
        string comment = Js.Str(Js.Get(ws, "comment"));
        if (string.IsNullOrEmpty(comment) && Js.Get(ws, "entries") is JsonArray ea)
        {
            foreach (var e in ea)
            {
                var c = Js.Str(Js.Get(e, "comment"));
                if (!string.IsNullOrEmpty(c)) { comment = c; break; }
            }
        }

        return new WorkScheduleDetail
        {
            Id = Js.Str(Js.Get(ws, "id")),
            OrganizationId = Js.Str(Js.Get(ws, "organization")),
            DateIn = dateIn.Value,
            DateOut = Js.Truthy(Js.Get(ws, "date_out")) ? Js.ToDate(Js.Get(ws, "date_out")) : null,
            Comment = comment,
            ProjectTitle = string.IsNullOrEmpty(projectTitle) ? null : projectTitle,
            ProjectId = projectId,
            Breaks = breaks,
            Raw = ws,
        };
    }

    /// <summary>
    /// Speichern Ende/Kommentar wie Web-App WorkScheduleService.end():
    /// POST …/work-schedule/{id}/end { verify, date: date_out, comment, entries, workplace }.
    /// </summary>
    public async Task SaveWorkScheduleEnd(WorkScheduleDetail detail, DateTimeOffset dateOut, string comment, CancellationToken ct = default)
    {
        var ws = detail.Raw ?? throw new LupaxException("Keine Rohdaten für Speichern", 0);
        var org = detail.OrganizationId;
        var entriesSrc = (Js.Get(ws, "entries") as JsonArray)?.Select(e => e?.DeepClone()).ToList() ?? new List<JsonNode?>();
        var ordered = entriesSrc.Select((e, i) => (e, i))
            .OrderByDescending(x => Js.ToDate(Js.Get(x.e, "start"))?.ToUnixTimeMilliseconds() ?? 0)
            .ThenBy(x => x.i)
            .Select(x => x.e).ToList();
        var outEntries = new JsonArray();
        for (int i = 0; i < ordered.Count; i++)
        {
            var t = ordered[i] as JsonObject ?? new JsonObject();
            var hasEnd = t.TryGetPropertyValue("end", out var endN) && endN != null;
            if (!hasEnd && i == 0) t["end"] = Format.LupaxDate(dateOut);
            outEntries.Add(t);
        }
        if (outEntries.Count == 0)
            outEntries.Add(new JsonObject { ["type"] = "working", ["end"] = Format.LupaxDate(dateOut) });

        var body = new JsonObject
        {
            ["verify"] = "app",
            ["date"] = Format.LupaxDate(dateOut),
            ["comment"] = comment ?? "",
            ["entries"] = outEntries,
        };
        var wp = Js.Get(ws, "workplace");
        if (Js.Truthy(wp)) body["workplace"] = wp!.DeepClone();
        var path = "/v1/organizations/" + Uri.EscapeDataString(org) + "/work-schedule/" + Uri.EscapeDataString(detail.Id) + "/end";
        await Api("POST", path, body, ct).ConfigureAwait(false);
    }

    /// <summary>DELETE /v1/organizations/{org}/work-schedule/{id}</summary>
    public async Task DeleteWorkSchedule(string orgId, string id, CancellationToken ct = default)
    {
        var path = "/v1/organizations/" + Uri.EscapeDataString(orgId) + "/work-schedule/" + Uri.EscapeDataString(id);
        await Api("DELETE", path, null, ct).ConfigureAwait(false);
    }

    /// <summary>POST …/work-schedule-break – Pause anlegen/ändern (Web: createBreak / Dialog CREATE_BREAK).</summary>
    public async Task CreateBreak(string orgId, string workScheduleId, DateTimeOffset start, DateTimeOffset? end, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["organization"] = orgId,
            ["ws"] = workScheduleId,
            ["start"] = Format.WebDate(start),
        };
        if (end != null) body["end"] = Format.WebDate(end.Value);
        await Api("POST", "/v1/organizations/" + Uri.EscapeDataString(orgId) + "/work-schedule-break", body, ct).ConfigureAwait(false);
    }

    /// <summary>PATCH …/work-schedule-break/{id}</summary>
    public async Task UpdateBreak(string orgId, string breakId, string workScheduleId, DateTimeOffset start, DateTimeOffset end, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["id"] = breakId,
            ["organization"] = orgId,
            ["ws"] = workScheduleId,
            ["start"] = Format.WebDate(start),
            ["end"] = Format.WebDate(end),
        };
        await Api("PATCH", "/v1/organizations/" + Uri.EscapeDataString(orgId) + "/work-schedule-break/" + Uri.EscapeDataString(breakId), body, ct).ConfigureAwait(false);
    }

    /// <summary>DELETE …/work-schedule-break/{id}</summary>
    public async Task DeleteBreak(string orgId, string breakId, CancellationToken ct = default)
    {
        await Api("DELETE", "/v1/organizations/" + Uri.EscapeDataString(orgId) + "/work-schedule-break/" + Uri.EscapeDataString(breakId), null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Arbeitszeit nachtragen: Web-App create() nur mit Start, dann Details-Seite für Ende.
    /// Desktop: create + optional end in einem Schritt (kein Live-Schreiben ohne Credentials).
    /// </summary>
    public async Task<WorkScheduleDetail> CreatePastWorkSchedule(
        string orgId,
        DateTimeOffset start,
        DateTimeOffset end,
        string comment,
        long? projectId,
        IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)>? pauses,
        JsonNode? company,
        CancellationToken ct = default)
    {
        var entry = new JsonObject { ["type"] = "working" };
        if (projectId is long pid) entry["project"] = pid;
        var createBody = new JsonObject
        {
            ["verify"] = "app",
            ["date"] = Format.LupaxDate(start),
            ["date_ref"] = Format.LupaxDate(Js.Now()),
            ["comment"] = comment ?? "",
            ["entry"] = entry,
        };
        if (company != null) createBody["company"] = company.DeepClone();
        var created = await Api("POST", "/v1/organizations/" + Uri.EscapeDataString(orgId) + "/work-schedule", createBody, ct).ConfigureAwait(false);
        var detail = ParseWorkScheduleDetail(created) ?? throw new LupaxException("Nachtragen: ungültige Antwort", 0);
        if (string.IsNullOrEmpty(detail.OrganizationId)) detail.OrganizationId = orgId;

        if (pauses != null)
        {
            foreach (var p in pauses)
                await CreateBreak(orgId, detail.Id, p.Start, p.End, ct).ConfigureAwait(false);
        }

        // Ende setzen (wie Details speichern)
        detail = await FetchWorkSchedule(orgId, detail.Id, ct).ConfigureAwait(false);
        await SaveWorkScheduleEnd(detail, end, comment ?? "", ct).ConfigureAwait(false);
        return await FetchWorkSchedule(orgId, detail.Id, ct).ConfigureAwait(false);
    }
}
