---
title: Your agents in the header
parent: Usage and limits
nav_order: 2
summary: "The header's right end shows each agent you're using, with its service status and what's left of its limits, and its details a click away."
---

# Your agents in the header

The header's right end shows each agent you're using: Claude Code, Codex, GitHub Copilot, Google Antigravity. Each has its provider's service status, what's left of its limits, its week among them, and its details a click away. They come first, before the processes' totals. The meters at the header's left are still the selected tab's, as [the usage header](the-usage-header.md) describes.

{% include shot.html name="guide/usage/header-agents" alt="The header's right end with four agents in two columns: Claude's line, outlined as the selected tab's, with its session's bar at 61% and W 41%, Codex's under it at 35% and W 12%, then Copilot's with its month at 29%, and Antigravity's under it at 22% and W 31%" %}

## Which agents show

An agent shows when it's signed in, or when a tab of it is open. One that's signed in with no tab open still shows, with the last limits it reported. One that isn't installed, or is signed out with no tab open, doesn't.

Deventry asks the agents besides Claude Code whether they're signed in once the window is up, so their lines can take a moment to appear.

If Google Antigravity's line says **Status unavailable**, click it and choose **Retry** to check your sign-in again. With no Antigravity tab open, you can [retry in Settings](../antigravity/index.md#adding-antigravity).

## One agent, or several

- **One agent** is a card: its status dot and name above its session's bar and percent, and **Week** above a smaller bar and percent for the week. An agent with no limits says who it's signed in as instead. Its plan is in its details.
- **Two or more** are a stack of lines, two to a column, so the header stays as tall. Each line has its status dot and short name, its session's bar and percent, and its week (*W 41%*). An agent with no limits says who it's signed in as, and one that's signed out says **Sign in**, in amber.
- **The selected tab's agent** is outlined: the meters at the header's left are its.
- **Colors** are the meters': amber at the warning level and red at the alert level (Settings → Usage, 75% and 90% by default).
- **Old numbers**, limits an agent said more than an hour ago, are dimmed, and its details say when they're from.

Hover over a line for all of it: the agent, its plan and account, each limit and when it resets, how old the numbers are, and its provider's incident if there is one.

## More than four

The stack takes two columns at most. With more than four agents in use, it keeps the selected tab's agent first, then those that need you (signed out, or at a limit), then those with tabs open, and shows them in their usual order. Its last line is **+N more**, with the icons of the rest. Click it for a list of every agent in use, and click one there for its details.

## An agent's details

Click an agent's line, or the card, for its details.

{% include shot.html name="guide/usage/agent-details" alt="Claude Code's details: its name and Max plan, the account it's signed in as, the session's, week's and Fable's limits with their bars and resets and a Plan usage link, the session's projection and what's left of the week, three other accounts with their spend today and this month, its tabs and version, and the buttons Usage window, Plan and billing, Settings and Sign out" %}

- **Who it's signed in as**, and for Claude Code the organization.
- **Its provider's status**, while **Show the agents' service status** is on: the level, when it was read, any incident, and a link to the status page. See [An agent is having problems](../troubleshooting/an-agent-is-having-problems.md).
- **Its limits**, each with its bar, percent and when it resets, then the session's projection and what's left of the week. The link beside them opens the plan's usage page: **Plan usage ›** on claude.ai for Claude Code (**Console billing ›** for a Console account), **Copilot on GitHub ›** for Copilot. For Google Antigravity it's **Read again**, which reads them now.
- **Other accounts**, for Claude Code: the [accounts](../accounts/index.md) besides Default that its tabs run under, each with its spend today and this month.
- **Its tabs** (*7 open · 2 working · 1 waiting on you*) and its version.
- **What you can do from there**. For every agent, **Usage window**, which opens [the Usage window](the-usage-window.md) on it. For Claude Code: **Plan and billing** (or **Console billing**), **Settings** and **Sign out…**, which [Your Claude sign-in](../accounts/your-claude-sign-in.md) describes. For the others: **Settings**.

When an agent is signed out, its details sign it in. Claude Code opens its sign-in, as at [the start](../getting-started/signing-in.md); the others show the same sign-in as the start screen.

Not every agent reports its limits. Codex's are its sessions' windows, as its tabs report them. Copilot's is its premium requests this month: Deventry asks Copilot for them while it's signed in, and every five minutes after, and its bar and its details show how much of the month's allowance you've used and when it resets. An unlimited allowance has no bar. A Copilot that can't say them, an older one, keeps its line of who it's signed in as, and its details link to your Copilot settings on GitHub. Google Antigravity's are read after a turn you send, at most every five minutes, and when you open its details: until the first time, its line says who it's signed in as, and after that it shows them as they were last read ([its plan's limits](../antigravity/index.md#its-plans-limits)).

## In a narrow window

When the window narrows, the agents fold before the meters at the left lose more than their trendline and countdown: first to their dots, icons and the tighter of their limits, then to their dots and icons. Click one for its details as before. See [In a narrow window](the-usage-header.md#in-a-narrow-window).

## Settings

Settings → General → **Show the agents' service status**, on by default, shows the status dots and checks each provider's status page. Off hides the dots and the banner. See [An agent is having problems](../troubleshooting/an-agent-is-having-problems.md).

## See also

- [The usage header](the-usage-header.md), for the meters at the left.
- [Codex](../codex/index.md), [GitHub Copilot](../copilot/index.md) and [Google Antigravity](../antigravity/index.md), the agents besides Claude Code.
