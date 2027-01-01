---
title: Styles and themes
parent: Settings
nav_order: 4
summary: "Deventry has three looks, Standard, Claude and Codex, and each comes in light and dark."
---

# Styles and themes

Deventry has three looks, Standard, Claude and Codex, and each comes in light and dark. You pick the look with **Style** and the light or dark with **Theme**, in Settings → Appearance. Both change at once, with no restart. The preview at the top of the page, a little of a tab with Deventry on its message box, follows each choice as you make it.

{% include shot.html name="guide/settings/appearance" alt="Settings, Appearance: the preview of a tab at the top, then the theme, style, density and full-width conversation, the conversation and code fonts with their sizes, zoom and motion, and Deventry's settings" %}

## Theme

Settings → Appearance → **Theme** is **System**, **Light** or **Dark**. **System**, the default, follows your OS and changes when it does.

## Style

Settings → Appearance → **Style** is **Standard** (the default), **Claude** or **Codex**. The layout, the tool rows, the diffs and every control are the same in all three. So are the islands: the sidebar, each pane and each tool window are rounded panels with a gap between them, on the window's frame, which the header and the strip of tool window icons sit on. The look changes.

{% include shot.html name="standard" alt="Deventry in the Standard style: ten tabs over three game projects in the sidebar, one each on Codex, GitHub Copilot and Google Antigravity, a C++ conversation with tool calls and a code block, the Changed files tool window, the plan's usage in the header and Joulene standing on the message box" %}

**Standard** takes JetBrains Rider as its reference, in its Islands colors: a grey frame with darker panels in dark, white panels on light grey in light, and Rider's blue for selection, the usage meters, checked boxes and the icon of a tool window showing. Its type is Rider's too, Inter for the interface and JetBrains Mono for code, which come with Deventry, so it looks the same on every system. The conversation keeps the dense, calm layout of Claude Code's extension for Visual Studio Code: diffs are inline, in red and green, and code takes Visual Studio Code's Light+ and Dark+ colors. The composer is a rounded box, and Send and Stop are round buttons: an arrow in the accent color, and a square.

{% include shot.html name="claude" alt="The same window in the Claude style: an ivory page and warm greys, Claude's orange for the accent, rounder cards and the replies set in a serif" %}

**Claude** takes the Claude apps (the iOS app and claude.ai) as its reference:

- **Colors** from the Claude apps. In light, ivory panels on a warmer frame, white cards and composer, and near-black text. In dark, charcoal panels on a darker frame, and lighter cards. The accent is Claude's orange, including the working line's glyph and verb and the Send button.
- **Cautions are warm tints of the orange**, not yellow: a waiting prompt, a usage alert, *Needs your input*. Errors, diffs, the charts' model lines and a folder group's own color keep their usual colors.
- **Replies are set in a serif**, as in the Claude apps. Their typeface isn't available, so Deventry uses the closest installed one: Charter on macOS, Georgia or Cambria on Windows, and Charter, Noto Serif or DejaVu Serif on Linux. A conversation font you pick in Settings wins.
- **A bigger composer**, a big rounded box lifted a little off the page, and rounder corners on the cards, code blocks and the sidebar's rows.
- **Your system's interface font**, rather than Standard's Inter.

{% include shot.html name="codex" alt="The same window in the Codex style: white and neutral greys, OpenAI's blue for the accent, rounder cards and the replies in the system's font" %}

**Codex** takes the ChatGPT and Codex apps as its reference, which share one palette:

- **Colors** from OpenAI's palette for apps in ChatGPT. In light, white panels on a light grey frame, a lighter grey sidebar, and near-black text. In dark, grey panels on a darker frame, lighter cards, and white text. The accent is OpenAI's blue, including the Send button.
- **Cautions are tints of OpenAI's orange**, not yellow: a waiting prompt, a usage alert, *Needs your input*. Errors, diffs, the charts' model lines and a folder group's own color keep their usual colors.
- **Replies are in your system's interface font**, as the ChatGPT and Codex apps set theirs, and inline code is the text's own color on grey. A conversation font you pick in Settings wins.
- **The Claude style's shapes**: the big rounded composer lifted a little off the page, and rounder corners on the cards, code blocks and the sidebar's rows.

All six, side by side:

| ![Deventry in the Standard style, light](../screenshots/standard-light.png) | ![Deventry in the Standard style, dark](../screenshots/standard-dark.png) |
|:---:|:---:|
| Standard, light | Standard, dark |
| ![Deventry in the Claude style, light](../screenshots/claude-light.png) | ![Deventry in the Claude style, dark](../screenshots/claude-dark.png) |
| Claude, light | Claude, dark |
| ![Deventry in the Codex style, light](../screenshots/codex-light.png) | ![Deventry in the Codex style, dark](../screenshots/codex-dark.png) |
| Codex, light | Codex, dark |

