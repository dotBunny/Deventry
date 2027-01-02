// Starts grok in a throwaway home, on a fake model server, and speaks ACP to it. Nothing here touches the real ~/.grok or the
// real account: every variable that names a home points at the throwaway one, the model is a custom one on 127.0.0.1, the API key
// is made up, and a proxy refuses and logs every other connection.
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { startMock } from './mock-chat.mjs';
import { startDenyProxy } from './deny-proxy.mjs';

const win = process.platform === 'win32';
export const ROOT = path.resolve(process.env.SPIKE_ROOT ?? path.join(os.tmpdir(), 'deventry-grok-spike'));
export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// The program Deventry's installer put in place (or any other copy): set GROK to its path, else the first one on PATH.
function findGrok() {
  if (process.env.GROK) return path.resolve(process.env.GROK);
  const r = spawnSync(win ? 'where' : 'which', ['grok'], { encoding: 'utf8' });
  const first = r.status === 0 ? r.stdout.split(/\r?\n/).find(Boolean) : null;
  if (!first) throw new Error('grok not found: set GROK to the path of the grok program (the one Deventry installed)');
  return first;
}
export const GROK = findGrok();

const configToml = (port, extra) => `[cli]
auto_update = false

[features]
telemetry = false

[models]
default = "spike"

[model.spike]
model = "spike-model"
name = "Spike"
base_url = "http://127.0.0.1:${port}/v1"
env_key = "XAI_API_KEY"
api_backend = "chat_completions"
context_window = 128000
${extra}`;

function baseEnv(home, proxy) {
  const grokHome = path.join(home, '.grok'), tmp = path.join(home, 'tmp');
  const common = {
    HOME: home, GROK_HOME: grokHome, GROK_TELEMETRY_ENABLED: 'false', NO_COLOR: '1',
    HTTPS_PROXY: `http://127.0.0.1:${proxy}`, HTTP_PROXY: `http://127.0.0.1:${proxy}`, ALL_PROXY: `http://127.0.0.1:${proxy}`, NO_PROXY: '127.0.0.1,localhost',
  };
  if (win) {
    const sys = process.env.SystemRoot;
    return {
      ...common, SystemRoot: sys, windir: sys, SystemDrive: 'C:', ComSpec: path.join(sys, 'System32', 'cmd.exe'), PATHEXT: '.COM;.EXE;.BAT;.CMD',
      OS: 'Windows_NT', PROCESSOR_ARCHITECTURE: process.env.PROCESSOR_ARCHITECTURE ?? 'AMD64', NUMBER_OF_PROCESSORS: '4',
      ProgramFiles: process.env.ProgramFiles, ProgramData: path.join(home, 'ProgramData'),
      PATH: [path.join(sys, 'System32'), sys, path.join(sys, 'System32', 'WindowsPowerShell', 'v1.0'), path.dirname(process.execPath), 'C:\\Program Files\\Git\\cmd'].join(';'),
      USERPROFILE: home, LOCALAPPDATA: path.join(home, 'AppData', 'Local'), APPDATA: path.join(home, 'AppData', 'Roaming'),
      TEMP: tmp, TMP: tmp, USERNAME: 'spike',
    };
  }
  return { ...common, USER: 'spike', SHELL: '/bin/sh', LANG: 'C.UTF-8', TMPDIR: tmp, PATH: ['/usr/bin', '/bin', '/usr/local/bin', path.dirname(process.execPath)].join(':'), XDG_CONFIG_HOME: path.join(home, '.config'), XDG_DATA_HOME: path.join(home, '.local', 'share') };
}

export async function makeRun(name, { apiKey = 'xai-mock-key', signedOut = false, toml = '' } = {}) {
  const dir = path.join(ROOT, 'runs', name);
  fs.rmSync(dir, { recursive: true, force: true });
  const home = path.join(dir, 'home'), work = path.join(dir, 'work'), logs = path.join(dir, 'logs');
  for (const d of [home, work, logs, path.join(home, '.grok'), path.join(home, 'tmp'), path.join(home, 'AppData', 'Local'), path.join(home, 'AppData', 'Roaming')]) fs.mkdirSync(d, { recursive: true });
  const mock = await startMock(path.join(logs, 'api.jsonl'));
  const proxy = await startDenyProxy(path.join(logs, 'network.log'));
  fs.writeFileSync(path.join(home, '.grok', 'config.toml'), configToml(mock.port, toml));
  const env = { ...baseEnv(home, proxy.port), ...(signedOut ? {} : { XAI_API_KEY: apiKey }) };
  spawnSync('git', ['init', '-q'], { cwd: work, env, windowsHide: true });
  return { dir, home, work, logs, grokHome: path.join(home, '.grok'), env, mock, proxy, close() { mock.close(); proxy.close(); } };
}

