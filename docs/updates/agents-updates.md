---
title: Your agents' updates
parent: Updates
nav_order: 1
redirect_from: /updates/claude-codes-updates/
summary: "Claude Code, Codex, GitHub Copilot, Google Antigravity and Grok Build: when a new version is out, and installing it."
---

# Your agents' updates

Deventry checks for new versions of each agent it found, Claude Code, Codex, GitHub Copilot CLI, Google Antigravity CLI and Grok Build, tells you when one is out, and installs it for you when it can, or by itself if you'd like. How an agent updates depends on how it was installed. Deventry never restarts a tab to apply an update.

It matters more than it might seem: the agents' own updaters don't run in Deventry's tabs. Claude Code seems to update itself only when it's started in a terminal, and Deventry starts GitHub Copilot, Google Antigravity and Grok Build with their updates turned off, so a tab doesn't change under you. If you only use them in Deventry, Deventry's updates are the ones that happen. A new version is often what brings a new model: Claude Code's list of models is what the installed version offers.

## The badge

A small badge appears at the foot of the sidebar for each agent with something to say: *Claude Code 2.1.354 is ready*. With the sidebar collapsed it's an icon. It appears when:

- a newer version than the one installed is out: your package manager has it, or the agent has released it, or
- the installed version is newer than the one an open tab of the agent is running.

Choose it to open a card with the current and the new version, **What's new** (a link to the agent's changelog or releases), and the actions that apply:

- **Update now** appears when Deventry can install the new version for you. It shows the command's output in the card and reports the new version. When you need to run a command yourself, the card shows it with **Copy** instead.
- **Update on next launch** takes its place when a running tab prevents the update. Before starting the agent's tabs next time, Deventry checks again and runs the update unless the agent turns out to be up to date. **Don't update on next launch** cancels it.
- **Dismiss** hides the badge until a newer version comes along. It stays hidden across restarts, and goes away by itself once no open tab runs an older version.

Each agent's page in Settings → Agents shows the same details and actions, under its installed version and how it was installed. Claude Code's also shows whether it updates itself, its channel, the last update attempt, and any warnings `claude doctor` found, with the fix it suggests.

After installing an agent or changing its path, choose **Check now**. Deventry looks for the program again, using the path you gave it or searching automatically if you left it empty. If the program can't be used, the page says why instead of offering updates for the old one.

*Up to date* means Deventry found no newer version, so there's no **Update now**. *Couldn't find out whether a newer version is out* means it couldn't get an answer, as when you're offline. You can still choose **Update now**: the agent's own updater, or your package manager, looks for a newer version and installs it if there is one. Or choose **Check now** to ask again.

## Tell me, or install them automatically

Each agent's page in Settings → Agents has **Updates**:

