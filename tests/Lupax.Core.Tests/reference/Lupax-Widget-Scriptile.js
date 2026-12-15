const T0 = Date.now(); // Startzeit für die Zeitmessung (erste Zeile)
// Lupax-Widget für Scriptile (iOS)
// Zeigt, ob du bei Lupax eingestempelt bist („Gekommen“), die laufend mitzählende Arbeitszeit (abzüglich Pausen)
// und einen großen Button „Kommen“/„Gehen“.
// Der Button ist ein echter Scriptile-Widget-Button (addButton + runScript(null, { action: "toggle" })):
// Ein Tipp stempelt im Hintergrund um und aktualisiert das Widget, OHNE die App zu öffnen.
// WICHTIG: Scriptile erlaubt Netzwerk pro Webseite. Das Skript einmal in der App starten und api.lupax.org erlauben.
// Einrichtung: siehe README.md im Ordner lupax-widget.
//
// Lupax-API (aus dem Web-App-Bundle app.lupax.org abgelesen):
//   POST /v1/auth/login {email, password}                       -> JWT als Antworttext
//   GET  /v1/organizations                                      -> Liste der Organisationen
//   GET  /v1/account                                            -> summary.overtime (Arbeitszeitkonto)
//   GET  /v1/work-schedule/current                              -> laufende Buchung (date_out null) oder leer
//   POST /v1/organizations/{org}/work-schedule                  -> Kommen
//   POST /v1/organizations/{org}/work-schedule/{id}/end         -> Gehen
//   PATCH /v1/organizations/{org}/work-schedule-break/{id}      -> laufende Pause beenden (vor „Gehen“)
//   POST /v1/organizations/{org}/work-schedule-break            -> Pausen-Vorschlag übernehmen (vor „Gehen“)
//   GET  /v1/work-schedules?date_from=YYYY-MM-DD&date_to=YYYY-MM-DD -> Wochenübersicht Mo–So (nur für das große Widget)

// Zeitmessung im großen Widget (kleine Zeile unten rechts, z. B. „⏱ 85 ms · Cache“):
// Zeit vom Skriptstart bis kurz vor dem Anzeigen, dazu „Cache“ (ohne Netz) oder „Netz“.
// Zum Abschalten false eintragen.
const SHOW_TIMING = false;
let NET_USED = false;

// API-Basis. Nur für Tests ändern.
const API_BASE = "https://api.lupax.org/api";

const KC_EMAIL = "lupax.widget.email";
const KC_PASSWORD = "lupax.widget.password";
const KC_TOKEN = "lupax.widget.token";
const KC_ORG = "lupax.widget.orgId";
const CACHE_FILE = "lupax-widget-cache.json";

// Stil des Widget-Buttons. "plain" entfernt die helle Kapsel, die iOS sonst um den Button zeichnet.
// Falls die Kapsel bleibt, hier "borderless" eintragen.
const BUTTON_STYLES = ["plain", "borderless"];

// Offene Buchung älter als 20 Stunden: Die Lupax-Web-App leitet dann auf die Bearbeitungsseite um.
// Das Widget beendet so eine Buchung nicht automatisch, sondern bittet um Prüfung in Lupax.
const MAX_OPEN_HOURS = 20;

// ---------------------------------------------------------------- Zugangsdaten

// Zugangsdaten: Keychain, falls vorhanden, sonst Datei im Dokumente-Ordner.
const CRED_FILE = "lupax-widget-credentials.json";
function credFile() { const fm = FileManager.local(); return fm.joinPath(fm.documentsDirectory(), CRED_FILE); }
function hasKeychain() { try { return typeof Keychain !== "undefined" && Keychain && typeof Keychain.get === "function"; } catch (e) { return false; } }
function readCredFile() { try { const fm = FileManager.local(); return fm.fileExists(credFile()) ? JSON.parse(fm.readString(credFile())) : {}; } catch (e) { return {}; } }
function credGet(k) {
  if (hasKeychain()) { try { if (Keychain.contains(k)) return Keychain.get(k); } catch (e) {} }
  return readCredFile()[k] || "";
}
function credSet(k, v) {
  let ok = false;
  if (hasKeychain()) { try { Keychain.set(k, v); ok = true; } catch (e) {} }
  if (!ok) { try { const d = readCredFile(); d[k] = v; FileManager.local().writeString(credFile(), JSON.stringify(d)); } catch (e) {} }
}

function loadCreds() {
  const email = credGet(KC_EMAIL);
  const password = credGet(KC_PASSWORD);
  if (!email || !password) return null;
  return { email, password, token: credGet(KC_TOKEN) || "", orgId: credGet(KC_ORG) || "" };
}

async function askCredentials(current) {
  const a = new Alert();
  a.title = "Lupax-Widget einrichten";
  a.message = "E-Mail-Adresse und Passwort deines Lupax-Kontos eintragen.\nDie Daten werden im Schlüsselbund (Keychain) des iPhones gespeichert.";
  a.addTextField("E-Mail-Adresse", (current && current.email) || "");
  a.addSecureTextField ? a.addSecureTextField("Passwort", "") : a.addTextField("Passwort", "");
  a.addAction("Speichern");
  a.addCancelAction("Abbrechen");
  const idx = await a.presentAlert();
  if (idx === -1) return null;
  const email = String(a.textFieldValue(0) || "").trim();
  const password = String(a.textFieldValue(1) || "");
  if (!email || !password) {
    const e = new Alert();
    e.title = "Unvollständig";
    e.message = "Bitte E-Mail-Adresse und Passwort eintragen.";
    e.addAction("OK");
    await e.presentAlert();
    return askCredentials({ email });
  }
  credSet(KC_EMAIL, email);
  credSet(KC_PASSWORD, password);
  credSet(KC_TOKEN, "");
  credSet(KC_ORG, "");
  return { email, password, token: "", orgId: "" };
}

async function getCredentials(interactive) {
  const c = loadCreds();
  if (c) return c;
  if (!interactive) return null;
  return askCredentials(null);
}

// ---------------------------------------------------------------- Server

function parseBody(text) {
  if (text == null) return null;
  const t = String(text).trim();
  if (!t) return null;
  try { return JSON.parse(t); } catch (e) { return t; }
}

async function rawRequest(method, path, body, token) {
  const req = new Request(API_BASE + path);
  req.method = method;
  req.headers = { "Accept": "application/json, text/plain, */*" };
  if (token) req.headers["Authorization"] = "Bearer " + token;
  req.timeoutInterval = 15;
  if (body !== undefined) { req.headers["Content-Type"] = "application/json"; req.body = JSON.stringify(body); }
  NET_USED = true;
  let text;
  if (typeof req.loadString === "function") text = await req.loadString();
  else { const j = await req.loadJSON(); text = typeof j === "string" ? j : JSON.stringify(j); }
  const status = req.response ? req.response.statusCode : 0;
  return { status, data: parseBody(text) };
}

function errText(data, status) {
  if (data && typeof data === "object") {
    if (data.text) return String(data.text);
    if (data.message) return String(data.message);
    if (data.slug) return String(data.slug);
  }
  if (typeof data === "string" && data.length < 120 && !/^</.test(data)) return data;
  return "HTTP " + status;
}

function mkErr(msg, status, slug) { const e = new Error(msg); e.status = status; e.slug = slug || null; return e; }

async function login(creds) {
  const r = await rawRequest("POST", "/v1/auth/login", { email: creds.email, password: creds.password }, null);
  let tok = r.data;
  if (tok && typeof tok === "object") tok = tok.token || tok.accessToken || tok.access_token || "";
  tok = typeof tok === "string" ? tok.trim().replace(/^"|"$/g, "") : "";
  if (r.status < 200 || r.status >= 300 || tok.split(".").length !== 3) {
    if (r.status === 0) throw mkErr("keine Verbindung", 0);
    throw mkErr("Anmeldung fehlgeschlagen", r.status === 401 || r.status === 403 || r.status === 422 ? 401 : r.status, r.data && r.data.slug);
  }
  creds.token = tok;
  credSet(KC_TOKEN, tok);
  return tok;
}

/**
 * Aufruf mit Token. Bei 401 einmal neu anmelden (gespeichertes Passwort) und wiederholen.
 */
async function api(creds, method, path, body) {
  if (!creds.token) await login(creds);
  let r = await rawRequest(method, path, body, creds.token);
  if (r.status === 401) {
    await login(creds);
    r = await rawRequest(method, path, body, creds.token);
  }
  if (r.status === 404 && /work-schedule\/current$/.test(path)) return null;
  if (r.status < 200 || r.status >= 300) throw mkErr(errText(r.data, r.status), r.status, r.data && typeof r.data === "object" ? r.data.slug : null);
  return r.data;
}

async function getOrganizations(creds) {
  const d = await api(creds, "GET", "/v1/organizations");
  return Array.isArray(d) ? d : (d && Array.isArray(d.data) ? d.data : []);
}

