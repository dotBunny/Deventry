---
title: Installing on Linux
parent: Getting started
nav_order: 4
summary: "There's no package for Linux yet, so you build Deventry from its source: a few commands, then a launcher in your app menu."
---

# Installing on Linux

There's no package for Linux yet, so you build Deventry from its source. It takes a few commands and a few minutes. From then on Deventry keeps itself current: when there are new changes, it pulls them, builds them and restarts into them, with your tabs as they were.

Linux isn't an afterthought. Every change to Deventry is built and tested on Linux, as on Windows and macOS.

## What you need

- **A Linux desktop on x64.** Every change is tested on x64. Arm64 builds the same way, but hasn't been tried yet.
- **X11 or Wayland.** Deventry draws its window through X11. On a Wayland desktop, such as GNOME or KDE Plasma, it runs through XWayland, which they include. It also needs the X11 and font libraries every desktop has: libX11, libICE, libSM and fontconfig.
- **git and curl**, to get the source and the installers.
- **An agent**: Claude Code, Codex, GitHub Copilot CLI, Google Antigravity CLI or Grok Build ([Choosing an agent](choosing-an-agent.md)). If you have one already, skip that step.
- **The .NET SDK**. The steps below install it.

A few features use programs a desktop may not have: `notify-send` for notifications, `secret-tool` for Perforce passwords and API keys, and `systemd-inhibit`, which comes with systemd, for keeping the computer awake. Deventry runs without them and says what's missing ([Something missing on Linux](../troubleshooting/something-missing-on-linux.md)). Install them with the rest:

| Distribution | Command |
|---|---|
| Debian, Ubuntu and the like | `sudo apt install git curl libnotify-bin libsecret-tools` |
| Fedora | `sudo dnf install git curl libnotify libsecret` |
| Arch | `sudo pacman -S git curl libnotify libsecret` |

## Install an agent

You can leave this to Deventry: with no agent on your computer, its [start screen](the-first-launch.md) offers **Install Claude Code**, **Install Codex** and **Install Grok Build**, and gives the command for GitHub Copilot CLI and Google Antigravity CLI. To install one yourself first, run its maker's installer:

