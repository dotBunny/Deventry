using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Json;

namespace Deventry.Usage;

/// <summary>Plan usage one machine shared through the session library, as another machine reads it.</summary>
/// <param name="Version">The file's format: <see cref="UsageSharing.FileVersion"/> when this Deventry can read it.</param>
/// <param name="MachineName">The machine's name when it wrote the file, for the log.</param>
/// <param name="WrittenBy">The version of Deventry that wrote it, for the log. Null in a file written before it was kept.</param>
/// <param name="Account">Which account it was signed in to: an <see cref="UsageSharing.AccountKey"/>.</param>
/// <param name="Samples">Empty when the file's format is newer than this Deventry reads.</param>
/// <param name="Agents">Other agents' readings, each with the account it's signed in to (DESIGN.md §6, "Each agent's usage").</param>
public sealed record SharedUsage(int Version, string MachineName, string? WrittenBy, string Account, DateTimeOffset Published, IReadOnlyList<UsageSample> Samples,
    IReadOnlyList<SharedAgentUsage>? Agents = null)
{
    /// <summary>A later Deventry wrote the file in a format this one can't read, so its samples were left out.</summary>
    public bool IsNewerFormat => Version > UsageSharing.FileVersion;
}

/// <summary>
/// <b>Clear on every machine</b> (DESIGN.md §6, "Clear usage history"): when a machine cleared its usage history and the
/// library's, which every machine that shares clears its own up to.
/// </summary>
/// <param name="MachineName">The machine that cleared it, for the log.</param>
/// <param name="ResetTabTotals">The tabs' saved token totals were reset too, so each machine resets its own.</param>
public sealed record UsageCleared(DateTimeOffset At, string MachineName, bool ResetTabTotals);

/// <summary>
/// Another agent's readings in a machine's shared file: the agent's kind, the account it's signed in to as
/// <see cref="UsageSharing.AccountKey"/> keys it, and its samples. A later file's agent this version doesn't know is kept by
/// its kind, as samples of it would be.
/// </summary>
public sealed record SharedAgentUsage(string Agent, string Account, IReadOnlyList<UsageSample> Samples);

/// <summary>
/// Plan usage shared between machines through the session library (DESIGN.md §6, "Sharing across machines"). Each
/// machine that shares writes its own samples of the last <see cref="SharedPeriod"/> to a file of its own, and imports
/// the others', from machines signed in to the same account: Claude Code's plan's, and beside them each other agent's
/// that reports its limits, by the account it's signed in to. Only usage readings: synced tabs' turns are shared in their
/// sessions' folders instead (<see cref="SessionUsageFile"/>).
/// </summary>
public static class UsageSharing
{
    /// <summary>
    /// The file's format. A change that only adds fields keeps it, since readers ignore fields they don't know; one that
    /// removes a field or changes what one means takes the next number, and a Deventry that reads an older format keeps
    /// reading it.
    /// </summary>
    public const int FileVersion = 1;

    /// <summary>How far back a machine's file goes: a week's window, and a day to spare.</summary>
    public static readonly TimeSpan SharedPeriod = TimeSpan.FromDays(8);

