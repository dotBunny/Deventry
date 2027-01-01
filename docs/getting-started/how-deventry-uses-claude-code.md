---
title: How Deventry uses Claude Code
parent: Getting started
nav_order: 10
summary: "Deventry doesn't replace Claude Code and doesn't call Claude's API itself."
redirect_from: /getting-started/how-claudette-uses-claude-code/
---

# How Deventry uses Claude Code

Deventry doesn't replace Claude Code and doesn't call Claude's API itself. Each Claude Code tab runs the real `claude` program in the tab's folder and draws what it says as a window instead of a terminal. This page says what that means for your settings, your sessions and the programs you see running. Codex, GitHub Copilot and Google Antigravity tabs run the real `codex`, `copilot` and `agy` in the same way: [Codex tabs](../codex/codex-tabs.md), [GitHub Copilot](../copilot/index.md) and [Google Antigravity](../antigravity/index.md) say what's theirs.

## Your configuration loads as in a terminal

A tab runs Claude Code in its streaming mode, which takes its messages as data. By default these load as they do in a terminal:

- your [`CLAUDE.md` files](https://code.claude.com/docs/en/memory) and [settings](https://code.claude.com/docs/en/settings);
- your [hooks](https://code.claude.com/docs/en/hooks) and [MCP servers](https://code.claude.com/docs/en/mcp);
- your [skills](https://code.claude.com/docs/en/skills) and [plugins](https://code.claude.com/docs/en/plugins);
- Claude Code's environment variables, which pass through to `claude`, `CLAUDE_CONFIG_DIR` among them.

Deventry keeps its own settings in its own folder, separate from Claude Code's. See [Where Deventry keeps things](../privacy/where-deventry-keeps-things.md).

{% include unreleased.html %}

In [Skills and plugins](../tabs/skills-and-plugins.md), you can attach a local plugin or hide a skill just for Deventry. Changes to Claude Code's installed plugins affect other clients too and ask first.

## Where a tab differs from a terminal

- **A folder's own configuration.** A terminal `claude` asks before it works in a new folder. A tab doesn't get that question from Claude Code, so Deventry asks first, before Claude Code starts there: see [Folder trust](../permissions/folder-trust.md). A tab started without the folder's configuration leaves out the folder's settings, its `.mcp.json` servers and its `CLAUDE.md`.
- **Allow rules in a project's shared settings.** Claude Code holds these back in this mode until you've trusted the folder in Claude Code itself. Trusting a folder in Deventry doesn't change that.
- **Prompts.** Claude Code's permission questions arrive in Deventry, which shows them as cards: see [Permission cards](../permissions/permission-cards.md).
- **The session's name.** Deventry gives each session the tab's name in Claude Code, so other sessions can message it by name and `claude --resume <name>` finds it. Settings → Agents → Claude Code → **Name each tab's session in Claude Code after the tab** turns that off. See [Reaching other sessions](../threads/reaching-other-sessions.md).

## Where Claude Code keeps sessions

Claude Code writes each session to a file, a transcript, in the `projects` folder of its configuration folder: normally `.claude/projects` in your home folder, or the folder `CLAUDE_CONFIG_DIR` names. Deventry reads these files to show the earlier conversation when a tab comes back, and for [History](../history/history.md). Claude Code deletes transcripts after 30 days by default. A tab that syncs keeps a copy in the [session library](../history/the-session-library.md), which that cleanup doesn't touch.

## Starting Deventry from a terminal inside Claude Code

Claude Code sets variables for the programs it starts, to tell them they're inside a session. If Deventry inherited them, every tab would behave as a child session, and can report you as not signed in. So Deventry removes exactly those variables from the environment of each `claude` it starts, and leaves your own configuration alone. You can run Deventry from a Claude Code session without a problem.

## The programs you see running

Open Task Manager or Activity Monitor and you'll see a `claude` for each tab that has started, plus one more. That one is a hidden helper that never receives a prompt and saves no session. It asks Claude Code for what doesn't belong to a tab: the list of models, your plan's usage and sign-in. Deventry also runs `claude` briefly to check its version and how it was installed, and to update it.

Tabs you haven't sent a message to since launch don't start `claude`, even when you select one to read it, so many pinned tabs cost nothing until used. Closing a tab stops its `claude`, and what it started unless you choose to leave that running. Closing Deventry stops every tab's. See [Processes](../tabs/processes.md).

## When you close Deventry

Closing Deventry's window doesn't end it at once. The window stays while Deventry:

1. Tells your [Telegram or Discord bot](../away/remote-clients.md) it's closing, if one is connected.
2. Stops every tab, all at once. A tab whose agent is working is interrupted first, so the session ends cleanly, and each agent gets a moment to finish writing its session. What the tabs started is stopped too.
3. Saves your scratch pads, the message in each tab's box, and which tabs are open.

With no tab working, that's well under a second. With one in a turn it can take a few seconds, so once it takes a moment the window dims under a card that says what Deventry is doing, such as *Stopping Claude in 3 tabs (1 of 3 done)*, with a bar that fills as it goes, and Joulene waving goodbye. Restarting into an update or a new build shows the same card, with *Installing Deventry 1.2.0…* or *Restarting into the new build…*.

## What Deventry asks Claude Code for on its own

- After your first message in a new session, one small request for a title, which becomes the tab's name.
- A check on a turn that has gone quiet, if you leave check-ins on, as on any agent's tab: see [Check-ins on long turns](../composer/check-ins-on-long-turns.md).

Both are small model calls that count toward your usage, and the tab's token counts include them. Deventry also asks Claude Code for your plan's usage from time to time, for the header.

## Versions

- Deventry needs Claude Code {{ site.claude_code.minimum }} or later and was last tested with {{ site.claude_code.tested }}. Newer versions are allowed.
- It decides what to offer from what Claude Code says it can do, not from its version number.
- When Claude Code sends something Deventry doesn't know, it's skipped and counted, and the session carries on. Settings → Advanced → **Diagnostics** counts them: see [Diagnostics and logs](../troubleshooting/diagnostics-and-logs.md).
- A tab keeps running the version of Claude Code it started with. See [Your agents' updates](../updates/agents-updates.md).

## See also

- [A tour of the window](a-tour-of-the-window.md)
- [An agent is having problems](../troubleshooting/an-agent-is-having-problems.md), for when Claude itself is at fault.
