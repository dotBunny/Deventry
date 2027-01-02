---
title: Signing in
parent: Troubleshooting
nav_order: 2
summary: "When signing in to Claude Code, Codex, GitHub Copilot, Google Antigravity or Grok Build doesn't work: a browser that doesn't come back, a code, another account."
---

# Signing in

[Signing in](../getting-started/signing-in.md) describes each agent's sign-in. This page is for when it doesn't work: [Claude Code's](#claude-code), [Codex's](#codex), [GitHub Copilot's](#github-copilot), [Google Antigravity's](#google-antigravity) or [Grok Build's](#grok-build).

## Claude Code

A sign-in that fails shows Claude Code's own message and a **Try again** button, which repeats the same kind of sign-in.

### The browser didn't open, or opened the wrong one

Choose **Open browser again**. It reopens the same address. If your default browser or profile isn't the one with your Claude account, copy the address into the right one: choose **Enter a code instead**, which opens the page that shows a code, and paste the code back.

### The browser finished but Deventry didn't notice

The automatic sign-in comes back to a port on your own computer. A firewall, a browser on another device, or a remote session can stop that.

1. Choose **Enter a code instead**.
2. Sign in on the page that opens. It shows a code.
3. Copy the whole code, including what follows the `#`, into the field, and choose **Submit code**.

If you paste only part of it, Claude Code may answer *Invalid code. Please make sure the full code was copied.* Deventry keeps waiting, so paste the whole code again.

### It timed out, or Claude Code stopped

- *Sign-in timed out. Try again.* A sign-in that waits too long is given up. Choose **Try again**.
- *Claude Code stopped while signing in.* Choose **Try again**. If it keeps stopping, check Claude Code in a terminal with `claude auth status`.

### An organization that isn't allowed

Claude Code refuses an account from an organization your own organization's settings don't allow, with a message that says so. Sign in with an account from an allowed organization: **Try again** and sign in with the other account in your browser. Your organization's settings can also limit which kind of account may sign in, or require its own sign-in. A tab then says so when it can't start: see [A tab that won't start](a-tab-that-wont-start.md).

### Another kind of account

Use **More options** for **Sign in with an Anthropic Console account (API usage billing)** or **Sign in with SSO**. SSO signs in through `claude auth login`.

### I signed in but Deventry still says I'm not

- If you signed in from a terminal, choose **I've already signed in**. Deventry asks Claude Code again.
- If it still says *Claude Code still reports that you're not signed in.*, Claude Code is looking somewhere else. Check that your terminal and Deventry use the same configuration folder: `CLAUDE_CONFIG_DIR` changes where Claude Code keeps its sign-in.
- An API key or token in your environment, such as `ANTHROPIC_API_KEY`, can make Claude Code report a sign-in that signing out doesn't remove. Deventry says so after you sign out.

### Claude Code is signed out in my terminal too

That's by design. There is one sign-in, Claude Code's, and **Sign out…** in Deventry signs Claude Code out everywhere on the computer, so Deventry asks first. Sign in again from either place. The other agents are the same.

### Messages sent while signed out

They aren't lost. They're held, with their images, and sent in order once you're signed in.

## Codex

**Sign in to Codex** on the start screen, or **Sign in** in Settings → Agents → **Codex**, runs `codex login`, which waits for your browser to come back to a port on your own computer.

- **The browser didn't open, or can't come back**, as in a remote session or behind a firewall. Run `codex login` in a terminal on the same computer instead, which prints the address to open. Then choose **Check now** on Codex's page.
- ***Couldn't sign in***, with what Codex said: try again. If it fails the same way, run `codex login status` in a terminal to see what Codex thinks.
- **A tab says *Codex isn't signed in*.** Sign in from Settings or Codex's line in the header, then **Restart** the tab.
- **An account you added stops working.** An OpenAI API key isn't checked until a tab's first message, which fails with what OpenAI said. Remove the account and add it again with the right key: see [Codex accounts](../codex/codex-accounts.md).

## GitHub Copilot

**Sign in**, on the start screen or in Settings → Agents → **GitHub Copilot**, runs `copilot login`.

- ***Copilot couldn't say whether it's signed in.*** Try again, or run `copilot login` in a terminal, then choose **Check now**.
- **Signed in, but not as the account you want.** A variable such as `GH_TOKEN`, or GitHub CLI's own sign-in, can sign Copilot in. **Sign out…** doesn't undo those: change them where they're set, then restart Deventry.
- **Your company's account is on GitHub Enterprise Cloud with data residency.** Type its host, such as `example.ghe.com`, in **GitHub host**, then sign in.
- **Signed in, but every message fails.** Your account needs a Copilot plan, and an organization can turn off Copilot CLI or a model for its members. The tab shows what GitHub said.
- **A tab says *GitHub Copilot isn't signed in*.** Sign in from Settings or Copilot's line in the header, then **Restart** the tab.

## Google Antigravity

{% include unreleased.html %}

**Sign in**, on the start screen or in Settings → Agents → **Google Antigravity**, runs `agy login`.

- ***Antigravity couldn't say whether it's signed in.*** Try again, or run `agy login` in a terminal, then choose **Check now**.
- ***Antigravity still has another way to sign in, such as an API key in your environment.*** **Sign out…** signed your Google account out, but a `GEMINI_API_KEY` variable keeps Antigravity signed in. Remove it where it's set, then restart Deventry.
- **A tab says *Google Antigravity isn't signed in*.** Sign in from Settings or Antigravity's line in the header, then **Restart** the tab.

## Grok Build

{% include unreleased.html %}

**Sign in**, on the start screen or in Settings → Agents → **Grok Build**, runs `grok login`.

- ***Grok couldn't say whether it's signed in.*** Try again, or run `grok login` in a terminal, then choose **Check now**.
- ***Grok still has another way to sign in, such as an XAI_API_KEY in your environment.*** **Sign out…** signed your Grok account out, but an `XAI_API_KEY` variable keeps Grok Build signed in. Remove it where it's set, then restart Deventry.
- **A tab says *Grok Build isn't signed in*.** Sign in from Settings or Grok Build's line in the header, then **Restart** the tab. Grok Build gets 30 seconds to take a sign-in it already has: one that has expired can leave it waiting for a browser, which a tab can't show.

## See also

- [Your Claude sign-in](../accounts/your-claude-sign-in.md), [Adding Codex](../codex/adding-codex.md#signing-in), [GitHub Copilot](../copilot/index.md#adding-copilot), [Google Antigravity](../antigravity/index.md#adding-antigravity) and [Grok Build](../grok/index.md#adding-grok-build)
- [Diagnostics and logs](diagnostics-and-logs.md)
