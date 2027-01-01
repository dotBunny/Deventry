using Deventry.Agents.Antigravity;

namespace Deventry.App.Demo;

/// <summary>
/// Deventry run as its demo's <c>agy</c> (DESIGN.md §11, "Demo mode"): <c>Program.Main</c> runs this before anything else
/// when <see cref="StandInAntigravity.Variable"/> is set, so it opens no window and hands nothing to a running Deventry.
/// </summary>
internal static class StandInAntigravityLaunch
{
    public static bool IsStandIn => Environment.GetEnvironmentVariable(StandInAntigravity.Variable) == "1";

    public static int Run(string[] args)
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        // The demo's own folder, which its Deventry was started with: never the user's.
        var home = Environment.GetEnvironmentVariable(AntigravityDemo.Home) is { Length: > 0 } folder ? folder : Path.Combine(Environment.CurrentDirectory, ".antigravity-demo");
        var standIn = new StandInAntigravity(input, output, TimeProvider.System, home, Environment.CurrentDirectory);
        return standIn.RunAsync(args).GetAwaiter().GetResult();
    }
}
