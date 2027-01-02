---
title: An agent is having problems
redirect_from: /troubleshooting/claude-is-having-problems/
parent: Troubleshooting
nav_order: 7
summary: "When Claude or GitHub Copilot is down, Deventry says so in the header, so you know a failing tab isn't your fault or Deventry's."
---

# An agent is having problems

When an agent's provider has trouble, tabs fail in ways that look like Deventry's fault or yours: retries, overloaded errors, a sign-in that won't finish. Deventry reads the provider's public status page and tells you, with a dot in the header and a banner across the top while there's an incident.

| Agent | Status page | What Deventry watches |
|---|---|---|
| Claude Code | status.claude.com | Claude Code, the Claude API (what Claude Code calls for the model) and claude.ai (sign-in, and the Claude app). The Console and other products don't count. |
| GitHub Copilot | githubstatus.com | Copilot and Copilot's model providers. |
| Codex | status.openai.com | Nothing yet: OpenAI's page has no summary Deventry can rely on, so Codex's dot stays grey, *Status unknown*, and its details link to the page. |
| Google Antigravity | None | Nothing: Google has no status page for it that Deventry can read, so its dot stays grey. |
| Grok Build | None | Nothing: Deventry knows of no status page for it, so its dot stays grey. |

## The dot

Each agent's line or card at the right of the header has its provider's dot ([Your agents in the header](../usage/your-agents-in-the-header.md)). For Claude it says:

| Color | Level |
|---|---|
| Green | *Claude is operational* |
| Amber | *Claude is having problems* (degraded), or *Claude is under maintenance* |
| Red | *Claude has an outage* |
| Grey | *Status unknown*, or not checked yet |

Hover the line for the level and the latest incident. Click it for the agent's details, which say the level, when it was checked and the incident, with a link to the status page.

## The banner

While a watched service isn't operational, or an open incident concerns one, a banner runs across the top under the header. It names the latest incident and where it's at: *Claude is having problems: Elevated errors on claude.ai, Claude Code and the Claude API (investigating)*, with *and 1 more incident* when there are others. Without an incident, it names the services that aren't well. Maintenance alone gets a quieter banner, *Claude maintenance in progress:* with its name.

- **Status page** opens the incident's page on the provider's status page.
- **Dismiss** hides the banner until a different incident or maintenance arrives, or things get worse. It's remembered on this computer.

The banner goes by itself when everything is operational again, and the dot stays, green. If a check fails, the banner hides and the dot goes grey, because the status is then unknown.

When more than one provider has trouble, the banner is about the first agent's in the header's order, Claude's before Copilot's, and names it: *GitHub Copilot is having problems: …*. Dismissing it is remembered for each provider.

## When it checks

- Claude's at launch, before Claude Code is found or signed in, since an incident can be why those fail. GitHub's while you're signed in to Copilot or have a Copilot tab open.
- Every 5 minutes after that. A failed check backs off to 10 minutes, then 20, then 30, and the first good answer goes back to every 5.
- Straight away, at most once a minute, when a Claude Code tab's request fails on Anthropic's side: a server error or an overloaded reply that Claude Code retries. A rate limit, a sign-in problem or a bad request is yours, and doesn't trigger a check.

The check reads the page's public summary. There's no sign-in, and Deventry sends nothing but the request.

## What to do

- **Wait.** If the banner names an incident that matches what a tab shows, it's the provider's. Tabs retry by themselves, and a retry note in the conversation updates as they do.
- **Check the page.** **Status page** shows what the provider says about it.
- **Work in another agent.** If you have one set up, open a tab on it in the same folder: see [Using more than one](../getting-started/choosing-an-agent.md#using-more-than-one).
- **If everything is green and a tab still fails,** the cause is elsewhere: see [A tab that won't start](a-tab-that-wont-start.md), [Signing in](signing-in.md) and [A tab that seems stuck](a-tab-that-seems-stuck.md).

## Settings

Settings → General → **Show the agents' service status**, on by default. Off hides the dots and the banner and stops the checks. It's this computer's and doesn't sync. It was called **Show Claude's service status** before every agent had a dot.

## See also

- [Your agents in the header](../usage/your-agents-in-the-header.md), for where the dots are.
- [What leaves this computer](../privacy/what-leaves-this-computer.md)
