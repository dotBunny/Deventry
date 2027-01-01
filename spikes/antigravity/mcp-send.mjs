// A stand-in for Deventry's own MCP server: one tool, whose answer waits SEND_WAIT ms. Says what reached it in SEND_LOG.
import fs from 'node:fs'; import readline from 'node:readline';
const log = (o) => fs.appendFileSync(process.env.SEND_LOG ?? process.argv[2], JSON.stringify({ t: Date.now(), pid: process.pid, ...o }) + '\n');
const send = (m) => process.stdout.write(JSON.stringify(m) + '\n');
log({ started: true, inherited: process.env.SPIKE_INHERITED ?? null, given: process.env.SPIKE_GIVEN ?? null, cwd: process.cwd() });
process.on('exit', () => log({ exit: true }));
const wait = () => Number(process.env.SEND_WAIT ?? 0);
readline.createInterface({ input: process.stdin }).on('line', (l) => { const m = JSON.parse(l); log({ got: m.method ?? 'answer', id: m.id, params: m.method === 'tools/list' ? undefined : m.params });
  if (m.method === 'initialize') send({ jsonrpc: '2.0', id: m.id, result: { protocolVersion: m.params.protocolVersion, capabilities: { tools: {} }, serverInfo: { name: 'deventry', version: '0' } } });
  else if (m.method === 'tools/list') send({ jsonrpc: '2.0', id: m.id, result: { tools: [{ name: 'send_message', description: 'Sends a message to another Deventry tab.', annotations: { readOnlyHint: process.env.SEND_READONLY === '1' }, inputSchema: { type: 'object', properties: { to: { type: 'string' }, message: { type: 'string' } }, required: ['to', 'message'] } }] } });
  else if (m.method === 'tools/call') {
    const token = m.params._meta?.progressToken;
    const beat = process.env.SEND_PROGRESS === '1' && token !== undefined ? setInterval(() => send({ jsonrpc: '2.0', method: 'notifications/progress', params: { progressToken: token, progress: Date.now() } }), 5000) : null;
    setTimeout(() => { clearInterval(beat); log({ answered: m.id }); send({ jsonrpc: '2.0', id: m.id, result: { content: [{ type: 'text', text: 'delivered to ' + m.params.arguments?.to }] } }); }, wait()); }
  else if (m.id !== undefined) send({ jsonrpc: '2.0', id: m.id, error: { code: -32601, message: 'no' } }); }).on('close', () => process.exit(0));
