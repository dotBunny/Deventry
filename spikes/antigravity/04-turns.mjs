import fs from 'node:fs'; import path from 'node:path'; import { execFileSync } from 'node:child_process'; import { makeRun, Acp, sleep } from './acp.mjs'; import { show, step } from './show.mjs';
const part = process.argv[2]; const run = await makeRun('04' + part); const script = path.join(run.work, 'beat.mjs');
fs.writeFileSync(script, "const n=+process.argv[2];let i=0;const t=setInterval(()=>{console.log('beat',++i);if(i>=n)clearInterval(t)},1000);");
const a = new Acp(run); await a.init(); const { sessionId } = await a.ask('session/new', { cwd: run.work, mcpServers: [] });
// Only node.exe running this run's own beat.mjs.
const kids = () => execFileSync('powershell', ['-NoProfile', '-Command', `Get-CimInstance Win32_Process -Filter "Name='node.exe'" | ?{ $_.CommandLine -like '*runs\\04${part}\\work\\beat.mjs*' } | %{ $_.ProcessId }`], { encoding: 'utf8' }).trim().split(/\r?\n/).filter(Boolean).map(Number);
const cmd = (secs, wait, more = {}) => 'CALL run_command ' + JSON.stringify({ CommandLine: `node "${script}" ${secs}`, WaitMsBeforeAsync: wait, toolSummary: 'Beat', ...more });
const ended = (r, t) => console.log('   prompt ended', Date.now() - t, 'ms', JSON.stringify(r).slice(0, 220));
if (part === 'a') {
  step('cancel while a command runs'); let n = a.updates.length; const p = a.prompt(sessionId, cmd(25, 60000)); await sleep(4000); console.log('   running:', kids()); const t = Date.now(); a.notify('session/cancel', { sessionId }); ended(await p, t); await sleep(1500); console.log('   after cancel:', kids()); show(a, n, 420);
  step('closing stdin with a command running'); void a.prompt(sessionId, cmd(30, 60000)); await sleep(4000); const t2 = Date.now(); await a.stop(); console.log('   exit', JSON.stringify(a.exit), a.killed ? 'had to be killed' : 'by itself', Date.now() - t2, 'ms'); await sleep(1000); const left = kids(); console.log('   left running:', left); for (const k of left) try { process.kill(k); } catch { /* gone */ }
} else {
  step('a command that outlives its wait'); let n = a.updates.length; let t = Date.now(); ended(await a.prompt(sessionId, cmd(7, 1000) + '\nSAY it is running', 30000), t); let m = a.updates.length; await sleep(4000); show(a, n, 420); console.log('   updates after the prompt ended:', a.updates.length - m);
  step('a daemon'); n = a.updates.length; t = Date.now(); ended(await a.prompt(sessionId, cmd(6, 1000, { IsDaemon: true }) + '\nSAY daemon is running', 30000), t); m = a.updates.length; await sleep(9000); show(a, n, 420); console.log('   updates after the prompt ended:', a.updates.length - m); await a.stop();
}
run.close(); process.exit(0);
