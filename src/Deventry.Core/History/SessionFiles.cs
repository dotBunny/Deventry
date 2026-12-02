using Deventry.Core.Library;
using Deventry.Core.Sessions;

namespace Deventry.Core.History;

/// <summary>
/// What deleting a past session takes from this computer (DESIGN.md §9, "Deleting a session"): the files and folders
/// Claude Code or Codex keeps for that one session, found by its id. Never what sessions share: Claude Code's prompt
/// history, auto memory and <c>~/.claude.json</c>, a task list named by <c>CLAUDE_CODE_TASK_LIST_ID</c>, or Codex's index
/// and databases. Copilot deletes its own sessions (<see cref="Auth.CopilotAuth.DeleteSessionAsync"/>).
/// </summary>
public static class SessionFiles
{
    /// <summary>The folders in Claude Code's config folder that hold one folder per session, named by its id.</summary>
    private static readonly string[] ClaudeSessionFolders = ["file-history", "session-env", "image-cache", "uploads", "dev-mods"];

    /// <summary>
    /// Claude Code's files for <paramref name="sessionId"/> that exist: in each project folder under
    /// <paramref name="projectsDirectory"/> and in <paramref name="localSessionsDirectory"/> (Deventry's working copies of
    /// library sessions), the transcript and the copies Claude Code set aside (<c>&lt;id&gt;.*</c>) and the folder of its
    /// subagents and tool results (<c>&lt;id&gt;/</c>); in <paramref name="configDirectory"/>, its file snapshots,
    /// environment, images, uploads, mods, task list and debug logs. None for an id that could name another path.
    /// </summary>
    public static IReadOnlyList<string> Claude(string sessionId, string? projectsDirectory, string? configDirectory, string? localSessionsDirectory)
    {
        if (!SessionLibrary.IsValidId(sessionId))
        {
            return [];
        }
        var found = new List<string>();
        var folders = new List<string>();
        if (projectsDirectory is not null && Directory.Exists(projectsDirectory))
        {
            try
            {
                folders.AddRange(Directory.EnumerateDirectories(projectsDirectory));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The rest still go.
            }
        }
        if (localSessionsDirectory is not null && Directory.Exists(localSessionsDirectory))
        {
            folders.Add(localSessionsDirectory);
        }
        foreach (var folder in folders)
        {
            found.AddRange(Named(folder, sessionId));
            AddFolder(found, Path.Combine(folder, sessionId));
        }
        if (configDirectory is not null)
        {
            foreach (var name in ClaudeSessionFolders)
            {
                AddFolder(found, Path.Combine(configDirectory, name, sessionId));
            }
            AddFolder(found, ClaudeTaskFolder.Folder(configDirectory, sessionId));
            var debug = Path.Combine(configDirectory, "debug");
            if (Directory.Exists(debug))
            {
                found.AddRange(Named(debug, sessionId));
            }
        }
        return found;
    }

    /// <summary>Codex's session files for <paramref name="sessionId"/> under <paramref name="codexHome"/> that exist.</summary>
    public static IReadOnlyList<string> Codex(string sessionId, string? codexHome)
    {
        if (!SessionLibrary.IsValidId(sessionId) || codexHome is null || !Directory.Exists(Path.Combine(codexHome, "sessions")))
        {
            return [];
        }
        try
        {
            // Checked by name, as Windows' patterns also match short names.
            return [.. Directory.EnumerateFiles(Path.Combine(codexHome, "sessions"), $"rollout-*-{sessionId}.jsonl", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f) is var name
                    && name.StartsWith("rollout-", StringComparison.OrdinalIgnoreCase)
                    && name.EndsWith($"-{sessionId}.jsonl", StringComparison.OrdinalIgnoreCase))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The files in <paramref name="folder"/> named <c>&lt;id&gt;.*</c>: checked by name, as Windows' patterns also match short names.</summary>
    private static IEnumerable<string> Named(string folder, string sessionId)
    {
        try
        {
            return [.. Directory.EnumerateFiles(folder, sessionId + ".*")
                .Where(f => Path.GetFileName(f).StartsWith(sessionId + ".", StringComparison.OrdinalIgnoreCase))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void AddFolder(List<string> found, string folder)
    {
        if (Directory.Exists(folder))
        {
            found.Add(folder);
        }
    }
}
