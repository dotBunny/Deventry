---
title: Adding Codex
parent: Codex
nav_order: 1
summary: "Installing Codex, signing in to it, and what Deventry sets up for it."
---

# Adding Codex

Deventry runs the Codex you have installed, signed in with your own ChatGPT account. It can install Codex for you, and sign you in the way Codex's own `codex login` does.

{% include shot.html name="guide/codex/settings-codex" alt="Settings → Agents → Codex: Codex 0.169.0, Check now and What's new in Codex, Updates set to Don't check, Path to Codex with its path hidden as dots behind Show, and Browse…, and Accounts with Default signed in using ChatGPT and Sign out…." %}

## Installing Codex

Deventry looks for Codex as it starts: on your `PATH`, and where Codex's installer puts it.

1. Open Settings → Agents → **Codex**.
2. If its first section says **Codex wasn't found.**, click **Install Codex**. It runs Codex's own installer, the command its docs give (`irm https://chatgpt.com/codex/install.ps1 | iex` on Windows, `curl -fsSL https://chatgpt.com/codex/install.sh | sh` elsewhere), which installs it in your home folder with no admin rights, and shows what it prints.
3. Once it's done, Deventry looks again, and the section names the version and how it was installed, with **Check now** to look again and ask whether a newer version is out ([Your agents' updates](../updates/agents-updates.md#codex)).

The start screen offers the same, when no agent is ready yet: choose **Codex** in its **Agent** list for **Install Codex**, then **Sign in to Codex** ([The first launch](../getting-started/the-first-launch.md#the-start-screen)). Once Codex is signed in, Deventry opens on it, with or without Claude Code, and a folder's new tabs start Codex.

If Codex is somewhere Deventry doesn't look, type its path in **Path to Codex**, or **Browse…** to it, then click **Check now**.

## Signing in

Under **Accounts**, **Default** is your own sign-in: **Sign in** runs `codex login`, which opens your browser to sign in with your ChatGPT account, as it would in a terminal, and **Sign out…** asks first, then runs `codex logout`. Deventry keeps nothing of it: Codex keeps it, in its own folder. Under it, **Add an account** adds an OpenAI API key or another ChatGPT sign-in for Codex tabs to run under: see [Codex accounts](codex-accounts.md).

## Codex's sandbox on Windows

Codex runs commands and edits in a sandbox. On Windows it has more than one kind, and none is set up until one is chosen, which would make every command and edit ask. So a Codex tab takes the first that's ready: the one your own Codex configuration chooses, then MXC, then the unelevated one, none of which needs setting up. If none is ready, the tab says so, and Codex asks before each command and edit; choose one in Codex's own configuration (`windows.sandbox`) to let it work on its own.

## In a Perforce workspace

In a Perforce workspace, files are read-only until they're checked out. With Settings → Perforce → **Check out before changes** on, Deventry checks files out before Codex changes them, through a hook that Codex runs before each edit. Codex runs a hook only once you've trusted it, so the first time a Codex tab opens in a workspace, Deventry asks **Let Codex check files out of Perforce?**, saying what the hook runs:

- **Trust Deventry's hook** writes its trust to Codex's own configuration, `config.toml`, as Codex's `/hooks` does. A new version of Deventry is a new hook, and asks again.
- **Not now** leaves Codex's edits without checking files out, which the tab says. It asks again the next time you open the tab.

## Settings

Settings → Agents → **Codex**:

- **Updates**: **Tell me when there's one** (the default), **Install them automatically** or **Don't check**. **Check now** looks for Codex again and checks for a newer version even with automatic checks off. See [Your agents' updates](../updates/agents-updates.md#codex).
- **Path to Codex**: empty finds Codex by itself, and the line under it says where. Both show as dots until you click **Show** ([Paths stay hidden until you ask](../settings/the-settings-window.md#paths-stay-hidden-until-you-ask)).
- **Model**: the model new Codex tabs start with; **Codex's default** leaves the choice to Codex. It's a dropdown of the models Codex last offered on this machine (they're known once a Codex tab has started): pick one.
- **Effort**: how hard the chosen model thinks in a new Codex tab, one of the levels it offers; empty uses the model's own. It applies to new sessions only, not to one picked up where it was left, and each tab can change it ([Tab settings](../tabs/tab-settings.md)).
- **Mode**: what Codex may do without asking in a new tab: **Read only**, **Auto** (the default) or **Full access**, or **Plan**. Each tab can change it; see [Codex tabs](codex-tabs.md#modes).
- **Extra arguments when a tab starts codex**, under **Sessions**: arguments added after Deventry's own to the `codex` each Codex tab starts ([Advanced](../settings/advanced.md#extra-arguments)).
- **Skills & plugins**: attach folders of skills for Codex tabs, or reload them in the selected idle session. Settings previews cached plugins. See [Skills and plugins](../tabs/skills-and-plugins.md).

Settings → Agents → All agents:

- **Offer to continue in the other agent at a usage limit**: off by default; see [Codex's usage](codex-and-usage.md#continuing-in-the-other-agent).

## See also

- [Codex tabs](codex-tabs.md), for opening one and what's different in it.
- [Signing in](../getting-started/signing-in.md), for Claude Code's own sign-in.
