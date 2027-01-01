// Starts agy in a throwaway home, on the fake Gemini API, and speaks ACP to it.
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { startMock } from './mock-gemini.mjs';
import { startDenyProxy } from './deny-proxy.mjs';

export const ROOT = path.resolve(process.env.SPIKE_ROOT ?? path.join(process.env.LOCALAPPDATA, 'Temp', 'deventry-agy-spike'));
export const AGY = process.env.AGY ?? path.join(ROOT, 'bin', 'agy.exe');
export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

export async function makeRun(name, { settings = {}, apiKey = 'AIza-mock-key', signedOut = false } = {}) {
  const dir = path.join(ROOT, 'runs', name);
  fs.rmSync(dir, { recursive: true, force: true });
  const home = path.join(dir, 'home'), work = path.join(dir, 'work'), logs = path.join(dir, 'logs');
  for (const d of [home, work, logs, path.join(home, 'AppData/Local/Temp'), path.join(home, 'AppData/Roaming')]) fs.mkdirSync(d, { recursive: true });
  const mock = await startMock(path.join(logs, 'api.jsonl'));
  const proxy = await startDenyProxy(path.join(logs, 'network.log'));
  const cli = path.join(home, '.gemini', 'antigravity-cli');
  fs.mkdirSync(cli, { recursive: true });
  fs.writeFileSync(path.join(cli, 'settings.json'), JSON.stringify(signedOut ? settings : { modelProvider: 'gemini', ...settings }, null, 2));
  const sys = process.env.SystemRoot;
  const env = {
    SystemRoot: sys, windir: sys, SystemDrive: 'C:', ComSpec: path.join(sys, 'System32', 'cmd.exe'), PATHEXT: '.COM;.EXE;.BAT;.CMD',
    OS: 'Windows_NT', PROCESSOR_ARCHITECTURE: 'AMD64', NUMBER_OF_PROCESSORS: '4',
    ProgramFiles: process.env.ProgramFiles, ProgramData: path.join(home, 'ProgramData'),
    PATH: [path.join(sys, 'System32'), sys, path.join(sys, 'System32', 'WindowsPowerShell', 'v1.0'), path.dirname(process.execPath), 'C:\\Program Files\\Git\\cmd'].join(';'),
    USERPROFILE: home, HOME: home, LOCALAPPDATA: path.join(home, 'AppData', 'Local'), APPDATA: path.join(home, 'AppData', 'Roaming'),
    TEMP: path.join(home, 'AppData', 'Local', 'Temp'), TMP: path.join(home, 'AppData', 'Local', 'Temp'), USERNAME: 'spike',
    HTTPS_PROXY: `http://127.0.0.1:${proxy.port}`, HTTP_PROXY: `http://127.0.0.1:${proxy.port}`, NO_PROXY: '127.0.0.1,localhost',
    AGY_CLI_DISABLE_AUTO_UPDATE: 'true', AGY_CLI_FORCE_FILE_TOKEN_STORAGE: '1', AGY_ACP_FORCE_FILE_STORAGE: '1',
    ...(signedOut ? {} : { GEMINI_API_KEY: apiKey, GOOGLE_GEMINI_BASE_URL: `http://127.0.0.1:${mock.port}` }),
  };
  return { dir, home, work, logs, cli, env, mock, proxy, close() { mock.close(); proxy.close(); } };
}

export function cli(run, args, { timeout = 30000, env = {}, input = '' } = {}) {
  const r = spawnSync(AGY, args, { cwd: run.work, env: { ...run.env, ...env }, encoding: 'utf8', timeout, input, windowsHide: true });
  return { code: r.status, signal: r.signal, out: r.stdout, err: r.stderr };
}

