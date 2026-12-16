using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lupax.Core;

/// <summary>Wochenübersicht wie normalizeWeek() und weekRows() im Widget.</summary>
public static class WeekLogic
{
    static double BreakMsOf(JsonObject e, DateTimeOffset now, bool includeRunning)
    {
        var breaks = Js.Get(e, "breaks") as JsonArray ?? new JsonArray();
        var min = Js.Num(e, "break");
        if (!Js.IsFinite(min))
        {
            min = 0;
            foreach (var b in breaks)
            {
                if (b == null || !Js.Truthy(Js.Get(b, "end"))) continue;
                var en = Js.ToDate(Js.Get(b, "end")); var st = Js.ToDate(Js.Get(b, "start"));
                if (en != null && st != null) min += Math.Max(0, (en.Value - st.Value).TotalMinutes);
            }
        }
        var ms = Math.Max(0, min) * 60000;
        if (includeRunning)
        {
            var running = breaks.FirstOrDefault(b => b != null && !Js.Truthy(Js.Get(b, "end")));
            if (running != null) { var rs = Js.ToDate(Js.Get(running, "start")); if (rs != null) ms += Math.Max(0, (now - rs.Value).TotalMilliseconds); }
        }
        return ms;
    }

    /// <summary>
    /// Antwort von /v1/work-schedules in eine kompakte Wochenliste umwandeln.
    /// Die Antwort ist nach Monaten gruppiert; eine Woche über den Monatswechsel steht in zwei Monatsobjekten.
    /// </summary>
    public static WeekData NormalizeWeek(JsonNode? data, string? orgId, string from, string to, DateTimeOffset? nowArg = null)
    {
        var now = nowArg ?? Js.Now();
        if (data is JsonValue sv && sv.GetValueKind() == JsonValueKind.String)
        {
            try { data = JsonNode.Parse(sv.GetValue<string>()); } catch { data = null; }
        }
        if (data is JsonObject d0 && Js.Get(d0, "data") is JsonArray da) data = da;
        var list = data is JsonArray arr ? arr.ToList() : data is JsonObject ? new List<JsonNode?> { data } : new List<JsonNode?>();
        var orgas = new List<JsonObject>();
        foreach (var m in list)
        {
            if (Js.Get(m, "orgas") is not JsonObject os) continue;
            foreach (var kv in os) if (kv.Value is JsonObject oo) orgas.Add(oo);
        }
        var pick = orgas;
        if (!string.IsNullOrEmpty(orgId))
        {
            var hit = orgas.Where(o => Js.Str(Js.Get(o, "orga_id")) == orgId).ToList();
            if (hit.Count > 0) pick = hit;
        }
        var rows = new List<WeekEntry>();
        double weekWorkH = 0; int weekObjs = 0; bool weekHasOpen = false;
        foreach (var o in pick)
        {
            if (Js.Get(o, "weeks") is not JsonObject weeks) continue;
            foreach (var wkv in weeks)
            {
                var wobj = wkv.Value as JsonObject;
                var entries = Js.Get(wobj, "entries") as JsonArray ?? new JsonArray();
                int inRange = 0;
                foreach (var en in entries)
                {
                    if (en is not JsonObject e || !Js.Truthy(Js.Get(e, "date_in"))) continue;
                    var di = Js.ToDate(Js.Get(e, "date_in"));
                    if (di == null) continue;
                    var day = Format.Ymd(di.Value);
                    if (string.CompareOrdinal(day, from) < 0 || string.CompareOrdinal(day, to) > 0) continue;
                    inRange++;
                    var dout = Js.Truthy(Js.Get(e, "date_out")) ? Js.ToDate(Js.Get(e, "date_out")) : null;
                    if (dout == null) weekHasOpen = true;
                    double? netMs = null;
                    if (dout != null)
                    {
                        var dur = Js.Num(e, "duration");
                        netMs = Js.IsFinite(dur) && dur > 0 ? dur * 3600000 : Math.Max(0, (dout.Value - di.Value).TotalMilliseconds - BreakMsOf(e, now, false));
                    }
                    rows.Add(new WeekEntry
                    {
                        Id = e.ContainsKey("id") ? Js.Str(Js.Get(e, "id")) : "undefined",
                        OrganizationId = Js.Str(Js.Get(o, "orga_id")),
                        DateIn = di.Value,
                        DateOut = dout,
                        NetMs = netMs,
                        BreakMs = dout != null ? BreakMsOf(e, now, false) : BreakMsOf(e, now, true),
                    });
                }
                // week.work nur übernehmen, wenn alle Buchungen dieser Woche im Bereich liegen.
                var ww = Js.Num(wobj, "work");
                if (inRange > 0 && inRange == entries.Count && Js.IsFinite(ww)) { weekWorkH += ww; weekObjs++; }
                else if (inRange > 0) weekObjs = -1000;
            }
        }
        rows = rows.Select((r, i) => (r, i)).OrderBy(x => x.r.DateIn.ToUnixTimeMilliseconds()).ThenBy(x => x.i).Select(x => x.r).ToList();
        var seen = new HashSet<string>();
        var uniq = rows.Where(r => seen.Add((r.OrganizationId ?? "") + "|" + r.Id + "|" + r.DateIn.ToUnixTimeMilliseconds())).ToList();
        var weekWorkOk = weekObjs > 0 && uniq.Count == rows.Count;
        return new WeekData
        {
            Key = from, From = from, To = to, Rows = uniq,
            WeekWorkMs = weekWorkOk ? weekWorkH * 3600000 : null,
            WeekHasOpen = weekHasOpen,
            FetchedAt = now.ToUnixTimeMilliseconds(),
        };
    }

