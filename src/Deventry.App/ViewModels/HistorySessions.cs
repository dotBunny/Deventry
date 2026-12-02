using Deventry.App.Services;
using Deventry.Core;
using Deventry.Core.Agents;
using Deventry.Core.Git;
using Deventry.Core.History;
using Deventry.Core.Library;
using Deventry.Core.Settings;

namespace Deventry.App.ViewModels;

/// <summary>
/// The past sessions History and the sidebar share: read the agents' local stores and merge them with the session
/// library's records off the UI thread (DESIGN.md §9, "History").
/// </summary>
internal static class HistorySessions
{
    /// <summary>
    /// Reads every session, newest first. With <paramref name="found"/>, each of Claude Code's own is handed over on the
    /// reading thread as the scan finds it, so a list can show them before the rest is read.
    /// </summary>
    /// <param name="open">The sessions open in tabs, which the entries say.</param>
    public static async Task<IReadOnlyList<HistoryEntry>> ReadAsync(AppServices services, HashSet<string> open, Action<HistoryEntry>? found = null)
    {
        var library = services.Library;
        var index = library.History;
        var context = new EntryContext(library.MachineName, services.Time.GetUtcNow(), open,
            // A copy: the list is built off the UI thread, which owns the state.
            new Dictionary<string, SessionMark>(services.State.SessionMarks));
        var sessionLibrary = library.Library;
        var enabled = AgentsService.Enabled(services.Settings).Select(a => a.Kind).ToHashSet(StringComparer.Ordinal);
        var codexHome = enabled.Contains(AgentKinds.Codex) ? services.CodexHome : null;
        var copilotHome = services.Demo is null && enabled.Contains(AgentKinds.Copilot) ? services.CopilotHome : null;
        return await Task.Run(async () =>
        {
            // Before the scan: the records name the sessions it finds, and say when another machine used one since.
            var stored = ListLibrary(sessionLibrary).Where(e => enabled.Contains(e.Record.Agent ?? AgentKinds.ClaudeCode)).ToArray();
            var records = Records(stored);
            Action<SessionSummary>? each = found is null
                ? null
                : summary => found(LocalEntry(summary, LibraryRecord(summary, records), context));
            var claude = index is null || !enabled.Contains(AgentKinds.ClaudeCode) ? [] : await index.ScanAsync(each).ConfigureAwait(false);
            // Codex's sessions too, from its own folder (DESIGN.md §18, "Codex, a second agent").
            var codex = codexHome is null ? [] : CodexHistory.Scan(codexHome);
            foreach (var summary in codex)
            {
                each?.Invoke(summary);
            }
            var environment = copilotHome is null ? null : await services.UserEnvironment.GetAsync().ConfigureAwait(false);
            var home = environment?.GetValueOrDefault("COPILOT_HOME") is { Length: > 0 } configured ? configured : copilotHome;
            var copilot = home is null ? [] : services.CopilotHistory.Scan(home);
            foreach (var summary in copilot)
            {
                each?.Invoke(summary);
            }
            IReadOnlyList<SessionSummary> local = [.. claude, .. codex, .. copilot];
            // Sessions only in the library are summarized from its copies, cached as Claude Code's own are.
            var localIds = LibrarySessionIds(local);
            var libraryOnly = stored.Where(e => e.IsConflictCopy || !localIds.Contains(e.Record.SessionId)).ToArray();
            var claudeOnly = libraryOnly.Where(e => e.Record.Agent is null).Select(e => e.TranscriptPath).ToArray();
            IReadOnlyDictionary<string, SessionSummary?> claudeSummaries = index is null
                ? claudeOnly.ToDictionary(p => p, HistoryIndex.ReadSummary, StringComparer.Ordinal)
                : await index.SummarizeAsync(claudeOnly).ConfigureAwait(false);
            // A Codex session's copy is its session file, read as Codex's own are.
            var summaries = new Dictionary<string, SessionSummary?>(claudeSummaries, StringComparer.Ordinal);
            foreach (var entry in libraryOnly.Where(e => e.Record.Agent == AgentKinds.Codex))
            {
                summaries[entry.TranscriptPath] = CodexHistory.Read(entry.TranscriptPath);
            }
            return (IReadOnlyList<HistoryEntry>)Merge(local, stored, records, summaries, context);
        });
    }

