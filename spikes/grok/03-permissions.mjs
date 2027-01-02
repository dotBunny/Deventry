// Permissions: for each mode the session offers (and yoloMode and autoMode on session/new), a file write and a command: whether it
// asked, what the request and its options look like, whether the call ran, and what Plan mode does. Answers spike question 3.
import fs from 'node:fs';
import path from 'node:path';
import { makeRun, Acp, call, short, network } from './acp.mjs';
import { step, brief } from './show.mjs';
const run = await makeRun('03');
const target = path.join(run.work, 'f.txt');
const W = target.replaceAll('\\', '/');

// Learn the tools' names and argument names from one prompt.
const probe = new Acp(run, { tag: 'probe' });
await probe.init();
const ps = await probe.newSession();
await probe.prompt(ps.ok.sessionId, 'PING');
const modes = ps.ok.modes?.availableModes?.map((m) => m.id) ?? [];
console.log('modes offered:', modes, 'current:', ps.ok.modes?.currentModeId);
await probe.stop();
const write = call(run, /edit|write|replace/i, { path: W, content: 'x', old: '' });
const shell = call(run, /terminal|bash|shell|command/i, { command: 'echo spike-ran' });
console.log(write, '\n' + shell);

async function one(title, { mode, meta, answer }) {
  step(title);
  fs.rmSync(target, { force: true });
  const a = new Acp(run, { tag: title.replace(/\W+/g, '-'), onPermission: answer });
  await a.init();
  const s = await a.newSession(meta ? { _meta: meta } : {});
  if (mode) console.log('   set_mode', JSON.stringify(await a.tryAsk('session/set_mode', { sessionId: s.ok.sessionId, modeId: mode }, 10000)));
  const t = Date.now();
  const r = await a.prompt(s.ok.sessionId, `${write}\n${shell}\nSAY done`);
  console.log('   turn', short(JSON.stringify(r), 300), Date.now() - t, 'ms; file written:', fs.existsSync(target), '; asked', a.requests.length, 'times');
  for (const q of a.requests) console.log('   asked:', short(JSON.stringify(q.params), 700));
  brief(a);
  await a.stop();
}

for (const mode of modes) await one('mode ' + mode, { mode });
await one('yoloMode', { meta: { yoloMode: true } });
await one('autoMode', { meta: { autoMode: true } });
await one('denied', { answer: (p) => p.options.find((o) => /reject|deny/.test(o.kind))?.optionId ?? 'deny' });
await one('allow always', { answer: (p) => p.options.find((o) => o.kind === 'allow_always')?.optionId ?? p.options[0]?.optionId });
console.log('\nnetwork tried:', network(run));
run.close();
process.exit(0);