| Agent | Command |
|---|---|
| Claude Code | `curl -fsSL https://claude.ai/install.sh \| bash` |
| Codex | `curl -fsSL https://chatgpt.com/codex/install.sh \| sh` |
| GitHub Copilot CLI | See [GitHub's docs](https://docs.github.com/en/copilot/how-tos/set-up/install-copilot-cli) |
| Google Antigravity CLI | `curl -fsSL https://antigravity.google/cli/install.sh \| bash` |
| Grok Build | `curl -fsSL https://x.ai/cli/unified/install.sh \| bash` |

They install in your home folder, without `sudo`. Any other way their docs describe works too, as long as the program is on your `PATH`.

## Get the source

```sh
git clone https://github.com/dotBunny/Deventry.git ~/Deventry
cd ~/Deventry
```

The rest of this page uses `~/Deventry`. Anywhere else works: change the paths to match.

This is `main`, which is built and tested with every change, and which Deventry keeps up with ([below](#keeping-it-current)). To stay on a release instead, check out its tag, such as `git checkout v0.6.0`. Deventry doesn't look for new commits in a checkout that isn't on a branch, so you move it on yourself.

## Install the .NET SDK

Deventry builds with the .NET SDK version that the checkout's `global.json` names. Microsoft's install script reads that file, so run it in the checkout:

```sh
curl -fsSL https://dot.net/v1/dotnet-install.sh | bash -s -- --jsonfile global.json --install-dir ~/.dotnet
```

It installs .NET in `~/.dotnet`, for you alone, without `sudo`. Then add it to your shell, at the end of `~/.bashrc` (or your shell's own startup file):

```sh
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
```

Open a new terminal, and `dotnet --version` in the checkout prints the SDK's version.

{: .note }
Your distribution's own .NET package is usually an earlier SDK, such as 10.0.1xx, which `global.json` doesn't accept: `dotnet` says it can't find a compatible SDK. The script's .NET sits beside it, and comes first on your `PATH`.

## Build and run it

```sh
dotnet run --project src/Deventry.App -c Release
```

The first build fetches Deventry's packages and takes a few minutes. `-c Release` builds it optimized, as a release is.

`./run-linux.sh` in the checkout does the same, and finds the .NET in `~/.dotnet` even in a terminal whose `PATH` doesn't have it ([With a script](running-from-source.md#with-a-script)).

Deventry opens, and `dotnet run` returns straight away: a build from source runs from a copy of itself in Deventry's data folder, so you can build again while it runs ([Running from a copy](running-from-source.md#running-from-a-copy)). [The first launch](the-first-launch.md) and [Signing in](signing-in.md) take it from there.

## Add it to your app menu

`dotnet run` needs a terminal. To start Deventry from your desktop's app menu, as any other app, give it a launcher, a desktop entry:

```sh
mkdir -p ~/.local/share/applications
cat > ~/.local/share/applications/deventry.desktop <<EOF
[Desktop Entry]
Type=Application
Name=Deventry
Comment=An agentic development environment for your desktop
Exec=$HOME/.dotnet/dotnet $HOME/Deventry/src/Deventry.App/bin/Release/net10.0/Deventry.dll
Icon=$HOME/Deventry/packaging/icon/deventry-1024.png
Categories=Development;
StartupWMClass=Deventry
Terminal=false
EOF
```

The shell fills in `$HOME` as it writes the file. **Deventry** is now in your app menu, with its icon, and its window is grouped under the launcher in your dock or taskbar.

- The launcher starts the build in the checkout with the .NET you installed above, which a launcher can't find by itself in `~/.dotnet`. If your .NET is somewhere else, use its `dotnet`.
- The build starts a copy of itself, as with `dotnet run`, so the launcher always starts the newest build you've made.
- `net10.0` in the path is the .NET version Deventry is built for. When Deventry moves to a newer one, the build's folder changes with it, and so does this line.
- Started from the menu, Deventry reads your login shell's environment, so your agent, `git`, `dotnet` and the rest are found as in a terminal ([Your agent can't find a program](../troubleshooting/your-agent-cant-find-a-program.md)).

To start Deventry when you log in, turn on Settings → General → **Start Deventry when I log in**. It adds `deventry.desktop` to `~/.config/autostart`, which starts this build the same way, with the .NET it runs on. See [Starting at login](../away/starting-at-login.md).

## Keeping it current

Deventry checks the branch your checkout tracks, `origin/main`, at launch and every hour, with your own git. When there are new commits, *3 new commits on origin/main* appears at the foot of the sidebar. **Pull, build and restart** pulls them, builds Deventry in the configuration you built (Release, above) and restarts into the new build, keeping every tab, its session and the message you were typing.

It only ever fast-forwards, so a checkout with changes of your own is never thrown away: the card says why it won't pull instead. To update by hand, `git pull` and `dotnet build src/Deventry.App -c Release`, then **New build ready** offers the restart. [Running from source](running-from-source.md#when-there-are-new-commits) has the details.

## Everything else

Deventry works on Linux as on Windows and macOS. Shortcuts use `Ctrl`, as on Windows. Settings are in `~/.config/deventry` and everything else Deventry keeps in `~/.local/share/deventry` ([Where Deventry keeps things](../privacy/where-deventry-keeps-things.md)). [Windows, macOS and Linux](../reference/windows-macos-and-linux.md) lists the few differences.

## If it doesn't start

- *You must install .NET to run this application*: something started Deventry's own program, `Deventry`, which looks for .NET only where `DOTNET_ROOT` says, else where `/etc/dotnet/install_location` says, else in `/usr/share/dotnet`. Start it with `dotnet`, as [the launcher](#add-it-to-your-app-menu) does, or register your .NET for every program: `sudo mkdir -p /etc/dotnet` and `echo "$HOME/.dotnet" | sudo tee /etc/dotnet/install_location`.
- *XOpenDisplay failed*: there's no desktop to draw on, as over SSH. Start it from your desktop session.
- **An error naming `libICE`, `libSM` or `libfontconfig`**: the system lacks a desktop's usual libraries. On Debian and Ubuntu, `sudo apt install libice6 libsm6 libfontconfig1`.
- **`dotnet` can't find a compatible SDK**: install the one `global.json` names, as in [Install the .NET SDK](#install-the-net-sdk).
- **Your agent can't run `node`, `dotnet` or another program** in a tab started from the menu: see [Your agent can't find a program](../troubleshooting/your-agent-cant-find-a-program.md).

Anything else, ask on [dotBunny's Discord](../discord.md) or see [Reporting an issue](../troubleshooting/reporting-an-issue.md).

## See also

- [Running from source](running-from-source.md), for how a build from source runs and restarts, and the demo you can try it on without an account.
- [Something missing on Linux](../troubleshooting/something-missing-on-linux.md)
- [Windows, macOS and Linux](../reference/windows-macos-and-linux.md)
