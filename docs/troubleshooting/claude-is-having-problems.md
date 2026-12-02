---
title: An agent's service is having problems
parent: Troubleshooting
nav_order: 7
summary: "When Claude, Codex or GitHub Copilot itself has trouble, tabs fail in ways that look like Deventry's fault or yours: retries, overloaded errors, a sign-in that won't finish."
---

# An agent's service is having problems

When Claude, Codex or GitHub Copilot itself has trouble, tabs fail in ways that look like Deventry's fault or yours: retries, overloaded errors, a sign-in that won't finish. Deventry reads each agent's public status page and tells you, with a **Status** button in the header and a banner across the top while there's an incident.

| Agent | Status page | What Deventry watches |
|---|---|---|
| Claude Code | status.claude.com | Claude Code, the Claude API (what Claude Code calls for the model) and claude.ai (sign-in, and the Claude app). The Console and other products don't count. |
| Codex | status.openai.com | The Codex CLI and the Codex API. Codex Web, the IDE extensions and ChatGPT's other services don't count. |
| GitHub Copilot | githubstatus.com | Copilot and Copilot AI Model Providers. Actions, Pages and the rest of GitHub don't count. |

Only the agents you've switched on in Settings → Agents → **All agents** are checked.

## The Status button

The **Status** button sits at the right of the header, before your account button. With one agent selected, it shows that agent's icon and a colored dot. With **All agents** selected, the button says **Status** and opens a menu of every enabled agent's status, rather than showing Claude Code's as if it represented them all.

| Color | Level, with the agent's name |
|---|---|
| Green | *Claude is operational* |
| Amber | *Claude is having problems* (degraded), or *Claude is under maintenance* |
| Red | *Claude has an outage* |
| Grey | *Status unknown*, or not checked yet |

Hover it for the level, each service Deventry watches and its status, the latest incident and where it's at, any maintenance under way, and when it last checked. Click it to open that agent's status page.

With one agent selected, a chevron beside the button opens the other agents' statuses under *Other agents*. With **All agents** selected, click **Status** to open *Agent statuses*. Each entry has its icon, level in a word and dot, with the same details on hover. Choose one to open its status page.

## The banner

While a service the selected tab's agent relies on isn't operational, or an open incident concerns one, a banner runs across the top under the header. It names the agent and the latest incident and where it's at: *Claude is having problems: Elevated errors on claude.ai, Claude Code and the Claude API (investigating)*, with *and 1 more incident* when there are others. Without an incident, it names the services that aren't well. Maintenance alone gets a quieter banner, *Claude maintenance in progress:* with its name.

- **Status page** opens the incident's page on the agent's status page.
- **Dismiss** hides the banner until a different incident or maintenance arrives, or things get worse. It's remembered on this computer, for each agent.

The banner goes by itself when everything is operational again, and the button's dot stays, green. If a check fails, the banner hides and the dot goes grey, because the status is then unknown. Another agent's incident doesn't bring a banner: its dot in the menu says so.

## When it checks

- At launch, before the agents are found or signed in, since an incident can be why those fail.
- Every 5 minutes after that. A failed check backs off to 10 minutes, then 20, then 30, and the first good answer goes back to every 5.
- Straight away, at most once a minute, when a tab's request fails on its agent's side: a server error or an overloaded reply that the agent retries. A rate limit, a sign-in problem or a bad request is yours, and doesn't trigger a check.

Each check reads the status page's public summary. For Codex, Deventry also reads status.openai.com's full list of services, since the summary leaves Codex's out. There's no sign-in, and Deventry sends nothing but the request.

## What to do

- **Wait.** If the banner names an incident that matches what a tab shows, it's the agent's. Tabs retry by themselves, and a retry note in the conversation updates as they do.
- **Check the page.** **Status page** shows what Anthropic, OpenAI or GitHub says about it.
- **If everything is green and a tab still fails,** the cause is elsewhere: see [A tab that won't start](a-tab-that-wont-start.md), [Signing in](signing-in.md) and [A tab that seems stuck](a-tab-that-seems-stuck.md).

## Settings

Settings → General → **Show service status**, on by default. Off hides the button and the banner and stops every check. It's this computer's and doesn't sync. Switching an agent off in Settings → Agents → **All agents** stops its checks alone.

## See also

- [A tour of the window](../getting-started/a-tour-of-the-window.md), for where the button is.
- [What leaves this computer](../privacy/what-leaves-this-computer.md)