// Organisation bestimmen: gespeicherte, sonst Organisationen mit Zeiterfassung aus /v1/account, sonst die erste.
async function resolveOrg(creds, account) {
  const orgs = await getOrganizations(creds);
  if (!orgs.length) throw mkErr("Keine Organisation gefunden", 0);
  if (creds.orgId) {
    const hit = orgs.find(o => String(o.id) === String(creds.orgId));
    if (hit) return hit;
  }
  let pick = null;
  const log = account && Array.isArray(account.work_schedule_logging_orgas) ? account.work_schedule_logging_orgas : [];
  if (log.length) pick = orgs.find(o => String(o.id) === String(log[0].id)) || null;
  if (!pick) pick = orgs[0];
  creds.orgId = String(pick.id);
  credSet(KC_ORG, creds.orgId);
  return pick;
}

async function getAccount(creds) {
  try { return await api(creds, "GET", "/v1/account"); } catch (e) { if (e.status === 401) throw e; return null; }
}

function overtimeText(account, org) {
  try {
    const list = account && account.summary && Array.isArray(account.summary.overtime) ? account.summary.overtime : [];
    if (!list.length) return null;
    let hit = org ? list.find(x => String(x.organization_id) === String(org.id) && (!x.company || org.company == null || String(x.company.id) === String(org.company))) : null;
    if (!hit) hit = list[0];
    const v = Number(hit && hit.value);
    if (!isFinite(v)) return null;
    const sign = v < 0 ? "−" : "+";
    const m = Math.round(Math.abs(v) * 60);
    return "Konto " + sign + Math.floor(m / 60) + ":" + String(m % 60).padStart(2, "0") + " h";
  } catch (e) { return null; }
}

function toDate(v) {
  if (!v) return null;
  if (v instanceof Date) return v;
  const d = new Date(String(v).replace(" ", "T"));
  return isNaN(d.getTime()) ? null : d;
}

/**
 * Antwort von /v1/work-schedule/current in einen Widget-Status umwandeln.
 */
function normalizeCurrent(ws) {
  if (typeof ws === "string") { try { ws = JSON.parse(ws); } catch (e) { ws = null; } }
  if (ws && typeof ws === "object" && ws.data && typeof ws.data === "object" && ws.id === undefined) ws = ws.data;
  const open = !!(ws && typeof ws === "object" && ws.id && ws.date_in && !ws.date_out);
  if (!open) return { stampedIn: false, serverTime: new Date().toISOString() };
  const now = Date.now();
  const dateIn = toDate(ws.date_in);
  const breaks = Array.isArray(ws.breaks) ? ws.breaks : [];
  const running = breaks.find(b => b && !b.end) || null;
  // Abgeschlossene Pausen in Minuten: Feld "break", sonst Summe der beendeten Pausen.
  let finishedBreakMin = Number(ws.break);
  if (!isFinite(finishedBreakMin)) {
    finishedBreakMin = breaks.filter(b => b && b.end).reduce((s, b) => s + Math.max(0, (toDate(b.end) - toDate(b.start)) / 60000), 0);
  }
  let breakMs = Math.max(0, finishedBreakMin) * 60000;
  if (running) { const rs = toDate(running.start); if (rs) breakMs += Math.max(0, now - rs.getTime()); }
  // Timer-Start so verschieben, dass der Timer die Netto-Zeit (ohne Pausen) anzeigt.
  const timerStart = dateIn ? new Date(dateIn.getTime() + breakMs) : null;
  const netNow = dateIn ? Math.max(0, now - dateIn.getTime() - breakMs) : 0;
  return {
    stampedIn: true,
    id: ws.id,
    organization: ws.organization,
    dateIn: dateIn ? dateIn.toISOString() : null,
    since: timerStart ? timerStart.toISOString() : null,
    onBreak: !!running,
    netMs: netNow,
    old: dateIn ? now - dateIn.getTime() > MAX_OPEN_HOURS * 3600000 : false,
    serverTime: new Date().toISOString(),
  };
}

async function fetchStatus(creds) {
  const ws = await api(creds, "GET", "/v1/work-schedule/current");
  const st = normalizeCurrent(ws);
  st._raw = ws && typeof ws === "object" ? ws : null;
  return st;
}

// Datum im Format der Lupax-Web-App: YYYY-MM-DDTHH:mm:ss±HH:MM (lokale Zeit mit Offset)
function lupaxDate(d) {
  d = d || new Date();
  const p = (n) => String(n).padStart(2, "0");
  const off = -d.getTimezoneOffset();
  const sign = off >= 0 ? "+" : "-";
  const a = Math.abs(off);
  return d.getFullYear() + "-" + p(d.getMonth() + 1) + "-" + p(d.getDate()) + "T" + p(d.getHours()) + ":" + p(d.getMinutes()) + ":" + p(d.getSeconds()) +
    sign + p(Math.floor(a / 60)) + ":" + p(a % 60);
}

function cacheFile() {
  const fm = FileManager.local();
  return fm.joinPath(fm.cacheDirectory(), CACHE_FILE);
}
function saveCache(status) {
  try {
    const s = Object.assign({}, status); delete s._raw;
    const prev = loadCache() || {};
    // Wochendaten des großen Widgets behalten, wenn ein kleines/mittleres Widget den Cache aktualisiert.
    const out = { status: s, savedAt: Date.now() };
    if (prev.week) { out.week = prev.week; out.weekSavedAt = prev.weekSavedAt; }
    if (prev.weeks) out.weeks = prev.weeks;
    if (prev.view) out.view = prev.view;
    if (prev.overtime !== undefined) out.overtime = prev.overtime;
    writeCache(out);
  } catch (e) {}
}
function saveWeekCache(week) {
  try {
    const prev = loadCache() || { status: null, savedAt: null };
    prev.week = week; prev.weekSavedAt = Date.now();
    prev.weeks = pruneWeeks(prev.weeks);
    prev.weeks[week.key] = week;
    delete prev.month; delete prev.monthSavedAt; // alter Monats-Cache
    writeCache(prev);
  } catch (e) {}
}
// Cache-Datei pro Skriptlauf nur einmal von der Platte lesen und einmal parsen.
let CACHE_MEM = { valid: false, data: null };
function loadCache() {
  if (!CACHE_MEM.valid) {
    let data = null;
    try {
      const fm = FileManager.local();
      if (fm.fileExists(cacheFile())) data = JSON.parse(fm.readString(cacheFile()));
    } catch (e) { data = null; }
    CACHE_MEM = { valid: true, data };
  }
  // Kopie, damit Aufrufer den gemerkten Inhalt nicht verändern.
  try { return CACHE_MEM.data ? JSON.parse(JSON.stringify(CACHE_MEM.data)) : null; } catch (e) { return CACHE_MEM.data; }
}
function writeCache(obj) {
  FileManager.local().writeString(cacheFile(), JSON.stringify(obj));
  CACHE_MEM = { valid: false, data: null };
}

// ---------------------------------------------------------------- Woche (großes Widget)

const MONTH_SHORT = ["Jan", "Feb", "Mär", "Apr", "Mai", "Jun", "Jul", "Aug", "Sep", "Okt", "Nov", "Dez"];
const WEEKDAYS = ["So", "Mo", "Di", "Mi", "Do", "Fr", "Sa"];

function ymd(d) {
  const p = (n) => String(n).padStart(2, "0");
  return d.getFullYear() + "-" + p(d.getMonth() + 1) + "-" + p(d.getDate());
}

function isLargeFamily(family) { return family === "large" || family === "extraLarge"; }

// Montag und Sonntag der Woche, in der "now" liegt (lokale Zeit).
function weekRange(now) {
  const d = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const back = (d.getDay() + 6) % 7;
  const mon = new Date(d.getFullYear(), d.getMonth(), d.getDate() - back);
  const sun = new Date(mon.getFullYear(), mon.getMonth(), mon.getDate() + 6);
  return { mon, sun };
}

function isoWeekNumber(d) {
  const t = new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()));
  const day = t.getUTCDay() || 7;
  t.setUTCDate(t.getUTCDate() + 4 - day);
  const y0 = new Date(Date.UTC(t.getUTCFullYear(), 0, 1));
  return Math.ceil(((t - y0) / 86400000 + 1) / 7);
}

function breakMsOf(e, now, includeRunning) {
  const breaks = Array.isArray(e.breaks) ? e.breaks : [];
  let min = Number(e.break);
  if (!isFinite(min)) min = breaks.filter(b => b && b.end).reduce((s, b) => s + Math.max(0, (toDate(b.end) - toDate(b.start)) / 60000), 0);
  let ms = Math.max(0, min) * 60000;
  if (includeRunning) {
    const running = breaks.find(b => b && !b.end);
    if (running) { const rs = toDate(running.start); if (rs) ms += Math.max(0, now - rs.getTime()); }
  }
  return ms;
}

/**
 * Antwort von /v1/work-schedules in eine kompakte Wochenliste umwandeln.
 * Die Antwort ist nach Monaten gruppiert; eine Woche über den Monatswechsel steht in zwei Monatsobjekten.
 * Liefert { key: Montag "YYYY-MM-DD", from, to, rows: [{id, dateIn, dateOut, netMs|null, breakMs}], weekWorkMs|null }.
 */
