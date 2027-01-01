using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Agents.Copilot;

/// <summary>
/// How GitHub Copilot CLI updates (DESIGN.md §12, "Each agent's updates"): WinGet, Homebrew, or <c>copilot update</c>,
/// wherever else its program is. It puts the new version in Copilot's package cache (<c>%LOCALAPPDATA%\copilot\pkg</c> on Windows), which the program
/// then runs, <c>COPILOT_AUTO_UPDATE=false</c> or not (seen with 1.0.128 from npm, 2026-12-21). What's out is npm's
/// <c>latest</c>.
/// </summary>
public static class CopilotUpdates
{
    public const string NpmPackage = "@github/copilot";

    public static AgentProgram Program { get; } = new("GitHub Copilot CLI", (releases, token) => releases.NpmVersionAsync(NpmPackage, "latest", token),
        CopilotLocator.ParseVersion, PlanFor);

    /// <summary>What every <c>copilot</c> Deventry starts has: no update of its own, which this one does instead.</summary>
    public static IReadOnlyDictionary<string, string?> Variables { get; } = new Dictionary<string, string?> { [CopilotArguments.NoAutoUpdate] = "false" };

    public static AgentUpdatePlan PlanFor(string program, string? resolved, IFileProbe probe)
    {
        if (PackageManagers.FindHomebrewPackage(resolved, program) is { } package)
        {
            return PackageManagers.HomebrewPlan(package, probe);
        }
        if (PackageManagers.IsIn(program, resolved, "/WinGet/") || PackageManagers.IsIn(program, resolved, "/GitHubCopilotCLI/"))
        {
            return PackageManagers.WinGetPlan("GitHub.Copilot", probe);
        }
        // Its install script puts it in /usr/local/bin when run as root.
        var method = PackageManagers.IsIn(program, resolved, "/node_modules/") ? "npm (global)"
            : PackageManagers.IsIn(program, resolved, "/.local/bin/") || PackageManagers.IsIn(program, resolved, "/usr/local/bin/") ? "Its installer"
            : "Unknown";
        return new AgentUpdatePlan(AgentUpdateKind.SelfUpdate, method, new ProcessStartSpec(program, ["update"]));
    }
}
