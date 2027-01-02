---
title: Google Antigravity
parent: Agents and threads
nav_order: 5
summary: "Google Antigravity CLI in Deventry: adding it, its models and modes, and what its tabs can't do."
---

# Google Antigravity

{% include unreleased.html %}

Google Antigravity CLI, `agy`, is Google's coding agent, signed in with your Google account. Deventry runs it in tabs, on its own or beside other agents' tabs. An Antigravity tab has most of what this guide describes: the conversation and its cards, Changed files, permission prompts, questions, plans, the to-do list, subagents, going back to an earlier message and History. This page covers what's Antigravity's own. [Choosing an agent](../getting-started/choosing-an-agent.md) compares it with the other agents.

{% include shot.html name="guide/antigravity/antigravity-tab" alt="A Google Antigravity tab, Camera shake on hard landings, in starfall's group: Antigravity's replies headed Antigravity with its icon, the steps of its to-do list over the tool calls that did them, and the composer saying Message Antigravity with Gemini 4 Neon, High and Ask under it. The header's left says who Antigravity is signed in as, with its Gemini session at 22% and when it resets, and Antigravity's line at the right is outlined." %}

## Adding Antigravity

Install Google Antigravity CLI as [Google's docs](https://antigravity.google/docs/install) say. Deventry needs version 1.5.28 or later. The Antigravity editor is another program: Deventry runs the CLI.

When no agent is ready yet, the start screen gives the command for your system: choose **Google Antigravity** in its **Agent** list, run the command in a terminal (PowerShell on Windows), then click **Look again**, and **Sign in** once it's found ([The first launch](../getting-started/the-first-launch.md#the-start-screen)). Once Antigravity is signed in, Deventry opens on it, with or without another agent.

Deventry looks for `agy` as it starts: on your `PATH`, and where Google's installer puts it. Settings → Agents → **Google Antigravity** says what it found, with the version, how it was installed and where it is. If it's somewhere Deventry doesn't look, type its path in **Path to Antigravity**, or **Browse…** to it, then click **Check now**.

{% include shot.html name="guide/antigravity/settings-antigravity" alt="Settings → Agents → Google Antigravity: the version found, Check now and What's new in Google Antigravity, Updates, Path to Antigravity with its path, and Browse…, and Accounts with Default signed in and Sign out…." %}

Under **Accounts**, **Default** is your own sign-in: **Sign in** runs Antigravity's own `agy login`, which opens your browser to sign in with your Google account, as it would in a terminal. **Sign out…** asks first, because it signs Antigravity out on this computer, in a terminal too. Deventry never reads or keeps Antigravity's credentials: Antigravity keeps them.

**Status unavailable** means Antigravity couldn't say whether you're signed in. Choose **Retry** on the start screen, under **Accounts**, or in Antigravity's details in the header. It checks only your sign-in (`agy login --status`), without opening your browser or reading your plan's limits. Your running tabs stay open.

Antigravity can also use a Gemini API key, from a `GEMINI_API_KEY` variable in your environment. Signing out doesn't undo that, and the page says so: remove the variable, then restart Deventry.

**New Google Antigravity tabs** sets the model, effort and mode a new Antigravity tab starts with. **Model** lists the models Antigravity last offered on this computer, with its default first. **Effort** is one of the chosen model's levels.

Set **Updates** to **Tell me when there's one** (the default), **Install them automatically** or **Don't check**. See [Your agents' updates](../updates/agents-updates.md#google-antigravity).

Under **Sessions**, **Extra arguments when a tab starts agy** adds arguments after Deventry's own to the `agy` each Antigravity tab starts ([Advanced](../settings/advanced.md#extra-arguments)).

## Antigravity tabs

Once Antigravity is found, a folder group's menu offers **New Google Antigravity tab here**, and the folder's next new tabs start Antigravity too, until you choose another agent there. While an Antigravity tab is selected, the header's left shows who Antigravity is signed in as, and its line at the header's right is outlined: see [Your agents in the header](../usage/your-agents-in-the-header.md).

An Antigravity tab has Antigravity's own modes:

- **Ask** asks before changing files or running commands, on a [permission card](../permissions/permission-cards.md).
- **Accept edits** changes files without asking, and asks before commands. A file's card in **Ask** has **Allow all edits this session**, which switches to it.
- **Plan** writes a plan before it changes anything. The plan comes as a card: approve it, with the mode to carry on in, or send it back with what to change.

None of them runs everything without asking. A folder whose tabs usually do, with another agent, starts Antigravity in **Accept edits**.

A few things are Antigravity's way of working:

- **A message you send while it works** goes into the turn. While a permission or a question waits for you, Antigravity can't take one, so Deventry keeps it until you've answered. Until it goes, you can take it back from its card.
- **Denying a command ends the turn**, without a reply. Say what you'd like instead in your next message.
- **Work it leaves running**, such as a server, can finish after the turn. What Antigravity says about it then shows in the conversation.

Deventry's notes for the folder, such as the project's and the Perforce workspace's, reach Antigravity from a folder of the tab's own under Deventry's data folder; your project's own files aren't changed. Files are opened in Perforce before Antigravity edits them, as for your other agents. When Settings → Agents → All agents → **Subagents** says not to use them, Deventry refuses to start one.

In a folder with Antigravity hooks in `.agents/hooks.json`, or MCP servers in `.agents/mcp_config.json`, the first tab of any agent asks whether to trust the folder, listing them under **Google Antigravity**. An Antigravity tab can't start without them, so its card offers only **Trust this folder** and closing the tab: see [Folder trust](../permissions/folder-trust.md).

An Antigravity tab picks up where it left off: when Deventry restarts, or from History, Antigravity loads the session and hands its earlier conversation back to show. Don't carry a session on in a terminal while its tab is open: the two don't see each other's messages, and one's are lost. A tab that starts while Antigravity isn't signed in says so: sign in from Settings → Agents → Google Antigravity, or Antigravity's line in the header, then **Restart** the tab.

[**Edit and resend…**, **Branch from here**](../conversation/rewind-and-branch.md) and **Duplicate tab** work as in any tab, except that Antigravity can't go back to a point after the conversation used subagents. The tab says so, and **Duplicate tab** still copies all of it.

An Antigravity tab can be a [thread](../threads/index.md), and hand work to sub-threads on any agent. Made a thread while it's running, it starts Antigravity again to give it the tool for that, and keeps its conversation.

## Its plan's limits

Antigravity's line at the header's right shows how much of your plan's session and week you've used. Click it for its details, which have every limit, with when it resets.

{% include shot.html name="guide/antigravity/limits" alt="Google Antigravity's details: who it's signed in as, then Limits with a Read again link, and a bar, a percent and a reset for Gemini session, Gemini week, Claude/GPT session and Claude/GPT week, when Antigravity said them, its open tabs and version, and the buttons Usage window and Settings" %}

- **Gemini session** and **Gemini week** are the 5-hour and weekly limits of Google's own models. They're what the line in the header shows, and Antigravity's card in [the Usage window](../usage/the-usage-window.md).
- **Claude/GPT session** and **Claude/GPT week** are those of the other makers' models, which have limits of their own.

Google asks that programs don't keep checking them in the background, so Deventry reads them only:

- **After a turn you send**, here or from a [remote client](../away/remote-clients.md), at most once every five minutes. A [timed message](../away/timed-messages.md)'s turn doesn't count, and nothing is read while you aren't using Antigravity.
- **When you open the details**, unless it read them in the last minute.
- **When you click Read again** in the details.

In between, the limits stay as they were, and the details say when that was. Until the first reading, the line says who you're signed in as. An [alert](../usage/alerts.md) about Antigravity's session comes as its limits are read.

Some accounts have no limits to show: with a Gemini API key, the details say so in Antigravity's words, and a turn checks again only once an hour.

[The Usage window](../usage/the-usage-window.md) and the tab's [Tokens tool window](../usage/token-breakdown.md#the-tokens-tool-window) count its tokens and turns with no cost, as Deventry doesn't have Antigravity's prices, and leave out its subagents' tokens, which Antigravity doesn't report.

## What an Antigravity tab doesn't do

- **Wait for a limit to reset.** A tab its limit stops says what Antigravity said, and doesn't carry on by itself. Send your message again once the limit has reset.
- **Sync its sessions.** They stay on this computer, and History on your other machines doesn't list them. Settings → Agents → Google Antigravity says so under **Sessions**.
- **Show its skills and plugins**, or its MCP servers. Antigravity uses the ones you've set up in it all the same.
- What's Claude Code's own, such as the Claude app, usage credits and Ultracode, isn't offered, and neither are other accounts or a worktree of the tab's own. [What each agent can do](../getting-started/choosing-an-agent.md#what-each-agent-can-do) has the whole list.
