// A hook command: records its input (and the environment names it was given) and answers by mode: ok, deny, crash or slow.
import fs from 'node:fs';
let raw = '';
process.stdin.on('data', (c) => raw += c);
process.stdin.on('end', () => {
  let input = null;
  try { input = JSON.parse(raw); } catch { /* recorded raw */ }
  fs.appendFileSync(process.argv[2], JSON.stringify({ at: Date.now(), pipe: process.env.DEVENTRY_HOOK_PIPE ?? null, grokEnv: Object.keys(process.env).filter((k) => k.startsWith('GROK_')), cwd: process.cwd(), in: input ?? raw }) + '\n');
  const mode = process.argv[3];
  if (mode === 'crash') process.exit(3);
  setTimeout(() => console.log(mode === 'deny' ? JSON.stringify({ decision: 'deny', reason: 'HOOK-DENIED: checked out by someone else' }) : JSON.stringify({ decision: 'allow' })), mode === 'slow' ? 2000 : 0);
});
