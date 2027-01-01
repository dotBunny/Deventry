import fs from 'node:fs'; import path from 'node:path'; import { makeRun, Acp, cli, short } from './acp.mjs'; import { show, step } from './show.mjs';
const run = await makeRun('03'); const W = run.work.replaceAll('\\', '/'); fs.writeFileSync(path.join(run.work, 'a.txt'), 'one\ntwo\n');
const a = new Acp(run, { tag: 'first' }); await a.init(); const { sessionId } = await a.ask('session/new', { cwd: run.work, mcpServers: [] });
const opt = (r) => JSON.stringify((r.ok ?? r).configOptions?.map((o) => o.id + '=' + o.currentValue) ?? r);
step('set model, effort, mode');
for (const [configId, value] of [['model', 'gemini-4-carbon'], ['thought_level', 'low'], ['mode', 'accept-edits']]) console.log(configId, opt(await a.tryAsk('session/set_config_option', { sessionId, configId, value })));
await a.prompt(sessionId, `CALL edit_file {"Path":"${W}/a.txt","Target":"two","Replacement":"TWO"}\nSAY first turn done`); await a.prompt(sessionId, 'SAY second turn done'); show(a, 0, 260); await a.stop();
const b = new Acp(run, { tag: 'second' }); await b.init();
step('session/list'); console.log(short(await b.tryAsk('session/list', {}), 1200));
step('session/load in a new process'); const l = await b.tryAsk('session/load', { sessionId, cwd: run.work, mcpServers: [] }); console.log(l.error ?? opt(l)); show(b, 0, 700);
step('model, effort and mode set again after the load'); for (const [configId, value] of [['model', 'gemini-4-carbon'], ['thought_level', 'low'], ['mode', 'accept-edits']]) await b.tryAsk('session/set_config_option', { sessionId, configId, value }); await b.prompt(sessionId, 'SAY after the load'); { const r = fs.readFileSync(path.join(run.logs, 'api.jsonl'), 'utf8').trim().split('\n').map(JSON.parse).filter((x) => x.body?.tools?.length).at(-1); console.log('  ', r.url.split('?')[0], JSON.stringify(r.body.generationConfig.thinkingConfig)); }
step('fork'); let n = b.updates.length; const f = await b.tryAsk('session/fork', { sessionId, cwd: run.work, mcpServers: [] }); console.log(f.error ?? [f.ok.sessionId, opt(f)]); show(b, n, 300);
step('fork from the first reply'); const ids = b.updates.filter((u) => u.params?.update?.sessionUpdate === 'agent_message_chunk').map((u) => u.params.update.messageId); console.log(ids);
const f2 = await b.tryAsk('session/fork', { sessionId, cwd: run.work, mcpServers: [], _meta: { 'jetbrains.air.fork.messageId': ids[0], jetbrains: { air: { fork: { messageId: ids[0] } } } } }); console.log(f2.error ?? f2.ok.sessionId);
if (f2.ok) { await b.prompt(f2.ok.sessionId, 'SAY in the fork'); const last = fs.readFileSync(path.join(run.logs, 'api.jsonl'), 'utf8').trim().split('\n').map(JSON.parse).filter((r) => (r.body.tools ?? []).length).at(-1); console.log('   what the fork sent the model:', last.body.contents.map((c) => c.role + ': ' + c.parts.map((p) => p.text?.replace(/\s+/g, ' ').slice(0, 60) ?? Object.keys(p)[0]).join(' | '))); }
step('resume'); n = b.updates.length; console.log(opt(await b.tryAsk('session/resume', { sessionId, cwd: run.work, mcpServers: [] }))); show(b, n, 300);
step('load one that is not there'); console.log(JSON.stringify(await b.tryAsk('session/load', { sessionId: '11111111-1111-4111-8111-111111111111', cwd: run.work, mcpServers: [] })));
await b.stop();
step('cli: conversations'); for (const x of [['conversations', 'list'], ['conversations', 'list', '--json'], ['conversations', '--help'], ['usage', '--json'], ['login', '--status'], ['models']]) { const r = cli(run, x); console.log('$ agy', x.join(' '), '->', r.code, short((r.out + r.err).trim(), 900)); }
step('files for the conversation'); const walk = (d) => fs.readdirSync(d, { withFileTypes: true }).flatMap((e) => e.isDirectory() ? walk(path.join(d, e.name)) : [path.join(d, e.name)]);
for (const x of walk(run.cli).filter((x) => !x.includes('builtin'))) console.log('  ', path.relative(run.cli, x), fs.statSync(x).size);
step('conversations clean'); const c = cli(run, ['conversations', 'clean', '--yes', sessionId]); console.log(c.code, short((c.out + c.err).trim(), 500)); console.log('left:', walk(run.cli).filter((x) => x.includes(sessionId)).map((x) => path.relative(run.cli, x)));
run.close(); process.exit(0);
