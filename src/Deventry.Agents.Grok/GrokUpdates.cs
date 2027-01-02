using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Agents.Grok;

/// <summary>
/// How Grok Build updates (DESIGN.md §12, "Each agent's updates"): WinGet (<c>xAI.GrokBuild</c>), or <c>grok update</c>,
/// wherever else its program is. What's out is the unified feed's own pointer, which its install script reads too.
/// </summary>
public static class GrokUpdates
{
    /// <summary>The feed's newest version, on one line: <c>2.0.31</c>.</summary>
    public const string LatestUrl = "https://x.ai/cli/unified/latest";

    public static AgentProgram Program { get; } = new("Grok Build", (releases, token) => releases.TextVersionAsync(LatestUrl, token),
        GrokLocator.ParseVersion, PlanFor);

    /// <summary>What every <c>grok</c> Deventry starts has in its environment besides: nothing, since it's told not to update on its command line (<see cref="GrokArguments.NoAutoUpdate"/>).</summary>
    public static IReadOnlyDictionary<string, string?> Variables { get; } = new Dictionary<string, string?>();

    public static AgentUpdatePlan PlanFor(string program, string? resolved, IFileProbe probe)
    {
        if (PackageManagers.IsIn(program, resolved, "/WinGet/"))
        {
            return PackageManagers.WinGetPlan("xAI.GrokBuild", probe);
        }
        var isInstallers = PackageManagers.IsIn(program, resolved, "/.grok/bin/") || PackageManagers.IsIn(program, resolved, "/.local/bin/");
        return new AgentUpdatePlan(AgentUpdateKind.SelfUpdate, isInstallers ? "Its installer" : "Unknown", new ProcessStartSpec(program, ["update"]));
    }
}
