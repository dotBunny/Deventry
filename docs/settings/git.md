---
title: Git
parent: Settings
nav_order: 7
summary: "Settings → Git, the first page under Source control, holds the branch on tab rows, cleaning up worktrees, the git Deventry runs, and what the Files tab shows of git."
---

# Git

Settings → **Git** is the first page under **Source control** in the Settings sidebar, before [Perforce](../project-tools/perforce.md). It gathers what Deventry does with git:

- **Tab rows**: **Show the git branch**, the branch badge on each tab's row. See [Styles and themes](styles-and-themes.md#what-the-tab-rows-show).
- **Worktrees**: removing worktrees no tab works in, and **Clean up now**. See [Worktree tabs](../tabs/worktree-tabs.md).
- **Git**: **Path to Git**, below.
- **Project Files tab**: **New Files tabs show**, which [Agents' changes in the editor](../project-files/agents-changes-in-the-editor.md#what-the-changes-are-against) explains. What the explorer does with ignored files is Settings → Files and diffs → **Ignored files**, since Perforce's P4IGNORE counts too ([The explorer](../project-files/the-explorer.md#the-tree)).

Everything but **Show the git branch** stays on this machine; Settings marks those sections *This computer*.

## Path to Git

Deventry runs git to ask about your repositories: for Changed files and the diff view, worktree tabs and cleaning them up, the `@` list, what the Files tab dims, and a source build's new commits. It also runs it as the git difftool, when that's your [diff tool](../changes/external-diff-tools.md).

By default it runs the first `git` on your `PATH`, as a terminal would. To use another, type its path in **Path to Git** or click **Browse…**. It's used from the next time Deventry runs git.

Under the box, Settings says which git it found and its version, such as *git 2.47.1.windows.2 at C:\Program Files\Git\cmd\git.exe*. When it can't use the one you named, it says why instead: there's no file at that path, it's a folder, or it isn't git.

{% include unreleased.html %}

The path in the box, and the one in that line, show as dots until you click **Show**, so sharing your screen doesn't share your user name. **Hide** covers it again, and it's hidden each time you open the page. See [Paths stay hidden until you ask](the-settings-window.md#paths-stay-hidden-until-you-ask).

The agent's own git commands, which it runs in its Bash tool, use the git Claude Code finds, whatever this says.

## See also

- [Every setting](every-setting.md#git)
- [The Settings window](the-settings-window.md)
