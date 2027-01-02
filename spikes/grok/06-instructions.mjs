// How Deventry's words and tool could reach grok: a project's AGENTS.md, one in an added folder, _meta.rules, --rules, and an MCP
// server given to session/new (its tool's name, a call, the environment the server gets) or added after a session started
// (x.ai/session/update_mcp_servers). Answers spike question 6.
import fs from 'node:fs';
import path from 'node:path';
import { makeRun, Acp, tools, short, network } from './acp.mjs';
import { step, brief } from './show.mjs';
const run = await makeRun('06');
const echo = path.join(run.logs, 'echo.jsonl');
const server = { name: 'deventry', command: process.execPath, args: [path.join(import.meta.dirname, 'mcp-echo.mjs')], env: [{ name: 'ECHO_LOG', value: echo }, { name: 'DEVENTRY_PIPE', value: 'pipe-of-this-tab' }] };
const sawMarker = (m) => fs.readFileSync(path.join(run.logs, 'api.jsonl'), 'utf8').includes(m);

fs.writeFileSync(path.join(run.work, 'AGENTS.md'), 'NOTE-PROJECT: always answer briefly.\n');
const extra = path.join(run.dir, 'extra');
fs.mkdirSync(extra, { recursive: true });
fs.writeFileSync(path.join(extra, 'AGENTS.md'), 'NOTE-EXTRA: an added folder.\n');

async function ask(title, { agentArgs = [], params = {}, after }) {
  step(title);
  const a = new Acp(run, { agentArgs, tag: title.replace(/\W+/g, '-') });
  await a.init();
  const s = await a.newSession(params);
  if (!s.ok) { console.log('   session/new', short(JSON.stringify(s.error), 400)); await a.stop(); return; }
  if (after) await after(a, s.ok);
  console.log('   prompt', short(JSON.stringify(await a.prompt(s.ok.sessionId, 'PING')), 200));
  console.log('   markers reached the model:', ['NOTE-PROJECT', 'NOTE-EXTRA', 'NOTE-RULES', 'NOTE-FLAG'].filter(sawMarker));
  await a.stop();
  fs.rmSync(path.join(run.logs, 'api.jsonl'), { force: true });
}

await ask('the project AGENTS.md alone', {});
await ask('an added folder (additionalDirectories)', { params: { additionalDirectories: [extra] } });
await ask('_meta.rules', { params: { _meta: { rules: 'NOTE-RULES: be terse.' } } });
await ask('agent --rules', { agentArgs: ['--rules', 'NOTE-FLAG: be terse.'] });

step('an MCP server given to session/new');
const a = new Acp(run, { tag: 'mcp' });
await a.init();
const s = (await a.newSession({ mcpServers: [server] })).ok;
console.log('   prompt', short(JSON.stringify(await a.prompt(s.sessionId, 'PING')), 200));
console.log('   tools with the server\'s name:', tools(run).map((t) => t.name).filter((n) => /deventry|send_message|mcp/i.test(n)));
try {
  const name = tools(run).find((t) => /send_message/i.test(t.name))?.name;
  if (!name) throw new Error('the model was offered no send_message tool');
  const from = a.updates.length;
  console.log('   CALL', name, '\n   turn', short(JSON.stringify(await a.prompt(s.sessionId, `CALL ${name} {"to":"other","message":"hi"}\nSAY done`, 60000)), 300));
  brief(a, from);
} catch (e) { console.log('   ', e.message); }
console.log('   what the server saw:', fs.existsSync(echo) ? fs.readFileSync(echo, 'utf8').trim().split('\n').slice(0, 6).map((l) => short(l, 500)) : 'nothing');
await a.stop();

step('an MCP server added after the session started');
fs.rmSync(echo, { force: true });
const b = new Acp(run, { tag: 'late' });
await b.init();
const t = (await b.newSession()).ok;
console.log('   x.ai/session/update_mcp_servers', short(await b.tryAsk('x.ai/session/update_mcp_servers', { sessionId: t.sessionId, mcpServers: [server] }, 15000), 500));
console.log('   prompt', short(JSON.stringify(await b.prompt(t.sessionId, 'PING')), 200));
console.log('   the server ran:', fs.existsSync(echo));
await b.stop();
console.log('network tried:', network(run));
run.close();
process.exit(0);
