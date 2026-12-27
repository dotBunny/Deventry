---
title: Check-ins on long turns
parent: The composer
nav_order: 10
summary: "If a turn runs for a long time, Deventry can ask the agent how it's going, so a tab doesn't sit stuck and burn usage without anyone noticing."
---

# Check-ins on long turns

If a turn runs for a long time, Deventry can ask the agent how it's going, so a tab doesn't sit stuck and burn usage without anyone noticing.

## When a check-in is sent

Either of two things starts a check-in. Each can be changed or turned off:

- **Run time.** The turn has been running for longer than a set time, 15 minutes by default.
- **Quiet time.** The turn has produced no new output for a set time, 5 minutes by default.

## The countdown

When a check-in is due, a bar over the message box counts down 30 seconds first: *Checking in with Claude in 30s.* Hover it to see the message that will be sent.

- **Send now** sends it straight away.
- The ✕ (**Don't check in**) skips it. The timers start again, so the next check-in is a whole interval away, as if the agent had just said something.

The bar goes away by itself if the turn no longer calls for a check-in: the agent said something after a quiet spell, a permission prompt or question came up, or the turn ended. Once a check-in is sent it can't be taken back.

## What happens

Deventry sends a message into the session, as if you'd typed it while the agent was working. The default is:

> Everything OK? Give me a one or two sentence status update: what you're doing, and whether you're stuck or waiting on something.

In the conversation it shows as your message with an **Automatic check-in** label, so it's clear you didn't type it. The agent's reply shows as usual, and the turn carries on.

The agent only sees the message between steps. If it's running one long command, such as a long test run, the check-in arrives when that command finishes. If the agent is in the middle of a long text-only reply, the check-in runs as the next turn.

## Possibly stuck

If two check-ins in a row get no reply, Deventry stops sending them for that turn. A bar over the box says *Claude hasn't answered two check-ins. It may be stuck.*, with **Stop**, and the tab's row in the sidebar says *Possibly stuck*. What to do about it is in [A tab that seems stuck](../troubleshooting/a-tab-that-seems-stuck.md).

## Limits

- At most one check-in per interval. The timers restart after the agent replies.
- No check-in while the tab is waiting on a permission prompt or question. That's waiting on you, not on the agent.
- Check-ins use a small amount of usage, counted in the tab's tokens like any other message.

## Settings

Settings → Tabs → Check-ins on long turns:

| Setting | Default |
|---|---|
| **Check in on long turns** | On |
| **After the turn has run (minutes)** | 15 |
| **After no output for (minutes)** | 5 |
| **Message** | The message above |
| **Notify me when a check-in is sent** | Off |

Set either time to 0 to turn that trigger off. **Notify me when a check-in is sent** also sends a system notification ([Notifications](../away/notifications.md)).

## For one tab

To turn check-ins on or off for one tab, right-click it and tick or untick **Check in on long turns**, in the menu's **Session** section. It's ticked as Settings says until you change it. Untick it on a tab you'd rather leave alone, or turn the setting off and tick it on the tabs you want checked. A check-in already counting down goes at once when you untick it. Ticking it back to what Settings says leaves the tab following Settings again.

A tab can also have its own times, message and notification: **Tab settings…** → **Use different check-ins for this tab**, with the same settings. Unticking the menu item on a tab that has its own keeps them. See [Tab settings](../tabs/tab-settings.md).

## See also

- [Sending and stopping](sending-and-stopping.md): a check-in always goes into the turn, whichever way **Messages sent while the agent works** is set.
- [The working line and running tasks](../conversation/the-working-line-and-running-tasks.md), which shows how long the turn has run.
