---
title: Signing in
parent: Getting started
nav_order: 6
summary: "Each agent keeps its own sign-in, and Deventry runs it for you: Claude Code's, Codex's, GitHub Copilot's, Google Antigravity's and Grok Build's."
---

# Signing in

Each agent keeps its own sign-in. Deventry never reads or stores your credentials: it only notices when an agent needs you to sign in, and runs that agent's own sign-in for you. Signing in from Deventry signs the agent in in your terminal too, and the other way round.

You only need to be signed in to the agents you use. At launch, if none is ready, Deventry shows the [start screen](the-first-launch.md#the-start-screen) instead of the tabs, with the chosen agent's sign-in under the **Agent** list. Later, each agent's page in Settings → Agents has **Sign in** and **Sign out…**, and so do its details, from its line in the [header](../usage/your-agents-in-the-header.md).

{% include shot.html name="guide/getting-started/sign-in" alt="Deventry's start screen with Claude Code chosen: Sign-in needed, and its Sign in, I've already signed in and More options buttons" %}

## Claude Code

1. Choose **Sign in**. Deventry opens your browser at Claude's sign-in page and shows *Finish signing in in your browser.*
2. Sign in there. When the browser finishes, Deventry notices and shows your account.
3. Your tabs start. A tab that couldn't start earlier is started again on its session.

Messages you sent while signed out aren't lost. Deventry keeps them, with their images, and delivers them in order once you're signed in.

### When the browser can't finish

While Deventry waits you can:

- **Open browser again**, if the browser didn't open or you closed the tab.
- **Enter a code instead**, if the browser is on another device or something blocks the page from reaching Deventry. The page shows a code. Paste all of it into the field (**Paste the code from the browser**) and choose **Submit code**.
- **Cancel**, which ends the sign-in.

### Another kind of account

**More options** offers other ways to sign in:

- **Sign in with an Anthropic Console account (API usage billing)**, for an account billed for API usage.
- **Sign in with SSO**, for single sign-on.
- **Sign in with a Claude subscription instead**, while one of the others is under way.

If your organization's settings limit the kind of account that may sign in, Claude Code refuses the others. Use the kind it allows.

### Signed in somewhere else

If you signed in from a terminal, choose **I've already signed in**. Deventry asks Claude Code again. If Claude Code still says you're not signed in, Deventry says so.

## Codex

**Sign in to Codex** on the start screen, or **Sign in** in Settings → Agents → **Codex**, runs Codex's own `codex login`: your browser opens, and you sign in with your ChatGPT account. Codex tabs can also run on an OpenAI API key, or on a second ChatGPT account: see [Codex accounts](../codex/codex-accounts.md).

## GitHub Copilot

**Sign in** on the start screen, or in Settings → Agents → **GitHub Copilot**, runs Copilot's own `copilot login`: your browser opens, and you sign in with your GitHub account. For an account on GitHub Enterprise Cloud with data residency, type its host in **GitHub host** in Settings first: see [GitHub Copilot](../copilot/index.md#adding-copilot).

## Google Antigravity

{% include unreleased.html %}

**Sign in** on the start screen, or in Settings → Agents → **Google Antigravity**, runs Antigravity's own `agy login`: your browser opens, and you sign in with your Google account. With a `GEMINI_API_KEY` variable in your environment, Antigravity is signed in already. See [Google Antigravity](../antigravity/index.md#adding-antigravity).

## Grok Build

{% include unreleased.html %}

**Sign in** on the start screen, or in Settings → Agents → **Grok Build**, runs Grok's own `grok login`: your browser opens, and you sign in with your Grok account. With an `XAI_API_KEY` variable in your environment, Grok Build is signed in already, and **Sign out…** doesn't change that. See [Grok Build](../grok/index.md#adding-grok-build).

## Without an account

**Try the demo**, at the foot of the start screen, opens Deventry on made-up projects, with stand-ins for the agents, in a window of its own: see [Trying the demo](trying-the-demo.md).

**More options** → **Use Ollama or llama.cpp instead, without a Claude account…** runs Claude Code on a model your own computer serves, with no Claude account: fill in its form and click **Add it and open Deventry**. While you have such an account, Deventry opens without asking you to sign in. See [Ollama and llama.cpp accounts](../accounts/ollama-and-llama-cpp-accounts.md).

Claude Code's **Ollama** and **llama.cpp** accounts are the only way to run a tab without an account with an agent's maker.

## In the middle of a session

If Claude Code loses its sign-in while Deventry is running, a banner runs across the top of every tab: *Claude Code needs you to sign in.* The tabs stay open. **Sign in** on the banner opens the same sign-in, *Sign in to Claude*, as a window over the main one, which you can close. It's the same if Deventry opened on another agent while Claude Code was signed out: a Claude Code tab shows the banner once it needs Claude Code. **Dismiss** hides the banner until Claude Code needs a sign-in again; Claude Code's details in the header still have **Sign in**, and messages you send still wait for it. If Deventry isn't in front, you also get one notification, whatever the number of tabs.

Another agent's tab that starts while its agent is signed out says so itself, such as *Codex isn't signed in*. Sign in from Settings → Agents or the agent's line in the header, then **Restart** the tab.

Your account, its plan and **Sign out…** are in Claude Code's details, which its line in the header opens: see [Your Claude sign-in](../accounts/your-claude-sign-in.md). Settings → Agents → Claude Code has **Sign in** and **Sign out…** too.

## When it goes wrong

A sign-in that fails shows the agent's own message. For Claude Code, **Try again** repeats the same kind of sign-in. [Troubleshooting: signing in](../troubleshooting/signing-in.md) lists the causes.
