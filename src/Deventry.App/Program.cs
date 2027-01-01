using Avalonia;
using Deventry.Agents.Codex;
using Deventry.App.Services;
using Deventry.Core;
using Deventry.Core.Processes;
using Deventry.Platform;
using Deventry.Platform.LoginItems;

namespace Deventry.App;

internal sealed class Program
{
    // Don't use Avalonia, third-party APIs or anything that needs a SynchronizationContext before AppMain is
    // called: they aren't initialized yet.
    /// <summary>Takes the arguments of later launches, such as the jump list's <c>--folder</c> (DESIGN.md §4).</summary>
    internal static SingleInstance? Instance { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Claude Code asking for an API-key account's key, through the apiKeyHelper Deventry gave it (DESIGN.md §4,
        // "Accounts"): print it and exit, before anything that would hand off to the running Deventry or open a window.
        if (Core.Accounts.ApiKeyHelper.TryGetAccountId(args, out var accountId))
        {
            return ApiKeyHelperLaunch.Run(accountId);
        }
        // Codex running a tab's hook before a patch (DESIGN.md §18, "Perforce"): the same.
        if (CodexHooks.IsHookLaunch(args))
        {
            return CodexHookLaunch.Run();
        }
        // And Antigravity running its tab's, before a tool call (DESIGN.md §18, "Google Antigravity CLI, a fourth agent").
        if (AntigravityHookLaunch.TryRun(args, out var exitCode))
        {
            return exitCode;
        }
        // Or as the server of Deventry's own tools, which a thread messages its sub-threads with (DESIGN.md §18, "Threads").
        if (AntigravityToolsLaunch.TryRun(args, out exitCode))
        {
            return exitCode;
        }
        // The demo's codex, which Deventry stands in for too (DESIGN.md §18, "Codex, a second agent").
        if (Demo.StandInCodexLaunch.IsStandIn)
        {
            return Demo.StandInCodexLaunch.Run(args);
        }
        // And its copilot (DESIGN.md §18, "GitHub Copilot CLI, a third agent").
        if (Demo.StandInCopilotLaunch.IsStandIn)
        {
            return Demo.StandInCopilotLaunch.Run(args);
        }
        // And its agy (DESIGN.md §18, "Google Antigravity CLI, a fourth agent").
        if (Demo.StandInAntigravityLaunch.IsStandIn)
        {
            return Demo.StandInAntigravityLaunch.Run(args);
        }
        // The demo's claude, which Deventry stands in for (DESIGN.md §11, "Demo mode"): the same, before anything else.
        if (Demo.StandInClaudeLaunch.IsStandIn)
        {
            return Demo.StandInClaudeLaunch.Run(args);
        }
        if (OperatingSystem.IsWindows())
        {
            SetWindowsIdentity();
        }
        // Before anything hands the arguments on, to a running Deventry or a copy of this build.
        args = LaunchArguments.WithFullPaths(args, Environment.CurrentDirectory);
        // FromClaudette: Claudette's folders and settings become Deventry's, before anything reads them (DESIGN.md §2,
        // "Renaming to Deventry").
        Core.FromClaudette.ClaudetteCarryOver.Run();
        var paths = AppPaths.ForCurrentUser();
        // The MSIX's startup task starts it without arguments: mark it as started at login, as the other entries do.
        if (LoginItemPlatforms.StartedByPackageTask())
        {
            args = [.. args, LaunchArguments.LoginOption];
        }
        // One Deventry per user and data folder: a second launch hands its arguments over and exits. A build that
        // Deventry restarted into takes over instead: the one that started it has stopped listening.
        var instance = new SingleInstance(paths.DataDirectory);
        var restoring = LaunchArguments.RestoreNonce(args) is not null;
        if (!restoring && instance.TryHandOffAsync(args).GetAwaiter().GetResult())
        {
            instance.Dispose();
            return 0;
        }
        // At login, a source build starts the installed release instead (DESIGN.md §9, "Starting at login").
        if (LaunchArguments.IsLogin(args) && LoginLaunch.TryHandOver(args, paths, new ProcessLauncher()))
        {
            instance.Dispose();
            return 0;
        }
        // A source build runs from a copy of its build output, so it can be rebuilt while it runs (DESIGN.md §9).
        if (DevelopmentLaunch.TryRunFromCopy(args, paths, new ProcessLauncher()))
        {
            instance.Dispose();
            return 0;
        }
        // Claim the data folder: another launch may have got past the hand-off above at the same moment. Whichever
        // claims first runs, and the other hands its arguments to it (DESIGN.md §4).
        if (!instance.StartAsync(args, takeOver: restoring).GetAwaiter().GetResult())
        {
            instance.Dispose();
            return 0;
        }
        Instance = instance;
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            instance.Dispose();
            // A demo's folder goes with it (DESIGN.md §11, "Demo mode"): last, once its claim on it is let go.
            if (Demo.DemoMode.FromEnvironment() is { } demo)
            {
                Demo.DemoLaunch.Remove(demo.Folder);
            }
        }
    }

    /// <summary>
    /// Toasts, taskbar grouping and the jump list need Deventry's AppUserModelID before the first window exists
    /// (DESIGN.md §10). Nothing here is worth failing to start over.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void SetWindowsIdentity()
    {
        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "deventry.ico");
            Platform.Notifications.Windows.WindowsAppIdentity.Initialize(File.Exists(icon) ? icon : null);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Couldn't set Deventry's Windows identity: {ex}");
        }
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .WithoutDisplayScale()
            .WithPrivacy()
            .LogToTrace();
}