function normalizeWeek(data, orgId, from, to, now) {
  now = now || Date.now();
  if (typeof data === "string") { try { data = JSON.parse(data); } catch (e) { data = null; } }
  if (data && typeof data === "object" && !Array.isArray(data) && Array.isArray(data.data)) data = data.data;
  const list = Array.isArray(data) ? data : (data && typeof data === "object" ? [data] : []);
  const orgas = [];
  for (const m of list) {
    if (!m || typeof m !== "object" || !m.orgas || typeof m.orgas !== "object") continue;
    for (const k of Object.keys(m.orgas)) if (m.orgas[k]) orgas.push(m.orgas[k]);
  }
  let pick = orgas;
  if (orgId) {
    const hit = orgas.filter(o => String(o.orga_id) === String(orgId));
    if (hit.length) pick = hit;
  }
  const rows = [];
  let weekWorkH = 0, weekObjs = 0, weekHasOpen = false;
  for (const o of pick) {
    const weeks = o.weeks && typeof o.weeks === "object" ? o.weeks : {};
    for (const wk of Object.keys(weeks)) {
      const wobj = weeks[wk];
      const entries = wobj && Array.isArray(wobj.entries) ? wobj.entries : [];
      let inRange = 0;
      for (const e of entries) {
        if (!e || !e.date_in) continue;
        const di = toDate(e.date_in);
        if (!di) continue;
        const day = ymd(di);
        if (day < from || day > to) continue;
        inRange++;
        const dout = e.date_out ? toDate(e.date_out) : null;
        if (!dout) weekHasOpen = true;
        let netMs = null;
        if (dout) {
          const d = Number(e.duration);
          netMs = isFinite(d) && d > 0 ? d * 3600000 : Math.max(0, dout - di - breakMsOf(e, now, false));
        }
        rows.push({
          id: e.id, dateIn: di.toISOString(), dateOut: dout ? dout.toISOString() : null, netMs,
          breakMs: dout ? breakMsOf(e, now, false) : breakMsOf(e, now, true),
        });
      }
      // week.work nur übernehmen, wenn alle Buchungen dieser Woche im Bereich liegen.
      const ww = Number(wobj && wobj.work);
      if (inRange && inRange === entries.length && isFinite(ww)) { weekWorkH += ww; weekObjs++; }
      else if (inRange) weekObjs = -1000;
    }
  }
  rows.sort((a, b) => new Date(a.dateIn) - new Date(b.dateIn));
  const seen = new Set();
  const uniq = rows.filter(r => { const k = String(r.id) + "|" + r.dateIn; if (seen.has(k)) return false; seen.add(k); return true; });
  const weekWorkOk = weekObjs > 0 && uniq.length === rows.length;
  return { key: from, from, to, rows: uniq, weekWorkMs: weekWorkOk ? weekWorkH * 3600000 : null, weekHasOpen, fetchedAt: now };
}

async function fetchWeek(creds, orgId, offset) {
  const now = new Date();
  const mon = weekMondayFor(offset || 0, now);
  const r = { mon, sun: new Date(mon.getFullYear(), mon.getMonth(), mon.getDate() + 6) };
  const from = ymd(r.mon), to = ymd(r.sun);
  const data = await api(creds, "GET", "/v1/work-schedules?date_from=" + from + "&date_to=" + to);
  return normalizeWeek(data, orgId, from, to, now.getTime());
}

// Mehrere Wochen (Abstände "offsets") in EINER Anfrage laden. Liefert { offset: Woche }.
async function fetchWeeks(creds, orgId, offsets) {
  const now = new Date();
  const offs = offsets.slice().sort((a, b) => a - b);
  const first = weekMondayFor(offs[0], now);
  const lastMon = weekMondayFor(offs[offs.length - 1], now);
  const from = ymd(first), to = ymd(new Date(lastMon.getFullYear(), lastMon.getMonth(), lastMon.getDate() + 6));
  const data = await api(creds, "GET", "/v1/work-schedules?date_from=" + from + "&date_to=" + to);
  const out = {};
  for (const o of offs) {
    const mon = weekMondayFor(o, now);
    const f = ymd(mon), t = ymd(new Date(mon.getFullYear(), mon.getMonth(), mon.getDate() + 6));
    out[o] = normalizeWeek(data, orgId, f, t, now.getTime());
  }
  return out;
}

// Nachbarwochen zum Vorabladen: die Woche davor (bis -52) und, falls nicht aktuell, die Woche danach.
function neighborOffsets(offset) {
  const out = [];
  if (offset - 1 >= -MAX_BACK_WEEKS) out.push(offset - 1);
  if (offset < 0) out.push(offset + 1);
  return out;
}

// Gespeicherte Woche zum Abstand "offset" (oder null).
function cachedWeekFor(offset, c) {
  const key = ymd(weekMondayFor(clampOffset(offset || 0)));
  if (c === undefined) c = loadCache();
  if (!c) return null;
  if (c.weeks && c.weeks[key] && c.weeks[key].key === key) return c.weeks[key];
  if (c.week && c.week.key === key) return c.week;
  return null;
}

// Mehrere Wochen speichern; die aktuelle Woche zusätzlich als "week".
function saveWeeksCache(weeksByOffset) {
  try {
    const prev = loadCache() || { status: null, savedAt: null };
    prev.weeks = pruneWeeks(prev.weeks);
    const curKey = ymd(weekMondayFor(0));
    for (const k of Object.keys(weeksByOffset)) {
      const wk = weeksByOffset[k];
      if (!wk) continue;
      prev.weeks[wk.key] = wk;
      if (wk.key === curKey) { prev.week = wk; prev.weekSavedAt = Date.now(); delete prev.month; delete prev.monthSavedAt; }
    }
    writeCache(prev);
  } catch (e) {}
}

// Konto-Text für Blätter-Tipps ohne Netz merken.
function saveOvertimeCache(overtime) {
  try {
    const prev = loadCache();
    if (!prev) return;
    prev.overtime = overtime || null;
    writeCache(prev);
  } catch (e) {}
}

function pruneWeeks(weeks) {
  const out = {};
  if (weeks && typeof weeks === "object") {
    const cutoff = ymd(new Date(Date.now() - 400 * 86400000));
    for (const k of Object.keys(weeks)) if (k >= cutoff && weeks[k]) out[k] = weeks[k];
  }
  return out;
}

// ---------------------------------------------------------------- Blättern im großen Widget (◀ ▶ Heute)

// Gewählte Woche als Abstand zur aktuellen Woche (0 = aktuell, -1 = Vorwoche, …), nur großes Widget.
const MAX_BACK_WEEKS = 52;
const VIEW_MAX_AGE_MS = 2 * 3600000;

function clampOffset(n) {
  n = Math.trunc(Number(n));
  if (!isFinite(n) || n > 0) return 0;
  return Math.max(-MAX_BACK_WEEKS, n);
}

// Gespeicherter Abstand; 0, wenn älter als 2 Stunden oder an einem anderen Tag gespeichert.
function readViewOffset(c) {
  if (c === undefined) c = loadCache();
  const v = c && c.view;
  if (!v || typeof v !== "object") return 0;
  const off = clampOffset(v.offset);
  if (!off) return 0;
  const at = Number(v.at);
  if (!isFinite(at) || Date.now() - at > VIEW_MAX_AGE_MS || at > Date.now() + 60000) return 0;
  if (v.day !== ymd(new Date())) return 0;
  return off;
}

function saveViewOffset(off, prev) {
  try {
    if (prev === undefined) prev = loadCache();
    prev = prev || { status: null, savedAt: null };
    prev.view = { offset: clampOffset(off), at: Date.now(), day: ymd(new Date()) };
    writeCache(prev);
  } catch (e) {}
}

// Montag der Woche mit Abstand "offset" (lokale Zeit).
function weekMondayFor(offset, now) {
  const r = weekRange(now || new Date());
  return new Date(r.mon.getFullYear(), r.mon.getMonth(), r.mon.getDate() + 7 * offset);
}

// Wochendaten laden (nur großes Widget). offset: 0 = aktuelle Woche, negativ = frühere Woche.
// Bei Fehler: gespeicherte Wochenliste, falls sie zu dieser Woche gehört.
async function loadWeek(creds, state, offset) {
  offset = clampOffset(offset || 0);
  const mon = weekMondayFor(offset);
  const key = ymd(mon);
  state.weekOffset = offset;
  if (creds && !state.needsSetup && !state.error) {
    try {
      let orgId = creds.orgId;
      if (!orgId) { try { orgId = String((await resolveOrg(creds, null)).id); } catch (e) {} }
      let week;
      try {
        // Angezeigte Woche und Nachbarwochen in einer Anfrage, damit Blättern später aus dem Speicher zeichnet.
        const got = await fetchWeeks(creds, orgId, [offset].concat(neighborOffsets(offset)));
        saveWeeksCache(got);
        week = got[offset];
      } catch (e) {
        week = await fetchWeek(creds, orgId, offset);
        if (offset === 0) saveWeekCache(week);
        else saveOtherWeekCache(week);
      }
      state.week = week;
      return state;
    } catch (e) {}
  }
  const c = loadCache();
  let hit = null;
  if (c && c.week && c.week.key === key) hit = c.week;
  else if (c && c.weeks && c.weeks[key] && c.weeks[key].key === key) hit = c.weeks[key];
  if (hit) { state.week = hit; state.weekCached = true; }
  else state.week = null;
  return state;
}

