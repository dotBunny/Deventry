using Deventry.Agents.Copilot;

namespace Deventry.App.Demo;

/// <summary>
/// Deventry run as its demo's <c>copilot</c> (DESIGN.md §11, "Demo mode"): <c>Program.Main</c> runs this before anything
/// else when <see cref="StandInCopilot.Variable"/> is set, so it opens no window and hands nothing to a running Deventry.
/// </summary>
internal static class StandInCopilotLaunch
{
    public static bool IsStandIn => Environment.GetEnvironmentVariable(StandInCopilot.Variable) == "1";

    public static int Run(string[] args)
    {
        // Streams rather than text: Copilot's account endpoint frames its messages by their length in bytes.
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        // The demo's own COPILOT_HOME, which its Deventry was started with: never the user's.
        var home = Environment.GetEnvironmentVariable("COPILOT_HOME") is { Length: > 0 } folder ? folder : Path.Combine(Environment.CurrentDirectory, ".copilot-demo");
        var standIn = new StandInCopilot(input, output, TimeProvider.System, home, Environment.CurrentDirectory);
        return standIn.RunAsync(args).GetAwaiter().GetResult();
    }
}