## The conversation's colors

Each step in the conversation is a card with a stripe down its left edge in its kind's color. The style changes the colors, so what the cards mean stays the same:

| Card | Standard | Claude | Codex |
|---|---|---|---|
| Your messages | Magenta | Warm grey | Grey |
| The agent's replies | Blue | Orange | Blue |
| The files a turn changed | Green | Blue, which stays apart from the orange with color blindness | Green |

Tool calls, thinking, subagents and notes are neutral in all three, and a turn's statistics are slate. [Reading the conversation](../conversation/reading-the-conversation.md) explains the cards.

## Density

Settings → Appearance → **Density** is **Comfortable** (the default) or **Compact**. Compact tightens the conversation's spacing, the padding of messages and cards, the tool rows, the sidebar's rows and the composer's padding, so more fits on screen.

## The title bar

On Windows and macOS the header is the window's title bar, as in JetBrains Rider: Deventry's logo, the menu, your usage, then the window's buttons. Deventry's other windows have title bars of their own too, one row each: the diff view's has the file's name, with its actions in a toolbar under it, as do the image viewer, the agent map and a tool call's window, and Settings, Usage and About Deventry have a slim one with their title. Settings → Appearance → **Use the system's title bar** puts your system's title bar over each window instead. It's this computer's, so it doesn't sync, and Linux always has the system's. See [A tour of the window](../getting-started/a-tour-of-the-window.md#the-header).

## Fonts

Four settings in Settings → Appearance choose the type:

- **Conversation font** and **Conversation font size** (9 to 28, 14 by default) for the conversation, which includes the Markdown in replies.
- **Code font** and **Code font size** (8 to 28, 13 by default) for code blocks, commands and diffs.

Pick a font from the list of the ones installed, or type a name. Leave a font empty for the default: Deventry's own font, and Cascadia Mono, Consolas or Menlo for code. A font that isn't installed on this machine falls back to the default.

[Zoom](accessibility.md#zoom) scales everything in the main window, fonts included.

## What the tab rows show

Settings → Appearance → **Tab activity** decides how a tab's row shows what its agent is doing: **Colored rows**, the default, washes the row in a color for it, a highlight running across it while the agent works; **Status dots** puts an icon at the row's start instead. See [What the tab is doing](../tabs/the-sidebar.md#what-the-tab-is-doing).

Four switches decide what else the row carries: three in Settings → Conversation → Tab rows, and the branch's in Settings → Git → Tab rows. [The sidebar](../tabs/the-sidebar.md) explains the rest of the row.

- **Show context** puts a small ring on the row that fills as the tab's context window does. It turns amber when the agent is about to compact the conversation, and red when it's nearly full ([Context and compacting](../usage/context-and-compacting.md)).
- **Show the git branch** shows the branch the tab's folder has checked out, such as `main`, at the right of the row's second line. A tab in a worktree shows the worktree's name instead. It's on the [Git](git.md) page, with the rest of what Deventry does with git.
- **Show task progress** shows how many of the agent's tasks are done, such as `3/7`, at the right of the second line, and the task it's working on in place of the model while it works ([The Tasks page](../plans/the-tasks-page.md)).
- **Show running subagents** shows how many of the tab's subagents are running, such as **2 running**, at the right of the second line, during the turn and after it. Click it to see them. While it shows, the count of tasks still running after the turn leaves them out ([Subagents](../conversation/subagents.md#subagents-that-run-in-the-background)).

**Show running subagents** is off by default, and the other three on.

## Settings

All of these sync to your other machines when [settings sync](../history/settings-sync.md) is on.

| Setting | Default | Where |
|---|---|---|
| **Theme** | System | Settings → Appearance |
| **Style** | Standard | Settings → Appearance |
| **Density** | Comfortable | Settings → Appearance |
| **Conversation font** | Deventry's default | Settings → Appearance |
| **Conversation font size** | 14 | Settings → Appearance |
| **Code font** | Cascadia Mono, Consolas or Menlo | Settings → Appearance |
| **Code font size** | 13 | Settings → Appearance |
| **Show context** | On | Settings → Conversation → Tab rows |
| **Show the git branch** | On | Settings → Git → Tab rows |
| **Show task progress** | On | Settings → Conversation → Tab rows |
| **Show running subagents** | Off | Settings → Conversation → Tab rows |

## See also

- [Accessibility](accessibility.md) for **Zoom** and **Motion**, which are on the same page of Settings.
- [Reading the conversation](../conversation/reading-the-conversation.md) for **Full-width conversation**, in Appearance, and **Quieter in-between steps**, in Conversation.
- [Joulene on the composer](../joulene/joulene-on-the-composer.md) for her settings, which are in Appearance too.