// Frühere Woche speichern, ohne den Cache der aktuellen Woche zu überschreiben.
function saveOtherWeekCache(week) {
  try {
    const prev = loadCache() || { status: null, savedAt: null };
    prev.weeks = pruneWeeks(prev.weeks);
    prev.weeks[week.key] = week;
    writeCache(prev);
  } catch (e) {}
}

// ---------------------------------------------------------------- Scriptile-Buttons

let BUTTON_MODE = "kein Button";
let BUTTON_STYLE_USED = "Standard";

function buttonsSupported(container) {
  try { return !!container && typeof container.addButton === "function"; } catch (e) { return false; }
}

function bindRunScript(btn, act) {
  if (typeof btn.runScript !== "function") { BUTTON_MODE = "runScript fehlt"; return false; }
  try {
    btn.runScript(null, { action: act });
    BUTTON_MODE = "addButton + runScript(null, {action})";
    return true;
  } catch (e) {}
  try {
    let name = null;
    try { name = Script.name(); } catch (e2) {}
    if (name) { btn.runScript(name, { action: act }); BUTTON_MODE = "addButton + runScript(name, {action})"; return true; }
  } catch (e) {}
  BUTTON_MODE = "Bindung fehlgeschlagen";
  return false;
}

// Echter Scriptile-Button in der farbigen Kachel. Liefert true, wenn er angelegt wurde.
function addActionButton(tile, label, symbol, size) {
  if (!buttonsSupported(tile)) return false;
  let btn = null;
  try { btn = tile.addButton(String(label)); } catch (e) { btn = null; }
  if (!btn) return false;
  try { btn.font = Font.boldSystemFont(size); } catch (e) {}
  try { btn.textColor = COL_BTN_LABEL; } catch (e) {}
  if (symbol) { try { btn.symbolName = symbol; } catch (e) {} }
  for (const st of BUTTON_STYLES) {
    try {
      btn.style = st;
      let back;
      try { back = btn.style; } catch (e2) { back = undefined; }
      if (back === st || back === undefined || back === null) { BUTTON_STYLE_USED = st; break; }
    } catch (e) {}
  }
  try { btn.accessibilityLabel = String(label); } catch (e) {}
  // Niemals btn.url setzen – sonst würde die App geöffnet.
  return bindRunScript(btn, "toggle");
}

// Aktion, mit der das Skript durch einen Widget-Button gestartet wurde.
function actionFromValue(v, depth) {
  depth = depth || 0;
  if (v == null || depth > 3) return null;
  if (typeof v === "string") {
    const s = v.trim().toLowerCase();
    if (s === "toggle") return "toggle";
    if (s === "weekprev" || s === "weeknext" || s === "weektoday") return s;
    if (/^\s*\{/.test(v)) { try { return actionFromValue(JSON.parse(v), depth + 1); } catch (e) {} }
    return null;
  }
  if (typeof v === "object") {
    for (const k of ["action", "id", "identifier", "name", "value", "argument"]) {
      try { const f = actionFromValue(v[k], depth + 1); if (f) return f; } catch (e) {}
    }
  }
  return null;
}

function readIncomingAction() {
  if (typeof args === "undefined" || !args) return null;
  try { const a = actionFromValue(args.action); if (a) return a; } catch (e) {}
  try { const q = args.queryParameters || {}; const a = actionFromValue(q.action); if (a) return a; } catch (e) {}
  return null;
}

// ---------------------------------------------------------------- Darstellung

const COL_IN = Color.dynamic(new Color("#0f766e"), new Color("#2dd4bf"));
const COL_OUT = Color.dynamic(new Color("#64748b"), new Color("#94a3b8"));
const COL_TEXT = Color.dynamic(new Color("#0f172a"), new Color("#f1f5f9"));
const COL_MUTED = Color.dynamic(new Color("#64748b"), new Color("#94a3b8"));
const COL_BG = Color.dynamic(new Color("#ffffff"), new Color("#0f172a"));
// Großer Stempel-Button: grün = Kommen, rot = Gehen, Schrift immer weiß.
const COL_GO_BG = Color.dynamic(new Color("#16a34a"), new Color("#16a34a"));
const COL_STOP_BG = Color.dynamic(new Color("#dc2626"), new Color("#ef4444"));
const COL_BTN_LABEL = new Color("#ffffff");
const COL_WARN = Color.dynamic(new Color("#b45309"), new Color("#fbbf24"));
const COL_BREAK = Color.dynamic(new Color("#a16207"), new Color("#facc15"));
const COL_LINE = Color.dynamic(new Color("#e2e8f0"), new Color("#334155"));
const COL_TODAY_BG = Color.dynamic(new Color("#ccfbf1", 0.9), new Color("#134e4a", 0.9));
const COL_FAINT = Color.dynamic(new Color("#94a3b8"), new Color("#64748b"));

function hm(date) {
  const d = new Date(date);
  return String(d.getHours()).padStart(2, "0") + ":" + String(d.getMinutes()).padStart(2, "0");
}
function durText(ms) {
  const m = Math.max(0, Math.round(ms / 60000));
  return Math.floor(m / 60) + ":" + String(m % 60).padStart(2, "0") + " h";
}

// Geschätzte Breite der Timer-Anzeige (m:ss bzw. h:mm:ss), ausgelegt auf die längste Form bis zum nächsten Widget-Refresh.
function timerWidth(sinceIso, size) {
  const sec = Math.max(0, (Date.now() + 15 * 60 * 1000 - new Date(sinceIso).getTime()) / 1000);
  const h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60);
  const digits = h > 0 ? String(h).length + 4 : String(m).length + 2;
  const colons = h > 0 ? 2 : 1;
  return Math.ceil(digits * size * 0.62 + colons * size * 0.3 + 4);
}

function addTimer(stack, sinceIso, size, color) {
  const t = stack.addDate(new Date(sinceIso));
  t.applyTimerStyle();
  t.font = Font.boldSystemFont(size);
  t.textColor = color;
  t.minimumScaleFactor = 0.5;
  t.lineLimit = 1;
  return t;
}

function symbolImage(name) {
  try {
    if (typeof SFSymbol === "undefined") return null;
    const s = SFSymbol.named(name);
    return s ? s.image : null;
  } catch (e) { return null; }
}

/**
 * Großer Stempel-Button über die volle Breite – das auffälligste Element im Widget.
 * stampedIn = true -> „■ Gehen“ (rot), sonst „▶ Kommen“ (grün).
 */
function addBigButton(w, stampedIn, medium) {
  const btn = w.addStack();
  if (medium) btn.layoutHorizontally();
  btn.centerAlignContent();
  btn.backgroundColor = stampedIn ? COL_STOP_BG : COL_GO_BG;
  btn.cornerRadius = medium ? 18 : 16;
  btn.size = new Size(0, 54); // Breite 0 = automatisch (volle Breite)
  btn.setPadding(0, medium ? 10 : 4, 0, medium ? 10 : 4);
  const label = stampedIn ? "Gehen" : "Kommen";

  if (buttonsSupported(btn)) {
    let host = btn;
    if (!medium) {
      btn.addSpacer();
      host = btn.addStack();
      host.layoutHorizontally();
      host.centerAlignContent();
    }
    host.addSpacer();
    const ok = addActionButton(host, label, stampedIn ? "stop.fill" : "play.fill", medium ? 28 : 24);
    host.addSpacer();
    if (!medium) btn.addSpacer();
    if (ok) return btn;
  }

  const img = symbolImage(stampedIn ? "stop.fill" : "play.fill");
  const addIcon = (stack, size) => {
    if (img) {
      const ic = stack.addImage(img);
      ic.imageSize = new Size(size, size);
      ic.tintColor = COL_BTN_LABEL;
      ic.resizable = true;
    } else {
      const g = stack.addText(stampedIn ? "■" : "▶");
      g.font = Font.boldSystemFont(size);
      g.textColor = COL_BTN_LABEL;
      g.lineLimit = 1;
      g.centerAlignText();
    }
  };
  const addLabel = (stack, size) => {
    const txt = stack.addText(label);
    txt.font = Font.boldSystemFont(size);
    txt.textColor = COL_BTN_LABEL;
    txt.lineLimit = 1;
    txt.minimumScaleFactor = 0.6;
    txt.centerAlignText();
  };

  btn.addSpacer();
  addIcon(btn, medium ? 22 : 16);
  btn.addSpacer(medium ? 10 : 3);
  addLabel(btn, medium ? 28 : 24);
  btn.addSpacer();
  return btn;
}

function statusLabel(st) {
  if (!st) return "Lupax";
  if (!st.stampedIn) return "Nicht eingestempelt";
  return st.onBreak ? "Pause" : "Eingestempelt";
}

/**
 * state: { status, offline, error, needsSetup, flash, overtime }
 */