    /// <summary>
    /// Claude Code's projects (DESIGN.md §4, "Claude Code's projects"): the sessions History lists, by project, newest
    /// first, for the projects whose folders are still here. Each folder is checked once, off the UI thread, as a network
    /// drive that's gone can take seconds to say so; the sidebar lays its groups out from the result without touching the disk.
    /// </summary>
    /// <param name="open">The sessions open in tabs, which the entries say.</param>
    public static async Task<IReadOnlyDictionary<string, HistoryEntry[]>> ReadProjectsAsync(AppServices services, HashSet<string> open)
    {
        var sessions = await ReadAsync(services, open);
        return await Task.Run(() => Projects(sessions, Directory.Exists));
    }

    /// <summary>The sessions by project, newest first, leaving out conflict copies and the projects whose folder <paramref name="exists"/> says is gone.</summary>
    internal static IReadOnlyDictionary<string, HistoryEntry[]> Projects(IEnumerable<HistoryEntry> sessions, Func<string, bool> exists)
    {
        var projects = new Dictionary<string, HistoryEntry[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in sessions.Where(e => e.ProjectFolder is not null && !e.IsConflictCopy).GroupBy(e => e.ProjectKey, StringComparer.OrdinalIgnoreCase))
        {
            var entries = project.OrderByDescending(e => e.LastActivity).ToArray();
            if (exists(entries[0].ProjectFolder!))
            {
                projects[project.Key] = entries;
            }
        }
        return projects;
    }

    /// <summary>The project a folder is in: the folder itself, or for a worktree Claude Code made, its main checkout; normalized.</summary>
    public static string ProjectKey(string? folder) =>
        folder is null ? "" : FolderHistory.Normalize(GitWorktrees.MainCheckoutOf(folder) ?? folder);

    public static string ProjectLabel(string? folder) => folder is null ? "Unknown folder" : Formats.FolderName(folder);

    internal static IReadOnlyList<LibraryEntry> ListLibrary(SessionLibrary library)
    {
        try
        {
            return library.List();
        }
        catch (Exception)
        {
            return [];
        }
    }


    // Copilot sessions are local only. An id from its store must never claim another agent's library record.
    private static LibraryEntry? LibraryRecord(SessionSummary summary, Dictionary<string, LibraryEntry> records) =>
        summary.Agent == AgentKinds.Copilot ? null : records.GetValueOrDefault(summary.SessionId);

    private static HashSet<string> LibrarySessionIds(IReadOnlyList<SessionSummary> sessions) =>
        sessions.Where(s => s.Agent != AgentKinds.Copilot).Select(s => s.SessionId).ToHashSet(StringComparer.Ordinal);

    internal static List<HistoryEntry> Merge(IReadOnlyList<SessionSummary> local, IReadOnlyList<LibraryEntry> stored, Dictionary<string, LibraryEntry> records,
        IReadOnlyDictionary<string, SessionSummary?> librarySummaries, EntryContext context)
    {
        var entries = local.Select(s => LocalEntry(s, LibraryRecord(s, records), context)).ToList();
        var seen = LibrarySessionIds(local);
        foreach (var libraryEntry in stored)
        {
            if (!libraryEntry.IsConflictCopy && seen.Contains(libraryEntry.Record.SessionId))
            {
                continue;
            }
            entries.Add(LibraryOnlyEntry(libraryEntry, librarySummaries.GetValueOrDefault(libraryEntry.TranscriptPath), context));
        }
        return entries.OrderByDescending(e => e.LastActivity).ToList();
    }

    /// <summary>What a load's entries are made with.</summary>
    internal sealed record EntryContext(string Machine, DateTimeOffset Now, HashSet<string> Open, Dictionary<string, SessionMark> Marks);

    /// <summary>The library's entries by session id, leaving out conflict copies.</summary>
    internal static Dictionary<string, LibraryEntry> Records(IReadOnlyList<LibraryEntry> stored) =>
        stored.Where(e => !e.IsConflictCopy).GroupBy(e => e.Record.SessionId).ToDictionary(g => g.Key, g => g.First());