- **Tell me when there's one**, the default: the badge and a notification, once for each version, and you choose when.
- **Install them automatically**: Deventry installs a new version as soon as a check finds it, and a notification says when it's installed. Open tabs keep the version they started with, and new tabs use the new one. Where Windows can't replace a program a tab is running (WinGet), it waits for the next launch. An update that needs administrator rights, or that you run yourself (npm's Codex), still only tells you. One that fails isn't tried again by itself: the badge offers it, with what went wrong.
- **Don't check**: no automatic checks and no badge. **Check now** still runs one. If you turned off automatic checks for Claude Code before, this is already selected.

**Install them automatically** is Deventry's choice, and it goes ahead even when the agent's own updates are turned off. Only Claude Code's `DISABLE_UPDATES`, often set by an administrator, stops it: then Deventry shows the version and doesn't offer to update.

## What **Update now** does

### Claude Code

| How Claude Code was installed | How it updates | What Deventry does |
|---|---|---|
| The native installer | Updates itself in the background when you start it in a terminal, unless that's turned off; not, it seems, in Deventry's tabs. The new version is used the next time a `claude` starts. | Tells you an update is out, or installed. **Update now** runs `claude update`. |
| npm | Updates itself, if the npm global folder is writable. | The same. If it can't update, the card shows the fix `claude doctor` suggests. |
| Homebrew | Doesn't update itself. | **Update now** runs `brew upgrade --cask claude-code`, or uses `claude-code@latest` for that cask. |
| WinGet | Doesn't update itself. | **Update now** runs `winget upgrade --id Anthropic.ClaudeCode`. Windows locks a running program, so while a tab runs it, **Update on next launch** takes its place. |
| apt, dnf or apk | Needs administrator rights. | Shows the command, with **Copy**. Run it in a terminal; Deventry doesn't. |

Claude Code's own docs describe [its installation and updates](https://code.claude.com/docs/en/setup).

### Codex

| How Codex was installed | What Deventry does |
|---|---|
| Its own installer (**Install Codex**, or the command from its docs) | **Update now** runs `codex update`. |
| Homebrew | **Update now** runs `brew upgrade --cask codex`, or uses `--formula` for a formula. |
| npm | Shows `npm install -g @openai/codex@latest`, with **Copy**. Run it in a terminal with Codex's tabs closed: Deventry runs the program inside npm's package, which `codex update` may not know as npm's. |

### GitHub Copilot

| How GitHub Copilot CLI was installed | What Deventry does |
|---|---|
| WinGet | **Update now** runs `winget upgrade --id GitHub.Copilot`. While a tab runs Copilot, **Update on next launch** takes its place. |
| Homebrew | **Update now** runs `brew upgrade --cask copilot-cli`, or uses `--formula` for a formula. |
| npm or Copilot's install script | **Update now** runs `copilot update`. New tabs use the version Copilot puts in its cache. |

If Deventry can't tell how you installed Codex or GitHub Copilot, as when it's in a folder of your own, **Update now** runs `codex update` or `copilot update` all the same. If the agent can't tell either, the card shows what it said: update it the way you installed it, then choose **Check now**.

### Google Antigravity

{% include unreleased.html %}

| How Google Antigravity CLI was installed | What Deventry does |
|---|---|
| Homebrew | **Update now** runs Homebrew's upgrade of it. |
| Google's install script, or anywhere else | **Update now** runs `agy update`. |

### Grok Build

{% include unreleased.html %}

| How Grok Build was installed | What Deventry does |
|---|---|
| WinGet | **Update now** runs `winget upgrade --id xAI.GrokBuild`. While a tab runs Grok Build, **Update on next launch** takes its place. |
| Its installer (**Install Grok Build**, or the command from its docs), or anywhere else | **Update now** runs `grok update`. |

If `grok update` can't tell how Grok Build was installed, the card shows what it said: update it the way you installed it, then choose **Check now**.

## Tabs keep their version

Open tabs are never restarted. Each tab's agent keeps the version it started with until you close the tab.

- **New tabs** start on the newly installed version.
- **To move an open tab** to it, close the tab and open a new one, or reopen the session from [History](../history/history.md).
- **Pinned tabs** pick it up the next time Deventry launches, because restored tabs start new processes.

A tab running an older version says so in its tooltip: *Running 2.1.284; 2.1.290 is installed. New tabs use 2.1.290.*

## When Deventry checks

At launch and every 4 hours, Deventry asks each agent it found for its version. It asks Homebrew or WinGet what's newer when it can. Otherwise, it reads the agent's release tags on npm, however you installed the agent, Google's own list of releases for Google Antigravity, or x.ai's own note of the newest version for Grok Build. It follows the channel `claude doctor` reports for Claude Code. The request doesn't sign in: see [What leaves this computer](../privacy/what-leaves-this-computer.md).

- If the agent's own installer doesn't have the advertised version yet, the card says so and waits for a newer release. If Homebrew or WinGet finds nothing newer, Deventry waits until the next check to offer the update again.
- If a check can't reach npm or Google's list, Deventry can still notice a new version another program has installed.
- An agent found later, from the start screen or its page in Settings, starts its checks then.
- If an agent's program doesn't answer, as a program just updated sometimes doesn't, Deventry goes on using it. If the program is gone, its new tabs can't start until Deventry finds it. Either way, Deventry looks again after 5 minutes, even with **Don't check**. **Check now** looks at once.

## A version that's too old

Deventry needs Claude Code {{ site.claude_code.minimum }} or later. With an older one, Claude Code's part of the start screen offers **Update now** before any of its tabs starts: see [The first launch](../getting-started/the-first-launch.md) and [An agent missing or too old](../troubleshooting/an-agent-missing-or-too-old.md).

## Settings

- Settings → Agents → each agent's page → **Updates**: **Tell me when there's one** by default. Each computer has its own.
- Settings → [Notifications](../away/notifications.md) → **An agent's update is ready**: a notification for each agent and version when Deventry isn't in front.

## See also

- [Deventry's updates](deventrys-updates.md), for updating Deventry itself.
- [How Deventry uses Claude Code](../getting-started/how-deventry-uses-claude-code.md).