function buildWidget(state, family) {
  const w = new ListWidget();
  w.backgroundColor = COL_BG;
  w.refreshAfterDate = new Date(Date.now() + 15 * 60 * 1000);
  // Mit Scriptile-Buttons keine URL setzen (sonst öffnet ein Tipp die App). Fallback ohne addButton: URL.
  const useButtons = buttonsSupported(w);
  if (!useButtons) w.url = "scriptable:///run/" + encodeURIComponent(Script.name()) + "?action=toggle";

  if (state.needsSetup) {
    if (!useButtons) w.url = "scriptable:///run/" + encodeURIComponent(Script.name());
    const t = w.addText("Lupax");
    t.font = Font.boldSystemFont(16); t.textColor = COL_TEXT;
    w.addSpacer(4);
    const m = w.addText("Bitte das Skript einmal in Scriptile starten und einrichten.");
    m.font = Font.systemFont(12); m.textColor = COL_MUTED;
    return w;
  }

  const st = state.status;
  const stampedIn = !!(st && st.stampedIn);
  const statusText = statusLabel(st);
  const statusColor = stampedIn ? (st.onBreak ? COL_BREAK : COL_IN) : COL_OUT;
  const action = stampedIn ? "Gehen" : "Kommen";
  const actionIcon = stampedIn ? "■" : "▶";
  // Während einer Pause läuft die Netto-Zeit nicht weiter -> feste Anzeige statt Timer.
  const liveTimer = stampedIn && st.since && !st.onBreak;

  if (family === "accessoryInline") {
    return (w.addText(stampedIn ? "Lupax: " + (st.onBreak ? "Pause" : "eingestempelt") : "Lupax: nicht eingestempelt"), w);
  }

  if (useButtons && (family === "accessoryCircular" || family === "accessoryRectangular")) {
    w.addSpacer();
    if (addActionButton(w, family === "accessoryCircular" ? actionIcon : actionIcon + " " + action, null, family === "accessoryCircular" ? 22 : 17)) {
      if (family === "accessoryRectangular") {
        if (liveTimer) {
          const row = w.addStack(); row.layoutHorizontally(); row.centerAlignContent();
          const s2 = row.addText(statusText); s2.font = Font.systemFont(12); s2.lineLimit = 1;
          row.addSpacer(4);
          addTimer(row, st.since, 12, COL_TEXT);
          row.addSpacer();
        } else { const s2 = w.addText(stampedIn ? statusText + " " + durText(st.netMs) : statusText); s2.font = Font.systemFont(12); s2.lineLimit = 1; }
      } else if (liveTimer) { const t = addTimer(w, st.since, 11, COL_TEXT); t.centerAlignText(); }
      if (state.flash) { const f = w.addText(state.flash); f.font = Font.systemFont(9); f.lineLimit = 1; f.minimumScaleFactor = 0.6; f.centerAlignText(); }
      w.addSpacer();
      return w;
    }
  }

  if (family === "accessoryCircular") {
    w.addSpacer();
    const a = w.addText(actionIcon);
    a.font = Font.boldSystemFont(24); a.centerAlignText(); a.lineLimit = 1;
    if (liveTimer) { const t = addTimer(w, st.since, 11, COL_TEXT); t.centerAlignText(); }
    else { const s = w.addText(stampedIn ? (st.onBreak ? "Pause" : "Ein") : "Aus"); s.font = Font.systemFont(10); s.centerAlignText(); }
    w.addSpacer();
    return w;
  }

  if (family === "accessoryRectangular") {
    const a = w.addText(actionIcon + " " + action);
    a.font = Font.boldSystemFont(17); a.lineLimit = 1; a.minimumScaleFactor = 0.7;
    if (liveTimer) {
      const row = w.addStack();
      row.layoutHorizontally();
      row.centerAlignContent();
      const s = row.addText(statusText);
      s.font = Font.systemFont(12); s.lineLimit = 1;
      row.addSpacer(4);
      addTimer(row, st.since, 12, COL_TEXT);
      row.addSpacer();
    } else {
      const s = w.addText(stampedIn ? statusText + " " + durText(st.netMs) : statusText);
      s.font = Font.systemFont(12); s.lineLimit = 1;
    }
    if (state.offline) { const o = w.addText("Offline"); o.font = Font.systemFont(10); }
    return w;
  }

  const medium = family === "medium" || family === "large" || family === "extraLarge";
  w.setPadding(12, medium ? 12 : 10, 12, medium ? 12 : 10);

  // Marke oben links
  const brand = w.addText("LUPAX");
  brand.font = Font.heavySystemFont(medium ? 12 : 11); brand.textColor = COL_TEXT; brand.lineLimit = 1;
  w.addSpacer(2);

  // Sekundär: Status (klein) + laufende Zeit
  const head = w.addStack();
  head.layoutHorizontally();
  head.centerAlignContent();
  const dot = head.addText("● ");
  dot.font = Font.systemFont(10); dot.textColor = statusColor;
  const s = head.addText(statusText);
  s.font = Font.semiboldSystemFont(12); s.textColor = statusColor; s.lineLimit = 1; s.minimumScaleFactor = 0.7;
  if (medium && state.overtime) {
    head.addSpacer(6);
    const p = head.addText("· " + state.overtime);
    p.font = Font.systemFont(12); p.textColor = COL_MUTED; p.lineLimit = 1; p.minimumScaleFactor = 0.7;
  }
  if (stampedIn && st.dateIn) {
    head.addSpacer();
    const since = head.addText("seit " + hm(st.dateIn) + (medium ? " Uhr" : ""));
    since.font = Font.systemFont(11); since.textColor = COL_MUTED; since.lineLimit = 1; since.minimumScaleFactor = 0.7;
  }
  // Arbeitszeit mittig zwischen Kopfzeile und Button, oben und unten gleicher (flexibler) Abstand
  w.addSpacer();
  const timeSize = medium ? 26 : 22;
  const timeRow = w.addStack();
  timeRow.layoutHorizontally();
  timeRow.centerAlignContent();
  timeRow.addSpacer();
  let z;
  if (liveTimer) {
    // iOS gibt einem Timer-Text die volle Breite und richtet ihn links aus (centerAlignText wirkt nicht).
    // Darum steckt er in einem Rahmen mit der geschätzten Breite der Zeit; die Spacer links/rechts zentrieren den Rahmen.
    const box = timeRow.addStack();
    box.size = new Size(timerWidth(st.since, timeSize), 0);
    z = addTimer(box, st.since, timeSize, COL_TEXT);
  } else if (stampedIn) {
    z = timeRow.addText(durText(st.netMs));
    z.font = Font.boldSystemFont(timeSize); z.textColor = COL_BREAK; z.lineLimit = 1;
  } else {
    z = timeRow.addText("–:––");
    z.font = Font.boldSystemFont(timeSize); z.textColor = COL_MUTED; z.lineLimit = 1;
  }
  z.centerAlignText();
  timeRow.addSpacer();
  if (stampedIn && st.old) {
    const oRow = w.addStack(); oRow.layoutHorizontally(); oRow.addSpacer();
    const f = oRow.addText("Offene Buchung prüfen");
    f.font = Font.systemFont(11); f.textColor = COL_WARN; f.lineLimit = 1; f.minimumScaleFactor = 0.7; f.centerAlignText();
    oRow.addSpacer();
  }
  w.addSpacer();
  addBigButton(w, stampedIn, medium);

  if (state.flash) {
    w.addSpacer(4);
    const f = w.addText(state.flash);
    f.font = Font.semiboldSystemFont(11); f.textColor = /^(Nicht|Bitte)/.test(state.flash) ? COL_WARN : COL_MUTED;
    f.lineLimit = 1; f.minimumScaleFactor = 0.6;
  } else if (state.offline || state.error) {
    w.addSpacer(4);
    const o = w.addText(state.error ? state.error : "Offline" + (state.savedAt ? " · Stand " + hm(state.savedAt) : ""));
    o.font = Font.systemFont(10); o.textColor = COL_WARN; o.lineLimit = 1; o.minimumScaleFactor = 0.7;
  } else {
    w.addSpacer(2);
  }
  return w;
}

function monoFont(size, weight) {
  try {
    const f = weight === "bold" ? "boldMonospacedSystemFont" : weight === "semibold" ? "semiboldMonospacedSystemFont" : "regularMonospacedSystemFont";
    if (typeof Font[f] === "function") return Font[f](size);
    if (typeof Font.mediumMonospacedSystemFont === "function") return Font.mediumMonospacedSystemFont(size);
  } catch (e) {}
  return weight ? Font.semiboldSystemFont(size) : Font.systemFont(size);
}
function hmShort(ms) {
  const m = Math.max(0, Math.round(ms / 60000));
  return Math.floor(m / 60) + ":" + String(m % 60).padStart(2, "0");
}

