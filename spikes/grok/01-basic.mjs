// The handshake and one turn: initialize (capabilities, auth methods, extension methods), session/new (modes, models, config
// options), a prompt, and what reached the fake model server. Answers spike questions 1 and 2.
import fs from 'node:fs';
import path from 'node:path';
import { makeRun, Acp, short, tools, network } from './acp.mjs';
import { step, show } from './show.mjs';
const run = await makeRun('01');
const t0 = Date.now();
const a = new Acp(run);
try {
  step('initialize');
  console.log(short(await a.init(), 5000), Date.now() - t0, 'ms');
  step('session/new');
  const s = await a.newSession();
  console.log(short(s, 6000), Date.now() - t0, 'ms');
  if (s.ok) {
    step('a prompt');
    console.log(short(await a.prompt(s.ok.sessionId, 'PING hello')));
    show(a);
    step('the tools offered to the model');
    for (const t of tools(run)) console.log('   ', t.name, Object.keys(t.parameters?.properties ?? {}).join(', '));
    step('the extension methods, asked for one by one (an unknown one says so)');
    for (const m of ['x.ai/prompt_history', 'session/list', 'x.ai/session/fork']) console.log('   ', m, short(await a.tryAsk(m, { sessionId: s.ok.sessionId, cwd: run.work }, 10000), 600));
  }
} catch (e) { console.log('FAILED', e.message, e.rpc ?? ''); }
await a.stop(); console.log('exit', a.exit, a.killed ? 'killed' : '');
run.close();
const api = path.join(run.logs, 'api.jsonl');
if (fs.existsSync(api)) for (const l of fs.readFileSync(api, 'utf8').trim().split('\n')) { const r = JSON.parse(l); console.log('API', r.method, r.url, r.headers?.authorization); }
console.log('NETWORK', network(run));
process.exit(0);
