using System.Text.Json.Nodes;

namespace Lupax.Core;

/// <summary>
/// Verbindet API, Cache und Einstellungen für die Desktop-App (entspricht main()/loadState()/loadWeek() im Widget).
/// Alle Aufrufe laufen nacheinander (kein paralleles Neu-Anmelden).
/// </summary>
public class LupaxService
{
    public AppStore Store { get; }
    public string ApiBase { get; }
    readonly HttpClient _http;
    readonly SemaphoreSlim _gate = new(1, 1);
    LupaxApi? _api;

    public LupaxService(AppStore store, string? apiBaseOverride = null, HttpClient? http = null)
    {
        Store = store;
        ApiBase = !string.IsNullOrWhiteSpace(apiBaseOverride) ? apiBaseOverride!
            : !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LUPAX_API_BASE")) ? Environment.GetEnvironmentVariable("LUPAX_API_BASE")!
            : !string.IsNullOrWhiteSpace(store.Settings.ApiBase) ? store.Settings.ApiBase!
            : LupaxApi.DefaultBase;
        _http = http ?? LupaxApi.CreateHttpClient();
        var c = store.LoadCredentials();
        if (c != null) _api = MakeApi(c);
    }

    LupaxApi MakeApi(Credentials c)
    {
        var a = new LupaxApi(c, ApiBase, _http);
        a.CredentialsChanged += () => Store.SaveCredentials(a.Creds);
        return a;
    }

    public bool HasCredentials => _api != null;
    public string Email => Store.Settings.Email;
    public string OrgId => _api?.Creds.OrgId ?? Store.Settings.OrgId;

    async Task<T> Locked<T>(Func<Task<T>> f)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return await f().ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    /// <summary>Zugangsdaten prüfen (Anmeldung) und bei Erfolg verschlüsselt speichern. Liefert null oder eine Fehlermeldung.</summary>
    public Task<string?> SetCredentials(string email, string password) => Locked<string?>(async () =>
    {
        var c = new Credentials { Email = email.Trim(), Password = password };
        var a = new LupaxApi(c, ApiBase, _http);
        try { await a.Login().ConfigureAwait(false); }
        catch (LupaxException e)
        {
            return e.Status == 401 ? "Anmeldung fehlgeschlagen – E-Mail oder Passwort falsch."
                : e.Status == 0 ? "Lupax nicht erreichbar – bitte Internetverbindung prüfen."
                : "Anmeldung fehlgeschlagen (" + e.Message + ").";
        }
        var sameUser = string.Equals(Store.Settings.Email, c.Email, StringComparison.OrdinalIgnoreCase);
        if (sameUser) c.OrgId = Store.Settings.OrgId ?? "";
        Store.SaveCredentials(c);
        if (!sameUser) Store.ClearCache();
        _api = MakeApi(c);
        return null;
    });

    /// <summary>Status (und optional Konto) laden; bei Fehlern den gespeicherten Stand liefern (loadState).</summary>
    public Task<AppState> LoadState(bool withAccount) => Locked(async () =>
    {
        var api = _api;
        if (api == null) return new AppState { NeedsSetup = true };
        try
        {
            var status = await api.FetchStatus().ConfigureAwait(false);
            string? overtime = Store.Cache.Overtime;
            if (withAccount)
            {
                var acc = await api.GetAccount().ConfigureAwait(false);
                string? orgId = api.Creds.OrgId;
                Organization? org = null;
                if (string.IsNullOrEmpty(orgId)) { try { org = await api.ResolveOrg(acc).ConfigureAwait(false); orgId = org.Id; } catch (LupaxException) { } }
                overtime = LupaxApi.OvertimeText(acc, string.IsNullOrEmpty(orgId) ? null : orgId, org?.Company);
                Store.Cache.Overtime = overtime;
                // Tages-Soll aus /v1/account bzw. Rohdaten von /current (falls Felder vorhanden)
                var fromAcc = DailyProgress.TryExtractTarget(acc);
                var fromCurrent = DailyProgress.TryExtractTarget(status.Raw);
                if (fromAcc != null)
                {
                    Store.Cache.ApiDailyTargetMinutes = fromAcc.Value.Minutes;
                    Store.Cache.ApiDailyTargetField = "account." + fromAcc.Value.Field;
                }
                else if (fromCurrent != null)
                {
                    Store.Cache.ApiDailyTargetMinutes = fromCurrent.Value.Minutes;
                    Store.Cache.ApiDailyTargetField = "work-schedule/current." + fromCurrent.Value.Field;
                }
            }
            Store.Cache.Status = status;
            Store.Cache.SavedAt = Js.NowMs;
            Store.SaveCache();
            return BuildState(status, overtime, Store.Cache.SavedAt);
        }
        catch (LupaxException e)
        {
            var c = Store.Cache;
            if (e.Status == 401 || e.Status == 403) return BuildState(c.Status, c.Overtime, null, error: "Anmeldung fehlgeschlagen", authFailed: true);
            if (e.Message == "Keine Organisation gefunden") return BuildState(c.Status, c.Overtime, null, error: e.Message);
            return BuildState(c.Status, c.Overtime, c.SavedAt, offline: true);
        }
    });