// Zeilen der Woche: Mo–So immer (ohne Buchung „–“). Mehrere Buchungen eines Tages in einer Zeile.
function weekRows(week, status, now) {
  let r = weekRange(new Date(now));
  // Angezeigte Woche aus den geladenen Daten (beim Blättern eine frühere Woche).
  if (week && typeof week.key === "string" && /^\d{4}-\d\d-\d\d$/.test(week.key) && week.key !== ymd(r.mon)) {
    const [y, m, d] = week.key.split("-").map(Number);
    const mon = new Date(y, m - 1, d);
    r = { mon, sun: new Date(y, m - 1, d + 6) };
  }
  const pastWeek = ymd(r.sun) < ymd(new Date(now));
  const entries = (week && Array.isArray(week.rows) ? week.rows : []).map(x => Object.assign({}, x));
  // Laufende Buchung ergänzen, falls die Wochenliste sie (noch) nicht enthält.
  if (status && status.stampedIn && status.dateIn && !entries.some(x => !x.dateOut)) {
    const d = ymd(new Date(status.dateIn));
    if (d >= ymd(r.mon) && d <= ymd(r.sun)) entries.push({ id: status.id, dateIn: status.dateIn, dateOut: null, netMs: null, breakMs: null });
  }
  const byDay = {};
  for (const e of entries) { const k = ymd(new Date(e.dateIn)); (byDay[k] = byDay[k] || []).push(e); }
  const today = ymd(new Date(now));
  const out = [];
  let sumClosed = 0, openNet = 0, anyOpen = false;
  for (let i = 0; i < 7; i++) {
    const d = new Date(r.mon.getFullYear(), r.mon.getMonth(), r.mon.getDate() + i);
    const key = ymd(d);
    const list = (byDay[key] || []).slice().sort((a, b) => new Date(a.dateIn) - new Date(b.dateIn));
    const label = WEEKDAYS[d.getDay()] + " " + String(d.getDate()).padStart(2, "0") + "." + String(d.getMonth() + 1).padStart(2, "0") + ".";
    const row = { label, today: key === today, future: !pastWeek && key > today, empty: !list.length, open: false, times: "–", brk: "", dur: "–" };
    if (list.length) {
      let net = 0, brk = 0;
      for (const e of list) {
        if (!e.dateOut) {
          row.open = true; anyOpen = true;
          let n;
          if (status && status.stampedIn && status.netMs != null && (!status.id || !e.id || String(status.id) === String(e.id))) n = status.netMs;
          else if (e.breakMs != null) n = Math.max(0, now - new Date(e.dateIn).getTime() - e.breakMs);
          else n = Math.max(0, now - new Date(e.dateIn).getTime());
          net += n; openNet += n;
          brk += e.breakMs || 0;
        } else {
          net += e.netMs || 0; sumClosed += e.netMs || 0;
          brk += e.breakMs || 0;
        }
      }
      // Laufend: „seit HH:mm“; abgeschlossen: „HH:mm–HH:mm“ (mehrere geschlossen: erster Start–letztes Ende).
      if (!row.open) {
        const lastOut = list.map(e => e.dateOut).filter(Boolean).sort().slice(-1)[0];
        row.times = hm(list[0].dateIn) + "–" + hm(lastOut);
      } else if (list.length === 1) {
        row.times = "seit " + hm(list[0].dateIn);
      } else {
        row.times = list.map(e => e.dateOut ? hm(e.dateIn) + "–" + hm(e.dateOut) : "seit " + hm(e.dateIn)).join(", ");
      }
      row.dur = hmShort(net);
      row.brk = "Pause " + hmShort(brk);
    }
    out.push(row);
  }
  let sum;
  if (week && week.weekWorkMs != null) sum = week.weekWorkMs + openNet;
  else sum = sumClosed + openNet;
  // week.work enthält die offene Buchung nicht (duration 0).
  const kw = isoWeekNumber(r.mon);
  const dm = (x) => String(x.getDate()).padStart(2, "0") + ".";
  let range;
  if (r.mon.getMonth() === r.sun.getMonth()) range = dm(r.mon) + "–" + dm(r.sun) + " " + MONTH_SHORT[r.mon.getMonth()];
  else range = dm(r.mon) + " " + MONTH_SHORT[r.mon.getMonth()] + " – " + dm(r.sun) + " " + MONTH_SHORT[r.sun.getMonth()];
  return { rows: out, sumMs: sum, title: "KW " + kw + " · " + range + " · " + hmShort(sum) + " h" };
}

// Kleiner Blätter-Button in der Wochen-Kopfzeile (gedämpfte Farbe, ohne Kapsel).
function addNavButton(row, label, symbol, act, a11y, size, dim) {
  if (!buttonsSupported(row)) return false;
  let btn = null;
  // Mit Symbol nur das Symbol zeigen (sonst stünde Pfeil-Text neben dem Pfeil-Symbol); Text nur als Rückfall.
  try { btn = row.addButton(symbol ? "" : String(label)); } catch (e) { btn = null; }
  if (!btn) return false;
  try { btn.font = Font.semiboldSystemFont(size); } catch (e) {}
  try { btn.textColor = dim ? COL_FAINT : COL_MUTED; } catch (e) {}
  if (symbol) {
    let ok = false;
    try { btn.symbolName = symbol; ok = btn.symbolName === symbol || btn.symbolName === undefined; } catch (e) { ok = false; }
    if (!ok) { try { btn.text = String(label); } catch (e) {} }
  }
  for (const st of BUTTON_STYLES) { try { btn.style = st; break; } catch (e) {} }
  try { btn.accessibilityLabel = a11y; } catch (e) {}
  return bindRunScript(btn, act);
}

const WEEK_ROW_SIZE = 13;

function addWeekRow(w, r, showBreak) {
  const size = WEEK_ROW_SIZE;
  const row = w.addStack();
  row.layoutHorizontally();
  row.centerAlignContent();
  row.size = new Size(0, 22);
  if (r.today) { row.backgroundColor = COL_TODAY_BG; row.cornerRadius = 5; }
  row.setPadding(1, 6, 1, 6);
  const muted = r.future || r.empty;
  const color = r.today ? COL_TEXT : (muted ? COL_FAINT : COL_MUTED);
  const weight = r.today || r.open ? "semibold" : null;
  const d = row.addText(r.label);
  d.font = monoFont(size, weight || (r.today ? "semibold" : null)); d.textColor = r.today ? COL_TEXT : (r.future ? COL_FAINT : COL_TEXT); d.lineLimit = 1;
  d.size = new Size(78, 0);
  row.addSpacer();
  const t = row.addText(r.times);
  t.font = monoFont(size, weight); t.textColor = r.empty ? COL_FAINT : color; t.lineLimit = 1; t.minimumScaleFactor = 0.8;
  t.size = new Size(92, 0); try { t.rightAlignText(); } catch (e) {}
  if (showBreak) {
    row.addSpacer(12);
    const b = row.addText(r.brk);
    b.font = monoFont(size - 1, null); b.textColor = r.today ? COL_MUTED : COL_FAINT; b.lineLimit = 1;
    b.size = new Size(76, 0);
  }
  row.addSpacer(12);
  const n = row.addText(r.dur);
  n.font = monoFont(size, r.empty ? null : "semibold"); n.textColor = r.open ? COL_IN : (r.empty || r.future ? COL_FAINT : COL_TEXT); n.lineLimit = 1;
  n.size = new Size(44, 0); try { n.rightAlignText(); } catch (e) {}
}

/**
 * Großes Widget: oben wie „mittel“ (kompakt), darunter die aktuelle Woche (Mo–So).
 */
