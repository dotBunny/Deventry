---
title: Privacy policy
nav_exclude: true
description: Deventry's privacy policy. Deventry collects nothing about you, and this site doesn't either.
# Its address before the site's were folders, which the Microsoft Store listing names (GUIDE.md, "Privacy policy").
redirect_from: /privacy-policy.html
---

# Privacy policy

Last updated · January 1, 2027

This policy covers Deventry, the desktop app for coding agents (Claude Code, Codex, GitHub Copilot, Google Antigravity and Grok Build), however you got it: from the Microsoft Store, from its [Downloads page](downloads.md), or built from its source. It also covers this website. We've kept it short and in plain English.

**The short version: we don't collect anything.** Deventry has no account, no analytics, no telemetry, no crash reporting and no ads. It doesn't send us anything, and there's no server of ours for it to send to.

## 01 What we collect

**Nothing.** What Deventry knows, such as your settings, saved tabs, drafts, usage history and logs, stays in its data folder on your computer. You can see what's there in [Where Deventry keeps things](privacy/where-deventry-keeps-things.md).

**Passwords and keys** you give Deventry, such as a Perforce password or an API key, are kept in your operating system's own credential store. They go only to the program on your computer that needs them, and are never synced, logged or sent to us. See [Passwords and keys](privacy/passwords-and-keys.md).

## 02 What leaves your computer

Deventry itself reaches a few services, none of them ours, and sends them nothing about you:

- **GitHub**, to check for a new version of Deventry and download it. The check is a plain request, without signing in. A copy from the Microsoft Store doesn't check: the Store updates it. You can turn the check off in Settings → General.
- **npm** (registry.npmjs.org), to see whether a newer version of Claude Code, Codex or GitHub Copilot is out. It's a plain request for their release tags, without signing in. Where Homebrew or WinGet can check, Deventry asks the package manager instead. Turn off automatic checks for each agent in Settings → Agents → **Updates** → **Don't check**.
- **Google** (antigravity.google), if you have Google Antigravity CLI, to see whether a newer version of it is out. It's a plain request for Google's list of releases, without signing in, and the same setting turns it off.
- **x.ai**, if you have Grok Build, to see whether a newer version of it is out. It's a plain request for the newest version's number, without signing in, and the same setting turns it off. **Install Grok Build** also downloads SpaceXSI's installer from x.ai, but only when you click it.
- **Your agents' status pages**, Anthropic's (status.claude.com) and, while you use GitHub Copilot, GitHub's (githubstatus.com), to show when one is having problems. You can turn it off in Settings → General.
- **An image's own address**, only when you choose **Load image** on a web image in a reply.

Some things leave your computer only if you set them up:

- **The session library.** If you put it in a folder that a service such as OneDrive, Google Drive, Dropbox or iCloud Drive keeps in sync, that service uploads what's in it. Deventry asks you to confirm before it uses such a folder.
- **The Claude app.** A tab you connect to the Claude app has its conversation stored by Anthropic. It's off until you turn it on, tab by tab.

Deventry also starts other programs for you, such as `git`, `p4` and diff tools. They talk to whatever they'd talk to from your terminal, such as your git remote or your Perforce server. [What leaves this computer](privacy/what-leaves-this-computer.md) lists every case.

## 03 Your agents and their makers

Deventry runs the coding agents you choose, which you sign in to yourself: Anthropic's Claude Code, OpenAI's Codex, GitHub Copilot, Google Antigravity and SpaceXSI's Grok Build. Each sends your prompts, and the files it reads, to its models, as it does in a terminal. That's between you and its maker, under the maker's own terms:

- **Claude Code**: Anthropic's [privacy policy](https://www.anthropic.com/legal/privacy) and Claude Code's [data usage](https://code.claude.com/docs/en/data-usage) page.
- **Codex**: OpenAI's [privacy policy](https://openai.com/policies/privacy-policy/).
- **GitHub Copilot**: GitHub's [privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement).
- **Google Antigravity**: Google's [privacy policy](https://policies.google.com/privacy) and Antigravity's [terms](https://antigravity.google/terms).
- **Grok Build**: SpaceXSI's [terms of service](https://x.ai/legal/terms-of-service) and [acceptable use policy](https://x.ai/legal/acceptable-use-policy).

Deventry doesn't see that traffic, add to it or change it.

Deventry is made by dotBunny. It isn't made by, or affiliated with, Anthropic, OpenAI, GitHub, Google or SpaceXSI.

## 04 The Microsoft Store, GitHub and Discord

- **The Microsoft Store** installs and updates Deventry under Microsoft's [privacy statement](https://privacy.microsoft.com/privacystatement). We don't see who installs it.
- **GitHub** hosts Deventry's downloads, source and issues under GitHub's [privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement). An issue you open there is public.
- **Reporting a problem.** **Report an issue** in Deventry's Settings opens a new GitHub issue in your browser, with Deventry's, Claude Code's, the operating system's and .NET's versions filled in: only versions, never paths, names or account details. Nothing is sent until you submit it on GitHub. See [Reporting an issue](troubleshooting/reporting-an-issue.md).
- **Discord** hosts dotBunny's server, where people ask questions about Deventry, under Discord's [privacy policy](https://discord.com/privacy). **Ask on Discord** in Deventry, and the links on this site, only open it in your browser; Deventry sends it nothing. The server's members see what you post there.

## 05 This website

This site has no analytics, no cookies and no trackers, and loads nothing from other sites. It's hosted on GitHub Pages, so GitHub may keep the usual server logs, such as your IP address, under its privacy statement.

Your browser remembers one thing for this site: whether you widened the guide's reading width. That stays in your browser and is never sent anywhere.

## 06 Children

Deventry and this site collect nothing from anyone, children included.

## 07 Changes

If what Deventry sends ever changes, we'll update this page and the date at the top before that version is released, and say so in the [changelog](https://github.com/dotBunny/Deventry/blob/main/CHANGELOG.md).

## 08 Contact

Deventry is published by dotBunny Inc., in Peterborough, Ontario, Canada. Questions about this policy, or about your privacy, go to [legal@dotbunny.com](mailto:legal@dotbunny.com).
