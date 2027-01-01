---
title: Folder trust
parent: Permissions and prompts
nav_order: 6
summary: "A folder can carry its own configuration for its agents: hooks, commands, environment variables, MCP servers."
---

# Folder trust

A folder can carry its own configuration for its agents: hooks, commands, environment variables, MCP servers. In a terminal, an agent asks before it works in a folder for the first time. When another app starts it, as Deventry does, Claude Code doesn't ask ([its permissions docs](https://code.claude.com/docs/en/permissions#what-runs-before-you-trust-a-folder) explain), and a cloned repository could run anything as its tab starts. A tab never shows any agent's own question about a folder, so Deventry asks first, once for every agent, before a tab of any agent starts in a folder you haven't trusted.

## The question

The tab shows a card above the composer, *Trust this folder?*, listing what the folder's configuration would make each agent run, under the agent's name: the tab's own agent first, then each other agent you've set up. Each item has the file that says so.

For Claude Code:

| Row | What it is |
|---|---|
| **Hook** | A hook in the folder's `.claude/settings.json` or `.claude/settings.local.json`, with its event and the command (or the address it sends to). |
| **Command** | A helper command, such as an API key helper or a cloud sign-in refresh. |
| **Environment variables** | The names an `env` block sets, not their values, which can be secrets. |
| **MCP server** | A server in a `.mcp.json` in the folder or a folder above it, with the command it starts or its address. |
| **Plugin** | A plugin the settings turn on. |
| **Skill with hooks** | A project skill with hooks in its frontmatter. |
| **Allowed without asking** | Allow rules in the folder's `.claude/settings.local.json`. |

For GitHub Copilot:

| Row | What it is |
|---|---|
| **Hook** | A hook in the repository's `.github/hooks` folder, with its event and the command it runs on your system. |
| **MCP server** | A server in a `.mcp.json` or `.github/mcp.json` in the repository, with the command it starts or its address. |

For Google Antigravity:

| Row | What it is |
|---|---|
| **Hook** | A hook in the folder's `.agents/hooks.json`, with its event and the command it runs. |
| **MCP server** | A server in the folder's `.agents/mcp_config.json`, with the command it starts or its address. |

Codex has nothing on the card: it uses a project's own `.codex` configuration only once you've trusted the project in Codex itself, and runs a hook only once you've reviewed it there.

The tab's row says it needs input while the card is up, and a message you send meanwhile goes once you've answered. A folder with nothing to list starts without asking.

A folder you trusted that gains something later, say an MCP server from a pull, asks again at its next tab of any agent. The card then says what's new since you trusted it, and marks those lines **New**.

## Answering

- **Trust this folder** starts the tab as usual and remembers the folder, for every agent: a Codex tab after a Claude Code tab doesn't ask again. Folders inside it are trusted too.
- **Start without it** starts the tab without the folder's configuration, each agent in its own way:
  - Claude Code starts without the folder's own settings, its `.mcp.json` servers and its `CLAUDE.md`.
  - An agent with nothing of its own on the card, such as Codex in a folder with Claude Code's hooks, starts without your trusting the folder, and runs none of it.
  - GitHub Copilot and Google Antigravity have no way to start without a folder's hooks and servers, so their tabs don't offer it, and the card says so.

  A note in the conversation says what it did, and Deventry remembers the choice for the tab.
- **Close tab** closes it. For a pinned tab the button says **Unpin and close**.

To use the folder's configuration after **Start without it**, open the tab's menu and choose **Trust this folder**. The tab starts again with it.

## Which folders are trusted

Trust is kept on this computer and doesn't sync. The first time Deventry runs with this feature, it trusts the folders you already use: your open tabs', and your recent and favorite folders.

Claude Code's own trust, the one it records when you accept its terminal dialog, isn't read or changed. Trusting a folder in Deventry doesn't change how Claude Code treats the folder's shared allow rules, which it still holds back until the folder is trusted in Claude Code itself.

## Settings

Settings → Agents → All agents → **Ask before using a new folder's own configuration** (on by default). Turn it off and every agent's tabs start in every folder without asking.

Under it, **Trusted folders** lists the folders you've trusted. **Remove** forgets one, and its next tab asks again.

## See also

- [Your first tab](../getting-started/your-first-tab.md): meeting the question for the first time.
- [How Deventry uses Claude Code](../getting-started/how-deventry-uses-claude-code.md): what a tab loads from a folder once it's trusted.