    static string Dm(DateTime d) => d.Day.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".";

    /// <summary>Kopfzeile ohne Summe, z. B. "KW 50 · 07.–13. Dez".</summary>
    public static string RangeTitle(DateTime mon)
    {
        var sun = mon.AddDays(6);
        var kw = Format.IsoWeekNumber(mon);
        string range = mon.Month == sun.Month
            ? Dm(mon) + "–" + Dm(sun) + " " + Format.MonthShort[mon.Month - 1]
            : Dm(mon) + " " + Format.MonthShort[mon.Month - 1] + " – " + Dm(sun) + " " + Format.MonthShort[sun.Month - 1];
        return "KW " + kw + " · " + range;
    }

    /// <summary>
    /// Zeilen der Woche: Mo–So immer (ohne Buchung „–“, Wochenende leer etwas gedämpft). Mehrere Buchungen eines Tages in einer Zeile.
    /// Wochensumme enthält alle Einträge Mo–So. Der API-Bereich /v1/work-schedules ist bereits Mon–Sun.
    /// </summary>
    public static WeekDisplay WeekRows(WeekData? week, StampStatus? status, DateTimeOffset now)
    {
        var (mon, sun) = Format.WeekRange(now);
        if (week != null && System.Text.RegularExpressions.Regex.IsMatch(week.Key ?? "", @"^\d{4}-\d\d-\d\d$") && week.Key != Format.Ymd(mon))
        {
            mon = Format.ParseYmd(week.Key!);
            sun = mon.AddDays(6);
        }
        var todayKey = Format.Ymd(now);
        var pastWeek = string.CompareOrdinal(Format.Ymd(sun), todayKey) < 0;
        var entries = (week?.Rows ?? new List<WeekEntry>()).Select(x => new WeekEntry { Id = x.Id, OrganizationId = x.OrganizationId, DateIn = x.DateIn, DateOut = x.DateOut, NetMs = x.NetMs, BreakMs = x.BreakMs }).ToList();
        // Laufende Buchung ergänzen, falls die Wochenliste sie (noch) nicht enthält.
        if (status != null && status.StampedIn && status.DateIn != null && !entries.Any(x => x.DateOut == null))
        {
            var dk = Format.Ymd(status.DateIn.Value);
            if (string.CompareOrdinal(dk, Format.Ymd(mon)) >= 0 && string.CompareOrdinal(dk, Format.Ymd(sun)) <= 0)
                entries.Add(new WeekEntry { Id = status.Id, OrganizationId = status.Organization, DateIn = status.DateIn.Value, DateOut = null, NetMs = null, BreakMs = null });
        }
        var byDay = entries.GroupBy(e => Format.Ymd(e.DateIn)).ToDictionary(g => g.Key, g => g.ToList());
        var outRows = new List<DayRow>();
        double sumClosed = 0, openNet = 0;
        for (int i = 0; i < 7; i++)
        {
            var d = mon.AddDays(i);
            var key = Format.Ymd(d);
            var lst = (byDay.TryGetValue(key, out var l) ? l : new List<WeekEntry>()).OrderBy(e => e.DateIn).ToList();
            var label = Format.Weekdays[(int)d.DayOfWeek] + " " + d.Day.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + "." + d.Month.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".";
            var row = new DayRow
            {
                Label = label, DayKey = key,
                Today = key == todayKey, Future = !pastWeek && string.CompareOrdinal(key, todayKey) > 0, Empty = lst.Count == 0,
                EntryIds = lst.Select(e => e.Id ?? "").Where(id => id.Length > 0).ToList(),
            };
            if (lst.Count > 0)
            {
                double net = 0, brk = 0;
                foreach (var e in lst)
                {
                    if (e.DateOut == null)
                    {
                        row.Open = true;
                        double n;
                        if (status != null && status.StampedIn && (string.IsNullOrEmpty(status.Id) || string.IsNullOrEmpty(e.Id) || status.Id == e.Id)) n = status.LiveNetMs(now);
                        else if (e.BreakMs != null) n = Math.Max(0, (now - e.DateIn).TotalMilliseconds - e.BreakMs.Value);
                        else n = Math.Max(0, (now - e.DateIn).TotalMilliseconds);
                        net += n; openNet += n;
                        brk += e.BreakMs ?? 0;
                    }
                    else
                    {
                        net += e.NetMs ?? 0; sumClosed += e.NetMs ?? 0;
                        brk += e.BreakMs ?? 0;
                    }
                }
                row.NetMs = net;
                row.Times = FormatDayTimes(lst);
                row.Dur = Format.HmShort(net);
                row.Brk = "Pause " + Format.HmShort(brk);
            }
            outRows.Add(row);
        }
        // week.work enthält die offene Buchung nicht (duration 0).
        double sum = week?.WeekWorkMs != null ? week.WeekWorkMs.Value + openNet : sumClosed + openNet;
        return new WeekDisplay { Rows = outRows, SumMs = sum, Title = RangeTitle(mon) + " · " + Format.HmShort(sum) + " h" };
    }

