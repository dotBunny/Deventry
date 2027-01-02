// Sessions: the list, what's kept on disk and where, loading in a new process (what's replayed, with which ids, and whether the
// model, effort and mode survive), resuming, the extension fork and rewind methods, and what `grok sessions delete` leaves.
// Answers spike question 5.
import path from 'node:path';
import { makeRun, Acp, cli, short, walk, network } from './acp.mjs';
import { step, brief } from './show.mjs';
const run = await makeRun('05');
const files = () => walk(path.join(run.grokHome, 'sessions')).map((f) => path.relative(run.grokHome, f));

step('a session with two turns');
const a = new Acp(run);
await a.init();
const n = (await a.newSession()).ok;
const id = n.sessionId;
console.log('   session', id, 'models', short(n.models ?? n.configOptions, 700));
console.log('   ', short(JSON.stringify(await a.prompt(id, 'SAY one')), 200), short(JSON.stringify(await a.prompt(id, 'SAY two')), 200));
console.log('   session/list', short(await a.tryAsk('session/list', { cwd: run.work }, 10000), 1200));
const configId = n.configOptions?.find((o) => o.category === 'thought_level' || o.id === 'reasoning_effort')?.id ?? 'reasoning_effort';
console.log('   set effort', short(await a.tryAsk('session/set_config_option', { sessionId: id, configId, value: { value: 'low' } }, 10000), 400));
console.log('   set mode', short(await a.tryAsk('session/set_mode', { sessionId: id, modeId: n.modes?.availableModes?.at(-1)?.id }, 10000), 300));
await a.stop();
console.log('   on disk:', files());
console.log('   $ grok sessions list', short((cli(run, ['sessions', 'list']).out), 800));

step('loaded in a new process');
const b = new Acp(run, { tag: 'load' });
await b.init();
const l = await b.tryAsk('session/load', { sessionId: id, cwd: run.work, mcpServers: [] }, 30000);
console.log('   session/load', short(l, 1200));
console.log('   replayed', b.kinds().length, 'updates:', [...new Set(b.kinds())].join(', '));
brief(b);
console.log('   a turn after the load', short(JSON.stringify(await b.prompt(id, 'SAY three')), 200));

step('resumed');
const r = await b.tryAsk('session/resume', { sessionId: id, cwd: run.work, mcpServers: [] }, 30000);
console.log('   session/resume', short(r, 600));

step('forked, and rewound');
for (const m of ['x.ai/session/fork', 'x.ai/rewind/list', 'x.ai/rewind/points', 'x.ai/rewind/to', 'x.ai/session/rename', 'session/fork']) {
  console.log('   ', m, short(await b.tryAsk(m, { sessionId: id, cwd: run.work }, 10000), 500));
}
await b.stop();

step('deleted');
console.log('   $ grok sessions delete', short(JSON.stringify(cli(run, ['sessions', 'delete', id])), 600));
console.log('   left on disk:', files());
console.log('   $ grok sessions list', short((cli(run, ['sessions', 'list']).out), 800));
console.log('network tried:', network(run));
run.close();
process.exit(0);
