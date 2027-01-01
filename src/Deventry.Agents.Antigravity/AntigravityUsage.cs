using System.Globalization;
using System.Text.Json.Nodes;
using Deventry.Core.Json;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;
using Deventry.Usage;

namespace Deventry.Agents.Antigravity;

/// <summary>What asking Antigravity for its plan's limits came to: the limits, or why there are none to show.</summary>
public sealed record AntigravityLimits(UsageSnapshot? Reading, string? Problem);

/// <summary>
/// Google Antigravity's plan limits (DESIGN.md §18, "Google Antigravity CLI, a fourth agent", step 6), as
/// <c>agy usage --json</c> says them, which asks Google and no model. Google asks that nothing polls them unattended, so
/// nothing here runs it by itself: the header does, after a turn the user sent and when they open Antigravity's details.
/// </summary>
/// <param name="folder">
/// The folder it runs in, one of Deventry's own: <c>agy</c> reads the hooks and MCP servers of the folder it's started in.
/// </param>
public sealed class AntigravityUsage(
    string agyPath,
    string folder,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    UserEnvironment? userEnvironment = null,
    IReadOnlyDictionary<string, string?>? variables = null)
{
    private const int LongestProblem = 300;

    private const string Elsewhere = "/usage in agy shows what it says.";

    private readonly AntigravityCommand _command = new(agyPath, launcher, timeProvider, userEnvironment, variables);

    /// <summary>Asks Antigravity for its limits now.</summary>
    public async Task<AntigravityLimits> ReadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _command.RunAsync([.. AntigravityArguments.Usage], AntigravityCommand.Timeout, cancellationToken, Directory.CreateDirectory(folder).FullName)
                .ConfigureAwait(false);
            return From(result, timeProvider.GetUtcNow());
        }
        catch (Exception ex) when (AntigravityCommand.IsRunFailure(ex) || ex is UnauthorizedAccessException)
        {
            return new(null, $"Couldn't ask Antigravity for its limits: {ex.Message}");
        }
    }

    /// <summary>What it printed: its answer, or the reason it gave for having none, in its own words.</summary>
    private static AntigravityLimits From(ProcessResult result, DateTimeOffset now)
    {
        var answer = Answer(result.StandardOutput);
        // An account's problem is all in its error, over a few lines, with the page that solves it; a command's is its first line.
        var problem = answer?.GetString("error") is { } error ? Said(string.Join(' ', Lines(error)))
            : result.ExitCode != 0 || answer is null ? Said(Lines(result.StandardError).FirstOrDefault() ?? "") ?? $"Antigravity didn't say its limits (exit {result.ExitCode}). {Elsewhere}"
            : null;
        if (problem is not null || answer is null)
        {
            return new(null, problem);
        }
        return From(answer, now) is { } reading
            ? new(reading, null)
            : new(null, $"Antigravity gives no session or weekly limits for this account. {Elsewhere}");
    }

    private static JsonObject? Answer(string output)
    {
        var start = output.IndexOf('{', StringComparison.Ordinal);
        try
        {
            return start < 0 ? null : JsonTree.ParseObject(output[start..]);
        }
        catch (Exception)
        {
            // Not its JSON: what it said on its error output is the reason.
            return null;
        }
    }

    private static string[] Lines(string text) =>
        text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A reason in its own words, without the <i>error:</i> it starts with: <i>Antigravity says: usage is not available with a Gemini API key; …</i></summary>
    private static string? Said(string line)
    {
        if (line.StartsWith("error:", StringComparison.OrdinalIgnoreCase))
        {
            line = line["error:".Length..].TrimStart();
        }
        return line.Length == 0 ? null : $"Antigravity says: {(line.Length > LongestProblem ? line[..LongestProblem] + "…" : line)}";
    }

    /// <summary>
    /// The limits in <paramref name="answer"/>: the Gemini models' are its session and week, as most of its models are
    /// Gemini's, and another group's, the Claude and GPT models', are those models' own. Each is how much of it is used,
    /// where Antigravity says how much is left. Null without a limit of the Gemini models.
    /// </summary>
    internal static UsageSnapshot? From(JsonObject answer, DateTimeOffset now)
    {
        var said = answer.GetObject("command")?.GetObject("data") ?? answer;
        var limits = new List<LimitReading>();
        foreach (var group in (said.GetArray("groups") ?? []).OfType<JsonObject>())
        {
            var name = group.GetString("name") ?? "";
            foreach (var bucket in (group.GetArray("buckets") ?? []).OfType<JsonObject>())
            {
                // One that's turned off, or doesn't say how much is left, limits nothing Deventry could show.
                if (bucket.GetBool("disabled") == true || bucket.GetDouble("remaining_fraction") is not { } left || !double.IsFinite(left)
                    || IsSession(bucket) is not { } isSession)
                {
                    continue;
                }
                var (kind, label) = (IsGemini(bucket, name), isSession) switch
                {
                    (true, true) => (LimitKind.Session, UsageParser.SessionLabel),
                    (true, false) => (LimitKind.WeeklyAll, UsageParser.WeeklyLabel),
                    (false, true) => (LimitKind.SessionModel, ModelsOf(name)),
                    (false, false) => (LimitKind.WeeklyModel, ModelsOf(name)),
                };
                if (!limits.Any(l => l.Kind == kind && l.Label == label))
                {
                    limits.Add(new LimitReading(kind, label, Math.Round(Math.Clamp((1 - left) * 100, 0, 100), 2), ResetOf(bucket), null, true));
                }
            }
        }
        return limits.Any(l => l.Kind is LimitKind.Session or LimitKind.WeeklyAll)
            ? new UsageSnapshot([.. limits.OrderBy(Order)], now, UsageSource.GetUsage)
            : null;
    }

    /// <summary>The Gemini models' session and week, then the others'.</summary>
    private static int Order(LimitReading limit) => limit.Kind switch
    {
        LimitKind.Session => 0,
        LimitKind.WeeklyAll => 1,
        LimitKind.SessionModel => 2,
        _ => 3,
    };

    /// <summary>A 5-hour window, or a weekly one; null for one Deventry doesn't know.</summary>
    private static bool? IsSession(JsonObject bucket)
    {
        var (window, id) = (bucket.GetString("window"), bucket.GetString("id") ?? "");
        return window == "5h" || (window is null && id.EndsWith("-5h", StringComparison.Ordinal)) ? true
            : window == "weekly" || (window is null && id.EndsWith("-weekly", StringComparison.Ordinal)) ? false
            : null;
    }

    private static bool IsGemini(JsonObject bucket, string group) =>
        bucket.GetString("id") is { Length: > 0 } id ? id.StartsWith("gemini", StringComparison.OrdinalIgnoreCase) : group.Contains("Gemini", StringComparison.OrdinalIgnoreCase);

    /// <summary>A group's models, short enough for a meter's name: <i>Claude/GPT</i> of <i>Claude and GPT models</i>.</summary>
    private static string ModelsOf(string group)
    {
        var name = group.Trim();
        name = name.EndsWith(" models", StringComparison.OrdinalIgnoreCase) ? name[..^" models".Length] : name;
        return name.Length == 0 ? "Other models" : name.Replace(" and ", "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>When it resets, to the second; a limit that's all left says none.</summary>
    private static DateTimeOffset? ResetOf(JsonObject bucket) =>
        DateTimeOffset.TryParse(bucket.GetString("reset_time"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
            ? DateTimeOffset.FromUnixTimeSeconds(at.ToUnixTimeSeconds())
            : null;
}
