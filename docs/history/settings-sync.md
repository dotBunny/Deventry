---
title: Settings sync
parent: History and syncing
nav_order: 5
summary: "Settings sync keeps Deventry's settings the same on every machine that uses the same session library folder."
---

# Settings sync

Settings sync keeps Deventry's settings the same on every machine that uses the same [session library](the-session-library.md) folder. Change your theme on one machine and the others follow.

## Turning it on

1. Open Settings → Sessions.
2. Turn on **Sync Deventry's settings through the library**. It's off by default.

If the library already holds settings from another machine, Deventry asks: *The library already has settings from another machine. Which should this machine use?*

- **Use synced settings** takes the library's settings, and every page shows them.
- **Replace them with this machine's** publishes this machine's settings to the library instead.
- **Cancel** leaves sync off.

Turning it off keeps the settings as they are on this machine and stops syncing.

## What syncs

- Appearance, except **Zoom**, which suits each machine's screen.
- Conversation, except **Show every hook run**, **Messages sent while the agent works** and **Suggest my next prompt**.
- Notifications.
- Keyboard: the shortcuts, **Send with** and the quick suffixes.
- Tabs, except the **Default agent**, **Subagents** and your favorite folders: what new tabs start with, what they do at a usage limit, check-ins and the process monitor.
- Usage, except **Detailed usage header**: the warning levels, usage history and **Share usage with my other machines**.

## What stays on each machine

- Whether Deventry starts at login, and the rest of Settings → General.
- The **Default agent** for new tabs (Settings → Tabs), since each machine may have different agents.
- The path to `claude`, the login shell setting, and the Claude app settings (Settings → Agents → Claude Code).
- This page's own settings: the machine's name, the library folder, how long library sessions are kept, and whether new tabs sync.
- Settings → Files and diffs, Settings → Project tools, and Source control's pages but Git's **Show the git branch**: Git's worktrees, Path to Git and Files tab choices, and Perforce. Program paths and installed tools differ between machines, and a Perforce server, workspace and stored password belong to the machine.
- Accounts and their keys.
- Recent and favorite folders, folder mappings, pinned tabs, and window sizes and positions.

A stored Perforce password is never in a settings file at all. See [Passwords and keys](../privacy/passwords-and-keys.md).

[Every setting](../settings/every-setting.md) says, for each setting, whether it syncs.

## How it merges

Deventry compares settings at launch, after each change you make, and once a minute to pick up changes from other machines. Each setting keeps the time it was last changed, and the newest change wins, so edits on two machines don't overwrite each other wholesale. A change on one machine and a different one on another both survive. When both changed the same setting, the newer one wins. Lists, such as quick suffixes, sync as one value.

The synced settings are one file in the library, `settings-sync.json`.

## Settings

| Setting | Default | Where |
|---|---|---|
| **Sync Deventry's settings through the library** | Off | Settings → Sessions |

No **Reset to defaults** changes it.

## See also

- [The session library](the-session-library.md) for the folder the settings travel through.
- [What leaves this computer](../privacy/what-leaves-this-computer.md).
