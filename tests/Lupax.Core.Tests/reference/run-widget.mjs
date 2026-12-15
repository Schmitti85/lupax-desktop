// Führt Funktionen aus dem ORIGINAL-Scriptile-Widget (Lupax-Widget-Scriptile.js) unter Node aus,
// damit die C#-Portierung gegen das Widget verglichen werden kann. Aufruf: node run-widget.mjs <befehl.json>
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { pathToFileURL, fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const cmd = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
let src = fs.readFileSync(cmd.widget || path.join(here, 'Lupax-Widget-Scriptile.js'), 'utf8');
const baseLine = 'const API_BASE = "https://api.lupax.org/api";';
if (!src.includes(baseLine)) throw new Error('API_BASE-Zeile nicht gefunden');
src = src.replace(baseLine, 'const API_BASE = ' + JSON.stringify(cmd.base || 'http://127.0.0.1:1/api') + ';');
if (!/await main\(\);\s*$/.test(src)) throw new Error('await main(); nicht gefunden');
src = src.replace(/await main\(\);\s*$/, '');

const prelude = String.raw`
const __mem = new Map();
globalThis.FileManager = { local: () => ({ documentsDirectory: () => '/mem', cacheDirectory: () => '/mem', joinPath: (a, b) => a + '/' + b,
  fileExists: (p) => __mem.has(p), readString: (p) => __mem.get(p), writeString: (p, s) => { __mem.set(p, s); } }) };
globalThis.Color = class { constructor(h, a) { this.hex = h; this.alpha = a; } static dynamic(a) { return a; } };
globalThis.Size = class { constructor(w, h) { this.width = w; this.height = h; } };
globalThis.Font = new Proxy({}, { get: () => () => ({}) });
globalThis.Request = class {
  constructor(url) { this.url = url; this.method = 'GET'; this.headers = {}; this.body = undefined; this.timeoutInterval = 60; }
  async loadString() {
    const r = await fetch(this.url, { method: this.method, headers: this.headers, body: this.body });
    this.response = { statusCode: r.status };
    return await r.text();
  }
};
`;

const epilogue = String.raw`
const __cmd = JSON.parse(process.env.__LUPAX_CMD);
const __creds = { email: __cmd.email || 'chris@example.org', password: __cmd.password || 'geheim123', token: '', orgId: __cmd.orgId || '' };
let __out;
if (__cmd.now) { const __fixed = __cmd.now; const __RealDate = Date; Date.now = () => __fixed; }
if (__cmd.cmd === 'toggle') { const t = await toggle(__creds); __out = { msg: t.msg, stampedIn: t.status ? t.status.stampedIn : null }; }
else if (__cmd.cmd === 'normalizeWeek') { __out = normalizeWeek(__cmd.data, __cmd.orgId, __cmd.from, __cmd.to, __cmd.now); }
else if (__cmd.cmd === 'weekRows') { __out = weekRows(__cmd.week, __cmd.status || null, __cmd.now); }
else if (__cmd.cmd === 'overtime') { __out = overtimeText(__cmd.account, __cmd.org || null); }
else if (__cmd.cmd === 'normalizeCurrent') { const s = normalizeCurrent(__cmd.ws); __out = s; }
else if (__cmd.cmd === 'lupaxDate') { __out = lupaxDate(new Date(__cmd.now)); }
else if (__cmd.cmd === 'webClockInBody') {
  // Referenz: Lupax-Web-App, Dialog „Arbeit starten“ -> getWorkScheduleEntryData() + WorkScheduleService.create():
  // { verify:"app", date: be(start), date_ref: be(dateRef), comment, entry: {id, work_schedule, end, project, qualification, duration, type}, workplace, company }
  // be() formatiert "YYYY-MM-DDTHH:mm:ssZ" (lokale Zeit mit Offset) – entspricht lupaxDate() des Widgets.
  const n = { id: undefined, organization: __cmd.org, work_schedule: undefined, start: new Date(__cmd.start), end: undefined, comment: '', project: undefined, qualification: undefined, duration: 0 || undefined, type: 'working', workplace: undefined };
  const { organization: r, start: s, comment: l, workplace: o, ...c } = n;
  __out = { path: '/v1/organizations/' + r + '/work-schedule', body: JSON.parse(JSON.stringify({ verify: 'app', date: lupaxDate(s), date_ref: lupaxDate(new Date(__cmd.ref)), comment: l, entry: c, workplace: o, company: __cmd.company })) };
}
else if (__cmd.cmd === 'webBreakBody') {
  // Referenz: Lupax-Web-App, Dialog „Pause starten/beenden“ -> getWorkScheduleBreakData() + axios (JSON.stringify, Date.toJSON).
  // Uhrzeiten stammen aus Formularfeldern HH:MM (Sekunden 0). Beim Beenden ist end = new Date() (HomePage.endBreak).
  const pr = __cmd.props; const now = new Date(__cmd.now);
  const minute = (d) => { const x = new Date(d); x.setSeconds(0, 0); return x; };
  const startDate = pr.start ? minute(new Date(pr.start)) : minute(now);
  const endDate = pr.type === 'endBreak' ? minute(now) : null;
  __out = JSON.parse(JSON.stringify({ id: pr.id, organization: pr.organization, ws: pr.workSchedule, start: startDate, end: endDate || undefined }));
}
process.stdout.write('@@RESULT@@' + JSON.stringify(__out === undefined ? null : __out));
`;

const tmp = path.join(os.tmpdir(), 'lupax-ref-' + process.pid + '-' + Date.now() + '.mjs');
fs.writeFileSync(tmp, prelude + '\n' + src + '\n' + epilogue);
process.env.__LUPAX_CMD = JSON.stringify(cmd);
try { await import(pathToFileURL(tmp).href); } finally { try { fs.unlinkSync(tmp); } catch {} }
