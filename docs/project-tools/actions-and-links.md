---
title: Actions and links
parent: Project tools
nav_order: 6
summary: "A folder's own commands and web links in the project's menu: run the tests, start a server, open the issue board."
---

# Actions and links

Any folder can have commands and web links of its own in the [project's menu](using-project-tools.md): run the tests, start a server, open the issue board, open a pull request for the current branch. They're kept in two files in the tab's folder:

- `deventry.json` is shared. You commit it with the project, so everyone who works on it gets the same actions and links.
- `deventry.local.json` is yours. Put it in `.gitignore`. Its entries come after the shared file's.

You can write the files by hand, which [Reference](../reference/deventry-json.md) describes, or add entries from the app.

## Add an action

1. Open the project's settings, with **Project settings…** in its group's or a tab's menu, and go to **Actions**. Choose the file the action goes in, **Just me (deventry.local.json)** or **Shared with the project (deventry.json)**, and then **Add…**.
2. Fill in **Name** and **Command**. The command runs through your shell: `cmd.exe` on Windows, and your `$SHELL` (or `/bin/sh`) on macOS and Linux.
3. Set **Working folder** if the command shouldn't run in the tab's folder. It's relative to that folder.
4. Optionally, set **Only show when this exists** to a file or folder, relative to the tab's folder, such as the build the action runs. The action shows only while it exists. **Browse…** picks one, and several are separated by semicolons.
5. Choose **Run with output**, which makes a run under the tab in the sidebar, with its log, **Stop** and a notification when it ends, or **Launch and forget**, for programs that keep running on their own.
6. Optionally, tick **Also run it in each new worktree a worktree tab makes** ([below](#setting-up-each-new-worktree)).
7. Optionally, give it a **Group** and an **Icon** ([below](#groups-and-icons)), and then **Save**.

The action appears in the project's menu in **Actions**, under **Folder**, or under its group there. Hovering it shows its whole command.

{: .warning }
Actions run when you click them, without asking, whichever file they're in. A project from someone else can put any command behind a friendly name in `deventry.json`, so hover an action to read its command before the first click. Nothing from these files runs by itself, except actions marked to run in each new worktree, and the shared file's only in a folder you trust ([Folder trust](../permissions/folder-trust.md)).

## Add a link

1. In the project's settings, go to **Links** and choose **Add…**.
2. Type the **Name**, which can be empty (the menu then shows the address), and the **Address**.
3. Optionally, give it a **Group** and an **Icon** ([below](#groups-and-icons)).
4. Choose which file it goes in, **Just me (deventry.local.json)**, the default, or **Shared with the project (deventry.json)**, and **Save**.

Links show in **Links** in the project's menu, under **Folder**, the shared file's first, or under their group there, each with an arrow out of a box unless you gave it another icon. Hovering one shows the address it opens, and a click opens it in your browser.

- Only `https`, `http` and `mailto` links open. Anything else, such as a `file:` address, shows greyed out with the reason, and never opens.
- An address can use placeholders, filled in from the selected tab and escaped for a web address: `{branch}` (the git branch), `{changelist}` (the Perforce changelist the agent is working in) and `{folderName}` (the tab's folder name). A link whose placeholder can't be filled right now is greyed out and says why, for example "No git branch." For example, `https://github.com/org/repo/compare/{branch}?expand=1` opens a pull request for the tab's branch.

## Groups and icons

Your actions and links are in two submenus of the project's menu, **Actions** and **Links**, under **Folder**. Point at one, or click it, and it opens beside the menu. Give actions a **Group** to put them in a section of **Actions** under that name: a *Deploy* group can hold your deploy actions together. Those without a group come first, then each group, in the order it first appears, and actions with the same group share its section whatever the case of its name. Links have groups of their own in **Links** the same way. A group is yours alone: one called *Build* is a section of **Actions**, apart from the project's own **Build**. **Group** offers the groups you've used already.

**Icon** picks the icon before it in the menu, from Deventry's own, each shown beside its name: `play`, `build`, `test`, `terminal` and so on. Without one, an action's icon follows how it runs (a terminal's prompt for **Run with output**, a play triangle for **Launch and forget**), and a link's is an arrow out of a box.

In the files, they're `group` and `icon` ([Reference](../reference/deventry-json.md)).

## Edit them in the project's settings

The project's [settings](../settings/project-settings.md), from **Project settings…** in its group's or a tab's menu, have **Actions** and **Links** pages.

- **Actions**: choose which file to work on, then use **Add…**, **Edit…**, **Remove**, **Move up**, **Move down** and **Open file**, which opens the file in your editor for anything the page doesn't cover. Entries for other operating systems are listed and marked "only on …", entries with a file they wait for are marked "only when … exists", and entries for new worktrees are marked "runs in each new worktree". An entry that can't be read is listed with its reason, and can only be removed.
- **Links**: the links of both files in the order the menu shows them, each with its address and its file. **Add…**, **Edit…**, **Remove**, **Move up** and **Move down** work as for actions, and a link moves within its own file. A link the menu won't open is listed with the reason.

Each change is saved as you make it, and every tab in the folder reads the files again at once. Saving rewrites the file: it keeps your other keys and each entry's other fields, but **comments in the file are dropped**. A file that isn't valid JSON is never rewritten. The page shows the reason, and you fix the file by hand first.

## When Deventry reads the files again

Deventry doesn't watch the files. It reads them again when you select the tab, when Deventry comes to the front, when a turn ends (the agent may have edited them), when the project's menu opens, and after the project's settings save. **Refresh** in the menu does it on demand. An entry it can't use is skipped with a reason, which the menu and the Project page show, such as "deventry.json: actions[2] has no command, so it was skipped."

## Setting up each new worktree

A new worktree is a fresh checkout: no installed packages, and none of the files git ignores, such as a local `.env`. Actions marked to run in each new worktree set it up.

- **When.** Once Claude Code has made the worktree for a [worktree tab](../tabs/worktree-tabs.md), not when a tab opens a worktree that was already there.
- **Which.** Those in `deventry.local.json` always run. Those in `deventry.json` run only while the main checkout is trusted. Otherwise a note names them and says they can be run from the project's menu.
- **How.** They run in the new worktree, with the variables `DEVENTRY_WORKTREE` and `DEVENTRY_MAIN_CHECKOUT` in their environment, so a command can copy a file from the main checkout: `copy "%DEVENTRY_MAIN_CHECKOUT%\.env" .env` on Windows, `cp "$DEVENTRY_MAIN_CHECKOUT/.env" .` elsewhere. A note says *"Setting up the new worktree: Install packages, Copy .env."* Launch actions start at once. Output actions run as jobs, one after another, each only once the one before it succeeded.

They stay in the project's menu, to run again by hand.

## See also

- [Project tools](using-project-tools.md) for the project's icon, runs and the Project page.
- [`deventry.json`](../reference/deventry-json.md) for the files' format.
- [Worktree tabs](../tabs/worktree-tabs.md).