    /// <summary>Effektives Tages-Soll (API bevorzugt, sonst Einstellung).</summary>
    public int EffectiveDailyTargetMinutes() =>
        DailyProgress.ResolveTargetMinutes(Store.Cache.ApiDailyTargetMinutes, Store.Settings.DailyTargetMinutes);

    AppState BuildState(StampStatus? status, string? overtime, long? savedAt, string? error = null, bool authFailed = false, bool offline = false)
    {
        int target = EffectiveDailyTargetMinutes();
        bool fromApi = Store.Cache.ApiDailyTargetMinutes is int a && a > 0;
        return new AppState
        {
            Status = status,
            Overtime = overtime,
            SavedAt = savedAt,
            Error = error,
            AuthFailed = authFailed,
            Offline = offline,
            DailyTargetMinutes = target,
            DailyTargetFromApi = fromApi,
            DailyTargetSource = fromApi ? Store.Cache.ApiDailyTargetField : "DailyTargetMinutes",
        };
    }

    /// <summary>Kommen bzw. Gehen.</summary>
    public Task<ToggleResult> Toggle() => Locked(async () =>
    {
        var api = _api;
        if (api == null) return new ToggleResult { Ok = false, Message = "Bitte zuerst anmelden." };
        var r = await api.Toggle().ConfigureAwait(false);
        if (r.Status != null)
        {
            Store.Cache.Status = r.Status;
            Store.Cache.SavedAt = Js.NowMs;
        }
        if (r.Ok) PatchCurrentWeekAfterStamp(r.Status);
        Store.SaveCache();
        return r;
    });

    /// <summary>Projekte für den Kommen-Dialog (wie SearchProject der Web-App).</summary>
    public Task<IReadOnlyList<ProjectOption>> FetchClockInProjects(DateTimeOffset forDate) => Locked(async () =>
    {
        var api = _api;
        if (api == null) return Array.Empty<ProjectOption>();
        return await api.FetchClockInProjects(forDate).ConfigureAwait(false);
    });

    /// <summary>Kommen mit Startzeit und optionalem Projekt.</summary>
    public Task<ToggleResult> ClockInAt(DateTimeOffset start, long? projectId = null) => Locked(async () =>
    {
        var api = _api;
        if (api == null) return new ToggleResult { Ok = false, Message = "Bitte zuerst anmelden." };
        var r = await api.ClockInAt(start, projectId).ConfigureAwait(false);
        if (r.Status != null) { Store.Cache.Status = r.Status; Store.Cache.SavedAt = Js.NowMs; }
        if (r.Ok) PatchCurrentWeekAfterStamp(r.Status);
        Store.SaveCache();
        return r;
    });

    /// <summary>Pause starten bzw. beenden.</summary>
    public Task<ToggleResult> ToggleBreak() => Locked(async () =>
    {
        var api = _api;
        if (api == null) return new ToggleResult { Ok = false, Message = "Bitte zuerst anmelden." };
        var r = await api.ToggleBreak().ConfigureAwait(false);
        if (r.Status != null)
        {
            Store.Cache.Status = r.Status;
            Store.Cache.SavedAt = Js.NowMs;
        }
        // Pause ändert die Wochenzeiten nicht strukturell; Cache behalten.
        Store.SaveCache();
        return r;
    });

    /// <summary>
    /// Wochen-Cache sofort anpassen (Anzeige ohne Warten auf Reload): Gehen schließt offene Zeilen,
    /// Kommen trägt eine offene Zeile ein. Anschließend holt Refresh die Server-Daten nach.
    /// </summary>
    void PatchCurrentWeekAfterStamp(StampStatus? status)
    {
        var key = Format.Ymd(Format.WeekMondayFor(0));
        if (!Store.Cache.Weeks.TryGetValue(key, out var week) || week == null) return;
        if (status?.StampedIn == true)
            WeekLogic.EnsureOpenEntry(week, status);
        else
            WeekLogic.CloseOpenEntries(week, Js.Now(), status?.Id);
    }

    /// <summary>Gespeicherte Woche zum Abstand (oder null).</summary>
    public WeekData? CachedWeek(int offset)
    {
        var key = Format.Ymd(Format.WeekMondayFor(Format.ClampOffset(offset)));
        return Store.Cache.Weeks.TryGetValue(key, out var w) && w.Key == key ? w : null;
    }