    /// <summary>
    /// Zeitspalte eines Tages: laufend „seit HH:mm“, abgeschlossen „HH:mm–HH:mm“.
    /// Mehrere abgeschlossene Einträge: von erstem Start bis letztem Ende (wie bisher).
    /// Gemischt/mehrere mit Offen: pro Eintrag, mit Komma getrennt.
    /// </summary>
    public static string FormatDayTimes(IReadOnlyList<WeekEntry> lst)
    {
        if (lst == null || lst.Count == 0) return "–";
        bool anyOpen = false;
        for (int i = 0; i < lst.Count; i++) if (lst[i].DateOut == null) { anyOpen = true; break; }
        if (!anyOpen)
            return Format.Hm(lst[0].DateIn) + "–" + Format.Hm(lst.Max(e => e.DateOut!.Value));
        if (lst.Count == 1)
            return "seit " + Format.Hm(lst[0].DateIn);
        var parts = new List<string>(lst.Count);
        foreach (var e in lst)
        {
            if (e.DateOut == null) parts.Add("seit " + Format.Hm(e.DateIn));
            else parts.Add(Format.Hm(e.DateIn) + "–" + Format.Hm(e.DateOut.Value));
        }
        return string.Join(", ", parts);
    }

    /// <summary>
    /// Offene Buchungen in der Wochenliste schließen (nach Gehen), damit die Anzeige sofort „HH:mm–HH:mm“ zeigt.
    /// </summary>
    public static void CloseOpenEntries(WeekData week, DateTimeOffset end, string? entryId = null)
    {
        if (week?.Rows == null) return;
        foreach (var e in week.Rows)
        {
            if (e.DateOut != null) continue;
            if (!string.IsNullOrEmpty(entryId) && !string.IsNullOrEmpty(e.Id) && e.Id != entryId) continue;
            e.DateOut = end;
            var brk = e.BreakMs ?? 0;
            e.NetMs = Math.Max(0, (end - e.DateIn).TotalMilliseconds - brk);
        }
        week.WeekHasOpen = week.Rows.Any(x => x.DateOut == null);
        week.WeekWorkMs = null; // Summe aus Einträgen neu berechnen
        week.FetchedAt = end.ToUnixTimeMilliseconds();
    }

    /// <summary>Offene Buchung in die aktuelle Woche eintragen (nach Kommen), falls noch nicht vorhanden.</summary>
    public static void EnsureOpenEntry(WeekData week, StampStatus status)
    {
        if (week?.Rows == null || status?.DateIn == null || !status.StampedIn) return;
        if (week.Rows.Any(e => e.DateOut == null && (string.IsNullOrEmpty(status.Id) || string.IsNullOrEmpty(e.Id) || e.Id == status.Id)))
            return;
        var dk = Format.Ymd(status.DateIn.Value);
        if (string.CompareOrdinal(dk, week.From) < 0 || string.CompareOrdinal(dk, week.To) > 0) return;
        week.Rows.Add(new WeekEntry { Id = status.Id, DateIn = status.DateIn.Value, DateOut = null, NetMs = null, BreakMs = 0 });
        week.WeekHasOpen = true;
        week.WeekWorkMs = null;
        week.FetchedAt = Js.NowMs;
    }
}
