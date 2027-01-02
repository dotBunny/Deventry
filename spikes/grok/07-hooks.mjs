// Hooks: a PreToolUse hook in the throwaway ~/.grok/hooks, in the project's .grok/hooks (untrusted, then trusted), in the
// project's .claude/settings.json (which grok also reads), and in an added folder; one that allows, denies, crashes and is
// slow; and whether an ACP client can register one for a session. Also what the hook is given and what the trust file does.
// Answers spike questions 3 and 6. The hooks are written in the throwaway home and folders only, never the real ones.
import fs from 'node:fs';
import path from 'node:path';
import { makeRun, Acp, call, short, network } from './acp.mjs';
import { step } from './show.mjs';
const run = await makeRun('07');
const W = run.work.replaceAll('\\', '/');
const target = path.join(run.work, 'f.txt');
const log = path.join(run.logs, 'hook.log');
const fwd = (p) => p.replaceAll('\\', '/');
const hookJs = fwd(path.join(import.meta.dirname, 'hook.mjs'));
const hooks = (mode) => JSON.stringify({ hooks: { PreToolUse: [{ matcher: 'Edit|Write|search_replace', hooks: [{ type: 'command', command: `node "${hookJs}" "${fwd(log)}" ${mode}`, timeout: 10 }] }] } });
const seen = () => fs.existsSync(log) ? fs.readFileSync(log, 'utf8').trim().split('\n').map(JSON.parse) : [];

const probe = new Acp(run, { tag: 'probe' });
await probe.init();
await probe.prompt((await probe.newSession()).ok.sessionId, 'PING');
await probe.stop();
const write = call(run, /edit|write|replace/i, { path: W, content: 'x', old: '' });
let firstInput = true;

async function one(title, { put, args = [], params = {}, env = {} }) {
  step(title);
  fs.rmSync(log, { force: true });
  fs.rmSync(target, { force: true });
  for (const [f, text] of put ?? []) { fs.mkdirSync(path.dirname(f), { recursive: true }); fs.writeFileSync(f, text); }
  const a = new Acp(run, { agentArgs: args, env: { DEVENTRY_HOOK_PIPE: 'pipe-of-this-tab', ...env }, tag: title.replace(/\W+/g, '-') });
  await a.init();
  const s = await a.newSession(params);
  const t = Date.now();
  const r = await a.prompt(s.ok.sessionId, `${write}\nSAY done`);
  const last = a.updates.filter((u) => /tool_call/.test(u.params?.update?.sessionUpdate)).at(-1)?.params.update;
  console.log('   hook ran', seen().length, 'times; file written:', fs.existsSync(target), '; asked', a.requests.length, 'times;', Date.now() - t, 'ms; last', last?.status, short(JSON.stringify(last?.rawOutput ?? last?.content ?? ''), 260), '; turn', short(JSON.stringify(r), 160));
  if (seen()[0] && firstInput) { firstInput = false; console.log('   hook got', short(JSON.stringify(seen()[0]), 1300)); }
  await a.stop();
  for (const [f] of put ?? []) fs.rmSync(f, { force: true });
}

const globalFile = path.join(run.grokHome, 'hooks', 'deventry.json');
const projectFile = path.join(run.work, '.grok', 'hooks', 'deventry.json');
for (const mode of ['ok', 'deny', 'crash', 'slow']) await one('global hook, ' + mode, { put: [[globalFile, hooks(mode)]], params: { _meta: { yoloMode: true } } });
await one('project hook, folder not trusted', { put: [[projectFile, hooks('deny')]], params: { _meta: { yoloMode: true } } });
await one('project hook, --trust', { put: [[projectFile, hooks('deny')]], args: ['--trust'], params: { _meta: { yoloMode: true } } });
console.log('   trusted_folders.toml after:', fs.existsSync(path.join(run.grokHome, 'trusted_folders.toml')) ? fs.readFileSync(path.join(run.grokHome, 'trusted_folders.toml'), 'utf8') : 'not written');
await one('the project\'s .claude/settings.json', { put: [[path.join(run.work, '.claude', 'settings.json'), hooks('deny')]], args: ['--trust'], params: { _meta: { yoloMode: true } } });
const extra = path.join(run.dir, 'extra');
await one('a hook in an added folder', { put: [[path.join(extra, '.grok', 'hooks', 'deventry.json'), hooks('deny')]], params: { additionalDirectories: [extra], _meta: { yoloMode: true } } });
await one('a hook an ACP client registers in _meta.hooks (a guess: the docs say clients can, not how)', { params: { _meta: { yoloMode: true, hooks: JSON.parse(hooks('deny')).hooks } } });
await one('no mode, a hook that denies and a permission asked for', { put: [[globalFile, hooks('deny')]] });
console.log('\nnetwork tried:', network(run));
run.close();
process.exit(0);
