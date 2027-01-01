using Deventry.Core.Agents;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// A folder of Deventry's for one Antigravity session, which <c>agy</c> is given besides the project's
/// (<c>--add-dir</c>) and reads as it does a project's: Deventry's notes in <c>AGENTS.md</c>
/// (<see cref="AgentLaunch.Instructions"/>) and its hook in <c>.agents/hooks.json</c> (<see cref="AntigravityHooks"/>). So
/// neither changes the project or the user's own configuration. It goes with the session.
/// </summary>
internal sealed class AntigravitySessionFolder : IAsyncDisposable
{
    private const string FolderName = "antigravity-sessions";

    private AntigravitySessionFolder(string path)
    {
        Path = path;
    }

    public string Path { get; }

    /// <summary>Makes a folder of its own under <paramref name="dataDirectory"/>.</summary>
    public static AntigravitySessionFolder Create(string dataDirectory)
    {
        var path = System.IO.Path.Combine(dataDirectory, FolderName, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return new AntigravitySessionFolder(path);
    }

    public Task WriteNotesAsync(string notes, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(System.IO.Path.Combine(Path, "AGENTS.md"), notes, cancellationToken);

    public Task WriteHooksAsync(string json, CancellationToken cancellationToken)
    {
        var agents = Directory.CreateDirectory(System.IO.Path.Combine(Path, ".agents")).FullName;
        return File.WriteAllTextAsync(System.IO.Path.Combine(agents, "hooks.json"), json, cancellationToken);
    }

    /// <summary>
    /// Deletes every session's folder: called once as Deventry starts, when no session of its is running, for the folders
    /// a Deventry that ended without closing them left.
    /// </summary>
    public static void DeleteAll(string dataDirectory) => Delete(System.IO.Path.Combine(dataDirectory, FolderName));

    public ValueTask DisposeAsync()
    {
        // Still open, it goes the next time Deventry starts.
        Delete(Path);
        return ValueTask.CompletedTask;
    }

    private static void Delete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // In use by an agy that outlived its session.
        }
    }
}
