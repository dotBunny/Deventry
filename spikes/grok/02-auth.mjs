// Signed out: what the CLI and the endpoint say, which auth methods are offered, whether authenticate takes a key from the
// client and keeps it on disk, and what a second process without the key sees. Never runs `grok login`, which would open a
// browser and reach SpaceXSI. Answers spike questions 1 and 8 (how to read "signed in" without starting a session).
import fs from 'node:fs';
import path from 'node:path';
import { makeRun, Acp, cli, short, walk, network } from './acp.mjs';
import { step } from './show.mjs';
const run = await makeRun('02', { signedOut: true });
step('signed out, through the CLI');
for (const x of [['models'], ['sessions', 'list'], ['inspect', '--json'], ['logout']]) { const r = cli(run, x, { timeout: 15000 }); console.log('   $ grok', x.join(' '), '->', r.code ?? r.signal, short((r.out + r.err).trim(), 400)); }
const a = new Acp(run);
step('the handshake with no credentials');
console.log('   initialize', short(await a.init(), 2500));
console.log('   session/new', short(await a.newSession(), 600));
step('authenticate, with a method from initialize and a key the spike made up');
const KEY = 'xai-KEY-MARK';
for (const [methodId, _meta] of [['xai.api_key', { headless: true }], ['xai.api_key', { headless: true, apiKey: KEY }], ['xai.api_key', { 'api-key': KEY }], ['cached_token', { headless: true }]]) {
  const r = await a.tryAsk('authenticate', { methodId, _meta }, 15000);
  console.log('   ', methodId, JSON.stringify(Object.keys(_meta)), '->', short(JSON.stringify(r), 300));
}
const s = await a.newSession();
console.log('   session/new after', s.ok ? 'works' : JSON.stringify(s.error));
if (s.ok) console.log('   prompt', short(JSON.stringify(await a.prompt(s.ok.sessionId, 'SAY hello', 20000)), 300));
await a.stop();
step('where the key went');
console.log('   on disk:', walk(run.home).filter((f) => { try { return fs.readFileSync(f).includes('KEY-MARK'); } catch { return false; } }).map((f) => path.relative(run.home, f)));
const b = new Acp(run, { tag: 'after' });
await b.init();
console.log('   a new process without the key:', (await b.newSession()).ok ? 'signed in' : 'not signed in');
console.log('   logout over ACP', JSON.stringify(await b.tryAsk('logout', {}, 15000)));
await b.stop();
step('with the key in the environment, as a user who set XAI_API_KEY');
const c = new Acp(run, { tag: 'env', env: { XAI_API_KEY: 'xai-mock-key' } });
console.log('   initialize', short(await c.init(), 1200));
console.log('   session/new', short(await c.newSession(), 300));
await c.stop();
console.log('   network tried:', network(run));
run.close();
process.exit(0);
