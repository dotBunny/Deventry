using Deventry.Agents.Antigravity;

namespace Deventry.App.Services;

/// <summary>
/// Deventry started by <c>agy</c> as a tab's hook before a tool call (DESIGN.md §18, "Google Antigravity CLI, a fourth
/// agent"): it passes what Antigravity gave it on standard input to the tab whose <c>agy</c> ran it, prints the tab's answer, and
/// exits. No window, and no hand-off to a running Deventry: Antigravity reads the answer from this process's output.
/// </summary>
internal static class AntigravityHookLaunch
{
    /// <summary>Runs as the hook when <paramref name="args"/> say so, and returns whether they did.</summary>
    /// <param name="exitCode">0 always: a refusal is an answer, and a hook that fails lets its call run.</param>
    public static bool TryRun(string[] args, out int exitCode, TextReader? input = null, TextWriter? output = null, string? pipeName = null)
    {
        exitCode = 0;
        if (AntigravityHooks.WaitIn(args) is not { } wait)
        {
            return false;
        }
        input ??= Console.In;
        output ??= Console.Out;
        var answer = AntigravityHooks.RelayAsync(input.ReadToEnd(), pipeName ?? Environment.GetEnvironmentVariable(AntigravityHooks.PipeVariable), wait, TimeProvider.System)
            .GetAwaiter().GetResult();
        output.Write(answer);
        output.Flush();
        return true;
    }
}
