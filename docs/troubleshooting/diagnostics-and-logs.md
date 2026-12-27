---
title: Diagnostics and logs
parent: Troubleshooting
nav_order: 8
summary: "When something looks wrong, Deventry has a page of diagnostics and two kinds of logs to look at."
---

# Diagnostics and logs

When something looks wrong, Deventry has a page of diagnostics and two kinds of logs to look at. All of it is in Settings → Advanced.

## Diagnostics

The **Diagnostics** section of Settings → Advanced shows:

- **Claude Code**, the installed version, and **Minimum supported Claude Code version**.
- **Login shell environment**: whether Deventry used your login shell's, and if not, why. See [Your agent can't find a program](your-agent-cant-find-a-program.md).
- **Keeping the computer awake**: whether it's being kept awake, for how many connected tabs, or why not.
- What Claude Code sent this run that Deventry doesn't know yet, in words: the message types it skipped and how many times, the new fields it saw, and how many lines couldn't be read.

Claude Code adds things between versions, and Deventry is built to skip what it doesn't know. Unknown messages and fields are ignored, and a line that can't be read never ends a session. A count here after a Claude Code update is worth a [bug report](reporting-an-issue.md). **Refresh** shows the page as it is now.

**Copy diagnostics** puts a report on the clipboard for a bug report: Deventry's version and how it was installed, the operating system, Claude Code's version and the path it runs from, the minimum version, the login shell line, the Claude app and keep-awake lines, whether protocol logging is on, and the counts above. The path to `claude` can hold your user name, so read the report before you post it.

## In the conversation

- *Deventry couldn't show part of this conversation (…). The session carries on.* A message arrived that Deventry failed to draw. It's logged and the rest of the conversation is unaffected.
- *Unsupported message from Claude Code*, a collapsed row with the raw message in it, shows for messages Deventry skips while protocol logging is on.

## Deventry's log

Deventry always writes its own warnings and errors to `deventry.log`, including anything nothing else caught. It's in the `logs` folder of Deventry's data folder, kept under 2 MB: past that it becomes `deventry.1.log`, replacing the one before. Settings → Advanced → **Open data folder** opens the data folder, which is:

| System | Data folder |
|---|---|
| Windows | `%LOCALAPPDATA%\Deventry` |
| macOS | `~/Library/Application Support/Deventry` |
| Linux | `~/.local/share/deventry` |

## The protocol log

**Log protocol traffic** (off by default) writes everything each session sends and receives, one file per session, to help find out what an agent did differently. It applies to tabs started after you turn it on.

- The files are in the `protocol` folder inside `logs`. **Open log folder** opens it.
- They hold your prompts and file contents, and are deleted after 7 days. Don't post one without reading it.
- Sign-in secrets are taken out of each line before it's written: the pasted code and its state, values under the usual names for tokens, keys and passwords, and the `code` and `state` of an address.

Turn it on, make the problem happen again, turn it off, and attach only the part that matters.

## Settings

Settings → Advanced:

- **Log protocol traffic**: off by default.
- **Open log folder** and **Open data folder**.
- **Copy diagnostics** and **Refresh**, under **Diagnostics**.
- **Extra arguments when a tab starts claude**, and Codex's and GitHub Copilot's, on each agent's page in Settings → Agents, which are added after Deventry's own to the program each tab starts, for tabs started after the change. A wrong one can stop tabs starting: clear it when you troubleshoot.

## See also

- [Reporting an issue](reporting-an-issue.md)
- [Advanced](../settings/advanced.md)
- [Where Deventry keeps things](../privacy/where-deventry-keeps-things.md)
