using System.Collections;
using Deventry.Agents.ClaudeCode;
using Deventry.App.Services;
using Deventry.Core;
using Deventry.Core.Agents;
using Deventry.Core.Demo;
using Deventry.Core.Processes;
using Deventry.Platform;
using Deventry.Usage.Demo;

namespace Deventry.App.Demo;

/// <summary>
/// This Deventry is a demo (DESIGN.md §11, "Demo mode"), started by another on <see cref="Folder"/>, which goes when it
/// closes: its banner shows, and its <c>claude</c> is Deventry standing in for Claude Code.
/// </summary>
public sealed record DemoMode(string Folder)
{
    /// <summary>In a demo's environment: the folder it runs on.</summary>
    public const string Variable = "DEVENTRY_DEMO";

    /// <summary>The demo this is, from the environment it was started with; null for any other Deventry.</summary>
    public static DemoMode? FromEnvironment() =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } folder ? new DemoMode(folder) : null;
}

/// <summary>
/// <b>Try the demo</b> (DESIGN.md §11, "Demo mode"): writes a demo into a folder of its own in the temporary folder and
/// starts a second Deventry on it, which leaves this one as it was.
/// </summary>
public static class DemoLaunch
{
    /// <summary>A demo's folder in the temporary folder starts so, which is how one left behind is found.</summary>
    public const string FolderPrefix = "deventry-demo-";

    /// <summary>
    /// What a Deventry passes on to another that it shouldn't: where its own data is, and the screenshot scripts' ways
    /// of driving it. Each other agent's folder and stand-in are its demo's to name (<see cref="IAgentDemo"/>).
    /// </summary>
    private static readonly string[] NotPassedOn =
        ["DEVENTRY_HOME", "CLAUDE_CONFIG_DIR", "DEVENTRY_AUTOMATION_PIPE", "DEVENTRY_UNFOCUSED", StandInClaude.Variable, DemoMode.Variable];

    /// <summary>Writes a demo under <paramref name="temporary"/> and starts <paramref name="app"/> on it; returns its folder.</summary>
    public static async Task<string> StartAsync(AppServices services, string app, string temporary)
    {
        RemoveLeftovers(temporary);
        var folder = Path.Combine(temporary, FolderPrefix + Guid.NewGuid().ToString("N")[..8]);
        var now = services.Time.GetLocalNow();
        // Each other agent's part, as its App half says (DESIGN.md §13, "Agents as plugins").
        var demos = AgentsService.AllUis.Select(ui => ui.Demo(app)).OfType<AgentDemoChoice>().ToList();
        var options = new DemoOptions
        {
            ClaudePath = app,
            Agents = [.. demos],
            WithoutStandIn = [.. AgentsService.AllUis.Skip(1).Where(ui => ui.Demo(app) is null).Select(ui => ui.Type)],
            Theme = services.Settings.Appearance.Theme,
            Style = services.Settings.Appearance.Style,
            WriteUsage = (paths, config, tabs) => DemoUsage.Write(paths.UsageDatabase, Path.Combine(config, StandInClaude.UsageFile), now.ToUniversalTime(), tabs),
        };
        // Off the UI thread: it writes a few hundred files.
        var written = await Task.Run(() => DemoHome.WriteAsync(folder, Path.Combine(folder, "projects"), now, options, DemoContent.EmptyFolder)).ConfigureAwait(false);
        var notPassedOn = NotPassedOn.Concat(demos.SelectMany(d => new[] { d.Demo.HomeVariable, d.Demo.StandInVariable })).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            if (variable.Key is string name && variable.Value is string value && !notPassedOn.Contains(name))
            {
                environment[name] = value;
            }
        }
        environment["DEVENTRY_HOME"] = Path.GetDirectoryName(written.Paths.DataDirectory)!;
        environment["CLAUDE_CONFIG_DIR"] = written.ClaudeConfig;
        foreach (var (demo, _) in options.Agents)
        {
            if (demo.HomeVariable is { } variable)
            {
                environment[variable] = written.Homes[demo.Type.Kind];
            }
        }
        environment[DemoMode.Variable] = folder;
        // A source build would copy itself into the demo's folder first (DESIGN.md §9, "Working on Deventry").
        environment["DEVENTRY_RUN_IN_PLACE"] = "1";
        _ = services.Launcher.Start(new ProcessStartSpec(app, []) { Environment = environment, Detached = true });
        return folder;
    }

    /// <summary>Deletes what it can of a demo's folder, as the demo closes; what's still open goes with the next demo's leftovers.</summary>
    public static void Remove(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file still open, such as the log: the next demo takes it.
        }
    }

    /// <summary>
    /// The folders of demos that crashed or were killed: the ones no Deventry has open any more, as its lock on its data
    /// folder says, which the OS lets go of when the process ends. A demo still running keeps its folder.
    /// </summary>
    private static void RemoveLeftovers(string temporary)
    {
        if (!Directory.Exists(temporary))
        {
            return;
        }
        foreach (var leftover in Directory.EnumerateDirectories(temporary, FolderPrefix + "*"))
        {
            if (!IsRunning(Path.Combine(AppPaths.Under(Path.Combine(leftover, "home")).DataDirectory, SingleInstance.ClaimFileName)))
            {
                Remove(leftover);
            }
        }
    }

    private static bool IsRunning(string claim)
    {
        if (!File.Exists(claim))
        {
            return false;
        }
        try
        {
            using var free = new FileStream(claim, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
