// A fake OpenAI-compatible model server for the Grok Build spike: grok is told, in the throwaway home's config.toml, to send a
// custom model's requests here (api_backend "chat_completions"), so no request reaches SpaceXSI. Scripted by the prompt:
//   CALL <tool> <json>   one line per tool call, made one after another
//   PARALLEL             makes every CALL line in one reply
//   SAY <text>           the reply once the calls are done (otherwise "pong")
//   THINK <text>         reasoning before the first reply
//   SLOW <n>             streams n words, a quarter second apart
//   FAIL <status>        answers the first request with that HTTP status
// Every request is logged whole, so the first one shows the tools grok offers the model (names and argument schemas).
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';

export function startMock(logFile) {
  fs.mkdirSync(path.dirname(logFile), { recursive: true });
  const log = (o) => fs.appendFileSync(logFile, JSON.stringify(o) + '\n');
  const failed = new Set();
  let id = 0;
  const server = http.createServer((req, res) => {
    const chunks = [];
    req.on('data', (c) => chunks.push(c));
    req.on('end', async () => {
      const raw = Buffer.concat(chunks).toString('utf8');
      let body = null;
      try { body = raw ? JSON.parse(raw) : null; } catch { /* logged raw */ }
      log({ t: Date.now(), method: req.method, url: req.url, headers: { authorization: req.headers.authorization ? 'present' : 'absent', 'user-agent': req.headers['user-agent'] }, body: body ?? raw });
      const json = (status, o) => { res.writeHead(status, { 'content-type': 'application/json' }); res.end(JSON.stringify(o)); };
      if (req.method === 'GET' && /\/models/.test(req.url)) return json(200, { object: 'list', data: [{ id: 'spike-model', object: 'model', owned_by: 'spike' }] });
      if (!/\/chat\/completions/.test(req.url)) return json(404, { error: { message: 'not in the mock', type: 'not_found' } });
      const plan = script(body, failed);
      if (plan.fail) return json(plan.fail, { error: { message: 'scripted failure', type: 'rate_limit_error' } });
      const usage = { prompt_tokens: 1000, completion_tokens: 20, total_tokens: 1020, prompt_tokens_details: { cached_tokens: 400 }, completion_tokens_details: { reasoning_tokens: plan.think ? 7 : 0 } };
      const base = { id: 'chatcmpl-' + ++id, object: 'chat.completion.chunk', created: Math.floor(Date.now() / 1000), model: body?.model ?? 'spike-model' };
      const deltas = [];
      if (plan.think) deltas.push({ reasoning_content: plan.think });
      if (plan.calls.length) plan.calls.forEach((c, i) => deltas.push({ tool_calls: [{ index: i, id: 'call-' + ++id, type: 'function', function: { name: c.name, arguments: JSON.stringify(c.args) } }] }));
      else for (const t of plan.text) deltas.push({ content: t });
      const finish = plan.calls.length ? 'tool_calls' : 'stop';
      if (body?.stream === false) {
        const message = { role: 'assistant', content: plan.calls.length ? null : plan.text.join(''), ...(plan.think ? { reasoning_content: plan.think } : {}), ...(plan.calls.length ? { tool_calls: deltas.flatMap((d) => d.tool_calls ?? []) } : {}) };
        return json(200, { ...base, object: 'chat.completion', choices: [{ index: 0, message, finish_reason: finish }], usage });
      }
      res.writeHead(200, { 'content-type': 'text/event-stream' });
      const chunk = (delta, reason) => ({ ...base, choices: [{ index: 0, delta, finish_reason: reason ?? null }] });
      for (const d of deltas) {
        if (res.destroyed) return;
        res.write('data: ' + JSON.stringify(chunk(d)) + '\n\n');
        if (plan.slow) await new Promise((r) => setTimeout(r, 250));
      }
      res.write('data: ' + JSON.stringify({ ...chunk({}, finish), usage }) + '\n\n');
      res.write('data: [DONE]\n\n');
      res.end();
    });
  });
  return new Promise((done) => server.listen(0, '127.0.0.1', () => done({ port: server.address().port, close: () => server.close() })));
}

const KEY = /^\s*(CALL|PARALLEL|SAY|THINK|SLOW|FAIL|PING)\b/m;
const textOf = (m) => typeof m.content === 'string' ? m.content : (m.content ?? []).map((p) => p.text ?? '').join('\n');

function script(body, failed) {
  const messages = body?.messages ?? [];
  let at = -1;
  for (let i = messages.length - 1; i >= 0; i--) {
    if (messages[i].role === 'user' && KEY.test(textOf(messages[i]))) { at = i; break; }
  }
  if (at < 0) return { calls: [], text: ['pong'] };
  const text = textOf(messages[at]);
  const lines = text.split(/\r?\n/).map((l) => l.trim());
  const calls = lines.filter((l) => l.startsWith('CALL ')).map((l) => {
    const m = /^CALL (\S+)\s*(.*)$/.exec(l);
    return { name: m[1], args: m[2] ? JSON.parse(m[2]) : {} };
  });
  const answered = messages.slice(at + 1).filter((m) => m.role === 'tool').length;
  const get = (k) => lines.find((l) => l.startsWith(k + ' '))?.slice(k.length + 1);
  const fail = Number(get('FAIL'));
  if (fail && !failed.has(text)) { failed.add(text); return { fail, calls: [], text: [] }; }
  const think = answered === 0 ? get('THINK') : undefined;
  if (answered < calls.length) return { think, calls: lines.includes('PARALLEL') ? calls.slice(answered) : [calls[answered]], text: [] };
  const slow = Number(get('SLOW'));
  if (slow) return { think, slow: true, calls: [], text: Array.from({ length: slow }, (_, i) => `word${i + 1} `) };
  return { think, calls: [], text: [get('SAY') ?? 'pong'] };
}
