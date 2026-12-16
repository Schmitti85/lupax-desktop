// Lokaler Mock der Lupax-API (nur für Tests, keine echten Aufrufe).
import http from 'node:http';
process.env.TZ = process.env.TZ || 'Europe/Berlin';
const PORT = Number(process.env.PORT || 8791);
export const state = {
  email: 'chris@example.org', password: 'geheim123',
  validTokens: new Set(), tokenSeq: 0,
  orgs: [{ id: 20, title: 'Testfirma', company: 5 }],
  account: { work_schedule_logging_orgas: [{ id: 20 }], summary: { overtime: [{ organization_id: 20, company: { id: 5 }, value: 3.5 }] } },
  current: null, currentMode: 'null', nextId: 11368, nextBreakId: 999,
  log: [], failLogin: false,
  // loginResponse: null = JWT-Text; 'json' = 200 mit JSON ohne JWT. currentStatus: 0 = normal, sonst dieser HTTP-Code für /current.
  loginResponse: null, currentStatus: 0,
  // Monatsübersicht: Liste von Buchungen {id, day, in:'HH:MM', out:'HH:MM'|null, break, date_in?, date_out?} im aktuellen Monat,
  // oder ein fertiges Antwort-JSON (monthRaw), oder Fehlercode monthStatus.
  monthEntries: null, monthRaw: null, monthStatus: 0, monthExtraOrgas: null,
  // Projektgruppen wie GET …/staffs/current/projects/date|title/… (SearchProject)
  projectGroups: [
    { type: 'dispos', projects: [{ id: 501, title: 'Dispo-Alpha', date_start: null }, { id: 502, title: 'Dispo-Beta', date_start: null }] },
    { type: 'other', title: 'Weitere', projects: [{ id: 601, title: 'Nebenprojekt' }] },
  ],
};

