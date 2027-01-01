---
title: Codex tabs
parent: Codex
nav_order: 2
summary: "Opening a Codex tab, its modes, and how plans, subagents, threads and going back work in it."
---

# Codex tabs

A Codex tab is a tab like any other, running Codex. A tab keeps its agent: a conversation can't move from one to the other, though [Codex's usage](codex-and-usage.md#continuing-in-the-other-agent) covers handing the work over.

{% include shot.html name="guide/codex/codex-tab" alt="A Codex tab, Load older inventory saves, in tidepool's group: Codex's replies headed Codex with its icon, a Read file, a Search and a Create file tile, and the composer saying Message Codex with GPT-5.5-Codex, Medium and Auto under it. The tab's row has Codex's icon, and the header shows Codex's session and weekly usage, and the account Codex is signed in to with its Pro plan." %}

## Opening one

Once Codex is [added](adding-codex.md), right-click a folder group's header and choose **New Codex tab here**. **New Claude Code tab here** is beside it.

{% include shot.html name="guide/codex/new-codex-tab" alt="A folder group's menu, its Tabs section listing New tab here, New Claude Code tab here, New Codex tab here, New GitHub Copilot tab here, New Google Antigravity tab here, New tab in a worktree and Add a timed message." %}

A folder remembers the agent its last new tab used: after a Codex tab, the group's next **New tab** opens Codex too, until you open a Claude Code tab there. A folder that has had none starts your [default agent](../tabs/opening-tabs.md#the-default-agent), Claude Code when it's ready unless you choose another in Settings → Tabs. If Deventry can't find an agent you chose, it starts the agent Deventry opened with.

Once more than one agent is set up, a folder group's label shows the agent its **+** opens, and a tab's row shows its agent's icon only when it isn't that one: see [Agent icons](../tabs/the-sidebar.md#agent-icons).

## Modes

A Codex tab's mode picker, under the composer, has Codex's own modes:

- **Read only**: Codex reads, and asks before every command and edit.
- **Auto**: Codex works in the project's folder without asking, and asks for anything outside it, such as the network. The default.
- **Full access**: Codex can run commands and change files outside the sandbox without asking. Choose **Enable Full access** to confirm, or **Cancel** to keep the current mode. A red warning above the composer stays visible while Full access is on.
- **Plan**: Codex plans before it changes anything.

A permission card answers **Allow** or **Deny**. See [Permission cards](../permissions/permission-cards.md).

## How the rest of the guide applies

- **The conversation**: replies, reasoning, commands, edits, searches and web searches as cards, Changed files and each turn's footer, the to-do list pinned at the top, and stopping Codex or sending while it works.
- **Plan mode**: Codex's questions are the question card, and its plan the plan card, titled *Codex's plan*. **Approve, auto mode** switches to **Auto**, and **Approve, ask before edits** to **Read only**, then Codex carries the plan out; **Keep planning…** sends what you write, in **Plan** still. See [Plans, tasks and agents](../plans/index.md).
- **Subagents**: each subagent Codex starts is under its call, and on the agent map, where **Stop** stops it. Turning subagents off ([Subagents](../conversation/subagents.md)) starts Codex without them, and stops one it starts anyway.
- **Threads**: a Codex tab can be a thread, and any agent's tab its sub-thread. Codex sends work to them through a tool of Deventry's own, as Claude does through SendMessage. See [Threads](../threads/index.md).
- **Going back**: **Edit and resend** and **Branch from here** carry on as a copy of the conversation from just before the message. Codex keeps no copies of files, so Deventry puts them back from its own record of each turn's changes: only the turns the tab saw since it opened, and a file changed since is left as it is and named. See [Rewind and branch](../conversation/rewind-and-branch.md).
- **History and syncing**: Codex's past sessions are in History, each saying *Codex*, and open as Codex tabs. A Codex tab can [sync](../history/syncing-a-tab.md) through the session library, and another computer opens it in its own Codex.
- **Your project's notes**: Deventry tells Codex about the project and its Perforce workspace, as it tells every agent. Codex reads `AGENTS.md`; in a project with only a `CLAUDE.md`, a Codex tab reads that instead.

A restored Codex tab starts Codex as it's shown, rather than with your first message, since Codex reads its earlier conversation back only while it runs. If Codex no longer has the conversation, the tab says so and offers **Start a new session**.

- **Accounts**: a folder's Codex tabs, or one tab, can run on an OpenAI API key or a second ChatGPT sign-in, from their **Account ▸** menu. See [Codex accounts](codex-accounts.md).

## What a Codex tab doesn't have

Some features are Claude Code's own, such as the Claude app, usage credits, Ultracode, output styles, prompt suggestions and Claude Docs, and a few need something Codex doesn't offer, such as the **MCP** tool window, a worktree of the tab's own and other sessions in the composer's `@`. A Codex tab's menu leaves them out. [What each agent can do](../getting-started/choosing-an-agent.md#what-each-agent-can-do) has the whole list.

## See also

- [Adding Codex](adding-codex.md), for installing and signing in.
- [Codex's usage](codex-and-usage.md), for its limits in the header.
