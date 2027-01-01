// Which points a fork takes: a reply, a tool call, a denied one, a message of the user's; and what each copy then has.
import { makeRun, Acp, short } from './acp.mjs'; import { step } from './show.mjs';
const run = await makeRun('17'); const W = run.work.replaceAll('\\', '/'); let deny = false;
const a = new Acp(run, { onPermission: (p) => p.options.find((o) => o.kind === (deny ? 'reject_once' : 'allow_once')).optionId }); await a.init(); const { sessionId } = await a.ask('session/new', { cwd: run.work, mcpServers: [] });
const say = async (t) => { const from = a.updates.length; const r = await a.prompt(sessionId, t); const u = a.updates.slice(from).map((x) => x.params?.update); console.log(JSON.stringify(t).slice(0, 60), '→', JSON.stringify(r).slice(0, 90), '· ids', [...new Set(u.map((x) => x?.messageId ?? x?.toolCallId).filter(Boolean))].join(' ')); };
await say('SAY one'); await say(`CALL write_file {"Path":"${W}/a.txt","Content":"1"}\nSAY two`); deny = true; await say('CALL run_command {"CommandLine":"echo hi","WaitMsBeforeAsync":5000}\nSAY never'); deny = false; await say('SAY four');
step('forks'); for (const messageId of ['step-1', 'step-2', 'step-3', 'step-4', 'step-5', 'step-6', 'step-7', 'step-8', 'step-9', 'step-10', 'call-7', 'nonsense', undefined]) {
  const f = await a.tryAsk('session/fork', { sessionId, cwd: run.work, mcpServers: [], ...(messageId ? { _meta: { jetbrains: { air: { fork: { messageId } } } } } : {}) });
  if (f.error) { console.log(messageId, 'refused', JSON.stringify(f.error).slice(0, 200)); continue; }
  const from = a.updates.length; await a.ask('session/load', { sessionId: f.ok.sessionId, cwd: run.work, mcpServers: [] });
  console.log(messageId, a.updates.slice(from).map((x) => x.params?.update).filter((u) => /chunk|tool/.test(u?.sessionUpdate)).map((u) => (u.sessionUpdate.startsWith('user') ? 'U:' + short(u.content.text.split('\n').pop(), 22) : u.sessionUpdate.startsWith('agent') ? 'A:' + u.content.text + '@' + u.messageId : 'T:' + u.toolCallId + ':' + u.status)).join(' | ')); }
await a.stop(); run.close(); process.exit(0);
