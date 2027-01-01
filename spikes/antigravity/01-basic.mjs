import fs from 'node:fs'; import path from 'node:path';
import { makeRun, cli, Acp, short } from './acp.mjs';
const run = await makeRun('01');
console.log('version', cli(run, ['--version']));
console.log('acp help', short(cli(run, ['acp', '--help']).out, 3500));
const t0 = Date.now();
const a = new Acp(run);
try {
  console.log('initialize', short(await a.init(), 4000), Date.now() - t0, 'ms');
  const s = await a.tryAsk('session/new', { cwd: run.work, mcpServers: [] });
  console.log('session/new', short(s, 5000), Date.now() - t0, 'ms');
  if (s.ok) {
    console.log('prompt', short(await a.prompt(s.ok.sessionId, 'PING hello')));
    for (const u of a.updates) console.log(' ', short(JSON.stringify(u.params), 500));
  }
} catch (e) { console.log('FAILED', e.message, e.rpc ?? ''); }
await a.stop(); console.log('exit', a.exit, a.killed ? 'killed' : '');
run.close();
const api = path.join(run.logs, 'api.jsonl');
if (fs.existsSync(api)) for (const l of fs.readFileSync(api, 'utf8').trim().split('\n')) { const r = JSON.parse(l); console.log('API', r.method, r.url); }
console.log('NETWORK', fs.existsSync(path.join(run.logs, 'network.log')) ? fs.readFileSync(path.join(run.logs, 'network.log'), 'utf8') : 'nothing');
process.exit(0);
