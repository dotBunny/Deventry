using Deventry.Core.Files;
using Deventry.Core.Git;
using Deventry.Core.Settings;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Deventry.App.ViewModels;

/// <summary>
/// Worktree tabs (DESIGN.md §4, "Worktree tabs"): a tab whose Claude Code works in a git worktree of its own, so its
/// edits don't meet those of the other tabs in the folder, and removing the worktree once its last tab closes.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>
    /// <b>New tab in a worktree</b>: a tab in the group's folder whose Claude Code starts with <c>--worktree</c> and a
    /// name Deventry picks, so a restart before its first turn opens the same worktree rather than another.
    /// </summary>
    [RelayCommand]
    private Task NewWorktreeTabAsync(TabGroupViewModel? group) =>
        group is null ? Task.CompletedTask : OpenWorktreeTabAsync(group.Folder);

    /// <summary>Opens a new tab that works in a new worktree of <paramref name="folder"/>'s repository, and selects it.</summary>
    /// <param name="opened">Runs on the new tab before it's selected and started, such as making it a sub-thread.</param>
    /// <param name="named">The worktree's name, such as a ticket's <c>issue-142</c>; <c>-2</c> and on are added when it's taken. Two words Deventry picks without it.</param>
    /// <param name="overrides">The tab's own model, effort and mode, set before it's made, which reads them.</param>
    /// <param name="select">Select the new tab; false leaves the tab the user is in selected, unless none is.</param>
    public async Task OpenWorktreeTabAsync(string folder, Action<TabViewModel>? opened = null, string? named = null, TabOverrides? overrides = null, bool select = true)
    {
        if (!_services.Settings.Agents.ClaudeCode)
        {
            Notify("Claude Code is disabled", "Enable Claude Code in Settings → Agents → All agents to start a worktree session.");
            return;
        }
        if (!Directory.Exists(folder))
        {
            return;
        }
        var main = FolderHistory.Normalize(folder);
        var root = await _services.Git.GetRepositoryRootAsync(main);
        if (root is null)
        {
            Notify($"{Path.GetFileName(main)} isn't in a git repository", "A worktree is a second checkout of a git repository, so a folder outside one can't have one.");
            return;
        }
        // Not one a folder, another tab or a branch left behind already has: Claude Code would meet that branch.
        var branches = await new GitWorktrees(_services.Git).BranchesAsync(root);
        bool Taken(string candidate) => Directory.Exists(GitWorktrees.PathFor(root, candidate)) || AllTabs.Any(t => t.State.NewWorktree == candidate)
            || branches.Contains(GitWorktrees.BranchPrefix + candidate);
        var name = named is { Length: > 0 }
            ? Enumerable.Range(1, 99).Select(n => n == 1 ? named : $"{named}-{n}").FirstOrDefault(c => !Taken(c)) ?? GitWorktrees.NewName(_services.Random, Taken)
            : GitWorktrees.NewName(_services.Random, Taken);
        FolderHistory.Touch(_services.State, main, _services.Time.GetUtcNow(), _services.Settings.NewTabs.RecentFolderLimit);
        var state = new TabState
        {
            Folder = main,
            WorktreeOf = main,
            NewWorktree = name,
            SyncToLibrary = _services.Settings.Sessions.SyncNewTabs,
            RemoteControl = _services.Settings.ClaudeCode.ConnectNewTabsToClaudeApp,
            Overrides = overrides ?? new(),
        };
        var tab = new TabViewModel(_services, this, state, isRestored: false);
        AddTab(tab);
        opened?.Invoke(tab);
        if (select || Selected is null && InAgentFilter(tab))
        {
            SelectedTab = tab;
        }
        SaveTabs();
        await tab.EnsureStartedAsync();
    }

    /// <summary>
    /// An open tab works in <paramref name="path"/>, or will: a copy made before the first turn starts Claude Code with
    /// the same <c>--worktree</c> name, while its folder is still the main checkout. Matched with symbolic links followed:
    /// Claude Code reports a worktree tab's folder by its real path, and another tab names it as it was opened.
    /// </summary>
    private bool IsWorktreeInUse(string main, string root, string path) => AllTabs.Any(t =>
        RealPath.Same(t.Folder, path)
        || t.State is { NewWorktree: { } pending, WorktreeOf: { } of } && RealPath.Same(of, main)
           && RealPath.Same(GitWorktrees.PathFor(root, pending), path));

    private ILogger WorktreesLog => field ??= _services.Loggers.CreateLogger("Worktrees");

    /// <summary>The selected tab's group folder can have worktrees: the palette offers one.</summary>
    private bool CanOpenWorktreeTab(TabViewModel? tab) => tab is not null && GroupOf(tab) is { CanMakeWorktrees: true };

    /// <summary>
    /// Tabs closed: for each worktree no open tab still works in, asks whether to remove it. One with nothing of its
    /// own is offered for removal; one holding changes or commits is kept unless the user says to discard them. When
    /// several closed at once, only those with nothing of their own are offered, and the rest are kept.
    /// </summary>
    internal async Task OfferToRemoveWorktreesAsync(IReadOnlyList<TabState> closed)
    {
        var found = new List<(string Main, GitWorktree Worktree, GitWorktreeWork? Work)>();
        foreach (var state in closed)
        {
            if (state.WorktreeOf is not { } main)
            {
                continue;
            }
            // Why a worktree isn't offered, or what's in one that is: the log is where it's said.
            if (!Directory.Exists(main) || await _services.Git.GetRepositoryRootAsync(main) is not { } root)
            {
                WorktreesLog.LogDebug("No worktree offer for {Folder}: its main checkout {Main} isn't a repository now.", state.Folder, main);
                continue;
            }
            var path = state.NewWorktree is { } name ? GitWorktrees.PathFor(root, name) : state.Folder;
            if (!Directory.Exists(path) || found.Any(f => RealPath.Same(f.Worktree.Path, path)) || IsWorktreeInUse(main, root, path))
            {
                WorktreesLog.LogDebug("No worktree offer for {Path}: {Why}.", path,
                    !Directory.Exists(path) ? "it isn't there" : IsWorktreeInUse(main, root, path) ? "an open tab works in it" : "it's offered already");
                continue;
            }
            var worktrees = new GitWorktrees(_services.Git);
            if (await worktrees.FindAsync(main, path) is not { } worktree)
            {
                WorktreesLog.LogDebug("No worktree offer for {Path}: git doesn't list it as a worktree of {Main}.", path, main);
                continue;
            }
            var work = await worktrees.InspectAsync(worktree);
            WorktreesLog.LogDebug("Worktree {Path} holds {Work}.", path, work is null ? "what git couldn't count"
                : $"changes: {work.HasChanges}, commits of its own: {work.OwnCommits}, ignored files: {work.HasIgnoredFiles}");
            found.Add((main, worktree, work));
        }
        if (found.Count == 1)
        {
            OfferToRemove(found[0].Main, found[0].Worktree, found[0].Work);
        }
        else if (found.Count > 1)
        {
            OfferToRemoveEmpty(found);
        }
    }

    private void OfferToRemove(string main, GitWorktree worktree, GitWorktreeWork? work)
    {
        var name = Path.GetFileName(worktree.Path);
        var branch = worktree.Branch is { } b ? $" Its branch {b} goes too." : "";
        if (work is { IsEmpty: true })
        {
            var lost = work.HasIgnoredFiles
                ? ", but files git ignores there, such as build output or a local .env, go with it"
                : ", so nothing is lost";
            Confirmation = new ConfirmationViewModel($"Remove the worktree {name}?",
                $"The tab you closed worked in it. It has no changes and no commits of its own{lost}.{branch}",
                "Remove", () => RemoveWorktreeAsync(main, worktree, discard: false, work), () => Confirmation = null, cancelText: "Keep");
            return;
        }
        Confirmation = new ConfirmationViewModel($"Keep the worktree {name}?",
            $"The tab you closed worked in it, and it has {WorkText(work)}. Keep it to carry on there from History, or remove it with that work.",
            "Keep", () => Task.CompletedTask, () => Confirmation = null,
            "Remove and discard", () => RemoveWorktreeAsync(main, worktree, discard: true, work), cancelText: null);
    }

    private void OfferToRemoveEmpty(List<(string Main, GitWorktree Worktree, GitWorktreeWork? Work)> found)
    {
        var empty = found.Where(f => f.Work is { IsEmpty: true }).ToList();
        if (empty.Count == 0)
        {
            return;
        }
        var kept = found.Count - empty.Count;
        var names = string.Join(", ", empty.Select(f => Path.GetFileName(f.Worktree.Path)));
        var lost = empty.Any(f => f.Work is { HasIgnoredFiles: true })
            ? ". Files git ignores in them, such as build output or a local .env, go too."
            : ", so nothing is lost.";
        Confirmation = new ConfirmationViewModel($"Remove the worktrees those tabs worked in?",
            $"{names} {(empty.Count == 1 ? "has" : "have")} no changes and no commits of {(empty.Count == 1 ? "its" : "their")} own{lost}"
            + (kept == 0 ? "" : $" {(kept == 1 ? "One more holds" : $"{kept} more hold")} work, and {(kept == 1 ? "stays" : "stay")}."),
            empty.Count == 1 ? "Remove it" : $"Remove {empty.Count}",
            async () =>
            {
                foreach (var (main, worktree, work) in empty)
                {
                    await RemoveWorktreeAsync(main, worktree, discard: false, work);
                }
            },
            () => Confirmation = null, cancelText: "Keep");
    }

    private static string WorkText(GitWorktreeWork? work) => work switch
    {
        null => "work git couldn't count",
        { HasChanges: true, OwnCommits: > 0 } => $"uncommitted changes and {Commits(work.OwnCommits)} on no other branch",
        { HasChanges: true } => "uncommitted changes",
        _ => $"{Commits(work.OwnCommits)} on no other branch",
    };

    private static string Commits(int count) => count == 1 ? "a commit" : $"{count} commits";

    /// <param name="agreed">What the user was told it holds. The question can wait a long time; if that changed since,
    /// say a commit made from a terminal, it's asked again rather than deleted.</param>
    private async Task RemoveWorktreeAsync(string main, GitWorktree worktree, bool discard, GitWorktreeWork? agreed)
    {
        var worktrees = new GitWorktrees(_services.Git);
        // Gone already, or a tab opened in it since.
        if (await _services.Git.GetRepositoryRootAsync(main) is not { } root || await worktrees.FindAsync(main, worktree.Path) is not { } current
            || IsWorktreeInUse(main, root, current.Path))
        {
            return;
        }
        var work = await worktrees.InspectAsync(current);
        if (work != agreed)
        {
            OfferToRemove(main, current, work);
            return;
        }
        if (await worktrees.RemoveAsync(main, current, discard, work?.OwnCommits ?? 0) is { } error)
        {
            Notify($"Couldn't remove the worktree {Path.GetFileName(worktree.Path)}", error);
        }
    }
}
