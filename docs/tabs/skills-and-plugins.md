---
title: Skills and plugins
parent: Tabs and sessions
nav_order: 15
summary: "See the skills a session reports, attach local folders to an agent's tabs and manage its plugins."
agents: [claude-code, codex, copilot]
---

# Skills and plugins

{% include unreleased.html %}

A skill gives an agent instructions for a particular job. If you already use skills in a terminal, the same agent can find them in Deventry. You don't need to attach them again. The agent matters, not the model: a GitHub Copilot tab using a Claude model still uses Copilot's skills.

{% include shot.html name="guide/tabs/skills" alt="The Skills window for a Codex tab. The project's check-imports skill is enabled, with its description and file path under its name." %}

## Check a session

Choose **Skills** on the strip at the right, or **Show skills** in the [command palette](the-command-palette.md). The window follows the focused session. Its icon appears once the agent is running and can report skills, even if the list is empty. A restored Claude Code tab may not start the agent until your first message.

Skills start collapsed here and in Settings. If there's an arrow beside a skill, click its name or the source line under it to see its description and file path, when available. You can select the path to copy it. Click again to hide the details.

**Filter skills** searches names, sources, descriptions and paths, even when the details are hidden. **Refresh** reads the report again without sending a message or changing the session.

| Agent | What the window can tell you |
|---|---|
| GitHub Copilot | Which commands the session offers that match known skills. A skill Copilot uses on its own might not appear. |
| Codex | The skills Codex lists for this folder, whether they're enabled and any problems reading them. |
| Claude Code | The skills Claude Code last reported, usually when a turn started. It may not say where each one came from. |

**Not confirmed** means the agent hasn't said whether the skill is enabled. A partial list, or a session that hasn't reported yet, doesn't mean a missing skill is disabled.

## Attach a folder for future tabs

1. Choose **Manage in Settings**, or open Settings → Agents and choose **GitHub Copilot**, **Codex** or **Claude Code**.
2. Under **Skills & plugins**, choose **View skills and plugins**. Check the agent and project shown. This list includes what Deventry can find on disk, not just the skills the running tab reports.
3. For **Attach skills folder…**, choose the parent of the individual skill folders. For example, if you have `tools/skills/playtest/SKILL.md`, choose `tools/skills`. For **Attach plugin…**, choose the plugin's root instead, such as `tools` if it holds the plugin manifest.
4. Check the path and choose **Confirm** only if you trust the source. Skills can include scripts. A whole plugin can also run hooks, start MCP servers and add agents.

{% include shot.html name="guide/tabs/skills-settings" alt="Claude Code's Skills & plugins section with the project's playtest skill collapsed and, below the divider, the installed level-tools plugin saying Update available: 1.3.0 beside its name, with an Update button." %}

Installed **Plugins** appear below the skill list. Choose **Hide skills and plugins** to close the list without detaching folders or disabling anything.

| Agent | What you can attach | Where to look for project skills |
|---|---|---|
| [GitHub Copilot](https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-skills) | A folder of skills or a Copilot plugin with a `plugin.json` manifest. A skills folder's path can't contain a comma. | `.github/skills`, `.agents/skills` and `.claude/skills` |
| [Codex](https://developers.openai.com/codex/skills/) | A folder of skills, not a whole local plugin. | `.agents/skills` from the working folder up to the repository root |
| [Claude Code](https://code.claude.com/docs/en/skills) | A [plugin](https://code.claude.com/docs/en/plugins) with `.claude-plugin/plugin.json`, not a loose skills folder. | `.claude/skills` |

Project skills are read-only here. Deventry doesn't follow links inside a project, so a skill folder that's a link isn't listed, though the agent may still load it. Selecting another project changes the list, not the folders you've attached. The agent decides what to load, including how it handles [folder trust](../permissions/folder-trust.md) and your organization's rules.

## Apply a change

An attachment applies to every tab of that agent started on this computer from then on, including a conversation you resume. Tabs already running keep their launch settings. **Refresh** doesn't apply a new folder.

In an idle Codex tab, choose **Reload** in **Skills**, or **Reload in** followed by the tab's name in Settings, to rescan with the current folders. This doesn't remove instructions already in the conversation. For Copilot and Claude Code, start a new tab to pick up a changed attachment.

**Detach** stops adding a folder. It doesn't delete anything. If the agent finds the folder on its own, those skills can still appear.

## Enable or disable a skill

Use a skill's **Disable** or **Enable** in Settings when available. For Claude Code, **Disable** hides one of your personal skills in future Deventry tabs. To leave out an attached plugin's skills, detach the plugin. **Enable** removes that restriction and leaves the decision to Claude Code.

Copilot changes a skill by name across projects. Codex changes a personal skill by its file path. Both change the agent's shared settings and ask first. You won't see a switch for every skill: a name can match several sources, or a plugin or your organization can control the skill.

## Install or change a plugin

Installing changes the agent's own profile, including outside Deventry. To use a local folder only in Deventry, attach it instead.

1. In **Skills & plugins**, enter `plugin@marketplace` using a marketplace already set up in that agent. Choose **Install…**. For a plugin already listed, choose its **Update**, **Enable**, **Disable** or **Uninstall**, where offered.
2. Check the plugin, profile and what else will change before choosing **Confirm**. A change affects the whole plugin, including its hooks and tools. Uninstalling may remove saved options or credentials. **Cancel** leaves it alone.

Codex shows cached plugins in Settings so that viewing the list doesn't contact a marketplace. It checks the installation before uninstalling. It doesn't offer an individual plugin update here. If a change couldn't be confirmed, use **Refresh** to check the result before trying again.

## Check for plugin updates

Deventry checks for plugin updates only when you choose **View skills and plugins**. **Refresh** reads the installed list again without checking for updates. To check again, choose **Hide skills and plugins**, then **View skills and plugins**.

While **Checking for updates…** appears under **Plugins**, you can still browse the list. **Update** appears once the check is done, unless the plugin is up to date or wasn't checked.

| Status | What it means |
|---|---|
| **Update available:** and a version | The marketplace offers a newer version. Choose **Update** and confirm to install it. |
| **Up to date** | The marketplace has no newer version, or the agent uses the files directly from a local marketplace folder. |
| **Can't check for updates** | The marketplace couldn't be reached, or the agent didn't provide versions Deventry could compare. You can still choose **Update** to have the agent look. |
| **Not checked** | The plugin or profile wasn't part of the last check. Hide and reopen the list to check it. |

For Claude Code, Deventry asks it to refresh the marketplaces your plugins came from, then reads which version each would install. Nothing is installed until you choose **Update** and confirm. A plugin that Claude Code fetches from its own repository can't be checked.

GitHub Copilot's CLI doesn't include versions in its marketplace listings, so installed copies say **Can't check for updates**. Copilot's `live` plugins use their marketplace folders directly and show **Up to date**.

When Deventry can't check a plugin, you won't know before you confirm whether there's a newer version, or which one you'd get. Afterwards, Deventry says whether the plugin was updated or was already up to date. New tabs use the new version.

## Settings

Settings → Agents → your agent → **Skills & plugins** → **Local sources** starts empty. These choices stay on [this computer](../settings/the-settings-window.md). **Reset to defaults** clears the attachments and local restrictions for that agent. It doesn't undo changes to the agent's own profile.

## See also

- [Tool windows](tool-windows.md) for moving **Skills** or keeping it open.
- [MCP servers](mcp-servers.md) for the tools a server gives Claude Code.
