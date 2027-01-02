---
title: The first launch
parent: Getting started
nav_order: 5
summary: "Deventry looks for the agents you have, opens on one that's ready, and helps you set one up if none is."
---

# The first launch

When Deventry starts it shows *Looking for your agents…* while it finds the ones you have, asks each for its version and asks whether it's signed in: Claude Code first, then Codex, GitHub Copilot CLI, Google Antigravity CLI and Grok Build. It opens on your [default agent](../tabs/opening-tabs.md#the-default-agent) if you've chosen one and it's ready, and otherwise on the first that's ready. On macOS and Linux it also reads your login shell's environment first, which can take a few seconds. With no agent ready, you see the start screen.

## The start screen

{% include shot.html name="guide/getting-started/sign-in" alt="Deventry's start screen: Choose an agent to start with, the Agent list with Claude Code chosen and Sign-in needed, and Claude Code's Sign in, I've already signed in and More options under it" %}

The start screen says *Choose an agent to start with*. Its **Agent** list has every agent Deventry can run: Claude Code, Codex, GitHub Copilot CLI, Google Antigravity CLI and Grok Build, each with who makes it, the version Deventry found, and where it stands:

| It says | What that means |
|---|---|
| **Ready** | Found and signed in. |
| **Sign-in needed** | Found, and not signed in. |
| **Needs an update** | Found, but older than Deventry needs. |
| **Can't be used** | Found, but it didn't answer, or it's an install Deventry can't start. |
| **Not installed** | Not found. |

Deventry chooses the agent closest to ready, and Claude Code among agents as close. Choose another from the list to set that one up instead. Under the list is the chosen agent's own part: installing it, updating it and signing it in. While it installs or signs in, the list says so and stays on it.

Once an agent is ready, the window opens on it. A folder's new tabs start that agent, or your [default agent](../tabs/opening-tabs.md#the-default-agent) if you've chosen one, until you choose another for the folder: see [Your first tab](your-first-tab.md). You can set up the other agents any time, in Settings → Agents.

**Try the demo**, at the foot, opens Deventry on made-up projects, with stand-ins for the agents, so it needs none at all: see [Trying the demo](trying-the-demo.md).

## Claude Code

If Claude Code can't be used, its part of the start screen says why, with what to do:

| Title | What happened |
|---|---|
| **Claude Code isn't installed** | Deventry found no `claude` on your `PATH` or where Claude Code installs to, or no file at the path you gave it, or that path is the Claude desktop app's. |
| **Claude Code needs an update** | Claude Code is installed but older than the minimum version. It says which version it found. |
| **Claude Code didn't respond** | `claude --version` failed, timed out or printed something Deventry couldn't read as a version. |
| **This Claude Code install isn't supported yet** | On Windows, Claude Code was installed with npm and only provides `claude.cmd`, which Deventry can't start. |

The buttons under the explanation:

- **Update now** runs the update command for the way Claude Code was installed, and shows its output. It appears only when Claude Code is too old. When the update works, Deventry checks again.
- **Install Claude Code** runs Claude Code's own installer, and shows its output. It appears when Claude Code isn't installed: see [Installing Claude Code from the start screen](#installing-claude-code-from-the-start-screen).
- **Check again** looks for `claude` again, after you've installed or fixed it.
- **Choose claude…** opens a file picker for the `claude` program. Deventry remembers your choice in Settings → Agents → Claude Code → **Path to Claude**.
- **Install instructions** opens Claude Code's [setup page](https://code.claude.com/docs/en/setup).

With Claude Code found but not signed in, its part is its sign-in: see [Signing in](signing-in.md).

Deventry needs Claude Code {{ site.claude_code.minimum }} or later. It was last tested with {{ site.claude_code.tested }}. A newer version is allowed, and an older one in between works too, with a quiet note in Settings. [An agent missing or too old](../troubleshooting/an-agent-missing-or-too-old.md) has the fixes for each case.

## Installing Claude Code from the start screen

When Claude Code isn't installed, its part of the start screen shows the command that Claude Code's [setup page](https://code.claude.com/docs/en/setup) gives for your system, and **Install Claude Code** runs it:

| System | The command |
|---|---|
| Windows | `irm https://claude.ai/install.ps1 \| iex`, in PowerShell |
| macOS and Linux | `curl -fsSL https://claude.ai/install.sh \| bash` |

It runs on the start screen rather than in a terminal, and shows what the installer prints. The installer prints nothing while it downloads Claude Code, which can take a few minutes. Claude Code goes in your home folder, so nothing asks for an administrator's password. When it's done, Deventry looks for Claude Code again and carries on to [signing in](signing-in.md). If it fails, the screen says why, and [An agent missing or too old](../troubleshooting/an-agent-missing-or-too-old.md) has what to try.

### The Claude desktop app isn't Claude Code

The Claude desktop app keeps a copy of Claude Code for its own use, but Deventry doesn't use it: the app replaces that copy whenever it updates, and doesn't make a `claude` you can run. If you have the desktop app and not Claude Code, Claude Code's part of the start screen says so above **Install Claude Code**. The two live side by side: installing Claude Code doesn't change the desktop app.

## Codex

Choose **Codex** in the list for **Install Codex**, which runs Codex's own installer and shows what it prints, then **Sign in to Codex**, in your browser with your ChatGPT account. See [Adding Codex](../codex/adding-codex.md).

## GitHub Copilot

Choose **GitHub Copilot** for the command that installs Copilot CLI on your system. Run it in a terminal, then click **Look again** and **Sign in**, in your browser with your GitHub account. See [GitHub Copilot](../copilot/index.md).

## Google Antigravity

{% include unreleased.html %}

Choose **Google Antigravity** for the command that installs Antigravity CLI on your system, or `agy update` if yours is too old. Run it in a terminal (PowerShell on Windows), then click **Look again** and **Sign in**, in your browser with your Google account. See [Google Antigravity](../antigravity/index.md).

## Grok Build

{% include unreleased.html %}

Choose **Grok Build** for **Install Grok Build**, which runs SpaceXSI's own installer and shows what it prints: the command is shown first, and nothing runs until you click. Then **Sign in**, in your browser with your Grok account, or **I've already signed in** if you did it in a terminal or have an `XAI_API_KEY`. See [Grok Build](../grok/index.md#adding-grok-build).

## Where Deventry looks

For every agent, Deventry looks at:

- Your `PATH`. On macOS and Linux that is the `PATH` your login shell builds, unless you started Deventry from a terminal.
- The folders the agent installs to, such as `~/.local/bin` for Claude Code's own installer. Deventry looks there after your `PATH`, so it finds an agent installed while it's open.
- The path on the agent's page in Settings → Agents (**Path to Claude**, **Path to Codex**, **Path to Copilot**, **Path to Antigravity** or **Path to Grok**), when you've set one. Leave it empty to find the agent automatically, and the line under it says where it was found. After changing it, choose **Check now** to use that copy for new tabs without restarting Deventry. If **Path to Claude** stops working and Deventry then finds Claude Code by looking, from **Check again** or **Install Claude Code**, it clears the path.

Deventry never runs the Claude desktop app's files, even when **Path to Claude** points at one.

## After it's found

Once an agent is ready, the window opens with no tabs on a first launch, and [Your first tab](your-first-tab.md) takes it from there.

On later launches, tabs you pinned come back where they left off. Unpinned tabs come back too when Settings → General → **Also restore unpinned tabs when Deventry starts** is on. [Closing and restoring](../tabs/closing-and-restoring.md) has the details.
