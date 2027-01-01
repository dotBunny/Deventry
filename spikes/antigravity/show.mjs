import { short } from './acp.mjs';
export function show(a, from = 0, n = 900) {
  for (const u of a.updates.slice(from)) { const x = u.params?.update; if (x?.sessionUpdate === 'available_commands_update') { console.log('   · commands:', x.availableCommands.map((c) => c.name).join(' ')); continue; }
    if (x?.sessionUpdate === 'usage_update') { console.log('   · usage', x.used + '/' + x.size); continue; }
    console.log('   ·', short(JSON.stringify(x ?? u), n)); }
}
export const step = (s) => console.log('\n=== ' + s);
export function brief(a, from = 0) {
  for (const u of a.updates.slice(from)) { const x = u.params?.update; if (!x) { console.log('   ·', short(JSON.stringify(u), 300)); continue; }
    if (/^tool_call/.test(x.sessionUpdate)) console.log(`   · ${x.sessionUpdate} ${x.toolCallId} ${x.name} [${x.status}] kind=${x.kind} title=${short(x.title ?? '', 90)}${x._meta ? ' _meta=' + short(JSON.stringify(x._meta), 260) : ''}${x.rawOutput ? ' out=' + short(JSON.stringify(x.rawOutput), 330) : ''}${u.params.sessionId ? '' : ' no session'}`);
    else if (x.sessionUpdate === 'available_commands_update' || x.sessionUpdate === 'config_option_update') continue;
    else if (x.sessionUpdate === 'usage_update') console.log('   · usage', x.used); else console.log('   ·', short(JSON.stringify(x), 330)); }
}
