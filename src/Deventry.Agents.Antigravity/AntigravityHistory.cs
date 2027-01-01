using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Files;
using Deventry.Core.History;
using Deventry.Core.Json;
using Deventry.Core.Protocol;
using Microsoft.Data.Sqlite;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Antigravity's past sessions for History (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"). Its folder has a
/// database for each conversation (<c>conversations/&lt;id&gt;.db</c>), one that lists them all with their folders
/// (<c>conversation_summaries.db</c>), and each one's transcript, a line for each step
/// (<c>brain/&lt;id&gt;/.system_generated/logs/transcript.jsonl</c>), which is what Deventry reads. None of it is documented:
/// without the list, the sessions are found by their transcripts, with no folder. Only read; <c>agy</c> replays a
/// conversation itself when its session is loaded.
/// </summary>
public static class AntigravityHistory
{
    /// <summary>What the list says of a conversation.</summary>
    private sealed record Listed(string Id, string? Title, string? Preview, string? Folder, DateTimeOffset? LastModified);

    /// <summary>How its transcripts keep its replies, for <b>Search replies too</b>.</summary>
    public static ReplyFormat Replies { get; } = new(
        line => line.Contains("\"PLANNER_RESPONSE\"", StringComparison.Ordinal),
        entry => IsReply(entry) && entry.GetString("content") is { Length: > 0 } text ? [text] : []);

    /// <summary>A conversation's transcript, in Antigravity's folder.</summary>
    public static string TranscriptOf(string home, string id) => Path.Combine(home, "brain", id, ".system_generated", "logs", "transcript.jsonl");

