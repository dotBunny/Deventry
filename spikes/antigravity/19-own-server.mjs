// Deventry's own MCP server where something's in the way: Plan mode, a helper that's missing or ends, and a server of the project's with its name.
// node 19-own-server.mjs
import fs from 'node:fs'; import path from 'node:path'; import { makeRun, Acp, short } from './acp.mjs'; import { brief, step } from './show.mjs';
const run = await makeRun('19'); const mcp = path.join(import.meta.dirname, 'mcp-send.mjs');
const log = (n) => path.join(run.logs, n + '.jsonl'); const said = (n) => fs.existsSync(log(n)) ? fs.readFileSync(log(n), 'utf8').trim().split('\n').map(JSON.parse).map((e) => e.got ?? Object.keys(e).filter((k) => !['t', 'pid'].includes(k)).join()) : ['none'];
const server = (name, command = process.execPath) => ({ name: 'deventry', command, args: [mcp], env: [{ name: 'SEND_LOG', value: log(name) }] });
const eager = { antigravity: { eagerMcpServers: ['deventry'] } };
const calls = () => fs.readFileSync(path.join(run.logs, 'api.jsonl'), 'utf8').trim().split('\n').map((l) => JSON.parse(l)).filter((c) => c.body?.contents);
const names = (c) => (c?.body.tools ?? []).flatMap((t) => t.functionDeclarations ?? []).map((f) => f.name).filter((n) => /mcp|deventry/.test(n));
const CALL = 'go\nCALL mcp_deventry_send_message {"to":"Fix tests","message":"hi","toolSummary":"Hand over"}\nSAY sent';
const go = async (title, servers, { mode, setup, args } = {}) => { step(title); setup?.(); const a = new Acp(run, { tag: title.replace(/\W+/g, '-'), args }); await a.init(); const t = Date.now(); const s = await a.tryAsk('session/new', { cwd: run.work, mcpServers: servers, _meta: eager }); console.log('   session/new', Date.now() - t, 'ms', s.error ? JSON.stringify(s.error) : 'ok'); if (s.ok) { if (mode) await a.ask('session/set_mode', { sessionId: s.ok.sessionId, modeId: mode }); const r = await a.prompt(s.ok.sessionId, CALL, 30000); console.log('  ', short(JSON.stringify(r), 160)); brief(a); for (const p of a.requests) console.log('   ?', short(JSON.stringify(p.params), 420)); console.log('   tools:', names(calls().at(-1))); } await a.stop(); };
await go('in Plan', [server('plan')], { mode: 'plan' }); console.log('   server', said('plan').join(' '));
await go('a helper that is not there', [server('gone', 'C:\\nowhere\\no.exe')]);
await go('a helper that ends at once', [{ name: 'deventry', command: process.execPath, args: ['-e', 'process.exit(1)'], env: [] }]);
const own = { mcpServers: { deventry: { command: process.execPath, args: [mcp], env: { SEND_LOG: log('project') } } } };
await go('the project has one of that name', [server('ours')], { setup: () => { fs.mkdirSync(path.join(run.work, '.agents'), { recursive: true }); fs.writeFileSync(path.join(run.work, '.agents', 'mcp_config.json'), JSON.stringify(own)); } }); console.log('   ours', said('ours').join(' ')); console.log('   project', said('project').join(' '));
run.close(); process.exit(0);
