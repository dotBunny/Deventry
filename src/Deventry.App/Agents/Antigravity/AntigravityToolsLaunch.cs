using Deventry.Agents.Antigravity;
using Deventry.Core.Agents;

namespace Deventry.App.Services;

/// <summary>
/// Deventry started by <c>agy</c> as the MCP server of a tab's own tools (DESIGN.md §18, "Threads"): it passes what
/// Antigravity asks it on to the tab whose <c>agy</c> ran it, and the tab's answers back, until either goes. No window, and
/// no hand-off to a running Deventry.
/// </summary>
internal static class AntigravityToolsLaunch
{
    /// <summary>Runs as the server when <paramref name="args"/> say so, and returns whether they did.</summary>
    /// <param name="exitCode">1 when there was no tab to reach, so <c>agy</c> sees its server fail.</param>
    public static bool TryRun(string[] args, out int exitCode, Stream? input = null, Stream? output = null, string? pipeName = null)
    {
        exitCode = 0;
        if (!AntigravityTools.IsServerLaunch(args))
        {
            return false;
        }
        input ??= Console.OpenStandardInput();
        output ??= Console.OpenStandardOutput();
        exitCode = AgentPipeRelay.RunAsync(input, output, pipeName ?? Environment.GetEnvironmentVariable(AntigravityTools.PipeVariable), AntigravityTools.ConnectWait, TimeProvider.System)
            .GetAwaiter().GetResult() ? 0 : 1;
        return true;
    }
}
