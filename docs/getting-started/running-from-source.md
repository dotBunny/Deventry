---
title: Running from source
parent: Getting started
nav_order: 10
summary: "You can build and run Deventry from a checkout of its repository."
---

# Running from source

You can build and run Deventry from a checkout of its [repository](https://github.com/dotBunny/Deventry). It's the way to run it on Linux, where there is no package, and the way to try changes. It works on Windows and macOS too. On Linux, [Installing on Linux](installing-on-linux.md) goes step by step, from installing .NET to a launcher in your app menu.

You need Claude Code installed ([What you need](what-you-need.md)) and the .NET SDK version the repository's `global.json` names. If `dotnet` says it can't find that SDK, install the one `global.json` asks for.

## Running it

From the checkout's root:

```sh
dotnet run --project src/Deventry.App
```

This uses your real account, so messages cost usage as they do in any tab. To open a tab in a folder at startup:

```sh
dotnet run --project src/Deventry.App -- --folder <path>
```

## With a script

{% include unreleased.html %}

The checkout's root has a script for each system that builds Deventry in Release, optimized as a release is, and starts it:

```sh
run-windows.bat     # Windows, where you can double-click it too
./run-macos.sh      # macOS
./run-linux.sh      # Linux
```

The first build fetches Deventry's packages and takes a few minutes. After that only what's changed is built again, which takes a few seconds, so the script is also the quick way to start the build you have. Anything after the script's name goes to Deventry, such as `--folder <path>`, and a relative path is taken from the folder you ran the script in.

The script builds with the first `dotnet` that has the SDK `global.json` names: the one in `DOTNET_ROOT`, the one on your `PATH`, then the one in `~/.dotnet` (`.dotnet` in your user folder on Windows). Deventry runs on that .NET too. When none has the SDK, the script says which one it needs and how to install it. Double-clicked on Windows, its window waits for a key when something goes wrong, so you can read why.

Run the script **from the checkout or worktree whose changes you want to try**. On a feature branch it opens a separate Deventry beside your normal one, and prints its profile folder. Running it again on that branch in the same checkout reuses its settings, tabs and window. Another worktree has its own profile, as does a detached checkout. `main`, `dev` and a source download without Git use your normal profile. An explicit `DEVENTRY_HOME` still wins. Agent CLI sign-ins aren't isolated: sending a prompt still uses that agent's account.

A Deventry the script started before offers **New build ready** once the build has changed ([below](#when-a-new-build-is-ready)).

## Running from a copy

A source build copies its build output to a `builds` folder in Deventry's data folder and runs from there. That lets you rebuild while it runs: on Windows a running program's files are locked, and elsewhere replacing them can crash it. `dotnet run`, and the scripts, return as soon as the copy has started.

To run in place instead, set `DEVENTRY_RUN_IN_PLACE=1`, or attach a debugger. Deventry counts as a source build when its program is in a `bin` folder below a checkout that holds `Deventry.slnx`.

A source build doesn't check for releases. It checks its checkout for new commits instead (below), and Settings → General says so.

## When there are new commits

A checkout of `main` can keep up with `main` as an installed Deventry keeps up with releases. At launch and every hour, Deventry fetches the branch the checkout tracks, such as `origin/main`, with your own git and its credentials. It never asks for a password: a remote that needs one fails the check, and Settings → General says what git said. When there are new commits, a badge at the foot of the sidebar says *3 new commits on origin/main*. Choose it to see them, newest first, with who made each and when, and these buttons:

- **Pull, build and restart** pulls the commits, builds Deventry and restarts into the build, keeping every tab as below.
- **Update when idle**, while a tab is working, pulls and builds now, and restarts once no tab is starting, working or waiting on you.
- **Pull and build** leaves the build to be offered as **New build ready**, below.
- **Skip these commits** hides the badge until more are pushed. It's remembered on this machine.

The checkout may be where you're working on Deventry, so Deventry only ever fast-forwards it. It doesn't merge, rebase, stash or throw anything away. With uncommitted changes to tracked files, or commits of your own that the remote doesn't have, the card still lists the new commits but says why it won't pull, such as *The checkout has uncommitted changes. Commit or stash them to pull.* Untracked files don't get in the way, unless the new commits add a file with the same name: then git refuses, and the card says so.

The build is `dotnet build` of the app, in the configuration you built it in, such as Debug, with the SDK `global.json` names. It uses the `dotnet` in `DOTNET_ROOT` if you've set one, else the one on your `PATH`. The card shows the build's last lines as it runs. If the build fails, the checkout stays pulled, and the card shows the error and **Build again**. A build that runs in place (`DEVENTRY_RUN_IN_PLACE=1`, or with a debugger) can't be rebuilt while it runs, so it offers **Pull** alone; build it yourself after that.

**Check for Deventry updates automatically** in Settings → General turns the hourly check off, and **Check now** checks straight away. A checkout that isn't on a branch, or whose branch doesn't track a remote one, isn't checked.

## When a new build is ready

Deventry checks the build output every two seconds. Once a build's files have stopped changing, **New build ready** appears at the foot of the sidebar. A failed build writes nothing, so it's never offered. Choose the badge to see when the build was made:

- **Restart now** restarts into it. A card over the window says *Restarting into the new build…* while the tabs stop and the new build starts.
- **Restart when idle** waits until no tab is starting, working or waiting on you. **Don't restart** cancels the wait.
- **Restart into new builds by itself when no tab is working** does that every time. It's remembered on this machine.

The restart keeps every tab, in order, with its session, name, settings and the message you were typing, the selected tab, and the window's size and place. A tab that was working carries on: Claude Code re-runs the turn by itself, once, and the conversation says *Carrying on with the turn the restart cut off.* Processes the tabs started are stopped, as when Deventry closes.

If the new build doesn't start, the old one takes its tabs back and the badge's window says why, with the last lines the new build wrote. The build stays offered, to try again once it's fixed, but isn't restarted into by itself again.

Stop Deventry by closing its window, not by killing the process. Closing interrupts running turns and stops each tab's `claude` and what it started. A killed Deventry leaves them running.

## Which build is this

The foot of the Settings sidebar shows the version and, for a source build, the commit it was built from, such as `Deventry 1.1.0 · 842169b`. Hover it to see which configuration it was built in. Click it to copy the versions for a bug report: see [Reporting an issue](../troubleshooting/reporting-an-issue.md).

## Keeping it apart from your own Deventry

Two environment variables keep a development copy out of your real setup:

- `DEVENTRY_HOME` is a folder for Deventry's settings, saved tabs and data. A copy with its own `DEVENTRY_HOME` counts as a separate Deventry, so it runs beside your installed one.
- `CLAUDE_CONFIG_DIR` points Claude Code at another configuration folder.

See [Command line and environment](../reference/command-line-and-environment.md).

## Try it without an account

`tools/Deventry.Demo` makes a demo: three game projects (Unreal in C++, Unity in C#, and Godot), eight tabs including a thread with two sub-threads and one on Codex, past sessions for History, and a usage history, with stand-ins for Claude Code and Codex. It needs no account and spends no tokens.

```sh
dotnet run --project tools/Deventry.Demo -- <empty folder>
```

Give it an empty folder, or one an earlier run made. It writes the demo there and prints the environment to start Deventry with:

```
DEVENTRY_HOME=<the folder>/home
CLAUDE_CONFIG_DIR=<the folder>/claude-config
FAKE_CLAUDE_USAGE=<the folder>/usage.json
CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1
```

Set those, then run Deventry as above. In PowerShell, set each one like this:

```powershell
$env:DEVENTRY_HOME = "C:\demo\home"
```

In bash or zsh, on macOS and Linux, `export` each one:

```sh
export DEVENTRY_HOME=~/demo/home
```

The conversations show the projects' paths. `--projects <folder>` puts the projects somewhere else, so you can choose a path that says nothing about you.

## See also

- [Installing](installing.md), for the packages, and [Installing on Linux](installing-on-linux.md).
- [Windows, macOS and Linux](../reference/windows-macos-and-linux.md).
