// Whether a running session can say the plan's limits itself (/usage over ACP), so Deventry needn't start a second agy
// for them: what it answers, whether it asks a model, and whether it stays in the conversation.
import fs from 'node:fs'; import path from 'node:path';
import { makeRun, cli, Acp, short, sleep } from './acp.mjs'; import { step } from './show.mjs';
const run = await makeRun('20');
const api = path.join(run.logs, 'api.jsonl');
const calls = () => fs.existsSync(api) ? fs.readFileSync(api, 'utf8').trim().split('\n').filter(Boolean).map((l) => JSON.parse(l)).filter((r) => /generateContent/i.test(r.url)) : [];
const a = new Acp(run); await a.init();
const s = (await a.ask('session/new', { cwd: run.work, mcpServers: [] })).sessionId; await sleep(1500);
step('the commands it offers');
const offered = a.updates.map((u) => u.params?.update).filter((u) => u?.sessionUpdate === 'available_commands_update').flatMap((u) => u.availableCommands.map((c) => c.name));
console.log('  ', offered.join(', '));
const ask = async (text) => {
  const [from, before, t] = [a.updates.length, calls().length, Date.now()];
  const r = await a.prompt(s, text, 20000); await sleep(300);
  console.log(`   ${text} -> ${short(JSON.stringify(r), 700)} (${Date.now() - t} ms, ${calls().length - before} model calls)`);
  for (const u of a.updates.slice(from)) console.log('     ', short(JSON.stringify(u.params?.update ?? u.params), 900));
};
step('before any turn'); await ask('/usage'); await ask('/usage --json');
step('after one'); await ask('SAY hello'); await ask('/usage');
step('what the model is sent next'); await ask('SAY again');
console.log('   ', short(JSON.stringify(calls().at(-1)?.body?.contents?.map((c) => [c.role, c.parts?.map((p) => p.text ?? Object.keys(p)).join('|').slice(-160)])), 1500));
step('agy usage --json beside the running session'); const r = cli(run, ['usage', '--json'], { timeout: 20000 }); console.log('  ', r.code, short((r.out + r.err).trim(), 400));
step('while a turn runs'); const slow = a.prompt(s, 'SLOW 20', 30000); await sleep(1200); await ask('/usage'); console.log('   the turn:', JSON.stringify(await slow));
await a.stop(); run.close();
const net = path.join(run.logs, 'network.log'); console.log('NETWORK', fs.existsSync(net) ? [...new Set(fs.readFileSync(net, 'utf8').trim().split('\n').map((l) => l.replace(/^\S+ /, '')))] : 'nothing');
process.exit(0);
