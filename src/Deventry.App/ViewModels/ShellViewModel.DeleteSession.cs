using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Copilot;
using Deventry.Core.Files;
using Deventry.Core.History;
using Deventry.Core.Library;
using Deventry.Core.ProjectFiles;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>
/// <b>Delete session…</b> on a tab's, a past session's or History's menu (DESIGN.md §9, "Deleting a session"): the
/// conversation goes from its agent's own storage on this computer, and from the session library. <b>Close</b> and
/// <b>Remove from the sidebar</b> only take it out of Deventry's sight.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>The tip on each <b>Delete session…</b>, which says how it differs from closing.</summary>
    public const string DeleteSessionTip = "Deletes the conversation from its agent's own storage on this computer, not only from Deventry";

    /// <summary>A session to delete: its agent, its tab if it's open in one, and for a conflict copy, that copy's file alone.</summary>
    private sealed record SessionToDelete(string SessionId, string AgentKind, string Title, TabViewModel? Tab, int? ProcessId, string? ConflictCopy);

    [RelayCommand]
    private Task DeleteTabSessionAsync(TabViewModel? tab) =>
        tab?.State.SessionId is { } id
            ? AskToDeleteAsync(new SessionToDelete(id, tab.Agent.Kind, tab.DisplayName, tab, tab.SessionProcessId, null))
            : Task.CompletedTask;

    [RelayCommand]
    private Task DeletePastSessionAsync(PastSessionRow? row) => row is null ? Task.CompletedTask : DeleteSessionAsync(row.Entry);

    /// <summary>A session History or the sidebar lists, open in a tab or not.</summary>
    internal Task DeleteSessionAsync(HistoryEntry entry)
    {
        if (entry.IsConflictCopy)
        {
            return AskToDeleteAsync(new SessionToDelete(entry.SessionId, AgentsService.Find(entry.Agent).Kind, entry.Title, null, null, entry.LibraryTranscript));
        }
        var tab = AllTabs.FirstOrDefault(t => t.State.SessionId == entry.SessionId);
        return AskToDeleteAsync(new SessionToDelete(entry.SessionId, AgentsService.Find(entry.Agent).Kind, entry.Title, tab, tab?.SessionProcessId, null));
    }

    /// <summary>Refuses a session open somewhere Deventry can't close it; otherwise asks first, saying what goes and where to.</summary>
    private async Task AskToDeleteAsync(SessionToDelete session)
    {
        var trash = _services.Trash.Name;
        if (session.ConflictCopy is { } copy)
        {
            Confirm($"Delete this conflict copy of \"{session.Title}\"?",
                $"It goes to {trash}, for every computer that shares the session library. The session itself stays.",
                "Delete", () => DeleteFilesAsync(session, [copy]));
            return;
        }
        var (inUse, inLibrary) = await Task.Run(() => (InUse(session), LibraryFolder(session.SessionId) is { } folder && Directory.Exists(folder)));
        if (inUse is not null)
        {
            Notify($"\"{session.Title}\" is still open", inUse);
            return;
        }
        var agent = AgentsService.Find(session.AgentKind);
        var message = session.AgentKind == AgentKinds.Copilot
            ? $"{agent.Name} deletes it from this computer for good: its conversation, plan, checkpoints and files. A copy synced to GitHub stays."
            : $"Its conversation, and everything {agent.Name} keeps for it on this computer, go to {trash}.";
        if (inLibrary)
        {
            message += " Its copy in the session library goes too, for every computer that shares it.";
        }
        if (session.Tab is not null)
        {
            message += " Its tab closes first, stopping anything it's running.";
        }
        Confirm($"Delete \"{session.Title}\"?", message, "Delete", () => DeleteAsync(session));
    }

    /// <summary>
    /// Why it can't be deleted now, or null: Claude Code has it open in another window, or Deventry on another machine
    /// holds its lease. Reads files, so not on the UI thread.
    /// </summary>
    private string? InUse(SessionToDelete session)
    {
        try
        {
            if (session.AgentKind == AgentKinds.ClaudeCode
                && _services.LiveSessions.ReadNow().FirstOrDefault(s => s.SessionId == session.SessionId && s.Pid != session.ProcessId) is { } live)
            {
                return $"Claude Code has it open in another window (process {live.Pid}). Close it there, then delete it.";
            }
            return LibraryFolder(session.SessionId) is not null && _services.Library.CheckLease(session.SessionId) is LeaseStatus.HeldByOther other
                ? $"It's open in Deventry on {other.Machine}. Close it there, then delete it."
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The session's folder in the library, whether or not it's there; null for an id that couldn't be one.</summary>
    private string? LibraryFolder(string sessionId)
    {
        try
        {
            return _services.Library.Library.GetSessionFolder(sessionId);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The confirmation's <b>Delete</b>: its tab closes, then Copilot deletes its own session, and Claude Code's and
    /// Codex's files go to the trash, with the library's copy.
    /// </summary>
    private async Task DeleteAsync(SessionToDelete session)
    {
        if (session.Tab is { } tab && AllTabs.Contains(tab))
        {
            await RemoveTabAsync(tab);
            try
            {
                // Its last copy to the library, which the folder's deletion mustn't race.
                await tab.LibraryCopy;
            }
            catch (Exception)
            {
                // Going anyway.
            }
        }
        if (session.AgentKind == AgentKinds.Copilot && await DeleteCopilotSessionAsync(session.SessionId) is { } failed)
        {
            Notify($"Couldn't delete \"{session.Title}\"", failed);
            return;
        }
        var paths = await Task.Run(() => FilesOf(session));
        await DeleteFilesAsync(session, paths);
    }

    /// <summary>Has Copilot delete the session (it alone knows its store); what went wrong, or null.</summary>
    private async Task<string?> DeleteCopilotSessionAsync(string sessionId)
    {
        if (_services.CopilotAuth is not { } auth)
        {
            return "GitHub Copilot isn't installed, and only it can delete its sessions.";
        }
        var host = CopilotAccountTypes.Host(_services.Settings.Copilot);
        try
        {
            var result = await Task.Run(() => auth.DeleteSessionAsync(_services.Paths.DataDirectory, sessionId, host));
            return result.Succeeded ? null : result.Text;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or System.Text.Json.JsonException
            or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return $"GitHub Copilot couldn't delete it: {ex.Message}";
        }
    }

    /// <summary>The agent's files for the session on this computer, and its library folder. Reads folders, so not on the UI thread.</summary>
    private List<string> FilesOf(SessionToDelete session)
    {
        var id = session.SessionId;
        List<string> paths = session.AgentKind switch
        {
            AgentKinds.Copilot => [],
            AgentKinds.Codex => [.. SessionFiles.Codex(id, _services.CodexHome)],
            _ => [.. SessionFiles.Claude(id, _services.ProjectsDirectory, _services.ClaudeConfigDirectory, _services.Paths.LocalSessionsDirectory)],
        };
        if (LibraryFolder(id) is { } folder && Directory.Exists(folder))
        {
            // No longer this machine's to hold: the tab's own release may not have run yet.
            _services.Library.Leases.Release(id);
            paths.Add(folder);
        }
        return paths;
    }

    /// <summary>
    /// Moves each to the trash. Where there's none, it asks once more, to delete what's left for good; what couldn't
    /// go is said in one notice.
    /// </summary>
    private async Task DeleteFilesAsync(SessionToDelete session, IReadOnlyList<string> paths)
    {
        var failures = new List<string>();
        var left = new List<string>();
        string? noTrash = null;
        foreach (var path in paths)
        {
            if (noTrash is not null)
            {
                left.Add(path);
                continue;
            }
            var result = await _services.Trash.MoveToTrashAsync(path);
            if (result.Outcome == TrashOutcome.NoTrash)
            {
                noTrash = result.Reason ?? "";
                left.Add(path);
            }
            else if (result.Outcome == TrashOutcome.Failed)
            {
                failures.Add($"Deventry couldn't move {Path.GetFileName(path)} to {_services.Trash.Name}.{ProjectFilesViewModel.Sentence(result.Reason)}");
            }
        }
        if (left.Count == 0)
        {
            Deleted(session, failures);
            return;
        }
        Deleted(session, null);
        Confirm($"Delete \"{session.Title}\" permanently?",
            $"Its files can't go to {_services.Trash.Name}.{ProjectFilesViewModel.Sentence(noTrash)} Delete them permanently? They can't be put back.",
            "Delete permanently", async () =>
            {
                foreach (var path in left)
                {
                    if (await Task.Run(() => DeleteEntry.DeletePermanently(path)) is { } failed)
                    {
                        failures.Add(failed);
                    }
                }
                Deleted(session, failures);
            });
    }

    /// <summary>
    /// What's gone is gone from the sidebar and History. Once all of it went, what this machine remembered of the
    /// session goes too; otherwise the notice says what stayed. Null <paramref name="failures"/> refreshes alone.
    /// </summary>
    private void Deleted(SessionToDelete session, List<string>? failures)
    {
        if (failures is { Count: 0 } && session.ConflictCopy is null)
        {
            var state = _services.State;
            var removed = state.RemovedPastSessions.Remove(session.SessionId);
            removed |= state.SessionMarks.Remove(session.SessionId);
            removed |= state.SessionOrigins.Remove(session.SessionId);
            if (removed)
            {
                _services.SaveState();
            }
        }
        RefreshClaudeProjects();
        History?.RefreshCommand.Execute(null);
        if (failures is { Count: > 0 })
        {
            Notify($"Some of \"{session.Title}\" is still here",
                string.Join(" ", failures.Take(3)) + (failures.Count > 3 ? $" And {failures.Count - 3} more." : ""));
        }
    }
}