export class Acp {
  constructor(run, { args = [], env = {}, tag = 'acp', onPermission } = {}) {
    this.run = run; this.tag = tag; this.next = 1; this.waiting = new Map(); this.updates = []; this.requests = [];
    this.onPermission = onPermission ?? ((p) => p.options.find((o) => o.kind === 'allow_once')?.optionId);
    this.onElicit = null;
    this.file = path.join(run.logs, tag + '.jsonl');
    this.child = spawn(AGY, ['acp', '--disable-telemetry', ...args], { cwd: run.work, env: { ...run.env, ...env }, windowsHide: true });
    this.pid = this.child.pid;
    this.exited = new Promise((r) => this.child.on('exit', (code, sig) => { this.exit = { code, sig }; for (const w of this.waiting.values()) w.no(new Error('exited ' + code)); r(this.exit); }));
    this.child.stderr.on('data', (d) => fs.appendFileSync(path.join(run.logs, tag + '.stderr.txt'), d));
    this.child.stdin.on('error', () => {});
    let buf = '';
    this.child.stdout.setEncoding('utf8');
    this.child.stdout.on('data', (d) => { buf += d; let i; while ((i = buf.indexOf('\n')) >= 0) { const l = buf.slice(0, i).trim(); buf = buf.slice(i + 1); if (l) this.line(l); } });
  }
  log(dir, m) { fs.appendFileSync(this.file, JSON.stringify({ t: Date.now(), dir, m }) + '\n'); }
  write(m) { this.log('>', m); this.child.stdin.write(JSON.stringify(m) + '\n'); }
  line(l) {
    let m; try { m = JSON.parse(l); } catch { this.log('<raw', l); return; }
    this.log('<', m);
    if (m.method && m.id !== undefined) { this.requests.push(m); void this.answer(m); }
    else if (m.method) this.updates.push({ t: Date.now(), ...m });
    else { const w = this.waiting.get(m.id); if (w) { this.waiting.delete(m.id); m.error ? w.no(Object.assign(new Error(m.error.message), { rpc: m.error })) : w.yes(m.result); } }
  }
  async answer(m) {
    if (m.method === 'session/request_permission') {
      const id = await this.onPermission(m.params);
      if (id === null) return;
      this.write({ jsonrpc: '2.0', id: m.id, result: { outcome: id ? { outcome: 'selected', optionId: id } : { outcome: 'cancelled' } } });
    } else if (m.method === 'elicitation/create' && this.onElicit) this.write({ jsonrpc: '2.0', id: m.id, result: await this.onElicit(m.params) });
    else this.write({ jsonrpc: '2.0', id: m.id, error: { code: -32601, message: 'not supported by the spike' } });
  }
  send(method, params) {
    const id = this.next++;
    const p = new Promise((yes, no) => this.waiting.set(id, { yes, no }));
    p.catch(() => {});
    this.write({ jsonrpc: '2.0', id, method, params });
    return p;
  }
  async ask(method, params, ms = 30000) {
    return Promise.race([this.send(method, params), sleep(ms).then(() => { throw new Error(`${method}: no answer in ${ms} ms`); })]);
  }
  async tryAsk(method, params, ms) { try { return { ok: await this.ask(method, params, ms) }; } catch (e) { return { error: e.rpc ?? e.message }; } }
  notify(method, params) { this.write({ jsonrpc: '2.0', method, params }); }
  init(extra = {}) {
    return this.ask('initialize', { protocolVersion: 1, clientInfo: { name: 'spike', version: '0' }, clientCapabilities: { fs: { readTextFile: false, writeTextFile: false }, terminal: false, elicitation: { form: {} }, ...extra } });
  }
  prompt(sessionId, text, ms = 45000) { return this.tryAsk('session/prompt', { sessionId, prompt: typeof text === 'string' ? [{ type: 'text', text }] : text }, ms); }
  kinds(from = 0) { return this.updates.slice(from).map((u) => u.params?.update?.sessionUpdate ?? u.method); }
  async stop() { if (this.exit) return; this.child.stdin.end(); await Promise.race([this.exited, sleep(4000)]); if (!this.exit) { this.child.kill(); await this.exited; this.killed = true; } }
}
export const short = (o, n = 1500) => { const s = typeof o === 'string' ? o : JSON.stringify(o, null, 1); return s.length > n ? s.slice(0, n) + ` …(${s.length})` : s; };
