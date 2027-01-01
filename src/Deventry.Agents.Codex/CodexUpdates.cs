using Deventry.Core.Agents;
using Deventry.Core.Diffs;
using Deventry.Core.Processes;

namespace Deventry.Agents.Codex;

/// <summary>
/// How Codex updates (DESIGN.md §12, "Each agent's updates"), by how it was installed: its own installer's copy with
/// <c>codex update</c>, Homebrew's with <c>brew upgrade</c>, and npm's with a command to run, since Deventry starts the
/// program inside npm's package, which <c>codex update</c> may not know as npm's. A program anywhere else runs
/// <c>codex update</c> too, which works out its own install and changes nothing when it can't. What's out is npm's
/// <c>latest</c>.
/// </summary>
public static class CodexUpdates
{
    public const string NpmPackage = "@openai/codex";

    public const string NpmCommand = "npm install -g @openai/codex@latest";

    public static AgentProgram Program { get; } = new("Codex", (releases, token) => releases.NpmVersionAsync(NpmPackage, "latest", token),
        output => CodexLocator.TryParseVersion(output, out var version) ? version : null, PlanFor);

    /// <summary>What <c>codex update</c> runs with: its installer's prompts take their defaults, as Install Codex's do.</summary>
    public static IReadOnlyDictionary<string, string?> Variables { get; } = new Dictionary<string, string?> { ["CODEX_NON_INTERACTIVE"] = "1" };

    public static AgentUpdatePlan PlanFor(string program, string? resolved, IFileProbe probe)
    {
        if (PackageManagers.FindHomebrewPackage(resolved, program) is { } package)
        {
            return PackageManagers.HomebrewPlan(package, probe);
        }
        if (PackageManagers.IsIn(program, resolved, "/node_modules/"))
        {
            return new AgentUpdatePlan(AgentUpdateKind.Manual, "npm (global)", ManualCommand: NpmCommand);
        }
        var isInstallers = PackageManagers.IsIn(program, resolved, "/Programs/OpenAI/Codex/")
            || PackageManagers.IsIn(program, resolved, "/.codex/packages/standalone/")
            || PackageManagers.IsIn(program, resolved, "/.local/bin/");
        return new AgentUpdatePlan(AgentUpdateKind.SelfUpdate, isInstallers ? "Codex's installer" : "Unknown", new ProcessStartSpec(program, ["update"]));
    }
}
