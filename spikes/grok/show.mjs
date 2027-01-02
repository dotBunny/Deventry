import { short } from './acp.mjs';
export const step = (s) => console.log('\n=== ' + s);
export function show(a, from = 0, n = 900) {
  for (const u of a.updates.slice(from)) {
    const x = u.params?.update;
    if (x?.sessionUpdate === 'available_commands_update') { console.log('   · commands:', x.availableCommands.map((c) => c.name).join(' ')); continue; }
    if (x?.sessionUpdate === 'usage_update') { console.log('   · usage', x.used + '/' + x.size); continue; }
    console.log('   ·', short(JSON.stringify(x ?? u), n));
  }
}
// One line for a tool call (its id, name, title, kind, status and input) or any other update.
export function brief(a, from = 0) {
  for (const u of a.updates.slice(from)) {
    const x = u.params?.update;
    if (!x) { console.log('   ·', short(JSON.stringify(u), 300)); continue; }
    if (/^tool_call/.test(x.sessionUpdate)) console.log(`   · ${x.sessionUpdate} ${x.toolCallId} ${x.name ?? ''} [${x.status}] kind=${x.kind} title=${short(x.title ?? '', 90)}${x.rawInput ? ' in=' + short(JSON.stringify(x.rawInput), 260) : ''}${x._meta ? ' _meta=' + short(JSON.stringify(x._meta), 260) : ''}${x.rawOutput ? ' out=' + short(JSON.stringify(x.rawOutput), 330) : ''}${x.content ? ' content=' + short(JSON.stringify(x.content), 330) : ''}`);
    else if (x.sessionUpdate === 'available_commands_update') continue;
    else console.log('   ·', short(JSON.stringify(x), 330));
  }
}
