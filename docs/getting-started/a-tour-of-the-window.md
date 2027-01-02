---
title: A tour of the window
parent: Getting started
nav_order: 9
summary: "The usage header, the sidebar, the conversation, the tool windows and the composer, and where each is explained."
---

# A tour of the window

The window has five parts: the usage header across the top, the sidebar on the left, the conversation in the middle, the tool windows on the right and the composer under the conversation. This page names each part and says where to read more.

{% include shot.html name="standard" alt="Deventry's window: ten tabs over three game projects in the sidebar, one each on Codex, GitHub Copilot and Google Antigravity, a conversation with tool calls and a code block, the Changed files tool window, each agent's usage in the header, and Joulene standing on the message box" %}

## The header

The header is always visible, and it's the window's title bar: drag its gaps to move the window, and double-click them to maximize it. From left to right it shows:

- **Deventry's logo**, which on Windows is the window's icon: click it for the window menu (Restore, Minimize, Maximize, Close and so on), or double-click it to close the window. Then **the menu**, three lines: **User Guide**, which opens this guide in your browser, then **Ask on Discord**, **Report an issue** ([Reporting an issue](../troubleshooting/reporting-an-issue.md)), your [remote clients](../away/remote-clients.md#in-the-menu), [**Keep awake**](../away/keeping-the-computer-awake.md), which also shuts the computer down or puts it to sleep when your agents are done, [**Timed messages**](../away/timed-messages.md), **Settings…** ([The Settings window](../settings/the-settings-window.md)), **Privacy mode**, which hides your paths and names while you share your screen ([Sharing your screen](../settings/sharing-your-screen.md)), and **About Deventry** ([About](../settings/about.md)). A dot on the menu means a remote client needs you.
- **What's on**, beside the menu, each only while it is: a crossed-out eye for Privacy mode, a steaming cup while the computer is kept awake, and a clock while a timed message is still to be sent. Point at one to see why, and click it to turn it off.
- **The usage meters.** The selected tab's agent's: for Claude Code and Codex, your session (5-hour) usage is the most prominent, with the weekly limit and each model's own limit beside it, their reset countdowns, and a short trend that says whether you'll reach the limit. For GitHub Copilot it's this month's premium requests. For Google Antigravity it's your session and week on its Gemini models, once you've opened its details at the header's right, which is when Deventry reads them, and who you're signed in as until then. The chevron at its right opens the header up into charts. See [The usage header](../usage/the-usage-header.md).
- **The processes' total**, when the process monitor is on: the CPU and memory of every tab's processes. See [Processes](../tabs/processes.md).
- **Your agents**: each one you're using, with a colored dot that shows whether its provider is having trouble, and what's left of its limits. Click one for its details: its account and plan, its limits, its tabs, and **Sign out…**. See [Your agents in the header](../usage/your-agents-in-the-header.md).
- On a Mac the traffic lights are at the header's left, before the logo. To have your system's title bar over the header instead, turn on Settings → Appearance → **Use the system's title bar**; Linux always has it. See [Windows, macOS and Linux](../reference/windows-macos-and-linux.md).

A banner can run across the top, under the header: usage credits paying for Claude Code, an agent's provider's status when there's an incident, **Claude Code needs you to sign in.**, or a usage alert. Each has a button to deal with it, and **Dismiss**.

## The sidebar

The sidebar lists your tabs, one row each, grouped by working folder. A row is colored by what the tab is doing (working, needs your input, finished while you were away, or an error), and shows the tab's name, its model and effort, and its git branch, mark and context ring. See [The sidebar](../tabs/the-sidebar.md), [Folder groups](../tabs/folder-groups.md) and [Icons and badges](../reference/icons-and-badges.md).

- **New tab** and **History** are at the top: see [Your first tab](your-first-tab.md) and [History](../history/history.md).
- Each folder's group has its project's icon on its row, with its actions and links ([Project tools](../project-tools/using-project-tools.md)).
- The foot shows only when there's an update: its badges ([Updates](../updates/index.md)).
- `Ctrl/Cmd+B` collapses the sidebar to a rail of status icons.
- `Ctrl/Cmd+J` jumps to the next tab waiting for you, and `Ctrl/Cmd+Shift+P` opens the [command palette](../tabs/the-command-palette.md), which reaches everything else.

## The conversation

The middle shows the selected tab's conversation: your messages, the agent's replies as Markdown with highlighted code, its tool calls, its thinking, and the questions it asks you. Permission prompts, questions and plans are cards with buttons, in the conversation itself. Read on in [The conversation](../conversation/index.md) and [Permissions and prompts](../permissions/permission-cards.md).

## Tool windows

The tool windows are on a strip of icons down the window's right edge, as in JetBrains Rider. Click an icon to show its window beside the strip, and click it again to hide it. They show the tab you're looking at.

| Window | What it shows | Where to read more |
|---|---|---|
| **Changed files** | The files this tab changed, with their diffs | [Changed files](../changes/changed-files.md) |
| **Agents** | The tab's subagents as a tree | [The agent map](../plans/the-agent-map.md) |
| **Project** | The project's tools, actions and their output, when the folder has any | [Project tools](../project-tools/using-project-tools.md) |
| **Processes** | The tab's processes, when the monitor is on | [Processes](../tabs/processes.md) |
| **Tasks** | The agent's plan and task list, while it keeps one | [The Tasks page](../plans/the-tasks-page.md) |
| **MCP** | A Claude Code session's MCP servers, when it has any | [MCP servers](../tabs/mcp-servers.md) |
| **Skills** | The skills the session can use | [Skills and plugins](../tabs/skills-and-plugins.md) |
| **Media** | The images, videos and sounds in the conversation, once it has any | [Media](../conversation/media.md) |
| **Tokens** | What the tab's tokens went on, and what your next message will cost | [A tab's token breakdown](../usage/token-breakdown.md#the-tokens-tool-window) |
| **Scratch pad** | Your notes for the project | [The scratch pad](../conversation/the-scratch-pad.md) |
| **Games** | Joulene, for a game while you wait | [Games with Joulene](../joulene/games-with-joulene.md) |
| **Find** | The searches you kept from Find in files, along the bottom | [Finding in files](../project-files/finding-in-files.md) |

[Tool windows](../tabs/tool-windows.md) covers the strip's groups, windows that hide when you click elsewhere, and moving and sizing them.

## The composer

Under the conversation is the message box, with a bar above it and a status line under it. The bar holds the tab's model, effort and permission mode, and its counts: processes, files changed, context and tokens, with **Send** (or **Stop**) at the right. The status line shows the working folder and the tab's status, with **Restart** if it has stopped. See [The composer](../composer/index.md) and [The composer bar](../composer/the-composer-bar.md).

Joulene, the pixel mascot, stands on the message box and reacts to what the agent is doing. See [Joulene on the composer](../joulene/joulene-on-the-composer.md).

## On macOS and Windows

- **macOS:** the menu bar has **Settings…** in the app menu, **File** with **New Tab**, **Open Recent**, **History…** and **Close Tab**, and **Help** with **User Guide**, **Ask on Discord** and **Report an Issue**. The Dock icon's menu lists your recent folders, and its badge counts the tabs that need you.
- **Windows:** the taskbar button's jump list lists your recent folders, and an overlay on the button counts the tabs that need you.

See [Notifications](../away/notifications.md) for the rest of what Deventry does to get your attention.
