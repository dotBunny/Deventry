using System.Text;
using System.Text.Json;
using Deventry.Core.Agents;
using Deventry.Core.Files;
using Deventry.Core.Json;
using Deventry.Core.Protocol;
using Microsoft.Extensions.Logging;

namespace Deventry.Core.History;

/// <summary>Local CLI and desktop sessions share COPILOT_HOME/session-state. Only summaries are cached;
/// Copilot replays the actual conversation when asked to load its session.</summary>
public sealed class CopilotHistory(ILogger logger)
{
    private readonly Lock _lock = new();
    private Dictionary<string, Cached> _cache = new(StringComparer.Ordinal);

    private sealed record Cached(long Size, DateTime Written, DateTime? MetadataWritten, SessionSummary? Summary);

    public IReadOnlyList<SessionSummary> Scan(string home)
    {
        var root = Path.Combine(home, "session-state");
        lock (_lock)
        {
            if (!Directory.Exists(root))
            {
                _cache.Clear();
                return [];
            }
            var next = new Dictionary<string, Cached>(StringComparer.Ordinal);
            string[] directories;
            try
            {
                directories = Directory.GetDirectories(root, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Couldn't list Copilot's local sessions.");
                return [];
            }
            foreach (var directory in directories)
            {
                try
                {
                    var file = new FileInfo(Path.Combine(directory, "events.jsonl"));
                    if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                    var metadata = new FileInfo(Path.Combine(directory, "workspace.yaml"));
                    var written = metadata.Exists ? metadata.LastWriteTimeUtc : default;
                    if (!_cache.TryGetValue(directory, out var cached) || cached.Size != file.Length ||
                        cached.Written != file.LastWriteTimeUtc || cached.MetadataWritten != written)
                    {
                        var summary = Read(file, metadata, out var metadataReadable);
                        cached = new Cached(file.Length, file.LastWriteTimeUtc, metadataReadable ? written : null, summary);
                    }
                    next.Add(directory, cached);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogDebug(ex, "Couldn't read a Copilot session; the next scan will try again.");
                }
            }
            _cache = next;
            return [.. next.Values.Select(v => v.Summary).OfType<SessionSummary>().OrderByDescending(s => s.LastActivity)];
        }
    }

    private SessionSummary? Read(FileInfo file, FileInfo metadata, out bool metadataReadable)
    {
        metadataReadable = true;
        string? id = null, folder = null, branch = null, first = null;
        var prompts = new StringBuilder();
        var count = 0;
        using var reader = new StreamReader(SharedFile.OpenRead(file.FullName));
        while (reader.ReadLine() is { } line)
        {
            if (!line.Contains("\"user.message\"", StringComparison.Ordinal) && !line.Contains("\"assistant.message\"", StringComparison.Ordinal)
                && !line.Contains("\"session.start\"", StringComparison.Ordinal) && !line.Contains("\"session.journal_link\"", StringComparison.Ordinal)
                && !line.Contains("\"session.context_changed\"", StringComparison.Ordinal) && !line.Contains("\"session.resume\"", StringComparison.Ordinal))
            {
                continue;
            }
            try
            {
                var entry = JsonTree.ParseObject(line);
                if (entry?.GetObject("data") is not { } data || entry.GetString("agentId") is not null)
                {
                    continue;
                }
                switch (entry.GetString("type"))
                {
                    case "session.start":
                    case "session.journal_link":
                        id ??= data.GetString("sessionId");
                        goto case "session.resume";
                    case "session.resume":
                    case "session.context_changed":
                        var context = data.GetObject("context") ?? data;
                        folder = context.GetString("cwd") ?? folder;
                        branch = context.GetString("branch") ?? branch;
                        break;
                    case "user.message" when data.GetString("content") is { Length: > 0 } text:
                        first ??= HistoryIndex.Preview(text);
                        if (prompts.Length < HistoryIndex.SearchTextLength)
                        {
                            prompts.AppendLine(HistoryIndex.Preview(text, HistoryIndex.SearchPromptLength));
                        }
                        count++;
                        break;
                    case "assistant.message" when data.GetString("content") is { Length: > 0 }:
                        count++;
                        break;
                }
            }
            catch (JsonException)
            {
                // Including an unfinished last line while Copilot is writing.
            }
        }
        if (id is null || id != file.Directory!.Name)
        {
            return null;
        }
        string? name = null, summary = null;
        try
        {
            if (metadata.Exists && (metadata.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                using var workspace = new StreamReader(SharedFile.OpenRead(metadata.FullName));
                while (workspace.ReadLine() is { } line)
                {
                    if (line.StartsWith("name:", StringComparison.Ordinal))
                    {
                        name = Scalar(line[5..]);
                    }
                    else if (line.StartsWith("summary:", StringComparison.Ordinal))
                    {
                        summary = Scalar(line[8..]);
                    }
                    else if (line.StartsWith("cwd:", StringComparison.Ordinal))
                    {
                        folder ??= Scalar(line[4..]);
                    }
                    else if (line.StartsWith("branch:", StringComparison.Ordinal))
                    {
                        branch ??= Scalar(line[7..]);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Couldn't read a Copilot session's workspace metadata; using its journal.");
            metadataReadable = false;
        }
        var title = string.IsNullOrWhiteSpace(name) ? summary : name;
        if (count == 0 && title is null)
        {
            return null;
        }
        var path = folder is not null && Path.IsPathFullyQualified(folder) && folder.IndexOf('\0') < 0 ? folder : null;
        return new SessionSummary(id, file.FullName, path, title, first, count, file.LastWriteTimeUtc, branch, null,
            prompts.ToString(0, Math.Min(prompts.Length, HistoryIndex.SearchTextLength))) { Agent = AgentKinds.Copilot };
    }

    // The CLI writes top-level scalar fields. For other YAML forms, prefer the journal's cwd and first prompt.
    private static string? Scalar(string raw)
    {
        var value = raw.Trim();
        if (value is "" or "null" or "~" || value[0] is '|' or '>' or '&' or '*' or '!' or '#')
        {
            return null;
        }
        if (value[0] == '"')
        {
            try
            {
                return JsonSerializer.Deserialize<string>(value);
            }
            catch (JsonException)
            {
                return null;
            }
        }
        return value[0] == '\'' ? value.Length >= 2 && value[^1] == '\'' ? value[1..^1].Replace("''", "'", StringComparison.Ordinal) : null : value;
    }
}
