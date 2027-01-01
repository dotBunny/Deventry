---
title: Model, effort and output style
parent: The composer
nav_order: 8
summary: "Two buttons on the left of the composer bar show which model the tab uses and how hard it thinks."
---

# Model, effort and output style

Two buttons on the left of the [composer bar](the-composer-bar.md) show which model the tab uses and how hard it thinks. They always show what the session is actually using, including changes you made with `/model` or another slash command.

The list of models and each model's effort levels come from the tab's agent, not from a list built into Deventry: Claude's in a Claude Code tab, OpenAI's in a Codex tab, and in a GitHub Copilot or Google Antigravity tab the ones your plan has, from several makers. [Claude Code's model configuration](https://code.claude.com/docs/en/model-config) describes its own.

## Switch the model

1. Click the model, shown by its name and ▾. A menu lists the models, each with a description.
2. Pick a different one. A question appears, **Switch model?**
3. Choose **Switch model**, or **Cancel**.

The question warns, with the model's name, that *Switching to Haiku resets this tab's cached context*, for one of Claude's: the new model has to read the whole conversation again, so your next message uses more of your limits. If the new model doesn't support the tab's current effort, the question says so, and the effort goes back to that model's default.

The conversation itself is kept. The agent switches the model in place.

A tab whose agent hasn't started yet, such as one Deventry reopened, lists the models that agent last offered on this computer, and says **Default** until you pick one. Picking one doesn't start it: the tab starts in that model with your next message. The same goes for a tab whose agent has stopped. The question comes only while the tab's conversation is still in the [prompt cache](../usage/the-prompt-cache.md): otherwise there's nothing cached to lose.

## Each family's newest model

This is for Claude Code tabs. Signed in with a token from `CLAUDE_CODE_OAUTH_TOKEN` (from `claude setup-token`), Claude Code can't see your plan, and its list can offer a family, such as Fable, only as an older version. The menu then adds the family's newest model just above it, such as **Fable (newest)**, which runs whichever Fable is newest. Once you've switched to it, the composer names the model it runs, such as *Fable 5.2*. The older one stays in the menu. With an ordinary sign-in the list is Claude Code's as it is. [Your Claude sign-in](../accounts/your-claude-sign-in.md#signed-in-with-a-token) says how the account menu shows this sign-in.

## Set the effort

Click the effort, such as **High ▾**, and pick a level. The menu offers the levels the current model supports, and **Default**, which leaves the choice to the agent. It applies from the next turn, with no question.

For GitHub Copilot's **Auto (Fusion)**, the same button sets the [tier](../copilot/index.md#auto-fusion-tiers). Changing it restarts Copilot in that tab and keeps the conversation.

## Claude Code's own

Ultracode and the output style are Claude Code's alone, so on a Claude Code tab they come after a short line on the bar, past the permission mode, with the [prompt cache](../usage/the-prompt-cache.md)'s countdown. Another agent's tab doesn't have them, and its bar simply ends at the permission mode: what every agent has, the model, the effort and the mode, stays in the same place on every tab ([What each agent can do](../getting-started/choosing-an-agent.md#what-each-agent-can-do)).

## Ultracode

**Ultracode** on the bar is a switch: click it to turn it on or off. With it on, its name is in the accent color, and the agent can run workflows of subagents on its own for big tasks, at the tab's effort. It uses more of your plan, as its tooltip says. See [Claude Code's workflows](https://code.claude.com/docs/en/workflows).

It applies from the next turn, is kept with the tab and is switched on again whenever the tab's Claude Code starts. The tab's info card says so beside the effort: *High · Ultracode*.

## Output style

The output style, such as **Default ▾**, comes after **Ultracode**. Click it for **Output style, for this folder**: the styles the session offers, with the current one in bold: **Default**, **Explanatory**, **Learning** and any you've made. Pick one and it applies from the agent's next reply. [Claude Code's output styles](https://code.claude.com/docs/en/output-styles) says what each does.

The choice is kept in the folder's own Claude Code settings, where `/output-style` keeps it, so a terminal session in the same folder uses it too. A tab started without the folder's own settings, through **Start without it** on the folder trust question, has no output style on its bar, because that's where the choice is kept ([Folder trust](../permissions/folder-trust.md)).

## A fallback model

Settings → Agents → Claude Code → **Fallback model** is none by default. Choose one and tabs start with it as the model to switch to when their own is overloaded, rather than waiting. It applies to tabs started after you change it.

## What new tabs start with

Settings → Agents → Claude Code → New Claude Code tabs → **Model** and **Effort** set what a new tab starts with. For one tab, **Tab settings…** has **Model** and **Effort** ([Tab settings](../tabs/tab-settings.md)).

## Settings

| Setting | Default | Where |
|---|---|---|
| **Model** | Default | Settings → Agents → Claude Code → New Claude Code tabs |
| **Effort** | Default | Settings → Agents → Claude Code → New Claude Code tabs |
| **Fallback model** | None | Settings → Agents → Claude Code |

The tab's own model and effort, and **Ultracode** and **Output style**, are on the tab, as above.

## See also

- [Permission modes](../permissions/permission-modes.md), the third choice on the bar.
- [The prompt cache](../usage/the-prompt-cache.md), which a model switch forgets.
