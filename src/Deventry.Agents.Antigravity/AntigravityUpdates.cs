using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// How Google Antigravity CLI updates (DESIGN.md §12, "Each agent's updates"): Homebrew, or <c>agy update</c>, wherever else
/// its program is. What's out is Google's own list of releases.
/// </summary>
public static class AntigravityUpdates
{
    /// <summary>Google's list: <c>{"latest":{"cli":{"version":"1.6.7", …}}}</c>.</summary>
    public const string ReleasesUrl = "https://antigravity.google/api/releases.json";

    public static AgentProgram Program { get; } = new("Google Antigravity CLI",
        (releases, token) => releases.JsonVersionAsync(ReleasesUrl, list => list.GetObject("latest")?.GetObject("cli")?.GetString("version"), token),
        output => AgentReleaseFeed.TryParseVersion(output, out var version) ? version : null, PlanFor);

    /// <summary>What every <c>agy</c> Deventry starts has: no update of its own, which this one does instead.</summary>
    public static IReadOnlyDictionary<string, string?> Variables { get; } = new Dictionary<string, string?> { [AntigravityArguments.NoAutoUpdate] = "true" };

    public static AgentUpdatePlan PlanFor(string program, string? resolved, IFileProbe probe)
    {
        if (PackageManagers.FindHomebrewPackage(resolved, program) is { } package)
        {
            return PackageManagers.HomebrewPlan(package, probe);
        }
        var isInstallers = PackageManagers.IsIn(program, resolved, "/agy/bin/") || PackageManagers.IsIn(program, resolved, "/.local/bin/");
        return new AgentUpdatePlan(AgentUpdateKind.SelfUpdate, isInstallers ? "Its installer" : "Unknown", new ProcessStartSpec(program, ["update"]));
    }
}
