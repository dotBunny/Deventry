using System.Security.Cryptography;
using System.Text;

namespace Deventry.Core.Copilot;

/// <summary>Writes Deventry's per-tab instructions where Copilot CLI can load them without changing the project.</summary>
public static class CopilotInstructions
{
    private const string Folder = "copilot-instructions";

    public static async Task<string> WriteAsync(string dataDirectory, string tabId, string instructions, CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(dataDirectory, Folder, Key(tabId));
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "AGENTS.md"), instructions, cancellationToken).ConfigureAwait(false);
        return directory;
    }

    /// <summary>Deletes the instructions of every tab but <paramref name="tabIds"/>: tabs that weren't restored, and won't be.</summary>
    public static void KeepOnly(string dataDirectory, IEnumerable<string> tabIds)
    {
        var root = Path.Combine(dataDirectory, Folder);
        if (!Directory.Exists(root))
        {
            return;
        }
        var kept = tabIds.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                if (kept.Contains(Path.GetFileName(directory)))
                {
                    continue;
                }
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // In use or locked: it goes the next time.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Key(string tabId) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tabId)));
}
