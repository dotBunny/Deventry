---
title: About Deventry
parent: Settings
nav_order: 10
summary: "About Deventry says which Deventry you have, where it is on the web, who has contributed to it, the trademarks it names, and the licenses of what it's built with."
---

# About Deventry

About Deventry is a window of its own. It says which Deventry you have and where to find it on the web, who has contributed to it, whose names and logos it uses, and the open-source libraries, font and artwork it's built with, each with its license. It opens over the window you opened it from, and `Esc` closes it.

{% include shot.html name="guide/settings/about" alt="About Deventry, its own window: Deventry's logo and name, the version, tagged Debug as this one was built from source, On the web with Website, Source code, Changelog and Privacy policy, Deventry's MIT License, and the Contributors, Steklorez and Nick Helish, each with what they brought and links to their GitHub profile and pull requests" %}

## Opening it

- **About Deventry** in the menu after the logo at the header's left.
- **About Deventry** in **Help**, the question mark at the foot of Settings' sidebar.
- On macOS, **About Deventry** in the app menu.
- **About Deventry** in the [command palette](../tabs/the-command-palette.md) (`Ctrl/Cmd+Shift+P`).

It opens in front of whichever Deventry window is in front, which waits until you close it with its close button or `Esc`.

## Deventry

- **The version**, the same as at the foot of the Settings window's sidebar, where a click copies the versions for a bug report ([The version and Help](the-settings-window.md#the-version-and-help)). If you [run Deventry from source](../getting-started/running-from-source.md), a tag beside it says so, and which build it is: **Debug**, as `dotnet run` builds it, or **Release**, as the run scripts do. An installed Deventry has no tag.
- **On the web**: **Website**, **Source code**, **Changelog** and **Privacy policy** open in your browser.
- **MIT License**: Deventry is free and open source, made by dotBunny. **License** shows the license's text under it.

## Contributors

The people outside dotBunny whose work is in Deventry, each with a line on what they brought. **GitHub** opens their profile, and **Pull requests** their pull requests to Deventry. Deventry's [source](https://github.com/dotBunny/Deventry) is on GitHub, and pull requests are welcome.

## Trademarks

Deventry names the agents, engines and tools it works with, to say what it works with, and the [Claude and Codex styles](styles-and-themes.md#style) follow the look of their makers' apps. Each has a row with its owner's notice: Claude and Claude Code, ChatGPT and Codex, GitHub and GitHub Copilot, Google, Gemini and Google Antigravity, Grok and Grok Build, Godot and the Godot logo, Unity, Unreal, Unreal Engine and the Unreal Engine logo, and Perforce, P4V and the Perforce logo. Deventry is made by dotBunny, and isn't sponsored by, affiliated with or endorsed by any of them.

Godot's logo is the icon of Godot projects, on their page in Settings and as the [project's icon](../project-tools/using-project-tools.md) on its group's row in the sidebar, and its whole logo, in color, is the title of Settings → [Godot](../project-tools/godot.md). Deventry uses it under the Godot Foundation's trademark policy, and the logo itself is by Andrea Calabró, under CC BY 4.0. Unity has an icon Deventry draws for it.

Unreal Engine's logo is the icon of Unreal Engine projects, on their page in Settings and as the project's icon, and the title of Settings → [Unreal Engine](../project-tools/unreal-engine.md). Deventry shows it with Epic's permission, in Epic's black, or its white in a dark theme.

Perforce's logo is on Settings → [Perforce](../project-tools/perforce.md): its symbol beside the page's name in the sidebar, and the whole logo as the page's title. Deventry shows it with Perforce's permission, only in Perforce's own colors, whatever the style: in the sidebar, black (white in a dark theme) until you select the page.

## Open-source licenses

The last section lists everything Deventry is built with that someone else made: each library it ships, the .NET runtime, Inter (the interface's font) and Godot's logo. Each row has the name and version, the license and whose it is.

- **Website** opens its project's page.
- **License** shows the license's text under the row. For a license that asks only for a link, such as the logo's CC BY 4.0, it opens the license's page instead.
- **Notices**, on some rows, shows the third-party notices it carries: the licenses of what it's built from in turn.

The list is made from the libraries the copy you have was built with, so it matches your version.
