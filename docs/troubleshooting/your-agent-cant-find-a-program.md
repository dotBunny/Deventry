---
title: Your agent can't find a program
redirect_from: /troubleshooting/claude-cant-find-a-program/
parent: Troubleshooting
nav_order: 5
summary: "When an agent can't run node, dotnet, brew or another program in a tab on macOS or Linux, though the same command works in a terminal."
---

# Your agent can't find a program

On macOS and Linux, you may see your agent fail to run `node`, `dotnet`, `brew` or another program in a Deventry tab, while the same command works when you run the agent in a terminal.

An app started from the Dock, Finder or a desktop launcher gets a minimal environment. On macOS its `PATH` is just `/usr/bin:/bin:/usr/sbin:/sbin`. Homebrew, nvm, pyenv and the like are set up in your shell's startup files, such as `~/.zprofile` or `~/.bashrc`, which a launcher doesn't read. So Deventry reads your login shell's environment, as VS Code does, and gives it to every agent it starts and to the other programs it runs for you.

On Windows apps get your full environment, so this page doesn't apply there.

## Check that it's on

Settings → Agents → Claude Code → **Use my login shell's environment** (macOS and Linux only). It's on by default, and it's for every agent, though it's on Claude Code's page. It applies to programs started after you change it.

## See what Deventry did

Settings → Advanced → **Diagnostics** has a **Login shell environment** row. It says whether Deventry used the shell's environment, which shell, how long it took, and the names of the variables it added or changed. It never shows their values, which can be secrets. When it didn't use it, the row says why:

- **Turned off**, in Settings.
- **Started from a terminal.** Then Deventry's environment already came from a shell, so it doesn't read another. Deventry counts as started from a terminal when `TERM` is set or it has a controlling terminal.
- **The shell timed out or failed.** Deventry gives the shell 10 seconds and carries on with its own environment if that isn't enough.
- **The shell isn't supported.**

## Fixes

- **Put the setup where a login shell reads it.** Deventry runs your shell (`$SHELL`, or `zsh` on macOS and `bash` on Linux) as a login, interactive shell. Variables and `PATH` entries your startup files set there are picked up. Anything the files print is ignored.
- **It reads the shell once per run.** After you change a startup file, restart Deventry.
- **Supported shells:** bash, zsh, sh, dash, ksh, mksh, yash, fish, tcsh and csh. Nushell, xonsh and PowerShell aren't run, and Diagnostics says so. If that's your login shell, start Deventry from a terminal.
- **A slow shell.** While Deventry reads the environment it sets `DEVENTRY_RESOLVING_ENVIRONMENT=1`. A startup file can check that variable and skip slow or interactive setup, such as a prompt theme or a version manager's long start.
- **Start Deventry from a terminal.** Then it uses that terminal's environment, and `dotnet run` builds do too.

Claude Code's own Bash tool reads your shell's startup file for aliases and functions, but it takes environment variables from the environment Deventry gave it, so the fix above is the one that matters.

## What gets it

Every agent Deventry starts, in tabs and behind them, and the programs it runs for you: git, `p4` and P4V, diff tools, and project tools' builds, editors and actions. The agents and the diff tool presets are looked for on the login shell's `PATH` too. Deventry's own small helpers keep its own environment.

## Settings

- Settings → Agents → Claude Code → **Use my login shell's environment**: on by default, macOS and Linux only.

## See also

- [An agent missing or too old](an-agent-missing-or-too-old.md), when it's the agent itself that isn't found.
- [Command line and environment](../reference/command-line-and-environment.md)