    /// <summary>The conversation a transcript is, by the folder it's in; null for a file that isn't one in <paramref name="home"/>.</summary>
    public static string? IdOf(string home, string transcript) =>
        AgentFolders.IsDirectlyIn(transcript, Path.Combine(home, "brain"), depth: 4)
        && Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(transcript))) is { } folder
        && Path.GetFileName(folder) is var id && Guid.TryParse(id, out _)
        && Path.GetFullPath(transcript) == Path.GetFullPath(TranscriptOf(home, id)) ? id : null;

    /// <summary>Its sessions in <paramref name="home"/>, newest first. A subagent's aren't sessions of their own.</summary>
    public static IReadOnlyList<SessionSummary> Scan(string home, CancellationToken cancellationToken = default)
    {
        var sessions = new List<SessionSummary>();
        foreach (var listed in ReadList(home) ?? FindByFiles(home))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // One that was deleted leaves its transcript, and can stay on the list.
            if (Guid.TryParse(listed.Id, out _) && File.Exists(DatabaseOf(home, listed.Id)) && Read(TranscriptOf(home, listed.Id), listed) is { } summary)
            {
                sessions.Add(summary);
            }
        }
        return [.. sessions.OrderByDescending(s => s.LastActivity)];
    }

    /// <summary>A session's summary from its transcript alone, without its folder; null for one that can't be read, or has nothing in it.</summary>
    public static SessionSummary? Read(string home, string transcript) =>
        IdOf(home, transcript) is { } id ? Read(transcript, new Listed(id, null, null, null, null)) : null;

    internal static string DatabaseOf(string home, string id) => Path.Combine(home, "conversations", id + ".db");

    private static SessionSummary? Read(string transcript, Listed listed)
    {
        string? first = null;
        var isCopy = false;
        var prompts = new StringBuilder();
        var count = 0;
        DateTimeOffset? written = null;
        try
        {
            var file = new FileInfo(transcript);
            if (file.Exists)
            {
                written = file.LastWriteTimeUtc;
                using var reader = new StreamReader(SharedFile.OpenRead(transcript));
                while (reader.ReadLine() is { } line)
                {
                    if (!line.Contains("\"USER_INPUT\"", StringComparison.Ordinal) && !line.Contains("\"PLANNER_RESPONSE\"", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    JsonObject? entry;
                    try
                    {
                        entry = JsonTree.ParseObject(line);
                    }
                    catch (JsonException)
                    {
                        // Including an unfinished last line while agy is writing.
                        continue;
                    }
                    if (entry is null)
                    {
                        continue;
                    }
                    if (PromptOf(entry) is { } prompt)
                    {
                        if (first is null)
                        {
                            first = HistoryIndex.Preview(prompt);
                            isCopy = entry.GetLong("step_index") is > 0;
                        }
                        if (prompts.Length < HistoryIndex.SearchTextLength)
                        {
                            prompts.AppendLine(HistoryIndex.Preview(prompt, HistoryIndex.SearchPromptLength));
                        }
                        count++;
                    }
                    else if (IsReply(entry) && entry.GetString("content") is { Length: > 0 })
                    {
                        count++;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The list says the rest.
        }
        // A copy's transcript starts where it was made: the list says what the conversation is about.
        if ((first is null || isCopy) && listed.Preview is { Length: > 0 } preview)
        {
            first = HistoryIndex.Preview(preview);
        }
        if (count == 0 && first is null)
        {
            return null;
        }
        return new SessionSummary(listed.Id, transcript, listed.Folder, listed.Title is { Length: > 0 } title ? title : null, first, count,
            listed.LastModified ?? written ?? DateTimeOffset.UnixEpoch, null, null,
            prompts.ToString(0, Math.Min(prompts.Length, HistoryIndex.SearchTextLength))) { Agent = AntigravityAgent.KindName };
    }

    private static bool IsReply(JsonObject entry) => entry.GetString("type") == "PLANNER_RESPONSE" && entry.GetString("source") == "MODEL";

    /// <summary>What the user said in a step: inside <c>&lt;USER_REQUEST&gt;</c>, with what <c>agy</c> adds for the model after it. Null for another step.</summary>
    private static string? PromptOf(JsonObject entry)
    {
        if (entry.GetString("type") != "USER_INPUT" || entry.GetString("source") != "USER_EXPLICIT" || entry.GetString("content") is not { } content)
        {
            return null;
        }
        const string Start = "<USER_REQUEST>", End = "</USER_REQUEST>";
        var start = content.IndexOf(Start, StringComparison.Ordinal);
        if (start >= 0)
        {
            content = content[(start + Start.Length)..];
            content = content.IndexOf(End, StringComparison.Ordinal) is >= 0 and var end ? content[..end] : content;
        }
        return content.Trim() is { Length: > 0 } text ? text : null;
    }

    /// <summary>The conversations <c>agy</c> lists; null when its list isn't there or isn't as Deventry knows it.</summary>
    private static List<Listed>? ReadList(string home)
    {
        var file = Path.Combine(home, "conversation_summaries.db");
        if (!File.Exists(file))
        {
            return null;
        }
        try
        {
            // Not pooled: a connection kept open would keep the file.
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT conversation_id, title, preview, workspace_uris, last_modified_time FROM conversation_summaries WHERE non_top_level = 0";
            using var reader = command.ExecuteReader();
            var listed = new List<Listed>();
            while (reader.Read())
            {
                listed.Add(new Listed(reader.GetString(0), Text(reader, 1), Text(reader, 2), FolderIn(Text(reader, 3)),
                    DateTimeOffset.TryParse(Text(reader, 4), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null));
            }
            return listed;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or InvalidCastException or FormatException)
        {
            return null;
        }
    }

    private static string? Text(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    /// <summary>The folder a conversation works in, the first of its workspace's: Deventry's own for the session comes after it.</summary>
    private static string? FolderIn(string? workspaceUris)
    {
        try
        {
            return workspaceUris is not null && JsonNode.Parse(workspaceUris) is JsonArray uris
                && uris.OfType<JsonValue>().FirstOrDefault() is { } first && first.TryGetValue<string>(out var text)
                && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.IsFile
                && uri.LocalPath is var path && Path.IsPathFullyQualified(path) && !path.Contains('\0', StringComparison.Ordinal) ? path : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The conversations there are files for, when nothing lists them.</summary>
    private static List<Listed> FindByFiles(string home)
    {
        try
        {
            var folder = Path.Combine(home, "conversations");
            return Directory.Exists(folder)
                ? [.. Directory.EnumerateFiles(folder, "*.db").Select(f => new Listed(Path.GetFileNameWithoutExtension(f), null, null, null, null))]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

/// <summary>Antigravity's past sessions as History reads every agent's (<see cref="IAgentHistory"/>), from its folder.</summary>
public sealed class AntigravityAgentHistory(Func<string?> home) : IAgentHistory
{
    public Task<IReadOnlyList<SessionSummary>> ScanAsync(Action<SessionSummary>? found = null, CancellationToken cancellationToken = default)
    {
        var sessions = home() is { } folder ? AntigravityHistory.Scan(folder, cancellationToken) : [];
        foreach (var session in sessions)
        {
            found?.Invoke(session);
        }
        return Task.FromResult(sessions);
    }

    public Task<IReadOnlyDictionary<string, SessionSummary?>> SummarizeAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, SessionSummary?>>(
            files.Distinct(StringComparer.Ordinal).ToDictionary(f => f, f => home() is { } folder ? AntigravityHistory.Read(folder, f) : null, StringComparer.Ordinal));

    public ReplyFormat Replies => AntigravityHistory.Replies;

    /// <summary>The conversation's database, with what SQLite keeps beside it, and its folder in <c>brain</c>.</summary>
    public IReadOnlyList<string> SessionFiles(string transcript)
    {
        if (home() is not { } folder || AntigravityHistory.IdOf(folder, transcript) is not { } id)
        {
            return [];
        }
        var database = AntigravityHistory.DatabaseOf(folder, id);
        return [.. new[] { database, database + "-wal", database + "-shm" }.Where(File.Exists), .. new[] { Path.Combine(folder, "brain", id) }.Where(Directory.Exists)];
    }
}
