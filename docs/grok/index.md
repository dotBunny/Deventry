---
title: Grok Build
parent: Agents and threads
nav_order: 6
summary: "Grok Build in Deventry: installing it from Deventry, signing in, its models and modes, and what its tabs can't do yet."
---

# Grok Build

{% include unreleased.html %}

Grok Build, `grok`, is SpaceXSI's coding agent, signed in with your Grok account or an xAI API key. Deventry runs it in tabs, on its own or beside other agents' tabs. A Grok Build tab has the conversation and its cards, Changed files, permission prompts, plans and the to-do list, and the model, effort and mode. It's the newest agent in Deventry, though, and has less of what this guide describes than the others: [What a Grok Build tab doesn't do yet](#what-a-grok-build-tab-doesnt-do-yet) lists what's missing. [Choosing an agent](../getting-started/choosing-an-agent.md) compares it with the others.

## Adding Grok Build

Deventry can install Grok Build for you, with SpaceXSI's own installer. When no agent is ready yet, the start screen's **Agent** list has **Grok Build** ([The first launch](../getting-started/the-first-launch.md#the-start-screen)). Choose it, and its panel shows the command it will run, before it runs anything:

- **On Windows**, `irm https://x.ai/cli/unified/install.ps1 | iex`, in PowerShell.
- **On macOS and Linux**, `curl -fsSL https://x.ai/cli/unified/install.sh | bash`. Linux needs glibc 2.28 or later: Alpine and other musl systems aren't supported.

Click **Install Grok Build** to run it. The panel shows the last lines the installer prints, and **Cancel** stops it; one that hasn't finished after 15 minutes is stopped. The installer puts Grok Build in `.grok` in your home folder, so it needs no administrator rights, and adds it to your `PATH`: on macOS and Linux it links `grok` into `~/.local/bin` and edits a shell profile, and it may edit Grok's own `config.toml`. Deventry looks where the installer puts it, so it finds Grok Build without restarting. When an install fails, the panel says what the installer said, and for a blocked connection or an unsupported system, what to do about it. If you'd rather not run it here, **Install instructions** opens SpaceXSI's page, and you can install Grok Build yourself as it says: WinGet has it as `xAI.GrokBuild`. Then click **Look again**, or **Choose grok…** if it's somewhere Deventry doesn't look.

Deventry looks for `grok` as it starts: on your `PATH`, and in the folder `GROK_HOME` names or `.grok` in your home folder. Settings → Agents → **Grok Build** says what it found, with the version, how it was installed and where it is. If it's somewhere else, type its path in **Path to Grok**, or **Browse…** to it, then click **Check now**. With no Grok Build found, that page has **Install Grok Build** too.

Under **Accounts**, **Default** is your own sign-in: **Sign in** runs Grok's own `grok login`, which opens your browser, as it would in a terminal. **Sign out…** asks first, because it signs Grok Build out on this computer, in a terminal too. Deventry never reads or keeps Grok's credentials: Grok Build keeps them. An `XAI_API_KEY` variable in your environment signs it in as well, and signing out doesn't undo that: the page says so. Remove the variable, then restart Deventry.

**New Grok Build tabs** sets the model, effort and mode a new tab starts with. **Model** lists the models Grok Build last offered on this computer, with its default first: Deventry asks Grok for them once it has found it and checked that it's signed in, so they're there before you've opened a tab. **Effort** is one of the chosen model's levels.

Set **Updates** to **Tell me when there's one** (the default), **Install them automatically** or **Don't check**. See [Your agents' updates](../updates/agents-updates.md#grok-build).

Under **Sessions**, **Extra arguments when a tab starts grok** adds arguments after Deventry's own to the `grok` each tab starts ([Advanced](../settings/advanced.md#extra-arguments)).

## Grok Build tabs

Once Grok Build is found, a folder group's menu offers **New Grok Build tab here**, and the folder's next new tabs start Grok Build too, until you choose another agent there. While a Grok Build tab is selected, the header's left says whether Grok Build is signed in, and how: see [Your agents in the header](../usage/your-agents-in-the-header.md).

A Grok Build tab has two modes:

- **Agent** asks before changing files or running commands, on a [permission card](../permissions/permission-cards.md).
- **Plan** plans, and asks its questions, before changing anything.

Grok Build's own **always approve** isn't offered. Deventry leaves that option off its permission cards, so a tab asks each time. A folder whose tabs usually run without asking, with another agent, starts Grok Build in **Agent**.

A few things are Grok Build's way of working:

- **An expired sign-in** can leave Grok Build waiting for a browser. Deventry gives it 30 seconds, then says the tab needs you to sign in: do that from Settings → Agents → **Grok Build**, then **Restart** the tab.
- **Each tab starts its own `grok`**, apart from the shared background process your terminal's Grok Build attaches to. Don't carry a session on in a terminal while its tab is open.

## What a Grok Build tab doesn't do yet

This is the first version of Grok Build in Deventry, and it was written from SpaceXSI's documentation and open source, not yet tried against every account and version. Some of what's missing is Grok Build's, and some is Deventry's to add later:

- **Appear in History.** Deventry doesn't read Grok Build's past sessions yet, so History doesn't list them, and they stay on this computer and don't sync. A tab that's open when Deventry restarts asks Grok Build to load its session and shows the conversation it hands back; that hasn't been tried against a real account yet.
- **Go back to an earlier message, branch or open a copy**, and be a [thread](../threads/index.md). It can be a sub-thread of another agent's thread.
- **Show its plan's limits or its costs.** The header says *Grok Build doesn't say its limits to Deventry yet*, and [the Usage window](../usage/the-usage-window.md) counts nothing for it.
- **Check out files in Perforce before it edits them**, or carry Deventry's notes for the folder and [folder trust](../permissions/folder-trust.md) checks. A Grok Build tab doesn't read those, so trust a folder's own Grok Build hooks and MCP servers in Grok Build itself.
- **Refuse subagents.** With Settings → Agents → All agents → **Subagents** at **Don't allow**, Deventry starts Grok Build without them, as `--no-subagents` says, but whether it honors that here hasn't been seen. A subagent it starts shows as a tool call.
- **Its status.** The header's status dot has no page to read for it.
- What's Claude Code's own, such as the Claude app, usage credits and Ultracode, isn't offered, and neither are other accounts or a worktree of the tab's own. [What each agent can do](../getting-started/choosing-an-agent.md#what-each-agent-can-do) has the whole list.

Grok Build's terms ask for no "unauthorized automated or non-human means" of use, which doesn't say whether a [timed message](../away/timed-messages.md) or a thread's is one. They work on any sign-in, as for the other agents. Check SpaceXSI's terms for your account.

Grok is a trademark of SpaceX Super Intelligence LLC. Deventry isn't sponsored, affiliated with or endorsed by it.
