---
title: What you need
parent: Getting started
nav_order: 2
summary: "A computer with Windows, macOS or Linux, one of the agents Deventry runs, and your account with it."
---

# What you need

Deventry needs a computer it runs on, one agent to run in its tabs, and your account with that agent's maker. The agent can be Claude Code, Codex, GitHub Copilot, Google Antigravity or Grok Build: [Choosing an agent](choosing-an-agent.md) compares them.

## A computer

| System | What works | Notes |
|---|---|---|
| Windows | Windows 10 (version 2004 or later) and Windows 11, on x64 and Arm64 processors | Installed from an MSIX package. |
| macOS | macOS 12 or later, on Apple silicon and Intel | Installed from a `.dmg`. |
| Linux | A desktop on x64, with X11 or Wayland, built from source | Every change to Deventry is built and tested on Linux, as on Windows and macOS. There's no package yet: [Installing on Linux](installing-on-linux.md) builds it in a few commands. |

You don't need to install .NET to use a package from the [Downloads page](../downloads.md). Running from source does need it: see [Installing on Linux](installing-on-linux.md) or [Running from source](running-from-source.md).

A few features need extra programs on Linux, such as `notify-send` for notifications. [Something missing on Linux](../troubleshooting/something-missing-on-linux.md) lists them.

## An agent

Any one of these is enough, and you can add the others later. If you have none yet, install Deventry first: its [start screen](the-first-launch.md) sets one up with you.

| Agent | Installing it | More |
|---|---|---|
| **Claude Code** | Deventry can, or any way [its docs](https://code.claude.com/docs/en/setup) describe: the native installer, npm, Homebrew, WinGet or your Linux package manager | [Below](#claude-code) |
| **Codex** | Deventry can, or as [Adding Codex](../codex/adding-codex.md#installing-codex) says | [Codex](../codex/index.md) |
| **GitHub Copilot CLI** | Deventry gives you the command for your system, or see [GitHub's docs](https://docs.github.com/en/copilot/how-tos/set-up/install-copilot-cli) | [GitHub Copilot](../copilot/index.md) |
| **Google Antigravity CLI** | Deventry gives you the command for your system, or see [Google's docs](https://antigravity.google/docs/install). Version 1.5.28 or later | [Google Antigravity](../antigravity/index.md) |
| **Grok Build** | Deventry can, with SpaceXSI's own installer, or see [SpaceXSI's docs](https://docs.grok.com/build/overview). On Linux it needs glibc 2.28 or later | [Grok Build](../grok/index.md) |

Deventry finds an agent's program on your `PATH`, or where its installer puts it. On macOS and Linux it reads the `PATH` your login shell sets up, so a Deventry started from the Dock still finds Homebrew's tools. You can also point it at one somewhere else, on the agent's page in Settings → Agents.

## Claude Code

- It needs Claude Code {{ site.claude_code.minimum }} or later. It was last tested with {{ site.claude_code.tested }}, and newer versions are allowed.
- On Windows, Claude Code itself needs Git for Windows to run commands. If it's missing, the tab tells you.
- On Windows, a Claude Code installed with npm that only provides `claude.cmd` can't be started by Deventry yet. Install the native build, or point Deventry at `claude.exe`.
- The Claude desktop app isn't Claude Code. It keeps a copy of Claude Code for its own use, which Deventry doesn't run, so install Claude Code too.

If it's missing or too old, Deventry says so on its start screen, and offers to install or update it: see [The first launch](the-first-launch.md).

## An account

Your agent has to be signed in, with your own account:

- **Claude Code** with a Claude subscription (Pro, Max, Team or Enterprise) or an Anthropic Console account billed for API usage. It can also run on a cloud provider, or on a model your own computer serves without any account: see [Accounts](../accounts/index.md).
- **Codex** with a ChatGPT account, or an OpenAI API key.
- **GitHub Copilot** with a GitHub account that has Copilot.
- **Google Antigravity** with a Google account, or a Gemini API key.
- **Grok Build** with a Grok account, or an xAI API key in an `XAI_API_KEY` variable.

If you're signed in already in a terminal, Deventry uses that. If you aren't, it signs you in from its own screen: see [Signing in](signing-in.md).

The usage meters in the header show a plan's limits. An account billed by the API has no plan limits to show.

## Next

[Choosing an agent](choosing-an-agent.md), if you haven't yet. Then [Installing](installing.md) covers the packages, and [Installing on Linux](installing-on-linux.md) building it on Linux.
