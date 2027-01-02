---
title: Advanced
parent: Settings
nav_order: 9
summary: "Settings → Advanced is for the things you reach for when something isn't working: protocol logging, Deventry's folders and Diagnostics."
---

# Advanced

Settings → Advanced is for the things you reach for when something isn't working. It holds protocol logging, two shortcuts to Deventry's folders, and Diagnostics. For when you want an agent to start with an option Deventry doesn't have a setting for, each agent's page has extra arguments.

## Extra arguments

Each agent's page in Settings → Agents ends its **Sessions** section with extra arguments for the program its tabs start: **Extra arguments when a tab starts claude** for Claude Code, **Extra arguments when a tab starts codex** for Codex, **Extra arguments when a tab starts copilot** for GitHub Copilot, and **Extra arguments when a tab starts agy** for Google Antigravity, and **Extra arguments when a tab starts grok** for Grok Build. Each takes command-line arguments, such as `--add-dir ../shared`, which Deventry adds after its own every time a tab of that agent starts. They apply to tabs started after you change them, so open a new tab, or close one and open it again, to pick them up.

{% include unreleased.html %}

- **Spaces separate them, except inside double quotes**, so a path with spaces stays one argument: `--add-dir "C:\My Projects\shared"`. The quotes themselves aren't passed on, except in a value in braces or brackets, whose quotes are its own: `--settings {"model":"opus"}`.
- **Only the tab's program gets them.** Deventry's own background `claude`, and signing in, start without them, so a wrong one can't stop you signing in. Claude Code's was called **Extra arguments for every claude process** until now, though Deventry's background `claude` never got them.
- **Every agent has them.** Codex's go after `app-server` and Deventry's own settings for it; one that sets Codex's Windows sandbox (`-c windows.sandbox=…`) keeps Deventry from trying the other sandboxes. GitHub Copilot's, Google Antigravity's and Grok Build's go after the flags Deventry starts them with.

Deventry already passes the arguments it needs to talk to each agent. An extra argument that changes how the program talks, such as its input or output format, can stop a tab from working. If a tab stops starting after you add one, empty the box. What each program takes is in its own docs: [Claude Code's CLI reference](https://code.claude.com/docs/en/cli-reference), `codex app-server --help` and `copilot --help`.

## Log protocol traffic

**Log protocol traffic** writes everything each session sends to and receives from its agent to the log folder. It's meant for bug reports: when an agent changes, a log shows exactly what changed. It applies to tabs started after you turn it on.

With it on, a message Deventry can't read also appears in the conversation, as a collapsed row, *Unsupported message from Claude Code* or the agent that sent it, with the raw message inside.

{: .warning }
A protocol log holds your prompts and the contents of files the agent read. Deventry deletes logs after 7 days, but check one before you share it.

## The log and data folders

- **Open log folder** opens the folder with the protocol logs, and with `deventry.log`, the file where Deventry notes its own problems.
- **Open data folder** opens the folder where Deventry keeps its settings, its saved tabs, usage history and drafts.

[Where Deventry keeps things](../privacy/where-deventry-keeps-things.md) lists what's in them.

## Diagnostics

The page's **Diagnostics** section shows how Deventry is getting on with Claude Code, and with this computer:

- **Claude Code** is the installed version, or "Not found".
- **Minimum supported Claude Code version** is the oldest one Deventry works with.
- **Login shell environment** says, on macOS and Linux, whether Deventry used your login shell's environment, which shell, how long it took, or why it didn't. It never shows the variables themselves.
- **Keeping the computer awake** says whether the computer is being kept awake for tabs connected to the Claude app, or why not.
- Under them, counts from this run: the message types Claude Code has sent that Deventry doesn't know, the new fields it has seen, and the lines it couldn't read. Deventry skips what it doesn't know without a problem, so a count here after a Claude Code update isn't an error, but it's worth a bug report.

**Copy diagnostics** copies the same, with Deventry's version, your OS and whether protocol logging is on, for pasting into a bug report. **Refresh** reads them again. [Diagnostics and logs](../troubleshooting/diagnostics-and-logs.md) says more about using them, and [Reporting an issue](../troubleshooting/reporting-an-issue.md) about the report.

## Settings

They stay on this machine, and can't be overridden per tab. **Reset to defaults** by each one's heading puts it back.

| Setting | Where | Default |
|---|---|---|
| **Extra arguments when a tab starts claude** | Settings → Agents → Claude Code → Sessions | Empty |
| **Extra arguments when a tab starts codex** | Settings → Agents → Codex → Sessions | Empty |
| **Extra arguments when a tab starts copilot** | Settings → Agents → GitHub Copilot → Sessions | Empty |
| **Extra arguments when a tab starts agy** | Settings → Agents → Google Antigravity → Sessions | Empty |
| **Extra arguments when a tab starts grok** | Settings → Agents → Grok Build → Sessions | Empty |
| **Log protocol traffic** | Settings → Advanced → Logs and files | Off |

## See also

- [Every setting](every-setting.md) for the other pages.
- [Your agents' updates](../updates/agents-updates.md) for the version of each agent Deventry found.
