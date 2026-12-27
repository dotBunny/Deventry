---
title: Codex's usage
parent: Codex
nav_order: 3
summary: "Codex's usage limits in the header, their alerts, and continuing in the other agent at a limit."
---

# Codex's usage

Codex has usage limits of its own, a five-hour window and a weekly one, separate from other agents'. The header shows whichever agent's the selected tab runs.

## The header follows the selected tab

Select a Codex tab, and the meters show Codex's windows: its session and week, the countdown to the session's reset, the sparkline and the projection. Select a Claude Code tab, and they're Claude's again. Codex's line at the header's right is outlined while they're its, and its details have the account Codex is signed in to, its plan, such as *Pro plan*, its limits, and **Settings**, where Codex signs in and out. Codex's line stays there while you're signed in to it, so you can see its limits whichever tab is selected: see [Your agents in the header](../usage/your-agents-in-the-header.md). Codex sends its limits with each turn, so the meters fill in after a Codex tab's first turn. See [The usage header](../usage/the-usage-header.md).

Deventry keeps Codex's readings in your [usage history](../usage/usage-history.md), so its meters are back after a restart before its tabs report again, and [shares them](../usage/sharing-usage-across-machines.md) with your other machines signed in to the same Codex account.

## In the Usage window

[The Usage window](../usage/the-usage-window.md) opens on Codex while a Codex tab is selected, with Codex's own session, week, past windows and turns, and its **Agent** list shows Claude Code's, or **All agents** side by side. Codex's turns are priced at OpenAI's API prices: on a ChatGPT plan, that's what the same tokens would cost through the API, not what you pay.

## Alerts

Codex's limits have [alerts](../usage/alerts.md) of their own, as Claude's do: passing 75% and 90% of the session, being on pace to hit the limit, and a limit resetting. Their notifications start **Codex:**, and while you use Codex, Claude's start **Claude:**. The line under the header is the shown agent's.

A Codex tab that hits its limit stops and waits for the reset, under the same rules as a Claude Code tab: **Continue when it resets**, or on its own if Settings → Tabs → **Continue tasks when a usage limit resets** is on. See [When a limit stops a task](../usage/when-a-limit-stops-a-task.md).

## Continuing in the other agent

Turn on Settings → Agents → All agents → **Offer to continue in the other agent**, and when a tab stops at its agent's limit, the bar under the conversation offers **Continue in Codex**, or another agent, beside waiting for the reset.

- **The button** is the agent with the most room: the one furthest from its own limits, as the header's meters say them. One whose limits aren't known, such as GitHub Copilot, comes after those with room and before those nearly out, at 90% or more.
- **Its arrow** lists every other agent with how it stands, such as *38% used · resets at 16:10*, *limits not known* or *Studio · no plan limits* for Claude Code on an API-key account. An agent at its own limit, or not set up, is greyed.

Either opens **Continue in Codex**, a list of what the new tab's first message would carry, each with its size in tokens: what you asked (the first message and the last two), the to-do list and how far it got, the files changed so far with their line counts, and the last reply, all ticked; and the plan you approved and the changes themselves as diffs, unticked, for when the new agent needs them. Untick what it doesn't need, then **Open Codex tab**.

The tab opens in the same folder, named after the first with the agent's name, such as *Grappling hook (Codex)*, with the message in its composer for you to trim and send. The first tab stays, waiting for its reset.

## Settings

- Settings → Agents → All agents → **Offer to continue in the other agent**: off by default.
- The warning levels in Settings → Usage, and Settings → Tabs → **Continue tasks when a usage limit resets**, apply to Codex as they do to Claude Code.

## See also

- [The usage header](../usage/the-usage-header.md), for Claude's limits.
- [Codex tabs](codex-tabs.md).
