// A fake Gemini API for the Antigravity CLI spike. Scripted by the prompt:
//   CALL <tool> <json>   one line per tool call, made one after another
//   PARALLEL             makes every CALL line in one reply
//   SAY <text>           the reply once the calls are done (otherwise "pong")
//   THINK <text>         a thought before the first reply
//   SLOW <n>             streams n words, a quarter second apart
//   FAIL <status>        answers the first request with that HTTP status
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
      log({ t: Date.now(), method: req.method, url: req.url.replace(/key=[^&]+/, 'key=…'), body: body ?? raw });
      const json = (status, o) => { res.writeHead(status, { 'content-type': 'application/json' }); res.end(JSON.stringify(o)); };
      if (req.method === 'GET') return json(200, { models: [] });
      if (/:countTokens/.test(req.url)) return json(200, { totalTokens: 1234 });
      if (!/:(stream)?[gG]enerateContent/.test(req.url)) return json(404, { error: { code: 404, message: 'not in the mock', status: 'NOT_FOUND' } });
      const stream = /:streamGenerateContent/.test(req.url);
      const model = decodeURIComponent((/models\/([^:]+):/.exec(req.url) ?? [])[1] ?? 'unknown');
      const plan = script(body, failed);
      if (plan.fail) return json(plan.fail, { error: { code: plan.fail, message: 'scripted failure', status: 'RESOURCE_EXHAUSTED' } });
      const usage = { promptTokenCount: 1000, candidatesTokenCount: 20, thoughtsTokenCount: plan.think ? 7 : 0, cachedContentTokenCount: 400, totalTokenCount: 1020 };
      const chunk = (parts, finish) => ({
        candidates: [{ content: { role: 'model', parts }, ...(finish ? { finishReason: 'STOP' } : {}), index: 0 }],
        usageMetadata: usage, modelVersion: model, responseId: 'resp-' + ++id,
      });
      const out = [];
      if (plan.think) out.push([{ text: plan.think, thought: true }]);
      if (plan.calls.length) out.push(plan.calls.map((c) => ({ functionCall: { id: 'call-' + ++id, name: c.name, args: c.args }, thoughtSignature: 'c2ln' })));
      else for (const t of plan.text) out.push([{ text: t }]);
      if (!stream) return json(200, chunk(out.flat(), true));
      res.writeHead(200, { 'content-type': 'text/event-stream' });
      for (let i = 0; i < out.length; i++) {
        if (res.destroyed) return;
        res.write('data: ' + JSON.stringify(chunk(out[i], i === out.length - 1)) + '\r\n\r\n');
        if (plan.slow) await new Promise((r) => setTimeout(r, 250));
      }
      res.end();
    });
  });
  return new Promise((done) => server.listen(0, '127.0.0.1', () => done({ port: server.address().port, close: () => server.close() })));
}

const KEY = /^\s*(CALL|PARALLEL|SAY|THINK|SLOW|FAIL|PING)\b/m;

function script(body, failed) {
  const contents = body?.contents ?? [];
  let at = -1;
  for (let i = contents.length - 1; i >= 0; i--) {
    if (contents[i].role === 'user' && (contents[i].parts ?? []).some((p) => p.text && KEY.test(p.text))) { at = i; break; }
  }
  if (at < 0) return { calls: [], text: ['pong'] };
  const text = contents[at].parts.filter((p) => p.text && KEY.test(p.text)).map((p) => p.text).join('\n');
  const lines = text.split(/\r?\n/).map((l) => l.trim());
  const calls = lines.filter((l) => l.startsWith('CALL ')).map((l) => {
    const m = /^CALL (\S+)\s*(.*)$/.exec(l);
    return { name: m[1], args: m[2] ? JSON.parse(m[2]) : {} };
  });
  const answered = contents.slice(at + 1).flatMap((c) => c.parts ?? []).filter((p) => p.functionResponse).length;
  const get = (k) => lines.find((l) => l.startsWith(k + ' '))?.slice(k.length + 1);
  const fail = Number(get('FAIL'));
  if (fail && !failed.has(text)) { failed.add(text); return { fail, calls: [], text: [] }; }
  const think = answered === 0 ? get('THINK') : undefined;
  if (answered < calls.length) return { think, calls: lines.includes('PARALLEL') ? calls.slice(answered) : [calls[answered]], text: [] };
  const slow = Number(get('SLOW'));
  if (slow) return { think, slow: true, calls: [], text: Array.from({ length: slow }, (_, i) => `word${i + 1} `) };
  return { think, calls: [], text: [get('SAY') ?? 'pong'] };
}
