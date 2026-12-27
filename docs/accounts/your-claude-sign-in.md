---
title: Your Claude sign-in
parent: Accounts
nav_order: 1
summary: "Claude Code keeps your Claude credentials, not Deventry."
agents: [claude-code]
---

# Your Claude sign-in

Claude Code keeps your Claude credentials, not Deventry. Whatever Claude Code is signed in to is the account your tabs run under, and the account whose plan limits the [usage header](../usage/the-usage-header.md) shows.

## Claude Code's details

Click Claude Code's line or card at the header's right for its details ([Your agents in the header](../usage/your-agents-in-the-header.md)). They show:

- Your plan (such as *Max plan*), your email and your organization.
- Claude's status, your plan's limits, the other accounts your tabs run under with their spend, and Claude Code's tabs and version.
- **Plan and billing**, which opens your plan and billing on claude.ai in your browser. For an API key or a Claude Console account, the button is **Console billing** and opens the Console's billing page instead. A cloud provider (Bedrock, Vertex or Foundry) bills through that provider, so there's none.
- **Usage window**, **Settings**, and **Sign out…**

When Claude Code is signed out, its line says **Sign in**, in amber, and its details say *Sign-in needed* and offer **Sign in**. With only an [Ollama or llama.cpp account](ollama-and-llama-cpp-accounts.md), its line names the server and its details offer **Sign in to Claude**.

## Signed in with a token

If Claude Code is signed in with a token from `CLAUDE_CODE_OAUTH_TOKEN` (from `claude setup-token`), Claude Code's line says *OAuth token*, with no email or plan, since Claude Code isn't told them. Once a tab has started, its details add *Signed in with a token from CLAUDE_CODE_OAUTH_TOKEN. Claude Code can't see your plan this way, so its list of models can lag behind; Deventry adds each family's newest model to the picker.* Settings → Agents → Claude Code's account says the same, and so does Settings → Advanced → Diagnostics under **Claude Code sign-in**. See [Each family's newest model](../composer/model-effort-and-output-style.md#each-familys-newest-model).

## Your plan's usage

Beside the limits in Claude Code's details, **Plan usage ›** opens your plan's usage on claude.ai. For an API key or Console account it's **Console billing ›**, which opens the Console's billing page.

## Signing out

1. Click Claude Code's line at the header's right, and click **Sign out…** in its details.
2. Read the question, *Sign out of Claude Code?*, and click **Sign out**. Every tab stops working until you sign in again, and Claude Code is signed out in the terminal too.

Deventry then asks Claude Code again. When it's signed out, the banner *Claude Code needs you to sign in.* shows across all tabs, messages you send are held, and every tab that was running starts again on its session after your next sign-in, since that may be a different account. There's no notification, because you just did it.

If Claude Code still reports a sign-in afterward, the menu says so: an API key set in the environment or in Claude Code's settings isn't removed by signing out.

Settings → Agents → Claude Code → Accounts shows the same account line as **Default**, the first of the accounts, with **Sign in** and **Sign out…**.

## Signing in again

The banner's **Sign in** opens the sign-in dialog and starts signing in. So does **Sign in** in Claude Code's details, which is there while Claude Code needs a sign-in, with the banner dismissed too. [Signing in](../getting-started/signing-in.md) walks through it, and [Signing in](../troubleshooting/signing-in.md) in Troubleshooting covers when it fails.

## The Default account

Once you add an [API-key account](api-key-accounts.md), this sign-in is called **Default**. Tabs run under it unless their folder group or the tab picks another account, and the header's plan meters are its plan's.

The sign-in banner and the messages held while signed out are about Default. A tab on an API-key account has its own key, and doesn't use them.

## See also

- [API-key accounts](api-key-accounts.md) for keys you add yourself.
- [A tour of the window](../getting-started/a-tour-of-the-window.md) for the rest of the header.
