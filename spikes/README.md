# Spikes

Throwaway Node scripts from the milestone 1 spikes (2026-09-28, Claude Code 2.1.284). They answered protocol questions before any app code was written: how to drive `claude` headlessly, where usage data comes from, how sign-in works, and so on.

**The findings live in [DESIGN.md](../DESIGN.md)**, in the sections they affected (§6, §7, §8, §9, §11, §13, §15). These scripts are kept for two reasons:

- **Reference.** They're working examples of the stream-json protocol, including the control messages that aren't documented anywhere else.
- **Re-checking.** When a new Claude Code version changes something (§16), re-run the relevant scenario to see what's different.

They aren't part of the app or the build, and aren't maintained like production code. The .NET test harness replaces them for day-to-day testing:

- `tools/Deventry.MockApi` is a port of `mock-server.mjs`, with the same prompt keywords.
- `tools/Deventry.FakeClaude` stands in for the CLI itself.
- `tests/Deventry.IntegrationTests` runs the real CLI against the mock.

## Requirements

- Node 22 or later.
- `claude` on `PATH`.

## Files

| File | Purpose |
|---|---|
| `mock-server.mjs` | A fake Anthropic Messages API. Point `claude` at it with `ANTHROPIC_BASE_URL` and any API key, and it replies with scripted responses, so sessions cost no tokens. Logs every request it receives. |
| `driver.mjs` | Runs `claude` in headless streaming mode, plays a scenario's steps (messages, control requests, waits), answers permission prompts, and logs every line in both directions. |
| `summarize.cjs` | Prints a driver log as one line per message. Hides partial stream events unless you pass `--all`. Redacts emails and sign-in URL secrets. |
| `auth-login-probe.mjs` | Runs `claude auth login` with no terminal attached, against a signed-out throwaway config, and prints what it outputs. Stops it after 10 seconds. |
| `dump-statusline.cjs` | A status line command that records its input. Used to check whether status lines run in headless mode (they don't). |
| `scenarios/*.json` | The scenarios. Each has a `description` field. |
| `antigravity/*.mjs` | Antigravity CLI over ACP, against a fake Gemini API. See [Antigravity](#antigravity). |
| `grok/*.mjs` | Grok Build over ACP, against a fake OpenAI-compatible model server. Written, not run yet. See [Grok](#grok). |
| `discord/user-install.mjs` | Whether a Discord app on your own account, in no server, could be a remote client. See [Discord](#discord-an-app-on-your-account). |

## Running

```sh
cd spikes
node mock-server.mjs                                 # terminal 1: the fake API on port 8787
node driver.mjs scenarios/02-control-protocol.json   # terminal 2
node summarize.cjs <log path printed by the driver>
```

Everything the scripts create goes under `<OS temp>/claudette-spikes/`: the working repo, config folders, a fake session library, and logs. Set `SPIKE_ROOT` to use a different folder, or `MOCK_URL` if the mock server isn't on port 8787.

## Scenarios

| Scenario | Checks | Cost | Finding |
|---|---|---|---|
| `01-mock-basic` | The `initialize` handshake and one turn against the mock server | Free | The real CLI runs against a mock API with a dummy key (§15) |
| `02-control-protocol` | Permission prompt, `set_model`, `apply_flag_settings` (effort), `get_context_usage`, a message queued during a reply, `interrupt` | Free | §13 wire format and control requests |
| `03-accept-edits-midturn-title` | A write with no prompt, a message sent while a tool runs, `generate_session_title`, `rename_session` | Free | Mid-turn delivery (§5 check-ins), session titles (§13) |
| `04-always-allow` | Allowing with `updatedPermissions` | Free | Claude Code writes the rule to `.claude/settings.local.json` (§7) |
| `05-resume-from-file` | `--resume <path>` on a copied transcript. Run after another mock scenario. | Free | New turns go to `<session-id>.jsonl` next to the given file (§9) |
| `06-edit-original-file` | Read, then Edit, of an existing file | Free | `tool_use_result.originalFile` gives the diff's "before" side (§8) |
| `10-real-usage` | `get_usage`, `/usage`, `rate_limit_event`, status line in headless mode | **Real tokens**: one small Haiku call on your account | §6 usage sources |
| `11-auth-control` | `claude_authenticate` against a signed-out config | Free; never completes sign-in | §11 sign-in flow |

## Safety

- The driver removes inherited `CLAUDE*` environment variables before starting `claude`. When run from inside a Claude Code session, those variables make `claude` act as a child session (see §13).
- Mock scenarios use a throwaway `CLAUDE_CONFIG_DIR`, so they never touch your real `~/.claude`.
- `10-real-usage` uses your real account, with `--no-session-persistence`, so no transcript is saved. Its log contains your usage figures and account details.
- `11-auth-control` and `auth-login-probe.mjs` use a separate signed-out config folder, and never finish signing in. `auth-login-probe.mjs` may open a browser tab to the sign-in page; close it.
- Logs stay under the temp folder. Don't commit them: some include account details.

## Discord: an app on your account

`discord/user-install.mjs` (2026-11-13) checks whether a Discord app installed to your own account, and in no server, could be Deventry's remote client (DESIGN.md §18, "Remote clients"). Discord documents that such an app's commands and buttons work in a DM with its bot, but not whether the bot can message you first without sharing a server with you, which Deventry needs to say a tab is waiting. Found on 2026-11-13: it can't until you've written to it, and can once you have (DESIGN.md §18, "Discord"). The rest of the steps check what's still to watch. It uses your Discord account and an app you make for it, costs nothing, and needs no `claude`.

1. In the [Developer Portal](https://discord.com/developers/applications), make a **New Application**. Under **Installation**, in **Installation Contexts**, tick **User Install** and untick **Guild Install**.
2. Under **Bot**, **Reset Token** and copy it. Leave the privileged intents off: the DM's text should arrive without them.
3. Run `node spikes/discord/user-install.mjs` in a terminal and paste the token when it asks. It isn't shown, saved or logged.
4. Before adding the app, type `dm`: can the bot message you at all?
5. Open the first link it printed and choose **Add to My Apps**. Type `installed`, then `dm` again.
6. Open the second link, the bot's profile, and **Message** it. In that DM run `/pair`, click a button, and send it a message.
7. Type `dm`, `buttons` (click one of its buttons in Discord), `silent` and `edit`. After each message, type `notified yes` or `notified no`. To see whether your phone notifies you, close Discord on the computer first.
8. Wait 15 minutes or more: `later 20` and leave it running, or `quit`, start it again later and type `dm`. That answers both "15 minutes after" and "after a restart".
9. `quit` prints the findings, with no tokens or ids, to paste back. Delete the app in the Developer Portal when you're done, or keep it for building the client.

It answers its owner only, and turns anyone else away. What it learns stays under `<OS temp>/deventry-discord-spike/`, across runs (`reset` starts again): `state.json`, with your Discord user id and your DM with the bot, and `spike.log`, with your Discord name and what you sent it, so don't commit either. `DISCORD_BOT_TOKEN` skips the question but puts the token in your environment; `DISCORD_API` points the script at a fake Discord.

## Mock server prompts

The mock server picks its reply from keywords in the latest prompt:

| Prompt contains | Reply |
|---|---|
| `WRITE_FILE <path>` | A Write tool call, then "Done with the tool." |
| `EDIT_FILE <path>` | A Read, then an Edit replacing `ORIGINAL LINE` with `EDITED LINE`, then done |
| `RUN_BASH <command>` | A Bash tool call, then done |
| `SLOW` | Text streamed in small chunks over about 20 seconds (for interrupts) |
| anything else | `pong` |

Requests with no tools that mention "title" get `{"title": "Mock session title"}`.

## Scenario format

```jsonc
{
  "description": "What this checks",
  "env": { "NAME": "value" },          // added to the clean environment
  "unsetEnv": ["NAME"],                // removed from it
  "args": ["--model", "claude-haiku-4-5"],  // added after -p and the stream-json flags
  "cwd": "${WORK}",                    // optional, defaults to ${WORK}
  "before": [                          // run before claude starts
    { "removeFile": "${WORK}/a.txt" },
    { "writeFile": { "path": "${WORK}/e.txt", "content": "..." } },
    { "copyLatestTranscriptTo": "${LIB}/copied-session.jsonl" }
  ],
  "watchFile": "${WORK}/a.txt",        // log whether it exists when a tool call or prompt arrives
  "autoPermission": "allow",           // or "deny": how to answer can_use_tool
  "permissionDelayMs": 0,
  "updatedPermissions": [],            // sent with "allow" replies
  "steps": [
    { "control": { "subtype": "initialize", "hooks": null }, "waitFor": { "type": "control_response" } },
    { "user": "hello", "waitFor": { "type": "result" }, "timeoutMs": 60000 },
    { "control": { "subtype": "set_model", "model": "sonnet" },
      "waitFor": { "type": "control_response", "response.request_id": "$last" }, "lastOf": "set_model" },
    { "sleep": 1000 }
  ]
}
```

- `waitFor` matches message fields by dotted path.
- `"$last"` with `lastOf` waits for the reply to the most recent control request of that subtype.
- Placeholders: `${SPIKES}`, `${ROOT}`, `${WORK}` (a git repo), `${CFG}` (the mock scenarios' config folder), `${AUTHCFG}` (a signed-out config folder), `${LIB}`, `${LOGS}` and `${MOCK_URL}`.

## Antigravity

`antigravity/` (2027-01-01, Antigravity CLI 1.6.7, Windows) checks what Deventry would need from `agy acp`. The findings are in DESIGN.md §18, "Google Antigravity CLI, a fourth agent". It uses no account, no tokens and no internet: `agy` runs with a home folder of its own, on a made-up API key, against `mock-gemini.mjs`, a fake Gemini API, and `deny-proxy.mjs` refuses and logs everything else.

1. Get `agy.exe` without installing it, as the installer changes your `PATH`: take `url` and `sha512` from the manifest [Google's install script](https://antigravity.google/cli/install.ps1) reads, download it and check it. Put it in `<temp>/deventry-agy-spike/bin/`, or set `AGY` to its path.
2. Run a scenario, such as `node spikes/antigravity/06-hooks.mjs`. `04-turns.mjs` takes `a` (stopping) or `b` (work in the background). Each prints what it found, and keeps the messages in both directions in `<temp>/deventry-agy-spike/runs/<number>/logs/`. `SPIKE_ROOT` uses another folder.

`15-history.mjs` prints the files it keeps of its conversations, `16-wire.mjs` the raw messages `fake-agy` follows, and `17-points.mjs` which points a copy can be made from. `18-threads.mjs` gives `agy` a tool of Deventry's through `mcp-send.mjs`, a stand-in MCP server (`slow` takes over three minutes, for a tool's time limit), and `19-own-server.mjs` tries it in Plan mode, with a server that won't run, and with one of the same name in the project. `20-usage.mjs` asks for the plan's limits in a running session and beside it.

The prompts script the fake model: `CALL <tool> <json>` (a line for each call), `SAY`, `THINK`, `SLOW <words>` and `FAIL <status>`.

## Grok

`grok/` checks what Deventry would need from `grok agent stdio`. The scripts are **written and not run yet**: they're run once the user has installed Grok Build through Deventry's own installer, which is the reason that installer comes first ([DESIGN.md §18, "xAI Grok Build, a fifth agent"](../DESIGN.md#xai-grok-build-a-fifth-agent)). Their findings go in that section, in `compat/grok-surface.yaml` and in cleaned fixtures. Only `mock-chat.mjs`, the fake model server, was exercised alone, with plain HTTP requests, and the others have only been checked for syntax (`node --check`).

It uses no account, no tokens and no internet. `grok` runs with a home folder of its own (`HOME`, `USERPROFILE` and `GROK_HOME` all point into the run's folder, so the real `~/.grok` and its `auth.json` are never read), on a made-up `XAI_API_KEY`, with a custom model in the throwaway `config.toml` whose `base_url` is `mock-chat.mjs`, an OpenAI-compatible server. Its telemetry and auto-update are turned off there, in the throwaway config only. `deny-proxy.mjs` refuses and logs every other connection, and each script prints what was refused. No script runs `grok login`, which would open a browser and reach SpaceXSI.

1. Install Grok Build the way a user would, through Deventry's **Install Grok Build**, and set `GROK` to the program's path (the first `grok` on `PATH` is used otherwise). Don't install it from the scripts: they never do.
2. Run a scenario, such as `node spikes/grok/01-basic.mjs`. Each prints what it found, and keeps the messages in both directions, the fake server's requests and the refused connections in `<temp>/deventry-grok-spike/runs/<number>/logs/`. `SPIKE_ROOT` uses another folder. Don't commit the logs: read them, and clean what a fixture keeps.

| Script | Asks | Spike question (DESIGN.md §18, "Its spike") |
|---|---|---|
| `00-isolation` | `--version`, the help, `update --check`, `models`, `sessions list`, `inspect`; what it writes and reaches with nothing started | 7, 8 |
| `01-basic` | `initialize`, `session/new` (modes, models, config options), a turn, the tools the model is offered | 1, 2 |
| `02-auth` | signed out; the auth methods; whether `authenticate` takes a key and keeps it; a process without it | 1, 8 |
| `03-permissions` | each mode, yolo and auto, allowed and denied, always allowed, Plan | 3 |
| `04-tools` | every tool's call: name, title, kind, input, output, content; calls made together | 4 |
| `05-sessions` | list, files, load and what it replays, resume, fork, rewind, delete | 5 |
| `06-instructions` | `AGENTS.md`, an added folder, `_meta.rules`, `--rules`; an MCP server at `session/new` and after | 6 |
| `07-hooks` | `PreToolUse` in the home, the project (trusted or not), `.claude/settings.json`, an added folder, and from the client | 3, 6 |
| `08-turns` | a message during a turn, stopping (and a command it started), a failed model call, a second process | 4 |

The prompts script the fake model: `CALL <tool> <json>` (a line for each call), `PARALLEL`, `SAY`, `THINK`, `SLOW <words>`, `FAIL <status>` and `PING`. The tool's name and argument names aren't known until the first request shows them, so `acp.mjs`'s `call()` builds a `CALL` line from a tool's name pattern and the argument names in its schema.
