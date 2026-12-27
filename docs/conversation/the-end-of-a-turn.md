---
title: The end of a turn
parent: The conversation
nav_order: 5
summary: "The cards that end a turn: the files it changed, its statistics, where the task list stands and the docs the agent wrote."
---

# The end of a turn

When the agent finishes a turn, the conversation ends it with a few short cards: the files the turn changed, its statistics, where the agent's task list stands, and any Claude Docs it wrote. They save you reading back through the tool calls to see what happened.

{% include shot.html name="guide/conversation/turn-end" alt="The end of a turn: a Modified files card with a tile for each changed file, and a Turn card with its duration, tokens and model." %}

## Modified files
A turn that changed files ends with a **Modified files** card. The header says *3 files changed*. It has a tile for each file the turn changed with Edit, Write, MultiEdit or NotebookEdit, its subagents' changes included. A tile shows the file's name, its counts (`+12 −3`) beside it, and its folder under it. Hover a tile for the full path.

Click a tile to open that turn's changes to the file in the [diff view](../changes/the-diff-view.md): the file as it was before the turn's first change, against how the turn left it. If no later turn changed the file, the diff is against the file as it is now, and the header says so. Changes you made yourself between turns count toward the turn before them. This diff only shows: there is no **Revert** or **Reviewed** in it. Those belong to [Changed files](../changes/changed-files.md), which lists everything since the session started. [Changes per turn](../changes/changes-per-turn.md) has more.

### Folding the files
A turn that changed many files has a big card. Click anywhere on its header line, which lights up under the pointer, or the chevron after *3 files changed*, and the card folds to that line; a second click brings the tiles back. It works as a [Tool calls card](tool-calls.md#folding-the-calls) does: Settings → Conversation → **Show modified files collapsed** starts new cards folded, and right-clicking a Modified files card gives **Collapse all modified files** and **Expand all modified files**, which fold or open every one in the tab and start the ones still to come the same way, without changing Settings. The tab remembers which you chose.

## Turn
A **Turn** card, one quiet line, comes next: how long the turn took, tokens in and out, what it cost, the model, how much came from the prompt cache, and how many tool calls every agent made. For example: *1m 04s · 75.2k in · 904 out · $0.12 · Opus 5.5 · 62k from cache · 7 tool calls*. The time the turn ended is at the right.

The card's label has the turn's number, *Turn 9*, as the tab's [token breakdown](../usage/token-breakdown.md) numbers it, and a thin bar after its statistics shows its tokens by kind, beside **Breakdown ›**. When the turn was sent after the [prompt cache](../usage/the-prompt-cache.md) had expired, a warning in the caution color says what reading the whole conversation again cost. **Breakdown ›** opens the breakdown on the turn. A tab Deventry restores after a restart shows its earlier turns without their cards, as the agent's own record of the session doesn't keep them; the tab's [token breakdown](../usage/token-breakdown.md) has them.

## Tasks

After a turn that changed the agent's task list, a **Tasks** card says where the list stands:

- *✓ All 7 tasks done · 23m*, timed from the first task's start to the turn's end.
- *4 of 7 tasks left · Next: #4 Run the migration*, with **Continue**. It sends *Carry on with the tasks that are left.* as your next message. Only the latest card offers it, until the next turn starts.

Reading the list without changing it doesn't count. [The Tasks page](../plans/the-tasks-page.md) has the full list and the plan.

## Claude Docs

When a turn made, edited or commented on a doc on claude.ai with the Docs connector, a **Claude Doc** card for each doc says so (*Created "Enemies: your task list"*) with **Open**, which opens the doc in your browser. It comes however the turn ended. See [Claude Docs](../plans/claude-docs.md).

## Which turns have them

These cards come from live turns. A restored tab shows none for its earlier turns, because restoring a session doesn't replay each turn's end. A turn that you stopped, or that ended in an error, has no **Modified files** card either: its changes are in Changed files only.

## Settings

The **Turn** card is an in-between step, so **Quieter in-between steps** (Settings → Conversation, on by default) draws it without a tint and outline until you point at it. **Modified files** always keeps its look.

## See also

- [Finding your way](finding-your-way.md): turns that changed files have a mark in the scroll bar.
- [Notifications](../away/notifications.md): the **Finished** notification starts with the same words as the **Tasks** card.
