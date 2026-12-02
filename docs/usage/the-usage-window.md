---
title: The Usage window
parent: Usage and limits
nav_order: 3
summary: "The Usage window is the header's detail: a larger chart of the session, where the tokens went and which tab, project, agent, model and tool used the most, the week, and how past sessions and weeks went."
---

# The Usage window

The Usage window is the header's detail: a larger chart of the session, where the tokens went and which tab, project, agent, model and tool used the most, the week, and how past sessions and weeks went. It's a window of its own, so it can sit beside your work.

{% include shot.html name="guide/usage/usage-window" alt="The Usage window: the session chart with its projection, Tokens over This session window, where the tokens went as bars of tokens and cost with each kind's share, and the tabs, the costliest first, each with a bar of its cost" %}

## Opening it

Click the usage header, or its charts when [the detailed header](the-detailed-header.md) is on. A usage alert's notification opens it too. While a tab on an API-key account is selected, clicking the header's spend opens it.

The window follows the same agent as the header. Under its session, each other enabled agent has a section of its own with its icon and latest readings; one with no reading yet says why rather than showing zero. With GitHub Copilot shown, its quotas take the session chart's place: its meters in a line, what's unlimited, the latest session counters, kept separate, and **Refresh usage**, which asks Copilot again. Copilot's section under another agent has **Refresh usage** too.

Deventry keeps each agent's readings in the [usage history](usage-history.md), so the charts below follow the agent shown:

- **Claude Code** and **Codex** have [This week](#this-week)'s chart and [past sessions and weeks](#past-sessions-and-past-weeks). After a restart, Codex's meters and sparkline show its last reading before a Codex tab reports again.
- **GitHub Copilot** has a chart of its premium requests over the month before they reset, such as *Premium requests since Oct 14*, from each time Copilot's quotas were read. Its quotas have no session window, so it has no past sessions.

## This session (5-hour window)

The session's percent and reset, the line that says where it's heading, and a chart of the window with the projection and faint dashed lines at the warning and alert levels. These are the header's own numbers: see [The usage header](the-usage-header.md).

## Tokens over

{% include unreleased.html %}

Every section from here to **Tools** covers the period you pick beside **Tokens over**:

- **This session window**, since the current 5-hour window started, where it starts
- **This week**, the weekly limit's week
- **The last 30 days**, as far back as **Keep usage history** goes

Deventry remembers your choice on this computer.

## Where the tokens went

{% include unreleased.html %}

A line with the period's tokens, estimated cost and turns, then two bars of the four kinds of token, one in tokens and one in cost, and each kind's numbers and share: cache read, cache write, fresh input and output. Counted in tokens, cache reads are nearly everything; counted in cost, which is closer to what uses your limits, output and cache writes are a good share. See [What the tokens were](token-breakdown.md#what-the-tokens-were).

When turns were sent after the [prompt cache](the-prompt-cache.md) had expired, a line in the caution color says how many and what reading their conversations again cost: *4 turns began after the cache expired: $2.73 to read their conversations again.*

## Tabs

{% include unreleased.html %}

Each tab's tokens over the period, the costliest first: its name, its project, a bar of its cost by kind, its tokens, estimated cost and turns, and how many of its turns found the cache expired. It answers which session is burning your limit fastest. Click a tab, or its **›**, for its [token breakdown](token-breakdown.md).

- Costs are Claude Code's estimates at list price, not your bill. On a plan, the limits are what count.
- A tab you've closed says *closed* and keeps the last name it had, even after a restart. If Deventry doesn't know one, it's *A closed tab*. Its breakdown still opens, from the usage history: its turns go by their numbers, as its conversation isn't open.
- A tab on an [API-key account](../accounts/index.md) says the account's name.
- A Codex or GitHub Copilot tab says its agent, such as *api · closed · Codex*. Neither reports what its turns cost, so their cost reads $0.00.
- With [usage sharing](sharing-usage-across-machines.md) on, tabs from your other machines show too, with the machine's name, such as *starfall · Laptop*.

This list used to be **Tabs in this session window**, of your Default account's tabs only. [The detailed header](the-detailed-header.md)'s busiest tabs still are.

## Projects

The tokens, estimated cost and turns for each project over the period, across every tab that worked in it, open or closed, in any of its folders (a worktree, another clone), heaviest first, with each project's share of the total.

A row is named for its folder. When two share a name, the parent folder is added, and hovering shows the full path. Turns from before Deventry noted each turn's folder are one row, **Earlier turns**.

With usage sharing on, a project adds up the tabs other machines sync to the [session library](../history/the-session-library.md), matched by the repository and the folder inside it, whatever each machine calls the folder. Hover over a row for what each machine spent, such as *This machine: $3.10 · 12 turns*.

## Agents

{% include unreleased.html %}

Once more than one agent has turns in the period, **Agents** appears under **Projects**: a row for each of Claude Code, [Codex](../codex/index.md) and [GitHub Copilot](../copilot/index.md), with its icon, a bar of its share of the period's tokens, its tokens, estimated cost and turns, heaviest first. Codex and Copilot don't report what their turns cost, so their cost says *not reported*.

Each agent's turns use its own plan. Only Claude Code's count toward Claude's session limit, a tab's share of it, the header's charts and busiest tabs, and the accounts below.

## Accounts

Once you have an API-key account besides Default, **Accounts** appears under **Projects** and **Agents**, over the same period: the tokens, estimated cost and turns each account has used, with Default's turns as one row. Hover over a row for the split by machine. Accounts are Claude Code's, so Codex's and Copilot's turns aren't in it.

Only Claude Code's turns under your Default account count in the header's charts and busiest tabs, because a key's turns don't use your plan, and nor do other agents'. See [Spend and its warnings](../accounts/spend-and-its-warnings.md).

## Models

{% include unreleased.html %}

Each model's calls over the period, the costliest first, with its cache reads, cache writes, output and estimated cost.

## Tools

{% include unreleased.html %}

Each tool's calls over the period, with what their results added to the conversation, how much later calls read again because of them, and what that cost. A result stays in the conversation until it's compacted or cleared, so a big file or log is read again by every call after it. The tools read again the most come first.

## This week

The weekly meters, each with its percent and reset, and a chart of the week's usage up to its reset.

## Past sessions and past weeks

Two lists of how earlier windows went, newest first, as far back as the [usage history](usage-history.md) goes: *Session ending Mon Oct 12, 3:45 PM*, with a bar and *peaked at 82%*. Each shows the highest usage that window reached. The lists show the latest 30 sessions and 12 weeks, and a button under each, such as **Show 30 more (45 left)**, adds the next page.

A note at the foot says how long the history is kept.

## See also

- [The usage header](the-usage-header.md) and [The detailed header](the-detailed-header.md) for the same numbers on the main window.
- [A tab's tokens](a-tabs-tokens.md) and [A tab's token breakdown](token-breakdown.md) for one tab.