function buildLarge(state, family) {
  const w = new ListWidget();
  w.backgroundColor = COL_BG;
  w.refreshAfterDate = new Date(Date.now() + 15 * 60 * 1000);
  const useButtons = buttonsSupported(w);
  if (!useButtons) w.url = "scriptable:///run/" + encodeURIComponent(Script.name()) + "?action=toggle";
  w.setPadding(12, 14, 10, 14);

  if (state.needsSetup) {
    if (!useButtons) w.url = "scriptable:///run/" + encodeURIComponent(Script.name());
    const t = w.addText("Lupax");
    t.font = Font.boldSystemFont(16); t.textColor = COL_TEXT;
    w.addSpacer(4);
    const m = w.addText("Bitte das Skript einmal in Scriptile starten und einrichten.");
    m.font = Font.systemFont(12); m.textColor = COL_MUTED;
    addTiming(w);
    return w;
  }

  const st = state.status;
  const stampedIn = !!(st && st.stampedIn);
  const statusText = statusLabel(st);
  const statusColor = stampedIn ? (st.onBreak ? COL_BREAK : COL_IN) : COL_OUT;
  const liveTimer = stampedIn && st.since && !st.onBreak;

  const brand = w.addText("LUPAX");
  brand.font = Font.heavySystemFont(12); brand.textColor = COL_TEXT; brand.lineLimit = 1;
  w.addSpacer(2);

  const head = w.addStack();
  head.layoutHorizontally();
  head.centerAlignContent();
  const dot = head.addText("● ");
  dot.font = Font.systemFont(10); dot.textColor = statusColor;
  const s = head.addText(statusText);
  s.font = Font.semiboldSystemFont(12); s.textColor = statusColor; s.lineLimit = 1; s.minimumScaleFactor = 0.7;
  if (state.overtime) {
    head.addSpacer(6);
    const p = head.addText("· " + state.overtime);
    p.font = Font.systemFont(12); p.textColor = COL_MUTED; p.lineLimit = 1; p.minimumScaleFactor = 0.7;
  }
  if (stampedIn && st.dateIn) {
    head.addSpacer();
    const since = head.addText("seit " + hm(st.dateIn) + " Uhr");
    since.font = Font.systemFont(11); since.textColor = COL_MUTED; since.lineLimit = 1; since.minimumScaleFactor = 0.7;
  }

  // Arbeitszeit mittig, gleicher fester Abstand oben und unten
  w.addSpacer(7);
  const timeSize = 26;
  const timeRow = w.addStack();
  timeRow.layoutHorizontally();
  timeRow.centerAlignContent();
  timeRow.addSpacer();
  let z;
  if (liveTimer) {
    const box = timeRow.addStack();
    box.size = new Size(timerWidth(st.since, timeSize), 0);
    z = addTimer(box, st.since, timeSize, COL_TEXT);
  } else if (stampedIn) {
    z = timeRow.addText(durText(st.netMs));
    z.font = Font.boldSystemFont(timeSize); z.textColor = COL_BREAK; z.lineLimit = 1;
  } else {
    z = timeRow.addText("–:––");
    z.font = Font.boldSystemFont(timeSize); z.textColor = COL_MUTED; z.lineLimit = 1;
  }
  z.centerAlignText();
  timeRow.addSpacer();
  if (stampedIn && st.old) {
    const oRow = w.addStack(); oRow.layoutHorizontally(); oRow.addSpacer();
    const f = oRow.addText("Offene Buchung prüfen");
    f.font = Font.systemFont(11); f.textColor = COL_WARN; f.lineLimit = 1; f.minimumScaleFactor = 0.7;
    oRow.addSpacer();
  }
  w.addSpacer(7);
  addBigButton(w, stampedIn, true);

  if (state.flash) {
    w.addSpacer(3);
    const f = w.addText(state.flash);
    f.font = Font.semiboldSystemFont(11); f.textColor = /^(Nicht|Bitte)/.test(state.flash) ? COL_WARN : COL_MUTED;
    f.lineLimit = 1; f.minimumScaleFactor = 0.6;
  } else if (state.offline || state.error) {
    w.addSpacer(3);
    const o = w.addText(state.error ? state.error : "Offline" + (state.savedAt ? " · Stand " + hm(state.savedAt) : ""));
    o.font = Font.systemFont(10); o.textColor = COL_WARN; o.lineLimit = 1; o.minimumScaleFactor = 0.7;
  }

  // ---- Woche
  w.addSpacer(8);
  const line = w.addStack();
  line.size = new Size(0, 1);
  line.backgroundColor = COL_LINE;
  w.addSpacer(6);

  const now = Date.now();
  const week = state.week;
  const headRow = w.addStack();
  headRow.layoutHorizontally();
  headRow.centerAlignContent();
  const data = week ? weekRows(week, st, now) : null;
  const fallback = weekRows({ rows: [], key: ymd(weekMondayFor(clampOffset(state.weekOffset || 0))) }, null, now).title.replace(/ · [^·]* h$/, "");
  const h1 = headRow.addText(data ? data.title : fallback);
  h1.font = Font.semiboldSystemFont(13); h1.textColor = COL_TEXT; h1.lineLimit = 1; h1.minimumScaleFactor = 0.7;
  const offset = clampOffset(state.weekOffset || 0);
  if (week && state.weekCached) {
    headRow.addSpacer(6);
    const c = headRow.addText("Stand " + hm(week.fetchedAt || now));
    c.font = Font.systemFont(10); c.textColor = COL_MUTED; c.lineLimit = 1;
  }
  headRow.addSpacer();
  // Blätter-Buttons nur mit Scriptile-Buttons (ohne addButton keine Pfeile, Kopfzeile wie bisher).
  if (useButtons) {
    if (offset !== 0) { addNavButton(headRow, "Heute", null, "weekToday", "Zurück zur aktuellen Woche", 12); headRow.addSpacer(10); }
    addNavButton(headRow, "◀", "chevron.left", "weekPrev", "Vorherige Woche", 15);
    headRow.addSpacer(22);
    // In der aktuellen Woche führt ▶ nicht weiter (keine zukünftigen Wochen): blasser, Tipp bleibt ohne Wirkung.
    addNavButton(headRow, "▶", "chevron.right", "weekNext", "Nächste Woche", 15, offset === 0);
  }
  w.addSpacer(4);

  if (!data) {
    const m = w.addText("Wochenübersicht nicht verfügbar");
    m.font = Font.systemFont(12); m.textColor = COL_MUTED;
    w.addSpacer();
    addTiming(w);
    return w;
  }
  // Pause-Spalte nur, wenn sie neben Tag, Zeiten und Netto Platz hat (Breite 338 - 28 Rand).
  const showBreak = true;
  for (const r of data.rows) addWeekRow(w, r, showBreak);
  w.addSpacer();
  addTiming(w);
  return w;
}

// Kleine, blasse Zeitmessung unten rechts (nur großes Widget, abschaltbar mit SHOW_TIMING).
function addTiming(w) {
  if (!SHOW_TIMING) return;
  try {
    const row = w.addStack();
    row.layoutHorizontally();
    row.addSpacer();
    const t = row.addText("⏱ " + (Date.now() - T0) + " ms · " + (NET_USED ? "Netz" : "Cache"));
    t.font = Font.systemFont(8); t.textColor = COL_FAINT; t.lineLimit = 1;
    try { t.textOpacity = 0.7; } catch (e) {}
  } catch (e) {}
}

function describeError(e) {
  if (!e) return "Fehler";
  if (e.status === 401) return "Anmeldung fehlgeschlagen";
  if (!e.status) return e.message === "Keine Organisation gefunden" ? e.message : "keine Verbindung";
  return e.message || ("HTTP " + e.status);
}

async function loadState(creds, withAccount) {
  if (!creds) return { needsSetup: true };
  try {
    const status = await fetchStatus(creds);
    let overtime = null;
    if (withAccount) {
      const acc = await getAccount(creds);
      let org = null;
      try { org = creds.orgId ? { id: creds.orgId } : await resolveOrg(creds, acc); } catch (e) {}
      overtime = overtimeText(acc, org);
    }
    saveCache(status);
    if (withAccount) saveOvertimeCache(overtime);
    return { status, overtime };
  } catch (e) {
    const c = loadCache();
    if (e.status === 401 || e.status === 403) return { status: c ? c.status : null, error: "Anmeldung fehlgeschlagen" };
    if (e.message === "Keine Organisation gefunden") return { status: c ? c.status : null, error: e.message };
    return { status: c ? c.status : null, offline: true, savedAt: c ? c.savedAt : null };
  }
}

async function notify(title, body) {
  try {
    if (typeof Notification === "undefined") return;
    const n = new Notification();
    n.title = title;
    n.body = body;
    n.sound = null;
    await n.schedule();
  } catch (e) {}
}

// ---------------------------------------------------------------- Stempeln

async function clockIn(creds) {
  const acc = await getAccount(creds);
  const org = await resolveOrg(creds, acc);
  const now = new Date();
  // Wie der Dialog „Arbeit starten“ der Web-App bei einfachem Start.
  const entry = { organization: org.id, start: now, comment: "", type: "working" };
  const body = {
    verify: "app",
    date: lupaxDate(now),
    date_ref: lupaxDate(now),
    comment: "",
    entry: { id: entry.id, work_schedule: undefined, end: undefined, project: undefined, qualification: undefined, duration: undefined, type: "working" },
    workplace: undefined,
    company: org.company,
  };
  // workplace nur mitschicken, wenn es die Organisation verlangt (dann kann das Widget ihn nicht wählen).
  const r = await api(creds, "POST", "/v1/organizations/" + encodeURIComponent(org.id) + "/work-schedule", body);
  return { at: now, result: r };
}

async function clockOut(creds, ws) {
  const org = ws.organization;
  const now = new Date();
  const base = "/v1/organizations/" + encodeURIComponent(org);
  // Laufende Pause zuerst beenden (in der Web-App ist „Arbeit beenden“ während einer Pause ausgeblendet).
  const breaks = Array.isArray(ws.breaks) ? ws.breaks : [];
  const running = breaks.find(b => b && !b.end);
  if (running && running.id) {
    await api(creds, "PATCH", base + "/work-schedule-break/" + encodeURIComponent(running.id), {
      id: running.id, organization: org, ws: running.ws != null ? running.ws : ws.id, start: running.start, end: lupaxDate(now),
    });
  }
  // Pausen-Vorschlag übernehmen, wie es die Web-App beim Speichern tut.
  if (ws.break_suggestion) {
    try { await api(creds, "POST", base + "/work-schedule-break", Object.assign({ organization: org }, ws.break_suggestion)); } catch (e) { if (e.status === 401) throw e; }
  }
  const entries = (Array.isArray(ws.entries) ? ws.entries.slice() : [])
    .sort((a, b) => (toDate(b.start) || 0) - (toDate(a.start) || 0));
  if (entries.some((t, i) => !t.end && i !== 0)) throw mkErr("Bitte in Lupax prüfen: offener Projekt-Eintrag", 0);
  const body = {
    verify: "app",
    date: lupaxDate(now),
    comment: ws.comment != null ? ws.comment : "",
    entries: entries.map((t, i) => Object.assign({}, t, { end: t.end != null ? t.end : (i === 0 ? lupaxDate(now) : undefined) })),
    workplace: ws.workplace ? ws.workplace : undefined,
  };
  const r = await api(creds, "POST", base + "/work-schedule/" + encodeURIComponent(ws.id) + "/end", body);
  return { at: now, result: r };
}

