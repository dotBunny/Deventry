// The raw messages Deventry reads, for its fake agy: a question, edits, a command, steps, a plan, an MCP call and a subagent.
import path from 'node:path'; import { makeRun, Acp } from './acp.mjs'; import { step } from './show.mjs';
const run = await makeRun('16'); const W = run.work.replaceAll('\\', '/'); const a = new Acp(run); const init = await a.init(); step('initialize'); console.log(JSON.stringify(init));
const s = await a.ask('session/new', { cwd: run.work, mcpServers: [{ name: 'deventry', command: process.execPath, args: [path.join(import.meta.dirname, 'mcp-echo.mjs')], env: [] }] }); step('session/new'); console.log(JSON.stringify(s)); const id = s.sessionId;
a.onElicit = (p) => { console.log('ELICIT', JSON.stringify(p)); return { action: 'accept', content: { q1: '1', q2: ['1', '2'] } }; };
const raw = async (what, text) => { step(what); const from = a.updates.length, asked = a.requests.length; const r = await a.prompt(id, text, 25000); for (const q of a.requests.slice(asked)) console.log('REQUEST', JSON.stringify(q)); for (const u of a.updates.slice(from)) console.log(JSON.stringify(u.params?.update ?? u)); console.log('=>', JSON.stringify(r)); };
await raw('question', 'CALL ask_question {"questions":[{"question":"Which color?","options":["Red","Blue"],"is_multi_select":false},{"question":"Which sizes?","options":["S","M"],"is_multi_select":true}]}\nSAY asked');
await raw('write', `CALL write_file {"Path":"${W}/a.txt","Content":"one\\ntwo\\n"}\nSAY wrote`);
await raw('edit', `CALL edit_file {"Path":"${W}/a.txt","Target":"two","Replacement":"three"}\nSAY edited`);
await raw('read', `CALL read_file {"Path":"${W}/a.txt"}\nSAY read`);
await raw('command', 'CALL run_command {"CommandLine":"echo hi","WaitMsBeforeAsync":5000,"toolSummary":"Say hi"}\nSAY ran');
await raw('steps', 'CALL update_steps {"steps":[{"title":"First","status":"done"},{"title":"Second","status":"in_progress"}]}\nSAY steps');
await raw('mcp', 'CALL call_mcp_tool {"ServerName":"deventry","ToolName":"echo","Arguments":{"text":"x"}}\nSAY mcp');
await raw('subagent', `CALL invoke_subagent ${JSON.stringify({ TypeName: 'self', Role: 'Writer', Prompt: `CALL write_file {"Path":"${W}/sub.txt","Content":"x"}\nSAY subagent finished` })}\nSAY waiting`);
await raw('after', 'SAY later');
const fs = await import('node:fs'); const api = fs.readFileSync(path.join(run.logs, 'api.jsonl'), 'utf8').trim().split('\n').map(JSON.parse).filter((x) => x.body?.tools?.length);
step('tools'); for (const f of api[0].body.tools.flatMap((x) => x.functionDeclarations ?? [])) console.log(f.name, Object.keys((f.parameters ?? f.parametersJsonSchema)?.properties ?? {}).join(' '));
await a.stop(); run.close(); process.exit(0);
