---
title: Usage and limits
parent: Usage and accounts
nav_order: 1
has_children: true
summary: "The usage header, the Usage window, where a tab's tokens went, context, the prompt cache, alerts, and what happens at a limit."
---

# Usage and limits

Deventry's main job beyond the tabs is to show how much of your plan's limits you've used, how fast, and when you'll run out, without you running `/usage`. This chapter covers the meters in the header and the charts behind them, what each tab has used and what its tokens went on, the warnings, what happens when a limit stops a task, and the history Deventry keeps so it can draw all of it.

Usage here means the limits of whichever plan the selected tab's agent runs on:

| Agent | What its plan limits | Where Deventry gets it |
|---|---|---|
| Claude Code | A 5-hour session and a week, and on some plans a week for one model | Claude Code, asked as you work |
| Codex | A 5-hour session and a week | Codex, as its tabs run ([Codex's usage](../codex/codex-and-usage.md)) |
| GitHub Copilot | A month's premium requests | Copilot ([GitHub Copilot](../copilot/index.md#copilot-tabs)) |
| Google Antigravity | A 5-hour session and a week for the Gemini models, and for the Claude and GPT ones | Antigravity, after a turn you send and when you open its details in the header ([Google Antigravity](../antigravity/index.md#its-plans-limits)) |

If a tab runs under an API key instead, it has no plan limits, and the header shows that key's estimated spend: see [Accounts](../accounts/index.md).