// Standard-Testdaten: Buchungen der aktuellen Woche (Mo–So), mit Datum relativ zu heute.
function defaultWeekEntries() {
  const now = new Date();
  const mon = new Date(now.getFullYear(), now.getMonth(), now.getDate() - ((now.getDay() + 6) % 7));
  const todayKey = ymdLocal(now);
  const base = [['08:42', '17:09', 30], ['08:30', '12:00', 0, '13:00', '17:30'], ['09:27', '18:28', 30], null, ['09:00', '17:30', 30]];
  const out = [];
  let id = 11100;
  for (let i = 0; i < 5; i++) {
    const d = new Date(mon.getFullYear(), mon.getMonth(), mon.getDate() + i);
    if (ymdLocal(d) >= todayKey || !base[i]) continue;
    const b = base[i];
    out.push({ id: id++, date: ymdLocal(d), in: b[0], out: b[1], break: b[2] });
    if (b[3]) out.push({ id: id++, date: ymdLocal(d), in: b[3], out: b[4], break: 0 });
  }
  return out;
}
const pad = (n) => String(n).padStart(2, '0');
function ymdLocal(d) { return d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate()); }
function isoLocal(d) { const off = -d.getTimezoneOffset(); const a = Math.abs(off); return d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate()) + 'T' + pad(d.getHours()) + ':' + pad(d.getMinutes()) + ':' + pad(d.getSeconds()) + (off >= 0 ? '+' : '-') + pad(Math.floor(a / 60)) + ':' + pad(a % 60); }
function isoWeek(d) { const t = new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate())); const day = t.getUTCDay() || 7; t.setUTCDate(t.getUTCDate() + 4 - day); const y0 = new Date(Date.UTC(t.getUTCFullYear(), 0, 1)); return t.getUTCFullYear() + '-' + Math.ceil(((t - y0) / 86400000 + 1) / 7); }
// Antwort wie Lupax: Array von Monatsobjekten (bei Wochen über den Monatswechsel zwei), gruppiert nach Wochen.
function buildRange(from, to) {
  const list = (state.monthEntries || defaultWeekEntries()).slice();
  if (state.current && !state.current.date_out && state.current.date_in && !list.some(e => e.open)) {
    list.push({ id: state.current.id, open: true, date_in: state.current.date_in, break: state.current.break || 0, breaks: state.current.breaks || [] });
  }
  const months = {};
  for (const e of list) {
    let di, dout = null;
    if (e.date_in) { di = new Date(e.date_in); dout = e.date_out ? new Date(e.date_out) : null; }
    else {
      const ds = e.date || (from.slice(0, 8) + pad(e.day));
      const [y, m, d] = ds.split('-').map(Number);
      const [ih, im] = e.in.split(':').map(Number);
      di = new Date(y, m - 1, d, ih, im);
      if (e.out) { const [oh, om] = e.out.split(':').map(Number); dout = new Date(y, m - 1, d + (e.outNextDay ? 1 : 0), oh, om); }
    }
    const key = ymdLocal(di);
    if (key < from || key > to) continue;
    const br = Number(e.break) || 0;
    const dur = dout ? Math.round(((dout - di) / 3600000 - br / 60) * 1e6) / 1e6 : 0;
    const mk = key.slice(0, 7);
    months[mk] = months[mk] || { month: mk + '-01', orgas: { '20-1': { orga_id: 20, company: { id: 1, title: 'Testfirma' }, weeks: {}, work_sum: 0 } } };
    const o = months[mk].orgas['20-1'];
    const wk = isoWeek(di);
    o.weeks[wk] = o.weeks[wk] || { week_number: String(Number(wk.split('-')[1])), entries: [], work: 0 };
    o.weeks[wk].entries.push({ break: br, break_suggestion: null, breaks: e.breaks || [], duration: dur, entries: [], daily_time_ignore: 0, request_pending: null, workplace_title: null, id: e.id, date_in: isoLocal(di), date_out: dout ? isoLocal(dout) : null, comment: '', staff: 103, workplace: 0, organization: 20 });
    o.weeks[wk].work += dur; o.work_sum += dur;
  }
  const res = Object.keys(months).sort().map(k => months[k]);
  if (!res.length) res.push({ month: from.slice(0, 8) + '01', orgas: { '20-1': { orga_id: 20, company: { id: 1 }, weeks: {}, work_sum: 0 } } });
  if (state.monthExtraOrgas) Object.assign(res[0].orgas, state.monthExtraOrgas);
  return res;
}
const jwt = () => 'eyJhbGciOiJIUzI1NiJ9.' + Buffer.from(JSON.stringify({ sub: 1, n: ++state.tokenSeq })).toString('base64url') + '.sig' + state.tokenSeq;

