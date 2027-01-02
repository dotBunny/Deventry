---
title: An agent missing or too old
redirect_from: /troubleshooting/claude-code-missing-or-too-old/
parent: Troubleshooting
nav_order: 1
summary: "What to do when Deventry can't find or use Claude Code, Codex, GitHub Copilot, Google Antigravity or Grok Build, or an install or update fails."
---

# An agent missing or too old

Deventry runs the agents you have installed, so it can't start a tab on one that's missing, too old or won't answer. The agent's page in Settings → Agents says so, and when no other agent is ready, so does the start screen. [The first launch](../getting-started/the-first-launch.md) describes that screen; this page is for fixing what it says, an agent at a time: [Claude Code](#claude-code), [Codex](#codex), [GitHub Copilot](#github-copilot), [Google Antigravity](#google-antigravity) and [Grok Build](#grok-build).

For any of them:

- **Installed, but not found.** Point Deventry at the program with **Browse…** beside its path on the agent's page in Settings → Agents, then choose **Check now**. On macOS and Linux, a Deventry started from the Dock or a launcher doesn't see the `PATH` your terminal does. It reads your login shell's, so check that your shell's startup files add the folder the program is in: see [Your agent can't find a program](your-agent-cant-find-a-program.md).
- **A path that doesn't exist.** The path in Settings names a file that's gone. Pick the right one, or empty the box to let Deventry look, then choose **Check now**.
- **Not needed.** Any one agent is enough. If you don't use this one, leave it.

## Claude Code

### Claude Code isn't installed

Deventry found no `claude` on your `PATH` or where Claude Code installs to, or no file at the path you gave it. The screen's text says which.

Choose **Install Claude Code**. It runs Claude Code's own installer and shows what it prints, and when it's done Deventry carries on by itself. [Installing Claude Code from the start screen](../getting-started/the-first-launch.md#installing-claude-code-from-the-start-screen) has the command it runs.

Or install Claude Code yourself:

1. Install Claude Code with [Claude Code's setup instructions](https://code.claude.com/docs/en/setup). **Install instructions** on the screen opens them.
2. Choose **Check again**.

If Claude Code is installed but Deventry can't find it, use **Choose claude…** on the start screen to pick the `claude` program. Deventry remembers it in Settings → Agents → Claude Code → **Path to Claude**.

### Install Claude Code didn't work

The screen shows the installer's output, and its last lines under it.

- **Nothing happens for a while.** The installer prints nothing while it downloads Claude Code. Wait a few minutes before deciding it's stuck.
- **It failed.** The installer couldn't reach `downloads.claude.ai`, through a proxy or a firewall for example, or Claude Code isn't available where you are. On macOS and Linux it needs `curl`. Run the command the screen shows in a terminal to see more, and see Claude Code's [Troubleshoot installation](https://code.claude.com/docs/en/troubleshoot-install).
- **It finished, but Deventry still can't use Claude Code.** The screen says what Deventry found. Restart Deventry, or use **Choose claude…** to pick `claude` in `~/.local/bin` (`claude.exe` in `.local\bin` in your user folder on Windows).

### You have the Claude desktop app

The Claude desktop app isn't Claude Code. It keeps a copy of Claude Code for its own use, which it replaces whenever it updates, and Deventry doesn't run it. When Claude Code isn't installed and the desktop app is, Claude Code's part of the start screen says so: choose **Install Claude Code**, which installs it beside the desktop app.

If **Path to Claude**, or a file you chose with **Choose claude…**, is one of the desktop app's, the screen says *That's the Claude desktop app, not Claude Code*, or *That's the copy of Claude Code the Claude desktop app keeps for its own use*, with the path. On Windows the app is `C:\Program Files\WindowsApps\Claude_…\app\claude.exe`, which is easy to find when you search for `claude.exe`. Choose **Install Claude Code**, or use **Choose claude…** to pick Claude Code's own `claude`.

### Claude Code needs an update

The screen says which version Deventry found. Deventry needs {{ site.claude_code.minimum }} or later.

- Choose **Update now**. It runs the update for the way Claude Code was installed and shows the output. When it works, Deventry checks again by itself.
- If **Update now** isn't offered, or fails, update Claude Code yourself and choose **Check again**. [Your agents' updates](../updates/agents-updates.md) has the command for each way of installing it.

### Claude Code didn't respond

Deventry runs `claude --version` to read the version. The screen says what went wrong: the command failed, ran too long, or printed something that isn't a version. Run `claude --version` in a terminal. If that fails too, Claude Code itself needs repairing: reinstall it. If it works, choose **Check again**, or **Choose claude…** if a different `claude` should be used.

### This Claude Code install isn't supported yet

On Windows, Claude Code installed with npm can leave only a `claude.cmd` launcher, which Deventry can't start. Choose **Install Claude Code** to install the native build of Claude Code, or use **Choose claude…** to pick `claude.exe`.

### A version newer or older than the one Deventry was tested with

Deventry records the newest Claude Code version it was checked against, currently {{ site.claude_code.tested }}. Only the minimum, {{ site.claude_code.minimum }}, is required, so neither of these stops anything. They're notes:

- **Newer.** Settings → Agents → Claude Code says *Newer than the last tested version ({{ site.claude_code.tested }})*. Claude Code ships often, and Deventry is built to skip what it doesn't know. If something looks wrong after an update, see [Diagnostics and logs](diagnostics-and-logs.md).
- **Older than the last tested, but at the minimum or above.** Settings → Agents → Claude Code says *Older than the last tested version ({{ site.claude_code.tested }})*. It recommends updating only when a newer version is available.

### A tab that starts and then says Claude Code is too old

Claude Code can refuse to run itself if it's older than Anthropic allows. The tab says so, and you update Claude Code in Settings → Agents → Claude Code and restart the tab. See [A tab that won't start](a-tab-that-wont-start.md).

## Codex

The start screen and Settings → Agents → **Codex** say what Deventry found:

- **Codex isn't installed.** Choose **Install Codex**. It runs Codex's own installer and shows what it prints. If it fails, its last lines are under it: it may not have reached `chatgpt.com`, through a proxy or a firewall for example, and on macOS and Linux it needs `curl`. Run the command [Adding Codex](../codex/adding-codex.md#installing-codex) gives in a terminal to see more, or install Codex another way its docs describe, then choose **Check now**.
- **Codex *version* is installed. Deventry needs a later one.** The message names both versions. Choose **Update now** if it's offered, or update Codex the way you installed it: [Your agents' updates](../updates/agents-updates.md#codex) has the command for each.
- **Running `codex --version` failed, or its version couldn't be read.** Run `codex --version` in a terminal. If that fails too, reinstall Codex.
- **The wrong Codex.** With two of them, such as npm's and the installer's, Deventry uses the first on your `PATH`. The line under **Path to Codex** says which. Type the other's path to use that one.

On Windows, Codex tabs that ask before every command and edit aren't broken: no Codex sandbox is ready. See [Codex's sandbox on Windows](../codex/adding-codex.md#codexs-sandbox-on-windows).

## GitHub Copilot

The start screen and Settings → Agents → **GitHub Copilot** say what Deventry found:

- **GitHub Copilot CLI isn't installed.** Copilot has no installer Deventry can run for you. Copy the command the start screen shows for your system, run it in a terminal, then choose **Look again** there, or **Check now** in Settings:

  | System | The command |
  |---|---|
  | Windows | `winget install GitHub.Copilot` |
  | macOS | `brew install --cask copilot-cli` |
  | Linux | `curl -fsSL https://gh.io/copilot-install \| bash` |

  Or, on any of them, `npm install -g @github/copilot`.
- **It's GitHub CLI you have.** `gh`, and its `gh copilot`, is another program. Deventry needs Copilot's own `copilot`.
- **Running `copilot --version` failed, or its version couldn't be read.** Run `copilot --version` in a terminal. If that fails too, reinstall it.
- **A tab says *This version of GitHub Copilot CLI can't load an earlier conversation*.** Update Copilot: [Your agents' updates](../updates/agents-updates.md#github-copilot).

## Google Antigravity

{% include unreleased.html %}

The start screen and Settings → Agents → **Google Antigravity** say what Deventry found:

- **Google Antigravity CLI isn't installed.** Deventry doesn't install it for you. Copy the command the start screen shows for your system, run it in a terminal, then choose **Look again** there, or **Check now** in Settings:

  | System | The command |
  |---|---|
  | Windows | `irm https://antigravity.google/cli/install.ps1 \| iex`, in PowerShell |
  | macOS and Linux | `curl -fsSL https://antigravity.google/cli/install.sh \| bash` |
- **It's the Antigravity editor you have.** That's another program. Deventry needs the CLI, `agy`.
- **Google Antigravity CLI *version* is too old.** Deventry needs 1.5.28 or later: an earlier one lets a second `agy` take over a conversation that's running. Run `agy update` in a terminal, then choose **Look again** or **Check now**.
- **Running `agy --version` failed, or its version couldn't be read.** Run `agy --version` in a terminal. If that fails too, reinstall it.

## Grok Build

{% include unreleased.html %}

The start screen and Settings → Agents → **Grok Build** say what Deventry found:

- **Grok Build isn't installed.** Choose **Install Grok Build**: it runs SpaceXSI's own installer and shows what it prints. Or run the command yourself in a terminal (PowerShell on Windows), then choose **Look again** there, or **Check now** in Settings:

  | System | The command |
  |---|---|
  | Windows | `irm https://x.ai/cli/unified/install.ps1 \| iex`, in PowerShell |
  | macOS and Linux | `curl -fsSL https://x.ai/cli/unified/install.sh \| bash` |
- **The install failed.** The panel shows the last lines the installer printed, and what to try:
  - *Grok Build doesn't run on Alpine or another musl system.* It needs macOS, or Linux with glibc 2.28 or later.
  - *If x.ai is blocked on this network, the script's files are also at* a Google Cloud Storage address, which the message gives. Download the script from there and run it by hand.
  - **The install was cancelled** is what **Cancel** does, and an install that hasn't finished after 15 minutes is stopped the same way. Choose **Install Grok Build** again.
- **Grok Build is installed, but Deventry can't find it.** The installer puts it in `.grok` in your home folder, or in the folder `GROK_HOME` names, and Deventry looks there. If you put it somewhere else, choose **Choose grok…**, or type its path in **Path to Grok** in Settings, then **Check now**.
- **Running `grok --version` failed, or its version couldn't be read.** Run `grok --version` in a terminal. If that fails too, reinstall it. An older Grok Build, from before the unified installer, may need `grok update --channel unified` in a terminal; Deventry hasn't been tried against one.

## See also

- [Your agents' updates](../updates/agents-updates.md)
- [What you need](../getting-started/what-you-need.md)