export function cli(run, args, { timeout = 30000, env = {}, input = '' } = {}) {
  const r = spawnSync(GROK, args, { cwd: run.work, env: { ...run.env, ...env }, encoding: 'utf8', timeout, input, windowsHide: true });
  return { code: r.status, signal: r.signal, out: r.stdout, err: r.stderr };
}

// `pre` goes before the agent command, `agentArgs` between it and the mode (the docs put agent options there, and say stdio takes none).
export class Acp {
  constructor(run, { pre = ['--no-auto-update'], agentArgs = [], env = {}, tag = 'acp', onPermission } = {}) {
    this.run = run; this.tag = tag; this.next = 1; this.waiting = new Map(); this.updates = []; this.requests = [];
    this.onPermission = onPermission ?? ((p) => p.options.find((o) => o.kind === 'allow_once')?.optionId);
    this.onElicit = null;
    this.file = path.join(run.logs, tag + '.jsonl');
    this.child = spawn(GROK, [...pre, 'agent', ...agentArgs, 'stdio'], { cwd: run.work, env: { ...run.env, ...env }, windowsHide: true });
    this.pid = this.child.pid;
    this.exited = new Promise((r) => this.child.on('exit', (code, sig) => { this.exit = { code, sig }; for (const w of this.waiting.values()) w.no(new Error('exited ' + code)); r(this.exit); }));
    this.child.on('error', (e) => { this.exit = { code: null, sig: String(e.message) }; });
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
    return this.ask('initialize', { protocolVersion: 1, clientInfo: { name: 'spike', version: '0' }, clientCapabilities: { fs: { readTextFile: false, writeTextFile: false }, terminal: false, ...extra } });
  }
  newSession(params = {}) { return this.tryAsk('session/new', { cwd: this.run.work, mcpServers: [], ...params }, 30000); }
  prompt(sessionId, text, ms = 45000) { return this.tryAsk('session/prompt', { sessionId, prompt: typeof text === 'string' ? [{ type: 'text', text }] : text }, ms); }
  kinds(from = 0) { return this.updates.slice(from).map((u) => u.params?.update?.sessionUpdate ?? u.method); }
  async stop() { if (this.exit) return; this.child.stdin.end(); await Promise.race([this.exited, sleep(4000)]); if (!this.exit) { this.child.kill(); await this.exited; this.killed = true; } }
}

// The tools grok offered the model, from the fake server's log of its first request that had any: run one prompt before asking.
export function tools(run) {
  const f = path.join(run.logs, 'api.jsonl');
  if (!fs.existsSync(f)) return [];
  for (const l of fs.readFileSync(f, 'utf8').trim().split('\n')) {
    const t = JSON.parse(l).body?.tools;
    if (Array.isArray(t) && t.length) return t.map((x) => x.function ?? x);
  }
  return [];
}

// A CALL line for the first tool whose name matches, with each value put in the first argument whose name fits.
export function call(run, nameRe, values) {
  const t = tools(run).find((x) => nameRe.test(x.name));
  if (!t) throw new Error(`no tool matching ${nameRe} in: ${tools(run).map((x) => x.name).join(', ') || 'none seen'}`);
  const props = Object.keys(t.parameters?.properties ?? {}), args = {};
  for (const [re, v] of [[/path|file/i, values.path], [/content|text|new_string|replacement|new/i, values.content], [/old|target|search/i, values.old], [/command|cmd/i, values.command], [/query|pattern/i, values.query], [/prompt|description/i, values.prompt]]) {
    const k = props.find((p) => re.test(p) && !(p in args));
    if (k && v !== undefined) args[k] = v;
  }
  return `CALL ${t.name} ${JSON.stringify(args)}`;
}

export const walk = (d) => fs.existsSync(d) ? fs.readdirSync(d, { withFileTypes: true }).flatMap((e) => e.isDirectory() ? walk(path.join(d, e.name)) : [path.join(d, e.name)]) : [];
export const network = (run) => { const f = path.join(run.logs, 'network.log'); return fs.existsSync(f) ? [...new Set(fs.readFileSync(f, 'utf8').trim().split('\n').map((l) => l.replace(/^\S+ /, '')))] : 'nothing'; };
export const short = (o, n = 1500) => { const s = typeof o === 'string' ? o : JSON.stringify(o, null, 1); return s.length > n ? s.slice(0, n) + ` …(${s.length})` : s; };