    /// <summary>Nachbarwochen zum Vorabladen: die Woche davor (bis -52) und, falls nicht aktuell, die Woche danach.</summary>
    public static List<int> NeighborOffsets(int offset)
    {
        var o = new List<int>();
        if (offset - 1 >= -Format.MaxBackWeeks) o.Add(offset - 1);
        if (offset < 0) o.Add(offset + 1);
        return o;
    }

    /// <summary>
    /// Woche laden (mit Nachbarwochen in einer Anfrage) und speichern. Bei Fehler: gespeicherte Woche oder null.
    /// </summary>
    public Task<(WeekData? Week, bool FromCache)> LoadWeek(int offset) => Locked<(WeekData?, bool)>(async () =>
    {
        offset = Format.ClampOffset(offset);
        var api = _api;
        if (api != null)
        {
            try
            {
                var orgId = api.Creds.OrgId;
                if (string.IsNullOrEmpty(orgId)) { try { orgId = (await api.ResolveOrg(null).ConfigureAwait(false)).Id; } catch (LupaxException e) when (e.Status != 401) { } }
                var offs = new List<int> { offset };
                offs.AddRange(NeighborOffsets(offset));
                Dictionary<int, WeekData> got;
                try { got = await api.FetchWeeks(orgId, offs).ConfigureAwait(false); }
                catch (LupaxException e) when (e.Status != 401 && e.Status != 0) { got = new() { [offset] = await api.FetchWeek(orgId, offset).ConfigureAwait(false) }; }
                foreach (var w in got.Values) Store.Cache.Weeks[w.Key] = w;
                Store.SaveCache();
                return (got[offset], false);
            }
            catch (LupaxException) { }
        }
        return (CachedWeek(offset), true);
    });

    public Task<List<Organization>> GetOrganizations() => Locked(async () =>
    {
        if (_api == null) throw new LupaxException("Bitte zuerst anmelden.", 0);
        return await _api.GetOrganizations().ConfigureAwait(false);
    });

    public void SetOrganization(string orgId)
    {
        if (_api == null) return;
        if (_api.Creds.OrgId == orgId) return;
        _api.Creds.OrgId = orgId;
        Store.SaveCredentials(_api.Creds);
        Store.Cache.Weeks.Clear();
        Store.Cache.Overtime = null;
        Store.SaveCache();
    }

    public Task<WorkScheduleDetail> FetchWorkSchedule(string orgId, string id) => Locked(async () =>
    {
        if (_api == null) throw new LupaxException("Bitte zuerst anmelden.", 0);
        return await _api.FetchWorkSchedule(orgId, id).ConfigureAwait(false);
    });

    public Task SaveWorkScheduleEnd(WorkScheduleDetail d, DateTimeOffset dateOut, string comment) => Locked(async () =>
    {
        if (_api == null) throw new LupaxException("Bitte zuerst anmelden.", 0);
        await _api.SaveWorkScheduleEnd(d, dateOut, comment).ConfigureAwait(false);
        return true;
    });

    public Task DeleteWorkSchedule(string orgId, string id) => Locked(async () =>
    {
        if (_api == null) throw new LupaxException("Bitte zuerst anmelden.", 0);
        await _api.DeleteWorkSchedule(orgId, id).ConfigureAwait(false);
        return true;
    });

    public Task CreateBreak(string orgId, string wsId, DateTimeOffset start, DateTimeOffset? end) => Locked(async () =>
    {
        if (_api == null) throw new LupaxException("Bitte zuerst anmelden.", 0);
        await _api.CreateBreak(orgId, wsId, start, end).ConfigureAwait(false);
        return true;
    });

    public Task UpdateBreak(string orgId, string breakId, string wsId, DateTimeOffset start, DateTimeOffset end) => Locked(async () =>
    {
        if (_api == null) throw new LupaxException("Bitte zuerst anmelden.", 0);
        await _api.UpdateBreak(orgId, breakId, wsId, start, end).ConfigureAwait(false);
        return true;
    });

    public Task DeleteBreak(string orgId, string breakId) => Locked(async () =>
    {
        if (_api == null) throw new LupaxException("Bitte zuerst anmelden.", 0);
        await _api.DeleteBreak(orgId, breakId).ConfigureAwait(false);
        return true;
    });

    public Task<WorkScheduleDetail> CreatePastWorkSchedule(
        string orgId, DateTimeOffset start, DateTimeOffset end, string comment, long? projectId,
        IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)>? pauses) => Locked(async () =>
    {
        if (_api == null) throw new LupaxException("Bitte zuerst anmelden.", 0);
        JsonNode? company = null;
        try
        {
            var org = await _api.ResolveOrg(null).ConfigureAwait(false);
            if (org.HasCompany) company = org.Company;
            if (string.IsNullOrEmpty(orgId)) orgId = org.Id;
        }
        catch (LupaxException) { }
        return await _api.CreatePastWorkSchedule(orgId, start, end, comment, projectId, pauses, company).ConfigureAwait(false);
    });
}
