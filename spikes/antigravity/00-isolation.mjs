import { execFileSync } from 'node:child_process'; import fs from 'node:fs'; import path from 'node:path';
import { makeRun, Acp, sleep } from './acp.mjs';
const run = await makeRun('00'); const a = new Acp(run);
await a.init(); const s = await a.ask('session/new', { cwd: run.work, mcpServers: [] });
const p = a.prompt(s.sessionId, 'SLOW 24'); const seen = new Set(); const procs = new Set();
for (let i = 0; i < 4; i++) {
  const o = execFileSync('powershell', ['-NoProfile', '-Command', `$k=@(${a.pid}); $all=Get-CimInstance Win32_Process; for($n=0;$n -lt 4;$n++){ $k+=($all|?{$k -contains $_.ParentProcessId -and $k -notcontains $_.ProcessId}).ProcessId }; $all|?{$k -contains $_.ProcessId}|%{ "P "+$_.Name+" "+[int]($_.WorkingSetSize/1MB)+" MB" }; Get-NetTCPConnection -ErrorAction SilentlyContinue|?{$k -contains $_.OwningProcess}|%{ "C "+$_.State+" "+$_.LocalAddress+" -> "+$_.RemoteAddress+":"+$_.RemotePort }; Get-NetUDPEndpoint -ErrorAction SilentlyContinue|?{$k -contains $_.OwningProcess}|%{ "U "+$_.LocalAddress }`], { encoding: 'utf8' });
  for (const l of o.trim().split(/\r?\n/)) (l.startsWith('P') ? procs : seen).add(l);
}
await p; await a.stop(); run.close();
console.log([...procs].join('\n')); console.log([...seen].join('\n'));
console.log('proxy log:', fs.existsSync(path.join(run.logs, 'network.log')) ? fs.readFileSync(path.join(run.logs, 'network.log'), 'utf8') : 'nothing');
process.exit(0);