/**
 * Stempelt um. Liefert { msg, status } – keine Mitteilung, kein Dialog.
 */
async function toggle(creds) {
  try {
    const before = await fetchStatus(creds);
    let msg;
    if (!before.stampedIn) {
      const r = await clockIn(creds);
      msg = "Gekommen um " + hm(r.at);
    } else {
      const ws = before._raw;
      if (before.old) return { msg: "Bitte in Lupax prüfen: Buchung älter als " + MAX_OPEN_HOURS + " h", status: before };
      const r = await clockOut(creds, ws);
      const dateIn = toDate(ws.date_in);
      let net = dateIn ? r.at - dateIn : 0;
      const br = Number(ws.break);
      if (isFinite(br)) net -= br * 60000;
      const running = (Array.isArray(ws.breaks) ? ws.breaks : []).find(b => b && !b.end);
      if (running) { const rs = toDate(running.start); if (rs) net -= Math.max(0, r.at - rs); }
      msg = "Gegangen um " + hm(r.at) + " – " + durText(net);
    }
    let status = null;
    try { status = await fetchStatus(creds); saveCache(status); } catch (e) {}
    return { msg, status };
  } catch (e) {
    const why = e && e.status === 0 && e.message && e.message !== "keine Verbindung" ? e.message : describeError(e);
    return { msg: (/^Bitte/.test(why) ? why : "Nicht umgeschaltet: " + why), status: null };
  }
}

async function showWidget(state, family) {
  const w = isLargeFamily(family) ? buildLarge(state, family) : buildWidget(state, family);
  if (typeof Script !== "undefined" && typeof Script.setWidget === "function") Script.setWidget(w);
  return w;
}

function finish() {
  try { if (typeof Script !== "undefined" && typeof Script.complete === "function") Script.complete(); } catch (e) {}
}

async function chooseOrg(creds) {
  const orgs = await getOrganizations(creds);
  if (orgs.length < 2) {
    const a = new Alert(); a.title = "Organisation"; a.message = orgs.length ? "Nur eine Organisation: " + (orgs[0].title || orgs[0].id) : "Keine Organisation gefunden."; a.addAction("OK"); await a.presentAlert();
    return;
  }
  const a = new Alert();
  a.title = "Organisation für „Kommen“";
  for (const o of orgs) a.addAction((String(o.id) === String(creds.orgId) ? "✓ " : "") + (o.title || ("Organisation " + o.id)));
  a.addCancelAction("Abbrechen");
  const i = await a.presentSheet();
  if (i >= 0 && i < orgs.length) { creds.orgId = String(orgs[i].id); credSet(KC_ORG, creds.orgId); }
}

async function main() {
  const inWidget = !!(typeof config !== "undefined" && config.runsInWidget);
  const params = (typeof args !== "undefined" && args && args.queryParameters) || {};
  const incoming = readIncomingAction();

  // Widget-Button gedrückt: im Hintergrund umschalten und Widget neu zeichnen (App wird nicht geöffnet).
  if (incoming === "toggle") {
    const creds = await getCredentials(false);
    let state, flash;
    if (!creds) {
      state = { needsSetup: true };
    } else {
      const t = await toggle(creds);
      flash = t.msg;
      state = t.status ? { status: t.status } : await loadState(creds, false);
      state.flash = flash;
    }
    saveViewOffset(0);
    const tfam = (typeof config !== "undefined" && config.widgetFamily) || "small";
    if (isLargeFamily(tfam)) await loadWeek(creds, state, 0);
    await showWidget(state, tfam);
    finish();
    return;
  }

  // Blätter-Buttons des großen Widgets: Woche wechseln, laden, großes Widget neu zeichnen (nichts stempeln).
  if (incoming === "weekprev" || incoming === "weeknext" || incoming === "weektoday") {
    // Cache-Datei einmal lesen und überall weiterreichen.
    const c0 = loadCache();
    let off = readViewOffset(c0);
    if (incoming === "weekprev") off = clampOffset(off - 1);
    else if (incoming === "weeknext") off = clampOffset(off + 1);
    else off = 0;
    let state = null;
    // Zielwoche schon gespeichert: nur aus dem Speicher zeichnen, ohne Keychain und ohne Netz (schnell).
    // Die aktuelle Woche darf bei normalen Aktualisierungen neu geladen werden; fürs Blättern reicht der Speicher.
    const cachedTarget = cachedWeekFor(off, c0);
    if (cachedTarget && c0 && c0.status) {
      // Neuen Wochenabstand im selben Schreibvorgang speichern.
      saveViewOffset(off, c0);
      state = { status: c0.status, overtime: c0.overtime || null, week: cachedTarget, weekOffset: off };
    } else {
      saveViewOffset(off, c0);
      const creds = await getCredentials(false);
      if (creds && c0 && c0.status) {
        // Zielwoche fehlt im Speicher: nur die Woche (samt Nachbarn) laden, Status und Konto aus dem Speicher.
        state = { status: c0.status, overtime: c0.overtime || null };
        await loadWeek(creds, state, off);
      } else {
        state = await loadState(creds, true);
        await loadWeek(creds, state, off);
      }
    }
    let wfam = (typeof config !== "undefined" && config.widgetFamily) || "large";
    if (!isLargeFamily(wfam)) wfam = "large";
    await showWidget(state, wfam);
    finish();
    return;
  }

  if (inWidget) {
    const creds = await getCredentials(false);
    const fam = config.widgetFamily || "small";
    const state = await loadState(creds, fam === "medium" || fam === "large" || fam === "extraLarge");
    if (isLargeFamily(fam)) await loadWeek(creds, state, readViewOffset());
    await showWidget(state, fam);
    finish();
    return;
  }

  // Fallback-Tipp über URL (nur wenn es keine Widget-Buttons gibt)
  if (params.action === "toggle") {
    const creds = await getCredentials(false);
    if (creds) { const t = await toggle(creds); await notify("Lupax", t.msg); }
    finish();
    return;
  }

  // Manuell in der App gestartet: Vorschau + Menü
  let creds = await getCredentials(true);
  for (;;) {
    const state = await loadState(creds, true);
    const w = buildWidget(state, "small");
    try { console.log("Lupax-Widget: BUTTON_MODE = " + BUTTON_MODE + " | BUTTON_STYLE_USED = " + BUTTON_STYLE_USED); } catch (e) {}
    const menu = new Alert();
    menu.title = "Lupax-Widget";
    if (state.needsSetup) menu.message = "Noch nicht eingerichtet.";
    else if (state.error) menu.message = state.error + ". Bitte Zugangsdaten prüfen.";
    else if (state.offline) menu.message = "Lupax nicht erreichbar. Falls das Skript zum ersten Mal läuft: Netzwerkzugriff auf api.lupax.org erlauben.";
    else if (!state.status) menu.message = "Kein Status verfügbar.";
    else menu.message = (state.status.stampedIn ? statusLabel(state.status) + " seit " + hm(state.status.dateIn) + " Uhr" : "Nicht eingestempelt") + (state.overtime ? "\n" + state.overtime : "") + "\nVorschau mit „Vorschau“ anzeigen.";
    const actions = [];
    menu.addAction("Vorschau (klein)"); actions.push("small");
    menu.addAction("Vorschau (mittel)"); actions.push("medium");
    if (!state.needsSetup) { menu.addAction("Kommen/Gehen"); actions.push("toggle"); }
    if (!state.needsSetup) { menu.addAction("Organisation wählen"); actions.push("org"); }
    menu.addAction("Zugangsdaten ändern"); actions.push("creds");
    menu.addCancelAction("Fertig");
    let choice = -1;
    try {
      choice = typeof menu.presentSheet === "function" ? await menu.presentSheet() : await menu.presentAlert();
    } catch (e) { choice = -1; }
    const act = choice >= 0 ? actions[choice] : null;
    if (act === "small") await w.presentSmall();
    else if (act === "medium") await buildWidget(state, "medium").presentMedium();
    else if (act === "toggle") {
      const t = await toggle(creds);
      const a = new Alert(); a.title = "Lupax"; a.message = t.msg; a.addAction("OK"); await a.presentAlert();
    } else if (act === "org") {
      try { await chooseOrg(creds); } catch (e) { const a = new Alert(); a.title = "Lupax"; a.message = describeError(e); a.addAction("OK"); await a.presentAlert(); }
    } else if (act === "creds") {
      const c = await askCredentials(creds);
      if (c) creds = c;
    } else break;
  }
  finish();
}

await main();
