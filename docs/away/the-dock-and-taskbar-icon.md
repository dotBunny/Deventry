---
title: The Dock and taskbar icon
parent: Away from your desk
nav_order: 2
summary: "The icon in the Dock or on the taskbar shows how many tabs need you and whether the agent is working, without bringing the window up, with Deventry's animations or your system's own way."
---

# The Dock and taskbar icon

Deventry's icon in the Dock (macOS), on the taskbar (Windows) or in your dock or panel (Linux) tells you what your tabs are doing without bringing the window up: how many tabs need you, whether any are working, and whether a usage limit has stopped a task. It can show that with Deventry's own animations or with your system's own way of showing what an app is doing.

## The badge

The icon shows the number of tabs that need your input: a waiting permission prompt, question or plan.

- On Windows it's an overlay on the taskbar button, or Windows' own badge with [the system's own](#the-systems-own).
- On macOS it's the Dock icon's badge.
- On Linux it's your dock's or panel's own count, if it shows one ([Linux](#linux)).

Turn it off with Settings → Notifications → The Dock or taskbar icon → **Show how many tabs need you** (on by default).

## What the icon shows

Settings → Notifications → The Dock or taskbar icon → **Show what tabs are doing with** chooses how:

- **Deventry's animations** (the default): the icon moves while tabs work or wait.
- **The system's own**: the taskbar button's progress bar on Windows, and the Dock icon bouncing on macOS.
- **Nothing**: the icon stays as it is, with the badge if it's on. The icon still asks for you when a tab needs you ([below](#asking-for-you)).

It used to be a switch, **Animate it while tabs work or wait**. If you'd turned that off, it's **Nothing** now.

### Deventry's animations

What they show, most important first:

| State | Windows (the overlay on the taskbar button) | macOS (the whole Dock icon) |
|---|---|---|
| A tab needs your input | The number of tabs | The sign shows a **?** and a **!** by turns, under the badge's number |
| A usage limit has stopped a task and hasn't reset | An hourglass, its sand running slowly down before it turns over | The sign shows the hourglass |
| A tab is working | Chevrons lighting one after another | The sign's prompt becomes chevrons lighting one after another, like an arrow board's |

The hourglass shows whether or not the task will continue by itself, and goes once the limit resets, a turn starts, or you choose **Don't continue** ([When a limit stops a task](../usage/when-a-limit-stops-a-task.md)). It comes before tabs working, since the limit stopped a task and the other tabs are likely to run into it too. It never flashes the taskbar, because nothing needs you.

On Windows the chevrons and the hourglass are blue on a light taskbar and white on a dark one, following the mode Windows uses for the taskbar (Settings → Personalization → Colors).

The overlay holds one image, so the number of tabs needing input comes first, then the hourglass, then the chevrons. The chevrons or hourglass come back once no tab needs input, or at once with the badge off. Windows takes the button's own icon from the app, so only the overlay can move.

With reduced motion, the icon shows its picture without moving. That's Settings → Appearance → **Motion**; see [Accessibility](../settings/accessibility.md).

Linux has nowhere for them, so there the icon shows the system's own whichever you choose.

### The system's own

In the same order, most important first:

| State | Windows (the taskbar button's progress bar) | macOS (the Dock icon) |
|---|---|---|
| A tab needs your input | Red, and full | Bounces until you bring Deventry to the front |
| A usage limit has stopped a task and hasn't reset | Yellow, filling up from when the limit stopped the task to when it resets | Nothing |
| A tab is working | Green, moving | Nothing |

- On Windows, with several tabs waiting for a limit, the bar fills up to the reset that comes first.
- The number on an installed Deventry is Windows' own badge, at the icon's bottom right. Run from source, Deventry has no package for Windows to put its badge on, so it keeps its own overlay for the number. Windows shows badges only while Settings → Personalization → Taskbar → Taskbar behaviors → **Show badges on taskbar apps** is on.
- macOS has no way for an app to show that it's working or waiting, so the Dock icon stays as it is, with its badge, until a tab needs you.

### Linux

On Linux, the icon follows the launcher API Unity began, which KDE Plasma's taskbar, Ubuntu's dock, Dash to Dock and Plank follow:

- The badge is your dock's own count.
- While a usage limit has stopped a task, a bar under the icon fills up to when it resets.
- When a tab needs you, the icon asks for your attention, as your dock shows it.

There's nothing for tabs working: the launcher's bar has no way to show it.

Your dock finds Deventry's icon through its menu entry, `deventry.desktop`, the one [Installing on Linux](../getting-started/installing-on-linux.md#add-it-to-your-app-menu) adds. Without it, or with a dock that doesn't follow the launcher API, such as GNOME's own without Dash to Dock, the icon shows nothing, and [notifications](notifications.md) are all you get.

## Asking for you

When a tab starts needing input while Deventry isn't in front, the icon asks for you until you bring Deventry to the front or no tab needs input any more:

- On Windows, the taskbar button flashes.
- On macOS, the Dock icon bounces, unless it's showing Deventry's animation, whose **?** and **!** do that job.
- On Linux, the icon asks for your attention, as your dock shows it.

It follows **A tab needs permission or an answer** in Settings → Notifications: turn that off and the icon doesn't ask.

## Settings

| Setting | Default | Where |
|---|---|---|
| **Show how many tabs need you** | On | Settings → Notifications → The Dock or taskbar icon |
| **Show what tabs are doing with** | Deventry's animations | Settings → Notifications → The Dock or taskbar icon |
| **A tab needs permission or an answer** (asking for you) | On | Settings → Notifications |

## See also

- [Notifications](notifications.md) for what the OS shows as a message.
- [The sidebar](../tabs/the-sidebar.md) for the icons on each tab's row.
