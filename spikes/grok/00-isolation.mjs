// What grok does on its own, with nothing started: its version, its help, an update check, its list of models and sessions, and
// what it writes and tries to reach. Answers spike question 7 (telemetry, auto-update, GROK_HOME) and 8 (output formats).
import path from 'node:path';
import { makeRun, cli, short, walk, network } from './acp.mjs';
import { step } from './show.mjs';
const run = await makeRun('00');
const tries = [
  ['--version'], ['--help'], ['agent', '--help'], ['agent', 'stdio', '--help'], ['login', '--help'], ['logout', '--help'], ['update', '--help'],
  ['update', '--check'], ['update', '--check', '--channel', 'unified'], ['models'], ['sessions', 'list'], ['inspect', '--json'],
  ['--no-auto-update', '--version'], ['agent', '--no-auto-update', 'stdio', '--help'],
];
for (const args of tries) {
  step('grok ' + args.join(' '));
  const r = cli(run, args, { timeout: 20000 });
  console.log('   exit', r.code ?? r.signal, '\n' + short((r.out + r.err).trim(), 2500));
}
step('what it wrote under its home');
for (const f of walk(run.home).map((f) => path.relative(run.home, f)).slice(0, 80)) console.log('   ', f);
step('what it tried to reach (every connection was refused)');
console.log('   ', network(run));
run.close();
process.exit(0);