    /// <summary>A session in Claude Code's storage on this machine, with its library entry if it has one.</summary>
    internal static HistoryEntry LocalEntry(SessionSummary summary, LibraryEntry? libraryEntry, EntryContext context)
    {
        var record = libraryEntry?.Record;
        var lastUsedElsewhere = record is not null && record.Machine != context.Machine && record.LastUsed > summary.LastActivity;
        return Entry(summary.SessionId, record?.Name ?? summary.Title, summary.FirstPrompt ?? record?.FirstPrompt, summary.Folder ?? record?.Folder,
            lastUsedElsewhere ? record!.Machine : context.Machine, lastUsedElsewhere ? record!.LastUsed : summary.LastActivity,
            summary.MessageCount, summary.GitBranch, summary.TranscriptPath, record, libraryEntry?.TranscriptPath, isConflict: false, label: null,
            context, continuedElsewhere: lastUsedElsewhere, prompts: summary.Prompts, librarySize: libraryEntry?.Size, agent: summary.Agent);
    }

    /// <summary>A session only in the library, from another machine (or older than Claude Code's own cleanup).</summary>
    internal static HistoryEntry LibraryOnlyEntry(LibraryEntry libraryEntry, SessionSummary? summary, EntryContext context)
    {
        var record = libraryEntry.Record;
        var title = record.Name ?? summary?.Title ?? summary?.FirstPrompt ?? "Untitled session";
        return Entry(record.SessionId, libraryEntry.IsConflictCopy ? $"{title} ({libraryEntry.ConflictLabel})" : title,
            summary?.FirstPrompt ?? record.FirstPrompt, record.Folder, record.Machine, record.LastUsed,
            summary?.MessageCount ?? 0, record.Project?.Branch, localTranscript: null, record, libraryEntry.TranscriptPath,
            libraryEntry.IsConflictCopy, libraryEntry.ConflictLabel, context, prompts: summary?.Prompts, librarySize: libraryEntry.Size, agent: record.Agent);
    }

    /// <param name="librarySize">What the session takes in the session library, for one that's there (DESIGN.md §9, "History").</param>
    internal static HistoryEntry Entry(string id, string? title, string? prompt, string? folder, string lastMachine, DateTimeOffset last, int messages, string? branch,
        string? localTranscript, SessionRecord? record, string? libraryTranscript, bool isConflict, string? label, EntryContext context,
        bool continuedElsewhere = false, string? prompts = null, long? librarySize = null, string? agent = null)
    {
        var who = lastMachine == context.Machine ? "This machine" : lastMachine;
        // Every session names its agent, Claude Code's too (DESIGN.md §18, "Codex, a second agent").
        var details = new List<string> { Services.AgentsService.Find(agent).Name, who, Formats.Ago(context.Now - last) };
        if (messages > 0)
        {
            details.Add($"{messages} message{(messages == 1 ? "" : "s")}");
        }
        // A worktree Claude Code made is listed under its repository, so it says which; its own branch goes without saying.
        var worktree = folder is not null && GitWorktrees.MainCheckoutOf(folder) is not null ? Formats.FolderName(folder) : null;
        if (branch is not null && (worktree is null || branch != GitWorktrees.BranchPrefix + worktree))
        {
            details.Add(branch);
        }
        if (worktree is not null)
        {
            details.Add($"worktree {worktree}");
        }
        if (librarySize is { } size)
        {
            details.Add($"{Formats.Size(size)} in the library");
        }
        if (context.Open.Contains(id))
        {
            details.Add("open in a tab");
        }
        return new HistoryEntry
        {
            Agent = agent,
            SessionId = id,
            Title = title is { Length: > 0 } ? title : prompt ?? "Untitled session",
            FirstPrompt = prompt,
            Prompts = prompts,
            Folder = folder,
            ProjectFolder = folder is null ? null : GitWorktrees.MainCheckoutOf(folder) ?? folder,
            ProjectKey = ProjectKey(folder),
            Machine = who,
            LastActivity = last,
            MessageCount = messages,
            Branch = branch,
            LocalTranscript = localTranscript,
            ContinuedElsewhere = continuedElsewhere,
            Record = record,
            LibraryTranscript = libraryTranscript,
            IsConflictCopy = isConflict,
            ConflictLabel = label,
            IsOpen = context.Open.Contains(id),
            MarkKey = TabMarks.ForSession(record, context.Marks.GetValueOrDefault(id)),
            Details = string.Join(" · ", details),
        };
    }
}
