// Turns: a message sent during a turn, stopping a turn (and a command it started), a failed model call, a turn's usage, and
// a second process on the same session. Answers spike question 4's turn half and what AcpSession's overrides are for.
import { makeRun, Acp, call, short, network, sleep } from './acp.mjs';
import { step, show } from './show.mjs';
const run = await makeRun('08');
const a = new Acp(run);
await a.init();
const s = (await a.newSession({ _meta: { yoloMode: true } })).ok;
const id = s.sessionId;
console.log('   a plain turn', short(JSON.stringify(await a.prompt(id, 'SAY hello')), 800));
console.log('   usage updates:', a.updates.filter((u) => u.params?.update?.sessionUpdate === 'usage_update').map((u) => JSON.stringify(u.params.update)));
const shell = call(run, /terminal|bash|shell|command/i, { command: `node -e "setTimeout(()=>{},30000)"` });

step('a message sent during a turn');
let from = a.updates.length;
const first = a.prompt(id, 'SLOW 12');
await sleep(1200);
const second = a.prompt(id, 'SAY steered');
console.log('   first ', short(JSON.stringify(await first), 500));
console.log('   second', short(JSON.stringify(await second), 500));
show(a, from, 200);

step('stopping a turn');
from = a.updates.length;
const slow = a.prompt(id, 'SLOW 40');
await sleep(1500);
const t = Date.now();
a.notify('session/cancel', { sessionId: id });
console.log('   ended', short(JSON.stringify(await slow), 500), Date.now() - t, 'ms after session/cancel');

step('stopping a turn that is running a command');
const cmd = a.prompt(id, `${shell}\nSAY done`, 60000);
await sleep(4000);
const t2 = Date.now();
a.notify('session/cancel', { sessionId: id });
console.log('   ended', short(JSON.stringify(await cmd), 500), Date.now() - t2, 'ms after session/cancel (was its node process left? look for one with setTimeout)');

step('a failed model call');
for (const code of [429, 500]) console.log('   FAIL', code, short(JSON.stringify(await a.prompt(id, `FAIL ${code}\nSAY recovered`, 60000)), 600));
show(a, a.updates.length - 6, 300);

step('a second process on the same session');
const b = new Acp(run, { tag: 'second' });
await b.init();
console.log('   load', short(await b.tryAsk('session/load', { sessionId: id, cwd: run.work, mcpServers: [] }, 20000), 300));
const long = a.prompt(id, 'SLOW 8');
await sleep(1000);
console.log('   second process prompt', short(JSON.stringify(await b.prompt(id, 'SAY from the second', 30000)), 400));
console.log('   first process turn', short(JSON.stringify(await long), 400));
await b.stop();

await a.stop();
console.log('   closed with a turn idle: exit', a.exit, a.killed ? '(had to be killed)' : '');
console.log('network tried:', network(run));
run.close();
process.exit(0);
