---
title: Sharing your screen
parent: Settings
nav_order: 6
summary: "Privacy mode hides paths, email addresses and your names everywhere in Deventry, and a private tab hides what one tab is."
---

# Sharing your screen

{% include unreleased.html %}

Deventry's window says a lot about you when you share or record your screen: paths with your user name in them, your account's email address, and the name and work of every tab you have open. **Privacy mode** hides the first two everywhere. **Private tab** hides one tab altogether. Use either, or both.

{% include shot.html name="guide/settings/privacy-mode" alt="Deventry in Privacy mode: the crossed-out eye beside the menu in the header, paths in the conversation with dots in place of their folders, and one tab in the sidebar that reads only Private tab" %}

## Privacy mode

Turn it on, and off again, any of these ways:

- The **≡** menu at the header's left → **Privacy mode**.
- `Ctrl/Cmd+Shift+.`, in any of Deventry's windows.
- Settings → General → Privacy → **Privacy mode**.
- The [command palette](../tabs/the-command-palette.md): **Turn on Privacy mode** or **Turn off Privacy mode**.

While it's on, a crossed-out eye beside **≡** says so, and a click on it turns it off. Deventry remembers it, so if you close Deventry in Privacy mode, it opens in it.

### What it hides

Dots take the place of:

- **The folders of a path.** The last name stays, so you can still tell which file is meant: `C:\Users\sam\Game\Player.cs` shows as `•••••\Player.cs`. Your home folder is hidden whole, as its name is yours.
- **Email addresses.**
- **Your names**: the one you sign in to your computer with, your computer's own, and the accounts you're signed in to in Deventry. A name as common as *admin* or *dev* stays, except in a path.

It works everywhere Deventry writes text: your messages and the agent's, commands and their output, diffs, open files, the sidebar, tooltips, and notifications. Web addresses stay, and so do paths inside your project, such as `src/Player.cs`.

### What stays the same

Only what's drawn changes. What you copy, search, save, export or send to your agent is the real text, and a screen reader reads it as it is. Turn Privacy mode off and everything reads as it did before.

### What it can't hide

- **Pictures**, such as a screenshot in the conversation.
- **What your system draws**: its file dialogs, the macOS menu bar, and the list on Deventry's taskbar icon.
- **Names it doesn't know**, such as a colleague's in a git log.

Look over what's on screen before you share it. To hide a tab's work as well as its paths, make it private.

## Paths in Settings

While Privacy mode is on, a path in Settings is hidden whole, and has **Show** at its end. This goes for boxes, such as **Path to Claude** and **Path to Git**, and for the lines that say where Deventry found a program.

- **Show** reads that one path, and **Hide** covers it again. A box with nothing in it has no **Show**.
- A path you've shown is hidden again when you leave the page.
- You can't copy from a hidden box. Click **Show** first.
- You can still type or paste into one. It goes in as dots.

## Private tabs

Right-click a tab's row and choose **Private tab**. The command palette has it for the selected tab, as **Make this tab private**.

- **Its row** says *Private tab*, with a crossed-out eye and how it stands: *Working*, *Waiting for you*, *Finished* and so on. Its name, branch, badges and the rows under it are hidden. Your own [mark](../tabs/names-marks-and-pins.md#marks) stays, to tell private tabs apart.
- **Its conversation and message box** are covered, and so are the tool windows that follow it.
- **Its folder group** reads *Private* once every tab in it is private, without the project's icon or menu. A tab you open in that group then starts private too.
- **A thread's sub-threads** go private with it.
- **Its notifications** say that something happened, not what. The command palette and **Find a tab** don't find it by its name, and the message box's `@` leaves it out.

The agent keeps working behind the cover. To see the tab again, click **Show** on the cover, or untick **Private tab** in its menu. A private tab stays private when Deventry restarts.

### What a private tab doesn't hide

- A window already open from it, such as a diff or its token breakdown. Close those first.
- Its folder's [Project Files](../project-files/index.md) and [Tickets](../project-tools/tickets.md) tabs.
- Its session in [History](../history/history.md), and its folder in the new tab picker.
- What your [remote clients](../away/remote-clients.md), the [Claude app](../away/the-claude-app.md) and your other computers are told. To keep a tab from your bots, use **Keep from remote clients** in its menu.

## Settings

| Setting | Default | Where |
|---|---|---|
| **Privacy mode** | Off | Settings → General → Privacy |

It's this computer's alone: [settings sync](../history/settings-sync.md) leaves it as it is on each one.

## Shortcuts

| Shortcut | What it does |
|---|---|
| `Ctrl/Cmd+Shift+.` | Turn Privacy mode on or off |

You can change it in Settings → Keyboard ([Keyboard](keyboard.md)).

## See also

- [Privacy and your data](../privacy/index.md), for what leaves your computer and where Deventry keeps things.
- [Remote clients](../away/remote-clients.md#privacy), for what your bots' messages say.
