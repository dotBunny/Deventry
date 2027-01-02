---
title: Every setting
parent: Settings
nav_order: 3
summary: "A table for each page in the Settings window, in the order its sidebar lists them."
---

# Every setting

A table for each page in [the Settings window](the-settings-window.md), in the order its sidebar lists them, and within a page in the order of its sections. Find a setting, then follow its link to the page that explains what it does.

The columns:

- **Setting** is its label, as the app shows it.
- **Section** is the section of the page it's in, whose **Reset to defaults** puts it back.
- **Default** is what a new install uses, and what **Reset to defaults** puts back.
- **Syncs** says whether **Sync Deventry's settings through the library** carries it to your other machines ([Settings sync](../history/settings-sync.md)). **No** means it stays on this machine, and Settings marks it **This computer**.
- **Per tab** says whether [Tab settings…](../tabs/tab-settings.md) can change it for one tab, and under what name. **Own switch** means each tab has a switch of its own, which this setting sets for tabs you open from now on. **No** means every tab uses it.

While **Privacy mode** is on, the settings that hold a path show it as dots until you click **Show** ([Sharing your screen](sharing-your-screen.md#paths-in-settings)).

## General

None of this page syncs, and a tab can't change it for itself.

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Start Deventry when I log in** | Starting and closing | Off (your OS keeps it) | [Starting at login](../away/starting-at-login.md) |
| **Also restore unpinned tabs when Deventry starts** | Starting and closing | On | [Closing and restoring](../tabs/closing-and-restoring.md) |
| **Unload idle tabs to save memory** | Starting and closing | Off | [Closing and restoring](../tabs/closing-and-restoring.md) |
| **After being idle for (minutes)** | Starting and closing | 60 | [Closing and restoring](../tabs/closing-and-restoring.md) |
| **Confirm before closing a tab where its agent is working** | Starting and closing | On | [Closing and restoring](../tabs/closing-and-restoring.md) |
| **Keep this computer awake** | Keeping the computer awake | Off | [Keeping the computer awake](../away/keeping-the-computer-awake.md) |
| **When**: **Only while an agent has work to finish** or **Whenever Deventry is running** | Keeping the computer awake | Only while the agent has work to finish | [Keeping the computer awake](../away/keeping-the-computer-awake.md) |
| **Also while tabs are connected to the Claude app** | Keeping the computer awake | On | [The Claude app](../away/the-claude-app.md) |
| **Also while a remote client is on** | Keeping the computer awake | On | [Remote clients](../away/remote-clients.md#keeping-the-computer-awake) |
| **Privacy mode** | Privacy | Off | [Sharing your screen](sharing-your-screen.md) |
| **Show the agents' service status** | Updates and status | On | [An agent is having problems](../troubleshooting/an-agent-is-having-problems.md) |
| **Check for Deventry updates automatically** | Updates and status | On | [Deventry's updates](../updates/deventrys-updates.md) |
| **Include pre-releases** | Updates and status | Off | [Deventry's updates](../updates/deventrys-updates.md) |

The page also shows Deventry's version and update status, with **Check now**, **Download** and **Release notes**. Those are on [Deventry's updates](../updates/deventrys-updates.md).

{: .note }
**Also restore unpinned tabs when Deventry starts** is on for new installs from 0.3.0. Settings saved by 0.2.0 or earlier keep it off until you turn it on, or use the **Reset to defaults** of **Starting and closing**.

## Appearance

The page starts with a preview that shows your choices as you make them.

| Setting | Section | Default | Syncs | Explained in |
|---|---|---|---|---|
| **Theme** | Look | System | Yes | [Styles and themes](styles-and-themes.md#theme) |
| **Style** | Look | Standard | Yes | [Styles and themes](styles-and-themes.md#style) |
| **Density** | Look | Comfortable | Yes | [Styles and themes](styles-and-themes.md#density) |
| **Full-width conversation** | Look | Off | Yes | [Reading the conversation](../conversation/reading-the-conversation.md) |
| **Use the system's title bar** (Windows and macOS) | Look | Off | Yes | [Styles and themes](styles-and-themes.md#the-title-bar) |
| **Conversation font** | Text | Deventry's default | Yes | [Styles and themes](styles-and-themes.md#fonts) |
| **Conversation font size** | Text | 14 (from 9 to 28) | Yes | [Styles and themes](styles-and-themes.md#fonts) |
| **Code font** | Text | Cascadia Mono, Consolas or Menlo | Yes | [Styles and themes](styles-and-themes.md#fonts) |
| **Code font size** | Text | 13 (from 8 to 28) | Yes | [Styles and themes](styles-and-themes.md#fonts) |
| **Zoom** | Accessibility | 100% | No | [Accessibility](accessibility.md#zoom) |
| **Tab activity** | Accessibility | Colored rows (or Status dots) | Yes | [The sidebar](../tabs/the-sidebar.md#what-the-tab-is-doing) |
| **Motion** | Accessibility | Follow the system | Yes | [Accessibility](accessibility.md#motion) |
| **Show Joulene on the composer** | Deventry | On | Yes | [Joulene on the composer](../joulene/joulene-on-the-composer.md) |
| **Size** | Deventry | Medium (or Small or Large) | Yes | [Joulene on the composer](../joulene/joulene-on-the-composer.md) |
| **How often** | Deventry | Lively: every 10 to 30 seconds (or Calm: every 30 to 90) | Yes | [Joulene on the composer](../joulene/joulene-on-the-composer.md) |
| **Shares tips** | Deventry | On | Yes | [Joulene on the composer](../joulene/joulene-on-the-composer.md) |
| **Games with Joulene** | Deventry | On | Yes | [Games with Joulene](../joulene/games-with-joulene.md) |

## Conversation

| Setting | Section | Default | Syncs | Per tab | Explained in |
|---|---|---|---|---|---|
| **Quieter in-between steps** | Steps and replies | On | Yes | No | [Reading the conversation](../conversation/reading-the-conversation.md) |
| **Indent your messages** | Steps and replies | Off | Yes | No | [Reading the conversation](../conversation/reading-the-conversation.md#indent-your-messages) |
| **Indent the agent's steps** | Steps and replies | Off | Yes | No | [Reading the conversation](../conversation/reading-the-conversation.md#indent-your-messages) |
| **Fold each chain of steps** | Steps and replies | Off | Yes | **Steps** | [Tool calls](../conversation/tool-calls.md#folding-a-chain-of-steps) |
| **Show tool calls collapsed** | Steps and replies | Off | Yes | No | [Tool calls](../conversation/tool-calls.md#folding-the-calls) |
| **Show modified files collapsed** | Steps and replies | Off | Yes | No | [The end of a turn](../conversation/the-end-of-a-turn.md#folding-the-files) |
| **Show thinking expanded** | Steps and replies | Off | Yes | No | [Thinking, notes and hooks](../conversation/thinking-notes-and-hooks.md) |
| **Show subagents' work** | Steps and replies | Under the tab in the sidebar | Yes | No | [Subagents](../conversation/subagents.md#subagents-under-their-tab) |
| **Show every hook run** | Steps and replies | Off | No | No | [Thinking, notes and hooks](../conversation/thinking-notes-and-hooks.md) |
| **Mark your messages** | Marks in the scroll bar | On | Yes | No | [Finding your way](../conversation/finding-your-way.md#marks-in-the-scroll-bar) |
| **Mark the agent's answers** | Marks in the scroll bar | Off | Yes | No | [Finding your way](../conversation/finding-your-way.md#marks-in-the-scroll-bar) |
| **Show fun words** | While the agent works | On | Yes | No | [The working line and running tasks](../conversation/the-working-line-and-running-tasks.md) |
| **Show what the agent is doing** | While the agent works | On | Yes | No | [The working line and running tasks](../conversation/the-working-line-and-running-tasks.md) |
| **Messages sent while the agent works** | While the agent works | Send them into the turn (the other choice queues them) | No | No | [Sending and stopping](../composer/sending-and-stopping.md) |
| **Show when the prompt cache expires** | Message box | On | Yes | No | [The prompt cache](../usage/the-prompt-cache.md) |
| **Suggest my next prompt** | Message box | Off | No | No | [Prompt suggestions](../composer/prompt-suggestions.md) |
| **Show context** | Tab rows | On | Yes | No | [Styles and themes](styles-and-themes.md#what-the-tab-rows-show) |
| **Show task progress** | Tab rows | On | Yes | No | [Styles and themes](styles-and-themes.md#what-the-tab-rows-show) |
| **Show running subagents** | Tab rows | Off | Yes | No | [Styles and themes](styles-and-themes.md#what-the-tab-rows-show) |

## Notifications

| Setting | Section | Default | Syncs | Explained in |
|---|---|---|---|---|
| **A tab finishes its turn** | Notify me when | On | Yes | [Notifications](../away/notifications.md) |
| **A tab needs permission or an answer** | Notify me when | On | Yes | [Notifications](../away/notifications.md) |
| **A tab's agent stops with an error** | Notify me when | On | Yes | [Notifications](../away/notifications.md) |
| **Usage crosses a warning level, is on pace to run out, or resets** | Notify me when | On | Yes | [Notifications](../away/notifications.md) |
| **An agent needs me to sign in** | Notify me when | On | Yes | [Notifications](../away/notifications.md) |
| **An agent's update is ready** | Notify me when | On | Yes | [Notifications](../away/notifications.md) |
| **A project action finishes** | Notify me when | On | Yes | [Notifications](../away/notifications.md) |
| **A timed message is sent or skipped** | Notify me when | On | Yes | [Notifications](../away/notifications.md) |
| **Show how many tabs need you** | The Dock or taskbar icon | On | Yes | [The Dock and taskbar icon](../away/the-dock-and-taskbar-icon.md) |
| **Show what tabs are doing with** | The Dock or taskbar icon | Deventry's animations | Yes | [The Dock and taskbar icon](../away/the-dock-and-taskbar-icon.md) |

The notification for a check-in is **Notify me when a check-in is sent**, on the Tabs page.

## Keyboard

| Setting | Section | Default | Syncs | Explained in |
|---|---|---|---|---|
| **Send with** | Sending | Enter, with Shift+Enter for a new line | Yes | [Keyboard](keyboard.md#send-with) |
| Each command's shortcut | Shortcuts | The defaults in [Keyboard shortcuts](../reference/keyboard-shortcuts.md) | Yes | [Keyboard](keyboard.md#changing-a-shortcut) |
| The list of suffixes, each with a label, its text and an optional shortcut, and **Add suffix** | Quick suffixes | Five: Clarify first, Plan only, Keep it small, Test it and Explain | Yes (as one list) | [Quick suffixes](../composer/quick-suffixes.md) |

## Tabs

Which agent a new tab starts, what every tab does at a usage limit, on a long turn and with its processes, and the folders you open them in. What else a new tab starts with is its agent's: [Claude Code](#claude-code), [Codex](#codex), [GitHub Copilot](#github-copilot), [Google Antigravity](#google-antigravity) and [Grok Build](#grok-build) have their own.

| Setting | Section | Default | Syncs | Per tab | Explained in |
|---|---|---|---|---|---|
| **Default agent** | New tabs | The agent Deventry opened with | No | No | [The default agent](../tabs/opening-tabs.md#the-default-agent) |
| **Use in every folder…** | New tabs | | No | No | [The default agent](../tabs/opening-tabs.md#the-default-agent) |
| **Continue tasks when a usage limit resets** | At a usage limit | On | Yes | Yes | [When a limit stops a task](../usage/when-a-limit-stops-a-task.md) |
| **Use usage credits once a limit is used up** | At a usage limit | Off | Yes | Yes (**Use usage credits**, and the tab's menu) | [Tabs that don't use usage credits](../usage/tabs-that-dont-use-usage-credits.md) |
| **Check in on long turns** | Check-ins on long turns | On | Yes | Yes (**Use different check-ins for this tab**, and the tab's menu) | [Check-ins on long turns](../composer/check-ins-on-long-turns.md) |
| **After the turn has run (minutes)** | Check-ins on long turns | 15 (0 turns it off) | Yes | Yes | [Check-ins on long turns](../composer/check-ins-on-long-turns.md) |
| **After no output for (minutes)** | Check-ins on long turns | 5 (0 turns it off) | Yes | Yes | [Check-ins on long turns](../composer/check-ins-on-long-turns.md) |
| **Message** | Check-ins on long turns | "Everything OK? Give me a one or two sentence status update: what you're doing, and whether you're stuck or waiting on something." | Yes | Yes | [Check-ins on long turns](../composer/check-ins-on-long-turns.md) |
| **Notify me when a check-in is sent** | Check-ins on long turns | Off | Yes | Yes | [Check-ins on long turns](../composer/check-ins-on-long-turns.md) |
| **Show the process monitor** | Process monitor | Off | Yes | Yes | [Processes](../tabs/processes.md) |
| **Refresh every (seconds)** | Process monitor | 2 (from 1 to 60) | Yes | No | [Processes](../tabs/processes.md) |
| **Show command lines** | Process monitor | On | Yes | No | [Processes](../tabs/processes.md) |
| **Recent folders to keep** | New tab picker | 20 (from 1 to 100) | Yes | No | [Opening tabs](../tabs/opening-tabs.md) |
| **Clear recent folders** | New tab picker | | No | No | [Opening tabs](../tabs/opening-tabs.md) |
| **Favorite folders**, with **Add folder…** | New tab picker | None | No | No | [Opening tabs](../tabs/opening-tabs.md) |
| **Show Claude Code's projects in the sidebar** | Claude Code's projects | Off | No | No | [Folder groups](../tabs/folder-groups.md#claude-codes-projects) |
| **Past sessions removed from the sidebar**, with **Show 12 again** | Claude Code's projects | None | No | No | [Folder groups](../tabs/folder-groups.md#removing-past-sessions) |

Your favorite and recent folders, and the past sessions you removed from the sidebar, belong to this machine. They stay put when settings sync is on, and **Reset to defaults** leaves them. **Default agent** belongs to this machine too, since each machine may have different agents, but **Reset to defaults** puts it back.

## Usage

| Setting | Section | Default | Syncs | Explained in |
|---|---|---|---|---|
| **Warn at (% of the session used)** | Warnings | 75 | Yes | [The usage header](../usage/the-usage-header.md) |
| **Alert at (% of the session used)** | Warnings | 90 | Yes | [The usage header](../usage/the-usage-header.md) |
| **Burn rate window (minutes)** | Warnings | 30 (from 5 to 300) | Yes | [The usage header](../usage/the-usage-header.md) |
| **Compact usage header** | The usage header | Off | Yes | [The usage header](../usage/the-usage-header.md#compact) |
| **Show model-specific weekly limits** | The usage header | On | Yes | [The usage header](../usage/the-usage-header.md) |
| **If Claude Code stops reporting them, read them from /usage** | The usage header | Off | Yes | [The usage header](../usage/the-usage-header.md) |
| **Detailed usage header** | The usage header | Off | No | [The detailed header](../usage/the-detailed-header.md) |
| **Keep usage history**, with **Clear…** | History | 1 month (or 1 day, 1 week, 1 year or Forever) | Yes | [Usage history](../usage/usage-history.md) |
| **Share usage with my other machines** | History | Off | Yes | [Sharing usage across machines](../usage/sharing-usage-across-machines.md) |
| **Clear usage history on every machine…** (while sharing is on) | History | | No | [Sharing usage across machines](../usage/sharing-usage-across-machines.md) |

**Keep usage history** isn't put back by **Reset to defaults**.

## Advanced

None of this page syncs.

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Log protocol traffic**, with **Open log folder** | Logs and files | Off | [Advanced](advanced.md#log-protocol-traffic) |
| **Deventry's data folder**, with **Open data folder** | Logs and files | | [Advanced](advanced.md#the-log-and-data-folders) |
| What Claude Code sent that Deventry doesn't know, with **Copy diagnostics** | Diagnostics | | [Advanced](advanced.md#diagnostics) |

## All agents

What every agent's tabs share, then what each agent can do. None of this page syncs.

| Setting | Section | Default | Per tab | Explained in |
|---|---|---|---|---|
| **Subagents** | Subagents | The agent decides | Yes (**Subagents**) | [Subagents](../conversation/subagents.md#discouraging-or-turning-off-subagents) |
| **Offer to continue in the other agent** | At a usage limit | Off | No | [Codex's usage](../codex/codex-and-usage.md#continuing-in-the-other-agent) |
| **Ask before using a new folder's own configuration** | A folder's own configuration | On | No | [Folder trust](../permissions/folder-trust.md) |
| **Trusted folders**, each with **Remove** | A folder's own configuration | The folders already used here | No | [Folder trust](../permissions/folder-trust.md#settings) |

### What each agent can do

The page ends with **What each agent can do**: what a tab offers depends on its agent. Every agent's tab has the conversation, Changed files, permission prompts, its modes and models, History, subagents and being a sub-thread; besides those, a row for each feature, with each agent's icon and ✓ or — beside it, and **Guide**, which opens its page here. A tab's menu and its **Tab settings…** leave out what its agent can't do and end with a line that says so, with **What each agent can do**, which opens Settings here.

[Choosing an agent](../getting-started/choosing-an-agent.md#what-each-agent-can-do) has the same table.

## Claude Code

Only what a new Claude Code tab starts with syncs. The rest of the page stays on this machine, accounts and their keys too, which are on the [Accounts](../accounts/index.md) pages.

| Setting | Section | Default | Syncs | Per tab | Explained in |
|---|---|---|---|---|---|
| **Updates** | Claude Code | Tell me when there's one | No | No | [Your agents' updates](../updates/agents-updates.md#tell-me-or-install-them-automatically) |
| **Path to Claude** | Claude Code | Found automatically | No | No | [The first launch](../getting-started/the-first-launch.md) |
| Default, Claude Code's own sign-in, with **Sign in** and **Sign out…** | Accounts | | No | No | [Your Claude sign-in](../accounts/your-claude-sign-in.md) |
| An account's name and tag color | Accounts | Chosen when you add it | No | No | [API-key accounts](../accounts/api-key-accounts.md) |
| **Warn when today's estimated spend passes ($)** and **Warn when this month's estimated spend passes ($)** | Accounts | No warning | No | No | [Spend and its warnings](../accounts/spend-and-its-warnings.md) |
| **Change key…** and **Remove…** | Accounts | | No | No | [API-key accounts](../accounts/api-key-accounts.md) |
| A cloud provider account's **Change settings…** | Accounts | | No | No | [Cloud provider accounts](../accounts/cloud-provider-accounts.md) |
| **New folders use** | Accounts | Default | No | No | [A folder's account](../accounts/a-folders-account.md) |
| **Warn before continuing a session under another account** | Accounts | On | No | No | [Moving a tab to another account](../accounts/moving-a-tab-to-another-account.md) |
| **Add an account**: a **Name**, its **Kind** and the key | Add an account | No accounts besides Default | No | No | [API-key accounts](../accounts/api-key-accounts.md) |
| **Add an account** for a cloud provider: **Sign in with**, what the provider needs, **Sign in again when the credentials expire** and the models | Add an account | On, for an AWS profile and gcloud | No | No | [Cloud provider accounts](../accounts/cloud-provider-accounts.md) |
| **Model** | New Claude Code tabs | Claude Code's default | Yes | Yes (**Model**) | [Model, effort and output style](../composer/model-effort-and-output-style.md) |
| **Effort** | New Claude Code tabs | The model's default | Yes | Yes (**Effort**) | [Model, effort and output style](../composer/model-effort-and-output-style.md) |
| **Permission mode** | New Claude Code tabs | Claude Code's default, named with the mode it gives | Yes | Yes (**Permission mode**) | [Permission modes](../permissions/permission-modes.md) |
| **Name each tab's session in Claude Code after the tab** | Sessions | On | No | No | [Names, marks and pins](../tabs/names-marks-and-pins.md) |
| **Use my login shell's environment** (macOS and Linux only) | Sessions | On | No | No | [Your agent can't find a program](../troubleshooting/your-agent-cant-find-a-program.md) |
| **Keep copies of files Claude changes, so prompts can be rewound** | Sessions | On | No | No | [Rewind and branch](../conversation/rewind-and-branch.md) |
| **Give Claude a task list** | Sessions | On | No | No | [The Tasks page](../plans/the-tasks-page.md) |
| **Summarize subagents' progress** | Sessions | Off | No | No | [The agent map](../plans/the-agent-map.md) |
| **Fallback model** | Sessions | None | No | No | [Model, effort and output style](../composer/model-effort-and-output-style.md) |
| **Extra arguments when a tab starts claude** | Sessions | Empty | No | No | [Advanced](advanced.md#extra-arguments) |
| **Local sources** | Skills & plugins | Empty | No | No | [Skills and plugins](../tabs/skills-and-plugins.md#settings) |
| **Connect new tabs to the Claude app** | Claude app | Off | No | Own switch (**Connect to the Claude app**) | [The Claude app](../away/the-claude-app.md) |

The page also shows the installed Claude Code and how it was installed, with **Check now**, **Update now** or **Update on next launch** unless it's up to date, and **What's new in Claude Code** ([Your agents' updates](../updates/agents-updates.md)), and what an organization has turned off for an account, each with **Remove** ([The Claude app](../away/the-claude-app.md)).

## Codex

Laid out as every agent's page is ([The Settings window](the-settings-window.md)). Only what a new Codex tab starts with syncs.

| Setting | Section | Default | Syncs | Per tab | Explained in |
|---|---|---|---|---|---|
| **Updates** | Codex | Tell me when there's one | No | No | [Your agents' updates](../updates/agents-updates.md#tell-me-or-install-them-automatically) |
| **Path to Codex** | Codex | Found automatically | No | No | [Adding Codex](../codex/adding-codex.md) |
| Default, Codex's own sign-in, with **Sign in** and **Sign out…** | Accounts | | No | No | [Adding Codex](../codex/adding-codex.md#signing-in) |
| **Add an account**: its kind (**OpenAI API key** or **Another ChatGPT sign-in**), a name and the key | Add an account | No accounts besides Default | No | Yes (**Account ▸**) | [Codex accounts](../codex/codex-accounts.md) |
| **Model**, a dropdown of the models Codex offered | New Codex tabs | Codex's own default | Yes | Yes (Tab settings) | [Adding Codex](../codex/adding-codex.md#settings) |
| **Effort** | New Codex tabs | The model's own | Yes | Yes (Tab settings) | [Adding Codex](../codex/adding-codex.md#settings) |
| **Mode** | New Codex tabs | Auto | Yes | No | [Codex tabs](../codex/codex-tabs.md#modes) |
| **Extra arguments when a tab starts codex** | Sessions | Empty | No | No | [Advanced](advanced.md#extra-arguments) |
| **Local sources** | Skills & plugins | Empty | No | No | [Skills and plugins](../tabs/skills-and-plugins.md#settings) |

The page also shows the Codex Deventry found and how it was installed, with **Check now**, **Update now** unless it's up to date, and **What's new in Codex** ([Your agents' updates](../updates/agents-updates.md#codex)), or **Install Codex** while it isn't found ([Adding Codex](../codex/adding-codex.md)), and each account besides Default, with **Remove…** ([Codex accounts](../codex/codex-accounts.md)).

## GitHub Copilot

Laid out as every agent's page is. Only what a new GitHub Copilot tab starts with syncs.

| Setting | Section | Default | Syncs | Per tab | Explained in |
|---|---|---|---|---|---|
| **Updates** | GitHub Copilot | Tell me when there's one | No | No | [Your agents' updates](../updates/agents-updates.md#tell-me-or-install-them-automatically) |
| **Path to Copilot** | GitHub Copilot | Found automatically | No | No | [GitHub Copilot](../copilot/index.md#adding-copilot) |
| Default, Copilot's own sign-in, with **Sign in** and **Sign out…** | Accounts | | No | No | [GitHub Copilot](../copilot/index.md#adding-copilot) |
| **GitHub host** | Accounts | github.com | No | No | [GitHub Copilot](../copilot/index.md#adding-copilot) |
| **Model** | New GitHub Copilot tabs | Copilot's default | Yes | Yes (Tab settings) | [GitHub Copilot](../copilot/index.md#adding-copilot) |
| **Effort**, or the tier for **Auto (Fusion)** | New GitHub Copilot tabs | The model's default | Yes | Yes (Tab settings) | [GitHub Copilot](../copilot/index.md#auto-fusion-tiers) |
| **Mode** | New GitHub Copilot tabs | Agent | Yes | No | [GitHub Copilot](../copilot/index.md#copilot-tabs) |
| **Extra arguments when a tab starts copilot** | Sessions | Empty | No | No | [Advanced](advanced.md#extra-arguments) |
| **Local sources** | Skills & plugins | Empty | No | No | [Skills and plugins](../tabs/skills-and-plugins.md#settings) |

The page also shows the GitHub Copilot CLI Deventry found and how it was installed, with **Check now**, **Update now** unless it's up to date, and **What's new in GitHub Copilot** ([Your agents' updates](../updates/agents-updates.md#github-copilot)), or the command that installs it while it isn't found, and under **Sessions** that its sessions stay on this computer.

## Google Antigravity

{% include unreleased.html %}

Laid out as every agent's page is, without **Skills & plugins**. Only what a new Google Antigravity tab starts with syncs.

| Setting | Section | Default | Syncs | Per tab | Explained in |
|---|---|---|---|---|---|
| **Updates** | Google Antigravity | Tell me when there's one | No | No | [Your agents' updates](../updates/agents-updates.md#tell-me-or-install-them-automatically) |
| **Path to Antigravity** | Google Antigravity | Found automatically | No | No | [Google Antigravity](../antigravity/index.md#adding-antigravity) |
| Default, Antigravity's own sign-in, with **Sign in** and **Sign out…** | Accounts | | No | No | [Google Antigravity](../antigravity/index.md#adding-antigravity) |
| **Model** | New Google Antigravity tabs | Antigravity's default | Yes | Yes (Tab settings) | [Google Antigravity](../antigravity/index.md#adding-antigravity) |
| **Effort** | New Google Antigravity tabs | The model's default | Yes | Yes (Tab settings) | [Google Antigravity](../antigravity/index.md#adding-antigravity) |
| **Mode** | New Google Antigravity tabs | Ask | Yes | No | [Google Antigravity](../antigravity/index.md#antigravity-tabs) |
| **Extra arguments when a tab starts agy** | Sessions | Empty | No | No | [Advanced](advanced.md#extra-arguments) |

The page also shows the Google Antigravity CLI Deventry found and how it was installed, with **Check now**, **Update now** unless it's up to date, and **What's new in Google Antigravity** ([Your agents' updates](../updates/agents-updates.md#google-antigravity)), or the command that installs or updates it while it isn't found or is too old, and under **Sessions** that its sessions stay on this computer.

## Grok Build

{% include unreleased.html %}

Laid out as every agent's page is, without **Skills & plugins**. Only what a new Grok Build tab starts with syncs.

| Setting | Section | Default | Syncs | Per tab | Explained in |
|---|---|---|---|---|---|
| **Updates** | Grok Build | Tell me when there's one | No | No | [Your agents' updates](../updates/agents-updates.md#tell-me-or-install-them-automatically) |
| **Path to Grok** | Grok Build | Found automatically | No | No | [Grok Build](../grok/index.md#adding-grok-build) |
| Default, Grok's own sign-in, with **Sign in** and **Sign out…** | Accounts | | No | No | [Grok Build](../grok/index.md#adding-grok-build) |
| **Model** | New Grok Build tabs | Grok Build's default | Yes | Yes (Tab settings) | [Grok Build](../grok/index.md#adding-grok-build) |
| **Effort** | New Grok Build tabs | The model's default | Yes | Yes (Tab settings) | [Grok Build](../grok/index.md#adding-grok-build) |
| **Mode** | New Grok Build tabs | Agent | Yes | No | [Grok Build](../grok/index.md#grok-build-tabs) |
| **Extra arguments when a tab starts grok** | Sessions | Empty | No | No | [Advanced](advanced.md#extra-arguments) |

The page also shows the Grok Build Deventry found and how it was installed, with **Check now** and **Update now** unless it's up to date ([Your agents' updates](../updates/agents-updates.md#grok-build)), or **Install Grok Build** while it isn't found, and under **Sessions** that its sessions stay on this computer.

## Sessions

None of this page syncs.

| Setting | Section | Default | Per tab | Explained in |
|---|---|---|---|---|
| **Folder**, with **Browse…**, **Move library…** and **Use the default folder** | Session library | A folder in Deventry's data folder | No | [The session library](../history/the-session-library.md) |
| **Sync new tabs to the session library** | Session library | Off | Own switch (**Sync to other machines**) | [Syncing a tab](../history/syncing-a-tab.md) |
| **Name for this machine** | Session library | The computer's name | No | [The session library](../history/the-session-library.md) |
| **Delete sessions not used for a while**, with **After going unused for (days)** | Session library | On, after 15 days | No | [The session library](../history/the-session-library.md#keeping-sessions) |
| **Sync Deventry's settings through the library** | Settings sync | Off | No | [Settings sync](../history/settings-sync.md) |

The library's **Folder** and **Sync Deventry's settings through the library** aren't put back by **Reset to defaults**.

## Files and diffs

None of this page syncs, and a tab can't change it for itself.

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Open files in** | Opening files | Deventry's editor, at the line named (or the app the OS uses) | [Opening files from the conversation](../project-files/opening-files-from-the-conversation.md) |
| **Show a file clicked in a conversation** | Opening files | Beside the conversation (or In its place) | [Opening files from the conversation](../project-files/opening-files-from-the-conversation.md) |
| **Open images in** | Opening files | Deventry's image viewer (or the app the OS uses) | [Images](../conversation/images.md#opening-an-image-the-agent-names) |
| **The explorer is on the** | Project Files tab | Left | [The explorer](../project-files/the-explorer.md) |
| **Wrap long lines** | Project Files tab | Off | [Editing](../project-files/editing.md) |
| **Indent new lines with** | Project Files tab | 4 spaces (or 2 spaces, 8 spaces or Tabs) | [Editing](../project-files/editing.md) |
| **Ignored files** | Project Files tab | Dimmed (or Hidden) | [The explorer](../project-files/the-explorer.md#the-tree) |
| **Hidden files** | Project Files tab | Dimmed (or Hidden) | [The explorer](../project-files/the-explorer.md#the-tree) |
| **Diff tool**: the built-in view, a tool installed here, or a custom command | Diff tool | Built-in diff view | [External diff tools](../changes/external-diff-tools.md) |
| **Command** (for a custom command), with **Test** | Diff tool | Empty | [External diff tools](../changes/external-diff-tools.md) |
| **Open in the diff window** | Diff tool | Opens the file, as Open files in says (or in the app the OS uses, or the changes in the diff tool) | [The diff view](../changes/the-diff-view.md#opening-the-file) |

## Attachments

None of this page syncs, and a tab can't change it for itself. **Keep attachments** was All clients' **Keep files sent to tabs**.

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Make frames from videos** | Videos | On | [Videos](../composer/videos.md) |
| **Path to FFmpeg**, with **Install ffmpeg**, **Get ffmpeg** and **Look again** | Videos | Found by itself | [Videos](../composer/videos.md#ffmpeg) |
| **One frame every** | Videos | 1 second (or 0.5, 2, 5 or 10 seconds) | [Videos](../composer/videos.md#how-the-frames-are-chosen) |
| **At most** | Videos | 40 frames (or 10, 20, 60 or 100) | [Videos](../composer/videos.md#how-the-frames-are-chosen) |
| **Largest side** | Videos | 1280 pixels (or 640, 960 or 1920) | [Videos](../composer/videos.md#how-the-frames-are-chosen) |
| **Skip frames that barely change** | Videos | On | [Videos](../composer/videos.md#how-the-frames-are-chosen) |
| **Keep attachments** | Keeping them | 1 month | [Videos](../composer/videos.md#settings), [Remote clients](../away/remote-clients.md#sending-images-and-files) |

## Timed messages

None of this page syncs, so two machines never send the same message, and a tab can't change it for itself.

| Setting | Section | Default | Explained in |
|---|---|---|---|
| The messages, each with its switch, **Edit…** and **Delete…**, and **Add a timed message…** | Timed messages | None | [Timed messages](../away/timed-messages.md) |
| **Install the wake helper…** and **Remove the wake helper…** (macOS and Linux) | Waking the computer | Not installed | [Timed messages](../away/timed-messages.md#if-the-computer-is-asleep) |

## All tools

The first page under **Project tools**: what every kind of project shares. None of this page syncs, nor do the project types' pages after it, since program paths and the editors you have installed differ from one machine to the next.

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Open solutions with** | Solutions | The app the OS uses for it (or Rider, Visual Studio, VS Code or another program) | [Unreal Engine](../project-tools/unreal-engine.md) |
| **Show editor logs under the tab** | Editor logs | On | [Editor logs](../project-tools/editor-logs.md) |

## Unreal Engine

Each kind of project Deventry knows has a page, which starts with two switches under **Projects**: **Recognize … projects** (off, Deventry treats its projects as plain folders, and their own actions and links still work; the sidebar says *Off* beside the page) and **Tell the agents about … projects**. Its own settings are under **Defaults**. None of them syncs.

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Recognize Unreal Engine projects** | Projects | On | [Unreal Engine](../project-tools/unreal-engine.md) |
| **Tell the agents about Unreal Engine projects** | Projects | On | [Unreal Engine](../project-tools/unreal-engine.md) |
| **Default editor configuration** | Defaults | Development (or DebugGame) | [Unreal Engine](../project-tools/unreal-engine.md) |
| **Project files for** | Defaults | The OS's own: Visual Studio on Windows, Xcode on macOS, VS Code on Linux | [Unreal Engine](../project-tools/unreal-engine.md) |

## Unity

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Recognize Unity projects** | Projects | On | [Unity](../project-tools/unity.md) |
| **Tell the agents about Unity projects** | Projects | On | [Unity](../project-tools/unity.md) |
| **Default code optimization** | Defaults | Release (or Debug) | [Unity](../project-tools/unity.md) |
| **Prefer JSON logging** | Defaults | On | [Editor logs](../project-tools/editor-logs.md#unitys-json-log) |

## Godot

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Recognize Godot projects** | Projects | On | [Godot](../project-tools/godot.md) |
| **Tell the agents about Godot projects** | Projects | On | [Godot](../project-tools/godot.md) |
| **Godot executable**, with **Browse…** and **Detect** | Defaults | Found automatically | [Godot](../project-tools/godot.md) |

## Git

The first page under **Source control**. A tab can't change any of it for itself.

| Setting | Section | Default | Syncs | Explained in |
|---|---|---|---|---|
| **Show the git branch** | Tab rows | On | Yes | [Styles and themes](styles-and-themes.md#what-the-tab-rows-show) |
| **Remove worktrees once everything in them is merged** | Worktrees | Off | No | [Worktree tabs](../tabs/worktree-tabs.md) |
| **Remove worktrees no tab has used for** | Worktrees | Never (or 7, 14, 30 or 90 days), with **Clean up now** | No | [Worktree tabs](../tabs/worktree-tabs.md) |
| **Path to Git**, with **Browse…** | Git | Empty: the first git on your `PATH` | No | [Git](git.md) |
| **New Files tabs show** | Project Files tab | The agent's changes (or Changes against git HEAD) | No | [Agents' changes in the editor](../project-files/agents-changes-in-the-editor.md#what-the-changes-are-against) |

## Perforce

The second page under **Source control**. None of this page syncs.

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Keep Perforce logins fresh** | Logins | Off | [Perforce](../project-tools/perforce.md) |
| **Password source** | Logins | Stored by Deventry (recommended) | [Perforce](../project-tools/perforce.md) |
| **Renew the ticket when less is left than (minutes)** | Logins | 30 | [Perforce](../project-tools/perforce.md) |
| **Request tickets valid on all hosts** | Logins | Off | [Perforce](../project-tools/perforce.md) |
| **Show changelist on tabs** | Logins | Off | [Perforce](../project-tools/perforce.md) |
| **Check out files before they're changed** | Opening files in Perforce | On | [Perforce](../project-tools/perforce.md#opening-files-in-perforce) |
| **Add new files** | Opening files in Perforce | On | [Perforce](../project-tools/perforce.md#opening-files-in-perforce) |
| **Mark deleted files for delete** | Opening files in Perforce | On | [Perforce](../project-tools/perforce.md#opening-files-in-perforce) |
| **Rename with p4 move** | Opening files in Perforce | On | [Perforce](../project-tools/perforce.md#opening-files-in-perforce) |
| **Show Perforce state in the Files tab** | Opening files in Perforce | On | [Perforce](../project-tools/perforce.md#in-the-files-tab) |
| A password for a server and user, with **Save password** and **Forget password** | Stored password | None | [Perforce](../project-tools/perforce.md) |
| Each folder's server and user, with **Add folder…** | Per-folder server and user | None | [Perforce](../project-tools/perforce.md) |

## Tickets

None of this group syncs, and a tab can't change it for itself. A server's token is in your computer's credential store.

### All providers

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Work on a ticket in**: **A new tab** or **A new tab in a worktree** | Working on a ticket | A new tab | [Tickets](../project-tools/tickets.md#work-on-a-ticket) |
| **Name new tabs after their ticket** | Working on a ticket | On | [Tickets](../project-tools/tickets.md#work-on-a-ticket) |
| **Include the ticket's comments** | Working on a ticket | On | [Tickets](../project-tools/tickets.md#work-on-a-ticket) |

### GitHub

| Setting | Section | Default | Explained in |
|---|---|---|---|
| Each server's **Sign in with**, with **Set token…**, and **Add a GitHub Enterprise server…** | Servers | github.com, Nothing (public repositories only) | [Tickets](../project-tools/tickets.md#sign-in) |
| **Find a project's repository from its git remote** | Projects | On | [Tickets](../project-tools/tickets.md#where-a-projects-tickets-come-from) |
| **Let Deventry change tickets** | Changing tickets | Off | [Tickets](../project-tools/tickets.md#change-a-ticket) |

### Jira

| Setting | Section | Default | Explained in |
|---|---|---|---|
| Each server, with **Set token…** (and for Jira Cloud, the email it goes with), and **Add a Jira server…** | Servers | None | [Tickets](../project-tools/tickets.md#sign-in) |
| **Let Deventry change tickets** | Changing tickets | Off | [Tickets](../project-tools/tickets.md#change-a-ticket) |

### YouTrack

| Setting | Section | Default | Explained in |
|---|---|---|---|
| Each server, with **Set token…**, and **Add a YouTrack server…** | Servers | None | [Tickets](../project-tools/tickets.md#sign-in) |
| **Let Deventry change tickets** | Changing tickets | Off | [Tickets](../project-tools/tickets.md#change-a-ticket) |

## Remote clients

None of this group syncs, and a tab can't change it for itself. A client's secret, such as a bot's token, is in your computer's credential store, and the paired accounts with Deventry's state.

### All clients

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Remote clients can** | What they can do | Watch, answer, send messages and stop the agent | [Remote clients](../away/remote-clients.md#what-remote-clients-can-do) |
| **Open new tabs** | What they can do | Off | [Remote clients](../away/remote-clients.md#what-remote-clients-can-do) |
| **A tab needs permission or an answer** | Messages | On | [Remote clients](../away/remote-clients.md#what-the-bot-sends) |
| **A tab finishes its turn** | Messages | On | [Remote clients](../away/remote-clients.md#what-the-bot-sends) |
| **A tab's agent stops with an error** | Messages | On | [Remote clients](../away/remote-clients.md#what-the-bot-sends) |
| **Usage alerts and accounts' spend warnings** | Messages | On | [Remote clients](../away/remote-clients.md#what-the-bot-sends) |
| **A project action finishes** | Messages | Off | [Remote clients](../away/remote-clients.md#what-the-bot-sends) |
| **When**: **While I'm away** or **Always, silently while I'm at the desk** | Messages | While I'm away | [Remote clients](../away/remote-clients.md#when-messages-come) |
| **Count me away after (minutes)** | Messages | 5 | [Remote clients](../away/remote-clients.md#when-messages-come) |
| **What they say**: **Everything** or **Just what happened** | Messages | Everything | [Remote clients](../away/remote-clients.md#privacy) |

### Telegram

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Use a Telegram bot** | The bot | Off | [Remote clients](../away/remote-clients.md#setting-up-a-telegram-bot) |
| **Send the agent's thinking** | Thinking | Off | [Remote clients](../away/remote-clients.md#claudes-thinking) |
| **Send the media the agent makes** | Media | Off | [Remote clients](../away/remote-clients.md#media-claude-makes) |
| **Send the media the agent reads** | Media | Off | [Remote clients](../away/remote-clients.md#media-claude-makes) |
| **Hold an image or file sent on its own** | Images and files from you | On | [Remote clients](../away/remote-clients.md#sending-images-and-files) |

### Discord

| Setting | Section | Default | Explained in |
|---|---|---|---|
| **Use a Discord bot** | The bot | Off | [Remote clients](../away/remote-clients.md#setting-up-a-discord-bot) |
| **Send the agent's thinking** | Thinking | Off | [Remote clients](../away/remote-clients.md#claudes-thinking) |
| **Send the media the agent makes** | Media | Off | [Remote clients](../away/remote-clients.md#media-claude-makes) |
| **Send the media the agent reads** | Media | Off | [Remote clients](../away/remote-clients.md#media-claude-makes) |
| **Hold an image or file sent on its own** | Images and files from you | On | [Remote clients](../away/remote-clients.md#sending-images-and-files) |

## A project's settings

A project's **Links**, **Actions**, **Tools** and **Group** pages aren't in this list. They belong to a project rather than to Deventry, in a window of their own: [Project settings](project-settings.md) says how they work, and [Actions and links](../project-tools/actions-and-links.md) what they hold.
