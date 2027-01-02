// A stand-in for Deventry's tool for a thread: an MCP server over stdio with one tool, send_message. Logs what it is asked
// to ECHO_LOG, and its own environment names to ECHO_LOG too, so the spike can see what grok gives a server it runs.
import fs from 'node:fs';
import readline from 'node:readline';
const send = (m) => process.stdout.write(JSON.stringify(m) + '\n');
const log = process.env.ECHO_LOG;
if (log) fs.appendFileSync(log, JSON.stringify({ started: true, env: Object.keys(process.env).sort(), cwd: process.cwd() }) + '\n');
readline.createInterface({ input: process.stdin }).on('line', (l) => {
  const m = JSON.parse(l);
  if (log) fs.appendFileSync(log, l + '\n');
  if (m.method === 'initialize') send({ jsonrpc: '2.0', id: m.id, result: { protocolVersion: m.params.protocolVersion, capabilities: { tools: {} }, serverInfo: { name: 'deventry', version: '0' } } });
  else if (m.method === 'tools/list') send({ jsonrpc: '2.0', id: m.id, result: { tools: [{ name: 'send_message', description: 'Sends a message to another Deventry tab.', inputSchema: { type: 'object', properties: { to: { type: 'string' }, message: { type: 'string' } }, required: ['to', 'message'] } }] } });
  else if (m.method === 'tools/call') send({ jsonrpc: '2.0', id: m.id, result: { content: [{ type: 'text', text: 'delivered to ' + m.params.arguments?.to }] } });
  else if (m.id !== undefined) send({ jsonrpc: '2.0', id: m.id, error: { code: -32601, message: 'no' } });
});
