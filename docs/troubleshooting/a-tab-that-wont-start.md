---
title: A tab that won't start
parent: Troubleshooting
nav_order: 3
summary: "A tab that can't start, or whose agent stops, says why, and Restart picks the session up again."
---

# A tab that won't start

A tab that can't start, or whose agent stops, shows an error icon in the sidebar. Its row and its [info card](../tabs/the-tab-info-card.md) say what went wrong: the last line the agent wrote to its error output, or why it couldn't start. If you aren't looking at the tab, you also get a notification, such as *Claude Code stopped unexpectedly (exit code 3).*

## Restart

When a tab's agent has stopped, a **Restart** button appears in the status line under the message box. It starts the agent again and resumes the same session, so the conversation carries on. If the reason is still there, the tab fails again with the same message.

## The reasons a Claude Code tab gives

Claude Code tells Deventry why it refused to start, and the tab puts it in words with what to do, followed by what Claude Code said. The common ones:

- **Your organization's settings.** They don't allow the sign-in or the provider this session is set up for, require a sign-in you don't have, or couldn't be loaded or were refused. Check the network or proxy, sign in with another account, or ask an administrator. A tab says, for example, *You're signed in to an organization your organization's settings don't allow. Sign in with another account.*
- **An API key conflict.** Your organization requires its own sign-in, but an API key, auth token or `apiKeyHelper` is set. Remove it, then restart the tab.
- **A proxy setting that isn't a URL.** Fix or unset it, then restart the tab.
- **A configuration file that isn't valid JSON.** Claude Code won't start until it's repaired, such as `~/.claude.json` after a crash or a full disk. What Claude Code said names the file and how to restore it from its backup. Fix it, then restart the tab.
- **A sandbox that can't run.** Your settings require Claude Code's sandbox, and it can't run here, for example because `bubblewrap` isn't installed on Linux. Make it available, or have the requirement changed.
- **Git for Windows missing.** Claude Code needs Git Bash to run commands on Windows. Install it from [git-scm.com](https://git-scm.com/downloads/win), then restart the tab.
- **Claude Code too old.** Update it in Settings → Agents → Claude Code, then restart the tab. See [Your agents' updates](../updates/agents-updates.md).
- **Bypass permissions mode as root.** Claude Code won't use that mode as root. Choose another permission mode in the tab's **Tab settings…**, then restart.
- **A conversation held by a background session.** It's running as a background session in Claude Code. Stop it there, or open a copy from [History](../history/history.md).
- **A worktree Claude Code won't resume the session in.** Restarting the tab may work.
- **Claude Code's temporary folder.** It's unsafe or couldn't be created.

A reason Deventry doesn't know yet shows Claude Code's own words.

## The reasons a Codex or GitHub Copilot tab gives

A Codex or GitHub Copilot tab says *Couldn't start Codex* or *Couldn't start GitHub Copilot* with what the agent said. The common ones:

- **It isn't found any more.** Its program was moved or uninstalled. Check its page in Settings → Agents: see [An agent missing or too old](an-agent-missing-or-too-old.md).
- **It isn't signed in.** See [below](#signed-out).
- **Its own configuration.** Codex won't start a session when its `config.toml` has a mistake, or names an MCP server it needs that doesn't start. Run `codex` in the same folder in a terminal: it says the same, with more to go on.
- **An argument of yours.** A wrong one in **Extra arguments when a tab starts codex** or **Extra arguments when a tab starts copilot** can stop every one of its tabs. Clear it on the agent's page in Settings → Agents, then restart the tab.
- **The model isn't yours.** A model chosen for new tabs that your plan no longer has. Choose another in the tab's **Tab settings…** or on the agent's page.

## Signed out

If Claude Code isn't signed in, a banner offers **Sign in**, and the tab waits. A Codex or GitHub Copilot tab says *Codex isn't signed in* or *GitHub Copilot isn't signed in*: sign in from Settings → Agents, or the agent's line in the header, then choose **Restart**. See [Signing in](signing-in.md).

## A folder that's gone

If the tab's folder was deleted or moved, the tab says *The folder … no longer exists. If it moved, choose where it is now and the session carries on there.* It offers:

- **Choose folder…**, for a folder that moved, or another clone of the same project. The tab moves to that folder's group and the session carries on there.
- **Unpin and close**, or **Close tab** for a tab that isn't pinned.

The same happens when the agent can't use the folder, for instance because it can't be read.

## A session that's gone

Claude Code deletes transcripts after 30 days by default, and any agent's sessions can be deleted by hand. A restored tab whose session is gone from this computer and from the [session library](../history/the-session-library.md) says *The earlier conversation couldn't be found here or in the session library (Claude Code may have cleaned it up). You can start a new session in this folder.* It doesn't start one by itself:

- **Start a new session** starts one in the same folder, keeping the tab's name, pinned state, settings and suffixes.
- **Unpin and close** (or **Close tab**) closes it.

## The tab is waiting for you

A tab waiting on the trust question, a permission prompt or a sign-in isn't broken. It shows as needing input, and `Ctrl/Cmd+J` goes to the next tab that is waiting. See [Folder trust](../permissions/folder-trust.md).

## See also

- [A tab that seems stuck](a-tab-that-seems-stuck.md), for a tab that started and then went quiet.
- [Closing and restoring](../tabs/closing-and-restoring.md)
- [Diagnostics and logs](diagnostics-and-logs.md)