    /// <summary>
    /// Which account a file belongs to, without naming it in the library: a hash of the email and organization Claude
    /// Code reports. Null without an email (an API key has no plan limits to share).
    /// </summary>
    public static string? AccountKey(string? email, string? organization)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }
        var identity = $"{email.Trim().ToLowerInvariant()}\n{organization?.Trim() ?? ""}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16];
    }

    /// <summary>The file this machine shares.</summary>
    /// <param name="writtenBy">This Deventry's version.</param>
    /// <param name="account">Claude Code's plan's account, as <see cref="AccountKey"/> keys it; empty while it isn't signed in, which no machine matches.</param>
    /// <param name="agents">Other agents' readings, beside the plan's, which a Deventry before them skips.</param>
    public static string Write(string machineName, string writtenBy, string account, DateTimeOffset published, IEnumerable<UsageSample> samples,
        IEnumerable<SharedAgentUsage>? agents = null)
    {
        var file = new JsonObject
        {
            ["version"] = FileVersion,
            ["machine"] = machineName,
            ["claudette"] = writtenBy,
            ["account"] = account,
            ["published"] = published.ToUnixTimeMilliseconds(),
            ["samples"] = SamplesJson(samples),
        };
        if (agents?.ToList() is { Count: > 0 } others)
        {
            file["agents"] = new JsonArray([.. others.Select(a => (JsonNode)new JsonObject
            {
                ["agent"] = a.Agent,
                ["account"] = a.Account,
                ["samples"] = SamplesJson(a.Samples),
            })]);
        }
        return file.ToJsonString();
    }

    private static JsonArray SamplesJson(IEnumerable<UsageSample> samples)
    {
        var array = new JsonArray();
        foreach (var sample in samples)
        {
            var entry = new JsonObject { ["at"] = sample.Timestamp.ToUnixTimeMilliseconds() };
            if (sample.SessionPercent is { } session)
            {
                entry["session"] = session;
                entry["sessionResetsAt"] = sample.SessionResetsAt?.ToUnixTimeMilliseconds();
            }
            if (sample.WeeklyPercent is { } weekly)
            {
                entry["weekly"] = weekly;
                entry["weeklyResetsAt"] = sample.WeeklyResetsAt?.ToUnixTimeMilliseconds();
            }
            if (sample.Models.Count > 0)
            {
                entry["models"] = new JsonArray([.. sample.Models.Select(ModelJson)]);
            }
            array.Add(entry);
        }
        return array;
    }

    private static JsonNode ModelJson(ModelSample model)
    {
        var entry = new JsonObject
        {
            ["label"] = model.Label,
            ["percent"] = model.Percent,
            ["resetsAt"] = model.ResetsAt?.ToUnixTimeMilliseconds(),
        };
        if (model.IsSession)
        {
            entry["session"] = true;
        }
        return entry;
    }

    /// <summary>
    /// Reads a file another machine shared. Null for one that isn't a shared usage file. One in a newer format than
    /// <see cref="FileVersion"/> reads without its samples (<see cref="SharedUsage.IsNewerFormat"/>), since what they mean
    /// may have changed. A sample without a time is skipped, and fields a later version adds are ignored.
    /// </summary>
    public static SharedUsage? Read(string json)
    {
        JsonObject? file;
        try
        {
            file = JsonTree.ParseObject(json);
        }
        catch (Exception)
        {
            return null;
        }
        if (file is null || file.GetDouble("version") is not { } number || file.GetString("account") is not { } account || file.GetArray("samples") is not { } array)
        {
            return null;
        }
        var version = (int)number;
        var machine = file.GetString("machine") ?? "";
        var writtenBy = file.GetString("claudette");
        var published = Time(file, "published") ?? DateTimeOffset.MinValue;
        if (version > FileVersion)
        {
            return new SharedUsage(version, machine, writtenBy, account, published, []);
        }
        var agents = (file.GetArray("agents") ?? []).OfType<JsonObject>()
            .Where(a => a.GetString("agent") is { Length: > 0 } && a.GetString("account") is not null && a.GetArray("samples") is not null)
            .Select(a => new SharedAgentUsage(a.GetString("agent")!, a.GetString("account")!, SamplesFrom(a.GetArray("samples")!)))
            .ToList();
        return new SharedUsage(version, machine, writtenBy, account, published, SamplesFrom(array), agents);
    }

    private static List<UsageSample> SamplesFrom(JsonArray array)
    {
        var samples = new List<UsageSample>();
        foreach (var entry in array.OfType<JsonObject>())
        {
            if (Time(entry, "at") is not { } at)
            {
                continue;
            }
            var models = (entry.GetArray("models") ?? []).OfType<JsonObject>()
                .Where(m => m.GetString("label") is not null && m.GetDouble("percent") is not null)
                .Select(m => new ModelSample(m.GetString("label")!, m.GetDouble("percent")!.Value, Time(m, "resetsAt"), m.GetBool("session") == true))
                .ToList();
            samples.Add(new UsageSample(at, entry.GetDouble("session"), Time(entry, "sessionResetsAt"), entry.GetDouble("weekly"),
                Time(entry, "weeklyResetsAt"), models));
        }
        return samples;
    }

    /// <summary>The note <b>Clear on every machine</b> leaves in the library.</summary>
    public static string WriteCleared(UsageCleared cleared) => new JsonObject
    {
        ["version"] = FileVersion,
        ["at"] = cleared.At.ToUnixTimeMilliseconds(),
        ["machine"] = cleared.MachineName,
        ["resetTabTotals"] = cleared.ResetTabTotals,
    }.ToJsonString();

    /// <summary>Reads the note <b>Clear on every machine</b> left; null for one without a time, or that isn't one.</summary>
    public static UsageCleared? ReadCleared(string json)
    {
        try
        {
            return JsonTree.ParseObject(json) is { } file && Time(file, "at") is { } at
                ? new UsageCleared(at, file.GetString("machine") ?? "", file.GetBool("resetTabTotals") == true)
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A time in Unix milliseconds; null when it's missing or out of range, rather than throwing.</summary>
    private static DateTimeOffset? Time(JsonObject obj, string name) =>
        obj.GetDouble(name) is { } milliseconds && double.IsFinite(milliseconds) && milliseconds is >= 0 and <= MaxMilliseconds
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds)
            : null;

    /// <summary>9999-12-31, the latest time a <see cref="DateTimeOffset"/> holds.</summary>
    private const double MaxMilliseconds = 253_402_300_799_000;
}
