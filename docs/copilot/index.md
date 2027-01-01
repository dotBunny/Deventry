---
title: GitHub Copilot
parent: Agents and threads
nav_order: 4
summary: "GitHub Copilot CLI in Deventry: adding it, its models and modes, its premium requests, and what its tabs can't do."
---

# GitHub Copilot

GitHub Copilot CLI is GitHub's coding agent, on the models your Copilot plan has, signed in with your GitHub account. Deventry runs it in tabs, on its own or beside other agents' tabs. A Copilot tab has most of what this guide describes: the conversation and its cards, Changed files, permission prompts, the model and effort, its plan as the to-do list, subagents and History. This page covers what's Copilot's own. [Choosing an agent](../getting-started/choosing-an-agent.md) compares it with Claude Code and Codex.

{% include shot.html name="guide/copilot/copilot-tab" alt="A GitHub Copilot tab, Slow motion on near misses, in orbit-game's group: Copilot's replies headed Copilot with its icon, its tool calls, and the composer saying Message Copilot with Auto (Fusion), High and Agent under it. The header's left shows this month's premium requests, 87 of 300, as a bar with when they reset, and Copilot's line at the right is outlined." %}

## Adding Copilot

Install GitHub Copilot CLI as [GitHub's docs](https://docs.github.com/en/copilot/how-tos/set-up/install-copilot-cli) say. When no agent is ready yet, the start screen gives the command for your system: choose **GitHub Copilot** in its **Agent** list, run the command in a terminal, then click **Look again**, and **Sign in** once it's found ([The first launch](../getting-started/the-first-launch.md#the-start-screen)). Once Copilot is signed in, Deventry opens on it, with or without Claude Code. Deventry looks for it as it starts: on your `PATH`, and where Copilot's installers put it. Settings → Agents → **GitHub Copilot** says what it found in its first section, with the version and how it was installed, and under **Path to Copilot** where it is, which shows as dots until you click **Show** ([Paths stay hidden until you ask](../settings/the-settings-window.md#paths-stay-hidden-until-you-ask)); if Copilot is somewhere Deventry doesn't look, type its path in **Path to Copilot**, or **Browse…** to it, then click **Check now**.

Under **Accounts**, **Default** is your own sign-in: **Sign in** runs Copilot's own `copilot login`, which opens your browser to sign in with your GitHub account, as it would in a terminal, and **Sign out…** asks first, then signs Copilot out. Deventry never reads or keeps Copilot's credentials: Copilot keeps them. A sign-in that comes from GitHub CLI or a `GH_TOKEN` variable is signed out there instead. For a GitHub Enterprise Cloud account with data residency, type its host, such as `example.ghe.com`, in **GitHub host**, and every Copilot Deventry starts signs in there.

{% include shot.html name="guide/copilot/settings-copilot" alt="Settings → Agents → GitHub Copilot: the version found and how it was installed, Check now, Updates, Path to Copilot with its path hidden as dots behind Show, and Browse…, and Accounts with Default signed in to GitHub, Sign out… and GitHub host." %}

**New GitHub Copilot tabs** sets the model, effort and mode a new Copilot tab starts with. **Model** lists the models your account has, with **Copilot's default** first. **Effort** is one of the chosen model's levels, **The model's default** unless you choose one. It applies to new sessions only, not to a conversation you pick up again.

{% include unreleased.html %}

Set **Updates** to **Tell me when there's one** (the default), **Install them automatically** or **Don't check**. **Check now** looks for Copilot again and checks for a newer version even with automatic checks off. See [Your agents' updates](../updates/agents-updates.md#github-copilot).

Under **Sessions**, **Extra arguments when a tab starts copilot** adds arguments after Deventry's own to the `copilot` each Copilot tab starts ([Advanced](../settings/advanced.md#extra-arguments)).

**Skills & plugins** lets you attach local skill folders and plugins to future Copilot tabs. The **Skills** window shows only the skills Deventry can match to commands the session offers. See [Skills and plugins](../tabs/skills-and-plugins.md).

## Auto (Fusion) tiers

With **Auto (Fusion)**, Copilot chooses a model for each turn. The effort button next to the model sets the **tier** instead. Choose **Standard**, **High** or **Max** there or in **Tab settings…**. Copilot takes a tier only when it starts, so Deventry waits for the current turn and any queued messages to finish, then restarts Copilot in that tab with the same conversation and permission mode. Your other tabs and new-tab settings don't change.

**The default tier** leaves the choice to Copilot for a new conversation. Copilot keeps the last tier when it resumes, so you can't reset an existing conversation that way. To use the default, choose **The default tier** in Settings and start a new tab.

## Copilot tabs

Once Copilot is found, a folder group's menu offers **New GitHub Copilot tab here**, and the folder's next new tabs start Copilot too, until you choose another agent there. While a Copilot tab is selected, the header's left shows Copilot's premium requests this month, as a bar with when they reset, or the GitHub account Copilot is signed in to when it can't say them, and its line at the header's right, with GitHub's status for Copilot, is outlined: see [Your agents in the header](../usage/your-agents-in-the-header.md).

A Copilot tab has Copilot's own modes:

- **Agent** asks before changing files or running commands, on a [permission card](../permissions/permission-cards.md).
- **Plan** plans, and asks its questions, before changing anything.
- **Autopilot** lets Copilot run commands and change files without asking, and keep going until the task is done. Choose **Enable Autopilot** to confirm, or **Cancel** to keep the current mode. A red warning above the composer stays visible while Autopilot is on.

Deventry's notes for the folder, such as the project's and the Perforce workspace's, reach Copilot as custom instructions, in a folder of the tab's own under Deventry's data folder; your project's own files aren't changed. When Settings → Agents → All agents → **Subagents** says not to use them, Copilot starts without its tools for them.

In a repository with Copilot hooks in `.github/hooks`, or MCP servers in a `.mcp.json` or `.github/mcp.json`, the first tab of any agent asks whether to trust the folder, listing them under **GitHub Copilot**. A Copilot tab can't start without them, so its card offers only **Trust this folder** and closing the tab: see [Folder trust](../permissions/folder-trust.md).

A Copilot tab picks up where it left off: when Deventry restarts, or from History, Copilot loads the session and hands its earlier conversation back to show. If Copilot no longer has the session, the tab says its earlier conversation is gone and offers **Start a new session**. A tab that starts while Copilot isn't signed in says so: sign in from Settings → Agents → GitHub Copilot, or Copilot's line in the header, then **Restart** the tab.

## What a Copilot tab doesn't do

- It can't be a thread, as Copilot has no way to send sub-threads messages; it can be a sub-thread of another agent's thread.
- It can't go back to an earlier message, branch or open a copy, and its menu has no **Duplicate tab**: Copilot can't carry a session on from a point in it.
- Its sessions stay on this computer: **Sync to other machines** isn't offered, and History on your other machines doesn't list them. Copilot keeps its sessions itself, and Settings → Agents → GitHub Copilot says so under **Sessions**. Copilot's own sync of your sessions to your GitHub account, if it's on, is Copilot's.
- Its usage is premium requests, not tokens: its meter is the month's premium requests, which warn at the same levels as a session ([Alerts](../usage/alerts.md)). [The Usage window](../usage/the-usage-window.md) and the tab's [Tokens tool window](../usage/token-breakdown.md#the-tokens-tool-window) count its tokens and turns with no cost, and the Tokens window has a **Premium requests** tile.
- What's Claude Code's own, such as the Claude app, usage credits and Ultracode, isn't offered, and neither are other accounts, the **MCP** tool window or a worktree of the tab's own. [What each agent can do](../getting-started/choosing-an-agent.md#what-each-agent-can-do) has the whole list.

Copilot support is based on work by Nick Helish.
