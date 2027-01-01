// Deventry's own tool for threads, as an MCP server: permissions, modes, its environment, loading, cancelling and timeouts.
// node 18-threads.mjs [quick|slow]; slow takes over three minutes, for the tool's time limit.
import fs from 'node:fs'; import path from 'node:path'; import { makeRun, Acp, short, sleep } from './acp.mjs'; import { brief, step } from './show.mjs';
const slow = process.argv[2] === 'slow'; const run = await makeRun(slow ? '18-slow' : '18'); const log = path.join(run.logs, 'send.jsonl');
const server = (env = {}, extra = {}) => ({ name: 'deventry', command: process.execPath, args: [path.join(import.meta.dirname, 'mcp-send.mjs')], env: Object.entries({ SEND_LOG: log, SPIKE_GIVEN: 'given', ...env }).map(([name, value]) => ({ name, value })), ...extra });
const eager = { antigravity: { eagerMcpServers: ['deventry'] } };
const said = (from = 0) => fs.existsSync(log) ? fs.readFileSync(log, 'utf8').trim().split('\n').slice(from).map((l) => JSON.parse(l)) : [];
const calls = () => fs.readFileSync(path.join(run.logs, 'api.jsonl'), 'utf8').trim().split('\n').map((l) => JSON.parse(l)).filter((c) => c.body?.contents);
const names = (c) => (c?.body.tools ?? []).flatMap((t) => t.functionDeclarations ?? []).map((f) => f.name).filter((n) => /mcp|deventry/.test(n));
const open = async (tag, params, args = []) => { const a = new Acp(run, { tag, args, env: { SPIKE_INHERITED: 'inherited' } }); await a.init(); const s = await a.tryAsk(params.sessionId ? 'session/load' : 'session/new', { cwd: run.work, mcpServers: [], ...params }); if (s.error) { console.log('   refused', JSON.stringify(s.error)); await a.stop(); return null; } return { a, id: params.sessionId ?? s.ok.sessionId }; };
const CALL = 'CALL mcp_deventry_send_message {"to":"Fix tests","message":"hi","toolSummary":"Hand over"}\nSAY sent';
const go = async (x, title, text = CALL, ms = 45000) => { step(title); const u = x.a.updates.length, q = x.a.requests.length, l = said().length; const t = Date.now(); const r = await x.a.prompt(x.id, text, ms); console.log(`   ${Date.now() - t} ms`, short(JSON.stringify(r), 200)); brief(x.a, u); for (const p of x.a.requests.slice(q)) console.log('   ?', short(JSON.stringify(p.params), 500)); for (const e of said(l)) console.log('   server', short(JSON.stringify(e), 260)); };
if (!slow) {
  const x = await open('new', { mcpServers: [server()], _meta: eager });
  console.log('server at the start:', said()); await go(x, 'eager, in Ask'); console.log('   tools:', names(calls().at(-1)));
  for (const mode of ['accept-edits', 'plan']) { await x.a.ask('session/set_mode', { sessionId: x.id, modeId: mode }); await go(x, 'in ' + mode); }
  await x.a.stop(); await sleep(300); console.log('\nafter agy went:', said().filter((e) => e.exit).length, 'server(s) ended');
  const n = said().length; const y = await open('load', { sessionId: x.id, mcpServers: [server()], _meta: eager }); await go(y, 'loaded, with the server given again'); console.log('   servers started:', said(n).filter((e) => e.started).length); await y.a.stop();
  const z = await open('load-without', { sessionId: x.id }); await go(z, 'loaded without it'); console.log('   tools:', names(calls().at(-1)));
  step('loaded again in the same process, with it'); console.log('  ', short(JSON.stringify(await z.a.tryAsk('session/load', { sessionId: x.id, cwd: run.work, mcpServers: [server()], _meta: eager })), 200)); await go(z, 'after that'); await z.a.stop();
  const late = await open('new-without', {}); await go(late, 'a session started without it', 'SAY ok'); await late.a.stop();
  const w = await open('load-first', { sessionId: late.id, mcpServers: [server()], _meta: eager }); await go(w, 'given it only as it loads'); await w.a.stop();
  const c = await open('cancel', { mcpServers: [server({ SEND_WAIT: '20000' })], _meta: eager }); step('stopped while the tool waits'); const l = said().length; const p = c.a.prompt(c.id, CALL); await sleep(4000); c.a.notify('session/cancel', { sessionId: c.id }); const t = Date.now(); console.log('  ', short(JSON.stringify(await p), 200), Date.now() - t, 'ms after'); await sleep(800); for (const e of said(l)) console.log('   server', short(JSON.stringify(e), 260)); await c.a.stop();
  const h = await open('steer', { mcpServers: [server({ SEND_WAIT: '6000' })], _meta: eager }); step('a message while the tool waits'); const first = h.a.prompt(h.id, CALL); await sleep(2500); const second = await h.a.prompt(h.id, 'SAY steered'); console.log('   second', short(JSON.stringify(second), 200), 'first', short(JSON.stringify(await first), 200)); brief(h.a); await h.a.stop();
} else {
  const tries = { plain: [server({ SEND_WAIT: '215000' }), eager], progress: [server({ SEND_WAIT: '215000', SEND_PROGRESS: '1' }), eager], 'timeoutSeconds on the server': [server({ SEND_WAIT: '215000' }, { timeoutSeconds: 900 }), eager], '_meta on the server': [server({ SEND_WAIT: '215000' }, { _meta: { antigravity: { timeoutSeconds: 900 } } }), eager], 'mcpServerTimeoutSeconds in _meta': [server({ SEND_WAIT: '215000' }), { antigravity: { ...eager.antigravity, mcpTimeoutSeconds: 900, timeoutSeconds: 900 } }] };
  await Promise.all(Object.entries(tries).map(async ([name, [s, _meta]], i) => { const x = await open('slow-' + i, { mcpServers: [s], _meta }); if (!x) return; const t = Date.now(); const r = await x.a.prompt(x.id, CALL, 260000); const done = x.a.updates.map((u) => u.params?.update).filter((u) => u?.sessionUpdate === 'tool_call_update' && u.rawOutput).at(-1); console.log(name, Math.round((Date.now() - t) / 1000) + ' s', short(JSON.stringify(r), 120), short(JSON.stringify(done?.rawOutput), 300)); await x.a.stop(); }));
}
run.close(); process.exit(0);