function readBody(req) { return new Promise(r => { let b = ''; req.on('data', c => b += c); req.on('end', () => { try { r(b ? JSON.parse(b) : null); } catch { r(b); } }); }); }

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url, 'http://x');
  const p = url.pathname.replace(/^\/api/, '');
  const body = await readBody(req);
  const auth = req.headers.authorization || '';
  const tok = auth.replace(/^Bearer /, '');
  const send = (code, data, type = 'application/json') => { res.writeHead(code, { 'Content-Type': type }); res.end(data === undefined ? '' : (type === 'application/json' ? JSON.stringify(data) : String(data))); };
  if (p === '/__test/state') return send(200, { ...state, validTokens: [...state.validTokens] });
  if (p === '/__test/set') { for (const [k, v] of Object.entries(body || {})) { if (k === 'validTokens') state.validTokens = new Set(v); else state[k] = v; } return send(200, { ok: true }); }
  if (p === '/__test/clearLog') { state.log = []; return send(200, { ok: true }); }
  state.log.push({ method: req.method, path: p, query: url.search, body, auth: !!tok });
  if (req.method === 'POST' && p === '/v1/auth/login') {
    if (state.failLogin || !body || body.email !== state.email || body.password !== state.password) return send(401, { slug: 'invalid-credentials' });
    if (state.loginResponse === 'json') return send(200, { success: true, user: { id: 1 } });
    const t = jwt(); state.validTokens.add(t); return send(200, t, 'text/plain');
  }
  if (!state.validTokens.has(tok)) return send(401, { slug: 'invalid-auth-token' });
  if (req.method === 'GET' && p === '/v1/organizations') return send(200, state.orgs);
  if (req.method === 'GET' && p === '/v1/account') return send(200, state.account);
  if (req.method === 'GET' && p === '/v1/work-schedules') {
    if (state.monthStatus) return send(state.monthStatus, { slug: 'month-error' });
    if (state.monthRaw) return send(200, state.monthRaw);
    const from = url.searchParams.get('date_from'), to = url.searchParams.get('date_to');
    if (!/^\d{4}-\d\d-\d\d$/.test(from || '') || !/^\d{4}-\d\d-\d\d$/.test(to || '')) return send(422, { slug: 'invalid-date' });
    return send(200, buildRange(from, to));
  }
  if (req.method === 'GET' && p === '/v1/work-schedule/current' && state.currentStatus) return send(state.currentStatus, { slug: 'forbidden' });
  if (req.method === 'GET' && p === '/v1/work-schedule/current') {
    if (state.current && !state.current.date_out) return send(200, state.current);
    if (state.currentMode === '404') return send(404, { slug: 'not-found' });
    if (state.currentMode === 'empty') return send(200, undefined);
    return send(200, null);
  }
  let m;
  if (req.method === 'GET' && (m = p.match(/^\/v1\/organizations\/(\d+)\/staffs\/current\/projects\/(date|title)\/(.*)$/))) {
    return send(200, state.projectGroups || []);
  }
  if (req.method === 'POST' && (m = p.match(/^\/v1\/organizations\/(\d+)\/work-schedule$/))) {
    if (state.current && !state.current.date_out) return send(422, { slug: 'already-open' });
    state.current = { id: state.nextId++, date_in: body.date, date_out: null, break: 0, breaks: [], duration: 0, entries: [], workplace: 0, staff: 103, organization: Number(m[1]) };
    return send(200, state.current);
  }
  if (req.method === 'POST' && (m = p.match(/^\/v1\/organizations\/(\d+)\/work-schedule\/(\d+)\/end$/))) {
    if (!state.current || String(state.current.id) !== m[2]) return send(404, { slug: 'not-found' });
    state.current.date_out = body.date; state.current.entries = body.entries || [];
    return send(200, state.current);
  }
  if (req.method === 'PATCH' && (m = p.match(/^\/v1\/organizations\/(\d+)\/work-schedule-break\/(\d+)$/))) {
    const b = state.current && (state.current.breaks || []).find(x => String(x.id) === m[2]);
    if (!b) return send(404, {});
    b.end = body.end; state.current.break += Math.round((new Date(b.end) - new Date(b.start)) / 60000);
    return send(200, b);
  }
  if (req.method === 'POST' && /work-schedule-break$/.test(p)) {
    if (!state.current || state.current.date_out) return send(422, { slug: 'no-open-work-schedule' });
    state.current.breaks = state.current.breaks || [];
    const nb = { id: state.nextBreakId++, ...body }; state.current.breaks.push(nb); return send(200, nb);
  }
  send(404, { slug: 'unknown', path: p });
});
server.listen(PORT, () => console.log('mock lupax on', PORT));
process.on('message', (msg) => {
  if (msg.cmd === 'get') process.send({ state: { ...state, validTokens: [...state.validTokens] } });
  if (msg.cmd === 'set') { for (const [k, v] of Object.entries(msg.patch)) { if (k === 'validTokens') state.validTokens = new Set(v); else state[k] = v; } process.send({ ok: true }); }
  if (msg.cmd === 'clearLog') { state.log = []; process.send({ ok: true }); }
});
