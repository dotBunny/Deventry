---
title: Choosing an agent
parent: Getting started
nav_order: 1
summary: "Claude Code, Codex, GitHub Copilot, Google Antigravity or Grok Build: which models each one gives you, what you pay with, and what each can do in Deventry."
---

# Choosing an agent

Deventry is a window for the coding agent you use, not an agent of its own. It runs Anthropic's **Claude Code**, OpenAI's **Codex**, **GitHub Copilot** (its CLI), **Google Antigravity** (its CLI) and SpaceXSI's **Grok Build**. You need one of them, whichever you have a plan for, and you can add the others whenever you like. Tabs on different agents sit side by side, in the same project if you want.

Deventry itself is free and has no account. You pay your agent's maker what you pay already, and Deventry shows you how much of it you've used.

## Which one to start with

| If you have | Start with | Models |
|---|---|---|
| A Claude plan (Pro, Max, Team or Enterprise) or an Anthropic Console account | **Claude Code** | Claude's |
| A ChatGPT plan with Codex | **Codex** | OpenAI's GPT models |
| A GitHub Copilot plan | **GitHub Copilot** | The ones your plan has, from several makers, or **Auto (Fusion)**, which picks one for each turn |
| A Google account, on any plan, or a Gemini API key | **Google Antigravity** | Google's Gemini models, and the others your plan has |
| A Grok account, or an xAI API key | **Grok Build** | The ones Grok Build offers you |
| An Anthropic API key | **Claude Code**, with an [API-key account](../accounts/api-key-accounts.md) | Claude's |
| An OpenAI API key | **Codex**, with a [Codex account](../codex/codex-accounts.md) | OpenAI's GPT models |
| Amazon Bedrock, Google Cloud or Microsoft Foundry | **Claude Code**, with a [cloud provider account](../accounts/cloud-provider-accounts.md) | Claude's, through your provider |
| A computer that can run a model of its own | **Claude Code**, with an [Ollama or llama.cpp account](../accounts/ollama-and-llama-cpp-accounts.md) | Yours, for nothing |
| None of these yet | [The demo](trying-the-demo.md) | None: made-up projects, to see what Deventry is like |

When Deventry opens with no agent ready, its [start screen](the-first-launch.md#the-start-screen) has each of them to choose from. It can install Claude Code, Codex or Grok Build for you, gives you the command that installs Copilot CLI or Antigravity CLI, and signs you in to any of them.

## What works with every agent

Most of Deventry doesn't mind which agent a tab runs. Every agent's tabs have the [conversation](../conversation/index.md) and its cards, [Changed files](../changes/changed-files.md) with diffs and **Revert**, [permission prompts](../permissions/permission-cards.md), questions and plans as cards, the agent's own [modes](../permissions/permission-modes.md) and [models](../composer/model-effort-and-output-style.md), [subagents](../conversation/subagents.md) and the [agent map](../plans/the-agent-map.md), the task list, [History](../history/history.md), [notifications](../away/notifications.md), [timed messages](../away/timed-messages.md) and your [Telegram or Discord bot](../away/remote-clients.md). [Project files](../project-files/index.md) and [Project tools](../project-tools/index.md) are the project's, whatever its tabs run.

## What each agent can do

The rest depends on the agent. Claude Code has been in Deventry the longest and gives it the most to work with, so it has the most features. The guide says under a page's title which agents its feature works with.

| Feature | Claude Code | Codex | GitHub Copilot | Google Antigravity | Grok Build |
|---|---|---|---|---|---|
| [Go back to an earlier message, branch and open a copy](../conversation/rewind-and-branch.md) | ✓ | ✓ | — | ✓ | — |
| [Sync its sessions to your other machines](../history/syncing-a-tab.md) | ✓ | ✓ | — | — | — |
| [Be a thread (any agent's tab can be a sub-thread)](../threads/what-threads-are.md) | ✓ | ✓ | — | ✓ | — |
| [Start in a worktree of its own](../tabs/worktree-tabs.md) | ✓ | — | — | — | — |
| [Run a folder or a tab under an API key](../accounts/index.md) | ✓ | ✓ | — | — | — |
| [Run on a cloud provider or a local model](../accounts/index.md) | ✓ | — | — | — | — |
| [Show its plan's limits, and wait for one to reset](../usage/when-a-limit-stops-a-task.md) | ✓ | ✓ | — | — | — |
| [Message other sessions on this computer with @](../threads/reaching-other-sessions.md) | ✓ | — | — | — | — |
| [Name its tab after the first prompt](../tabs/names-marks-and-pins.md) | ✓ | — | — | — | — |
| [Show its MCP servers, and sign in to them](../tabs/mcp-servers.md) | ✓ | — | — | — | — |
| [Suggest your next prompt](../composer/prompt-suggestions.md) | ✓ | — | — | — | — |
| [Ultracode](../composer/model-effort-and-output-style.md#ultracode) | ✓ | — | — | — | — |
| [Output styles](../composer/model-effort-and-output-style.md#output-style) | ✓ | — | — | — | — |
| [The prompt cache's countdown](../usage/the-prompt-cache.md) | ✓ | — | — | — | — |
| [Connect to the Claude app](../away/the-claude-app.md) | ✓ | — | — | — | — |
| [Use usage credits past a limit](../usage/tabs-that-dont-use-usage-credits.md) | ✓ | — | — | — | — |
| [Claude Docs](../plans/claude-docs.md) | ✓ | — | — | — | — |

GitHub Copilot and Google Antigravity show their limits too, though their tabs can't wait for one to reset. Copilot counts premium requests rather than a session and a week: the header shows [this month's](../copilot/index.md#copilot-tabs), with when they reset. Antigravity's are read [after a turn you send and when you open its details in the header](../antigravity/index.md#its-plans-limits). Grok Build doesn't say its limits to Deventry yet, and it has less of the rest of this guide than the others do: [its page](../grok/index.md#what-a-grok-build-tab-doesnt-do-yet) lists what's missing.

The same list is in Deventry, at the end of Settings → Agents → All agents. A tab's menu leaves out what its agent can't do, and ends with a line that says so.

## Using more than one

- **Open a tab on another agent.** Set it up in Settings → Agents, then right-click a project's group in the sidebar and choose **New Codex tab here**, or whichever you want. The [new tab picker](../tabs/opening-tabs.md#choosing-the-agent-account-and-model) has the agent under its list of folders.
- **Each folder remembers.** A folder's next new tab starts the agent its last one did, and a folder with none yet starts your [default agent](../tabs/opening-tabs.md#the-default-agent), Claude Code when it's ready unless you choose another in Settings → Tabs. A tab keeps its agent: a conversation can't move to another.
- **See them all in the header.** Each agent you use has a line at the [header's right](../usage/your-agents-in-the-header.md), with what's left of its limits, and the meters at the left are the selected tab's agent's.
- **Share a job out.** A [thread](../threads/index.md) on Claude Code, Codex or Google Antigravity hands work to its sub-threads, and those can be any agent's tabs.
- **Carry on at a limit.** With Settings → Agents → All agents → **Offer to continue in the other agent** on, a tab that stops at its agent's limit offers to [continue in another](../codex/codex-and-usage.md#continuing-in-the-other-agent).

## See also

- [How Deventry uses Claude Code](how-deventry-uses-claude-code.md), [Codex](../codex/index.md), [GitHub Copilot](../copilot/index.md), [Google Antigravity](../antigravity/index.md) and [Grok Build](../grok/index.md), for each agent's setup and what's its own.
- [Signing in](signing-in.md).
