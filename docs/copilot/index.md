---
title: GitHub Copilot
parent: Agents and threads
nav_order: 4
summary: "Run the installed GitHub Copilot CLI in its own tab, with Copilot's own sign-in."
---

# GitHub Copilot

{% include unreleased.html %}

Deventry can run GitHub Copilot CLI in a tab of its own, beside Claude Code and Codex. The tab uses Copilot CLI's own sign-in and configuration; Deventry doesn't read or store its credentials.

{% include shot.html name="copilot/settings-copilot" alt="Settings → Agents → GitHub Copilot, with the CLI path and signed-in GitHub account" %}

## Set up Copilot

1. Install [GitHub Copilot CLI](https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli) yourself. Deventry doesn't install or update it.
2. Open **Settings** → **Agents** → **GitHub Copilot**. You'll see the installed version, or **Look again** if the CLI wasn't found. **Browse to…** beside **Path to Copilot** selects another executable; leave it empty to find Copilot automatically. **Show path in use** shows the executable Deventry runs. **Check now** asks the CLI whether a newer release is available. It doesn't install it.
3. Under **Account type**, keep **GitHub**, or choose **GitHub Enterprise** and enter your company's host in **Enterprise address**, such as `example.ghe.com`. Copilot signs in to one of them at a time.
4. If you're already signed in, **Signed in as** your GitHub login appears in green. Otherwise choose **Sign in** and finish in the browser. Deventry checks the result without showing the browser link or the login transcript. **Sign out** signs Copilot out; a sign-in that comes from GitHub CLI or the `GH_TOKEN` variable is signed out there instead. Deventry checks your sign-in when Settings opens; **Check again** checks it now.
5. Choose a **Model** for new tabs. Its description and any reasoning levels, context limits or token prices Copilot reports appear below the picker. You can also hover over another model to compare it without selecting it. Input, cached input and output have separate rates; a long-context rate is labeled separately. These are rates, not credits already spent.
6. Leave **Model** on **Copilot's default** to use your CLI preference. The caption starts with **Default:** and the model's name. Without a model preference, Copilot CLI chooses the model itself, and the caption says so until a Copilot tab has started and Deventry knows which one. In a tab's model menu, that model is named **Default -** and its name, such as **Default - Claude Sonnet 5.5**, and the tab's row shows the model's full name. **Auto (Fusion)** lets Copilot Fusion choose a model for each turn. **Auto Routing (Fusion)** shows the routing preference, or the account's default tier, such as **Standard**. Choose another tier to override it for new tabs and read its description below the picker. Both pickers need sign-in, and routing only applies to Auto: with another model chosen, its caption says so.

Leave **Reasoning effort** on **The model's default**, or choose a level the model supports. If Copilot reports only `none`, the picker stays on the default and is disabled. **Name sessions after explicitly named tabs** sends Copilot's `/rename` command only for a new tab with a name or when you explicitly rename it; resuming a session alone doesn't rename it.

Before a Copilot tab starts, Deventry may ask you to review project hooks, MCP servers and instruction files it found in the working folder or its repository. It redacts known credential assignments and lets you start or cancel; it doesn't change Copilot's trust settings. Before resuming a conversation, Deventry asks if the available signed-in account differs from the account recorded when that session started.

The automatic update check runs at launch and every four hours when enabled. It asks Copilot CLI for its version status; Deventry doesn't install updates. The **Copilot account and organization settings** button opens GitHub's web settings.

{% include shot.html name="copilot/new-tab-defaults" alt="New Copilot tabs: the default model is Auto, with its description and usage discount; the default routing tier is Standard" %}

## Open a Copilot tab

Choose **GitHub Copilot** in the sidebar or the **New tab** picker, then pick the folder. New tabs now use Copilot, even in a folder you used with another agent. **All agents** shows every enabled agent's tabs and asks which agent a new tab should use. You can also right-click a folder group and choose **New GitHub Copilot tab here** once Deventry finds the CLI. Copilot, Claude Code and Codex are all enabled initially; their switches are in Settings → Agents → All agents.

A Copilot tab has its own conversation and shows the tool calls, permission requests and plans that Copilot CLI reports through ACP. Its model and mode can be changed in the tab or in **Tab settings…**. Deventry adds the project's notes in a private instruction folder, not in the project.

The composer's effort menu lists the reasoning levels the tab's model supports, with **Default** keeping the model's own. With **Auto (Fusion)** as the model, the menu is **Routing** instead: Copilot Fusion's tiers, with **Default** keeping your routing preference or the account's default tier. Hover a level or a tier for its description. A new effort applies straight away. Copilot reads routing only when it starts, so a new tier starts the tab's Copilot again, continuing the same conversation, once any turn in progress ends.

## Your account in the header

