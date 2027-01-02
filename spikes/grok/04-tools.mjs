// Tool calls: the name, title, kind, input, output and content (a diff, or the whole file) of each tool grok has, in always-approve
// so nothing waits, and whether calls made together arrive together. Answers spike question 4.
import fs from 'node:fs';
import path from 'node:path';
import { makeRun, Acp, call, tools, short, network } from './acp.mjs';
import { step, brief } from './show.mjs';
const run = await makeRun('04');
const W = run.work.replaceAll('\\', '/');
fs.writeFileSync(path.join(run.work, 'a.txt'), 'one\ntwo\nthree\n');
fs.writeFileSync(path.join(run.work, 'AGENTS.md'), 'The spike project.\n');

const a = new Acp(run, { pre: ['--no-auto-update'], agentArgs: ['--always-approve'] });
await a.init();
const s = (await a.newSession({ _meta: { yoloMode: true } })).ok;
await a.prompt(s.sessionId, 'PING');
console.log('tools:', tools(run).map((t) => t.name).join(', '));

const steps = [
  ['read', /read/i, { path: `${W}/a.txt` }],
  ['write a new file', /write|create/i, { path: `${W}/b.txt`, content: 'hello\n' }],
  ['edit', /replace|edit/i, { path: `${W}/a.txt`, old: 'two', content: 'TWO' }],
  ['shell', /terminal|bash|shell|command/i, { command: 'echo spike-ran' }],
  ['search', /grep|search/i, { query: 'TWO' }],
  ['list', /list|glob|dir/i, { path: W }],
  ['todos', /todo|task|plan/i, { content: 'a step' }],
  ['web', /web/i, { query: 'spike' }],
  ['a subagent', /agent/i, { prompt: 'SAY from the subagent' }],
];
for (const [title, re, values] of steps) {
  step(title);
  let line; try { line = call(run, re, values); } catch (e) { console.log('   ', e.message); continue; }
  const from = a.updates.length;
  console.log('   ', line);
  console.log('   turn', short(JSON.stringify(await a.prompt(s.sessionId, `${line}\nSAY done`, 60000)), 300));
  brief(a, from);
}
step('two calls in one reply');
try {
  const from = a.updates.length;
  const two = `${call(run, /read/i, { path: `${W}/a.txt` })}\n${call(run, /list|glob|dir/i, { path: W })}\nPARALLEL\nSAY done`;
  console.log('   turn', short(JSON.stringify(await a.prompt(s.sessionId, two, 60000)), 300));
  brief(a, from);
} catch (e) { console.log('   ', e.message); }
console.log('   a.txt now:', JSON.stringify(fs.readFileSync(path.join(run.work, 'a.txt'), 'utf8')), '; files:', fs.readdirSync(run.work));
await a.stop();
console.log('network tried:', network(run));
run.close();
process.exit(0);