While a Copilot tab is selected, the account button beside the usage meters says **GitHub Copilot** beside a person icon. Deventry asks Copilot which account it's signed in to when it starts, so the button knows before you open Settings or start a Copilot tab. Click it for:

- the login you're signed in as, and your company's host when it's GitHub Enterprise, such as *on example.ghe.com*;
- where to sign out, when the sign-in comes from GitHub CLI or a token such as `GH_TOKEN` rather than Copilot's own;
- **Plan and settings**, which opens your Copilot plan and its settings on GitHub in your browser;
- **GitHub Copilot settings…**, which opens Settings → Agents → **GitHub Copilot** at its sign-in.

## Output style

Copilot CLI has no output styles of its own, so Deventry offers its own at the foot of the effort menu, under **Output style**:

- **Default**: Copilot's own way of replying.
- **Concise**: short replies, the answer or the change first, without preamble or recaps.
- **Explain as you go**: says why as it works: the approach it chose, what the code it read does, and the trade-offs.
- **Teach me**: helps you learn the codebase: the ideas behind each change, and what to try next.

Deventry adds the style's words to the tab's private instructions, never to the project, and the folder's next new Copilot tab starts with the same style. Copilot reads its instructions only when it starts, so a new style starts the tab's Copilot again, continuing the same conversation, once any turn in progress ends.

## What works as in a Claude Code tab

- **Tool calls**: Copilot's file views, searches, commands, file edits, web fetches, subagents and MCP servers' tools show as their own tiles, as Claude Code's do, with an MCP tile naming its server and tool; a call Deventry doesn't recognize shows under Copilot's title for it.
- **Changed files**: the files Copilot creates and edits are in Changed files, the Project Files tab's gutter and Media. Copilot reports an edit as the text it replaced, so Deventry works out what the file held before from the file itself; when the replaced text appears more than once, the row says GitHub Copilot didn't report the earlier content.
- **Going back**: a message's **Restore files to before this…** puts back what Copilot changed since, from Deventry's own record of each turn. Copilot can't copy a session, so only the first message offers **Edit and resend…** and **Branch from here**, and there's no **Duplicate tab**. See [Rewind and branch](../conversation/rewind-and-branch.md#in-a-github-copilot-tab).
- **Subagents**: each subagent Copilot starts is under its call, with its replies and tool calls, and on the [agent map](../plans/the-agent-map.md). **Discourage them** in [Subagents](../conversation/subagents.md) asks Copilot not to use them. **Don't allow them** starts Copilot without its subagent and workflow tools, so it can't start one; Copilot reads its tools only when it starts, so changing it starts an open tab's Copilot again, keeping the conversation.
- **The tool windows** name Copilot where a Claude Code tab's name Claude, such as *Copilot is choosing its next step…* in Tokens and *Revert Copilot's changes* in a Files tab.

The prompt cache's countdown isn't shown on a Copilot tab, since Copilot doesn't say how long it keeps a prompt cached.

With GitHub Copilot selected in the sidebar, or a Copilot tab selected, the header's meters are the account quotas the CLI reports, premium requests first, each with its reset in its tooltip; the line under them says which are unlimited and how many requests you've used. Click them for the Usage window. Checks don't send a prompt or use model tokens; results are cached for five minutes, and the Usage window's **Refresh usage** checks now. This uses an experimental CLI endpoint: if your version or account can't provide quotas, the header says so instead of displaying zero. The latest session's cumulative counters are shown separately, not as account totals. With another agent's tab selected, Copilot's quotas have a section of their own in the Usage window. Deventry keeps each reading of the quotas in the [usage history](../usage/usage-history.md), so with Copilot shown the Usage window charts your premium requests over the month before they reset.

Deventry's thread-messaging tool and automatic Perforce checkout hook aren't connected to Copilot yet; its MCP servers remain those configured for Copilot CLI.

## Continue an existing conversation

Open [History](../history/history.md) with `Ctrl/Cmd+Shift+H`, choose **GitHub Copilot**, then search for the project, conversation name or a prompt. A conversation shows its saved name, or its summary or first prompt if it has no name. Choose the row to continue the original session in a Copilot tab. There's no import step, and opening it doesn't send a prompt.

The CLI and the GitHub Copilot desktop app [share a local session store](https://docs.github.com/en/copilot/concepts/security-governance-and-network-settings/session-data). Deventry looks in `~/.copilot/session-state`, or under `COPILOT_HOME` if set. **Refresh** picks up new local conversations. Sessions that exist only in the cloud, on another computer or in an IDE aren't listed here. Copilot tabs don't sync through Deventry's session library.

If a conversation is still in Copilot's legacy `history-session-state` store, resume it once with `copilot --resume` so the CLI migrates it, then refresh History.

To keep these conversations under their folders in the sidebar, turn on **Settings → Tabs → Show projects with past sessions in the sidebar**.
