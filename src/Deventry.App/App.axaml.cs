using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Deventry.App.Controls;
using Deventry.App.Services;
using Deventry.App.Services.Automation;
using Deventry.App.Themes;
using Deventry.App.ViewModels;
using Deventry.App.Views;
using Deventry.Core;
using Deventry.Core.Accessibility;
using Deventry.Core.Development;
using Deventry.Core.Logging;
using Deventry.Core.Processes;
using Deventry.Core.Settings;
using Deventry.Platform.Accessibility;
using Deventry.Platform.Credentials;
using Deventry.Platform.Files;
using Deventry.Platform.LoginShell;
using Deventry.Platform.Notifications;
using Deventry.Platform.Power;
using Deventry.Platform.Presence;
using Deventry.Platform.Processes;
using Deventry.Platform.ProjectTools;
using Deventry.Platform.Shell;
using Deventry.Platform.Shell.Windows;
using Deventry.Platform.Updates;
using LiveMarkdown.Avalonia;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Deventry.App;

public partial class App : Application
{
    private AppServices? _services;
    private MainWindowViewModel? _mainViewModel;
    private PlatformChrome? _chrome;
    private WindowPlacementTracker? _placement;
    private bool _shuttingDown;
    private bool _shutdownComplete;
    private MainWindow? _mainWindow;
    private AutomationChannel? _automation;

    /// <summary>Settings → Appearance → Style's colors (DESIGN.md §3, "Visual style").</summary>
    internal AppColors Colors { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Colors = new AppColors(this);
        // Images in Markdown load only what may, through Deventry's own client (DESIGN.md §18, "Images in Claude's replies"),
        // inline code that names a file links to it ("Files named in Claude's replies"), and a file's preview joins the
        // lines of a paragraph wrapped in the file ("Markdown preview").
        MarkdownNode.Edit(pipeline => pipeline
            .Unregister<LinkInlineNode>().Register<ReplyLinkInlineNode>()
            .Unregister<CodeInlineNode>().Register<ReplyCodeInlineNode>()
            .Unregister<LineBreakInlineNode>().Register<SoftBreakInlineNode>());
        // Right-click menus as wide as their longest entry (DESIGN.md §3).
        ContextMenuPlacement.Use();
        // Ctrl+click on a link opens it with the OS (DESIGN.md §18, "Files named in Claude's replies").
        SystemLinkClicks.Use();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            UnfocusedWindows.Use(this);
            var window = _mainWindow = new MainWindow();
            _placement = new WindowPlacementTracker(window);
            var launcher = new ProcessLauncher();
            var trees = TryCreateProcessTracker(launcher);
            var paths = AppPaths.ForCurrentUser();
            var loggers = new FileLoggerFactory(paths.LogDirectory, TimeProvider.System);
            CatchUnhandledExceptions(loggers.CreateLogger("Unhandled"));
            _services = new AppServices(
                paths,
                trees is null ? launcher : new TrackingProcessLauncher(launcher, trees),
                TimeProvider.System,
                new AvaloniaPlatformServices(() => TopLevel.GetTopLevel(window)),
                new AvaloniaUiDispatcher(),
                processTrees: trees,
                notifier: Notifier.CreateForCurrentOS(launcher),
                credentials: CredentialStores.CreateForCurrentOS(launcher, TimeProvider.System),
                appInstaller: AppInstallers.CreateForCurrentOS(launcher, TimeProvider.System, paths.UpdatesDirectory, NullLogger.Instance),
                loginShell: LoginShellReader.CreateForCurrentOS(launcher, TimeProvider.System),
                systemProcesses: new SystemProcesses(launcher, TimeProvider.System),
                unrealRegistry: UnrealEngineRegistries.CreateForCurrentOS(),
                sleepBlocker: SleepBlockers.CreateForCurrentOS(launcher),
                loginItems: LoginLaunch.CreateItems(launcher, TimeProvider.System),
                systemMotion: SystemMotion.CreateForCurrentOS(launcher, TimeProvider.System),
                trash: Trash.CreateForCurrentOS(launcher, TimeProvider.System),
                userPresence: UserPresences.CreateForCurrentOS(launcher, TimeProvider.System),
                // A demo never wakes the computer: its timed messages are pictures (DESIGN.md §11, "Demo mode").
                wakeTimer: Demo.DemoMode.FromEnvironment() is null ? WakeTimers.CreateForCurrentOS(launcher, TimeProvider.System) : null,
                // Nor shuts it down or puts it to sleep (DESIGN.md §9, "When Claude is done").
                computerPower: Demo.DemoMode.FromEnvironment() is null ? ComputerPowers.CreateForCurrentOS(launcher, TimeProvider.System) : null,
                // The guide's pictures of the Tickets tab: the demo's GitHub issues, answered without the network (DESIGN.md §18, "Tickets").
                httpHandler: Environment.GetEnvironmentVariable(Core.Demo.DemoTickets.Variable) is { Length: > 0 }
                    ? new Core.Demo.DemoTickets(TimeProvider.System) { InnerHandler = new System.Net.Http.SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All } }
                    : null,
                loggerFactory: loggers,
                demo: Demo.DemoMode.FromEnvironment());
            foreach (var agent in AgentsService.AllUis)
            {
                agent.Prepare(_services);
            }
            if (_services.Demo is not null)
            {
                // Told apart from the user's own Deventry in the taskbar and the OS's window lists (DESIGN.md §11, "Demo mode").
                window.Title = "Deventry demo";
            }
            // In the background, so the window isn't held up; the first claude start waits for it (DESIGN.md §13).
            _services.UserEnvironment.Start();
            // Whether the windows draw their own title bars (DESIGN.md §3, "Window frame").
            Controls.WindowFrame.Configure(_services);
            var services = _services;
            // The Dock or taskbar badge needs the window's native handle, so it's set up once the window exists.
            window.Opened += (_, _) => services.Notifications.UseBadge(
                Notifier.CreateBadgeForCurrentOS(() => window.TryGetPlatformHandle()?.Handle ?? 0, BadgeIcon.Render));
            ApplyAppearance();
            _services.SettingsChanged += (_, _) => ApplyAppearance();
            UseReducedMotion(desktop, _services);
            // Before the first window is laid out, so nothing private shows for a moment (DESIGN.md §3, "Privacy mode").
            PrivacyText.Use(_services.Privacy);
            var args = desktop.Args ?? [];
            _mainViewModel = new MainWindowViewModel(_services, LaunchArguments.Folder(args));
            UseRestarts(window, args);
            _services.ThisCopy = LoginLaunch.CurrentCopy(args, _services.AppVersion);
            var restored = RestoreAfterRestart(args);
            if (restored is null && _services.State.Window is { } saved)
            {
                // Where the window was last time on this machine (DESIGN.md §14).
                _placement.Apply(saved);
            }
            if (restored is null && LaunchArguments.IsLogin(args))
            {
                // Started at login: out of the way until it's wanted (DESIGN.md §9, "Starting at login").
                _placement.StartMinimized();
            }
            window.DataContext = _mainViewModel;
            var main = _mainViewModel;
            if (Program.Instance is { } instance)
            {
                instance.ArgumentsReceived += args => Dispatcher.UIThread.Post(() => main.OnLaunchedAgain(args));
            }
            window.Closing += OnMainWindowClosing;
            UseAutomation(desktop, loggers);
            desktop.MainWindow = window;
            _chrome = new PlatformChrome(this, window, _mainViewModel, _services, CreateJumpList());
            var opened = new TaskCompletionSource();
            window.Opened += (_, _) => opened.TrySetResult();
            var started = _mainViewModel.StartAsync();
            if (restored is not null)
            {
                var readyFile = LaunchArguments.ReadyFile(args);
                // FromClaudette: a Claudette before 0.7.0 that updated to this one waits in its own data folder.
                var oldReadyFile = Core.FromClaudette.ClaudetteReadyFile.AlsoFor(restored.Update is not null, readyFile);
                _ = SignalRestartedAsync(started, opened.Task, [readyFile ?? _services.Paths.RestartReadyFile, .. oldReadyFile is null ? [] : new[] { oldReadyFile }],
                    _services.Paths, restored.Nonce);
            }
            // An installed Deventry notes itself for source builds, and takes over an entry one left for it.
            _ = _services.StartAtLogin.RefreshAtLaunchAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The screenshot scripts' commands, with <c>DEVENTRY_AUTOMATION_PIPE</c> set (DESIGN.md §9, "Taking screenshots
    /// without the focus"): carried out on the UI thread, before the main window shows, so the first is answered.
    /// </summary>
    private void UseAutomation(IClassicDesktopStyleApplicationLifetime desktop, ILoggerFactory loggers)
    {
        if (AutomationChannel.PipeName is not { } pipe)
        {
            return;
        }
        OpenPopups.Watch();
        var services = _services;
        var commands = AutomationCommands.ForApp((theme, style) =>
        {
            if (services is null)
            {
                return;
            }
            services.Settings.Appearance.Theme = theme ?? services.Settings.Appearance.Theme;
            services.Settings.Appearance.Style = style ?? services.Settings.Appearance.Style;
            services.SaveSettings();
        });
        _automation = new AutomationChannel(pipe, request => Dispatcher.UIThread.InvokeAsync(() => commands.Execute(request)).GetTask(),
            loggers.CreateLogger("Automation"));
        desktop.Exit += (_, _) => _automation.Dispose();
    }

    /// <summary>
    /// Logs what nothing else caught, to <c>deventry.log</c> (DESIGN.md §13, "Diagnostics"). An exception on the UI
    /// thread is logged and handled rather than ending the app, which would leave every tab's <c>claude</c> running
    /// (the Job Objects deliberately don't end them, §4). A faulted task nobody awaited is logged and observed.
    /// </summary>
    private static void CatchUnhandledExceptions(ILogger logger)
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            logger.LogError(e.Exception, "Unhandled exception on the UI thread; carrying on.");
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            logger.LogError(e.Exception, "A background task failed and nothing was waiting for it.");
            e.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            logger.LogCritical(e.ExceptionObject as Exception, "Unhandled exception; Deventry is ending.");
    }

    // ---- Restarts: source builds (DESIGN.md §9, "Working on Deventry") and updates (§2, "Updating Deventry") -----

    /// <summary>
    /// Sets up handing over to a new build or version: the window's placement, closing once it's up, and passing on
    /// later launches. A source build also watches for its new builds.
    /// </summary>
    private void UseRestarts(MainWindow window, IReadOnlyList<string> args)
    {
        if (_mainViewModel is not { } main)
        {
            return;
        }
        var instance = Program.Instance;
        Action? stopListening = instance is null ? null : instance.StopListening;
        Action? resumeListening = instance is null ? null : instance.Listen;
        if (DevelopmentLaunch.Current(args) is { } build)
        {
            main.UseDevelopmentBuild(build, stopListening, resumeListening);
        }
        else
        {
            main.UseSingleInstance(stopListening, resumeListening);
        }
        main.GetWindowPlacement = _placement!.Current;
        main.ExitRequested += window.Close;
    }

    /// <summary>
    /// When an earlier build or version restarted into this one, takes over its tabs and window placement: the snapshot
    /// named by <c>--restore</c>, or, when Deventry was opened by hand after an update, the update's snapshot.
    /// </summary>
    private RestartSnapshot? RestoreAfterRestart(IReadOnlyList<string> args)
    {
        if (_services is null || _mainViewModel is null
            || RestartSnapshot.Load(_services.Paths.RestartFile, LaunchArguments.RestoreNonce(args), _services.Time.GetUtcNow()) is not { } snapshot)
        {
            return null;
        }
        _mainViewModel.RestoreOnStart(snapshot);
        if (snapshot.Window is { } where)
        {
            _placement!.Apply(where);
        }
        return snapshot;
    }

    /// <summary>
    /// Tells the build or version that restarted into this one that it's up, so it closes: once the window is open, the
    /// startup checks are done and the page they led to has rendered. Until then that build can still take its tabs
    /// back, so the snapshot is only deleted now.
    /// </summary>
    /// <param name="ready">Where to say so: <c>--ready-file</c>'s path after an update, the data folder's otherwise.</param>
    private static async Task SignalRestartedAsync(Task started, Task opened, IReadOnlyList<string> ready, AppPaths paths, string nonce)
    {
        await Task.WhenAll(started, opened);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        foreach (var path in ready)
        {
            RestartHandshake.SignalReady(path, nonce);
        }
        RestartSnapshot.Delete(paths.RestartFile);
    }

    /// <summary>Recent folders in the taskbar jump list, on Windows (DESIGN.md §4).</summary>
    private static IJumpList? CreateJumpList() =>
        OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe ? new WindowsJumpList(exe, NullLogger.Instance) : null;

    /// <summary>Process tracking for the process monitor and tab cleanup (DESIGN.md §4). Optional: tabs work without it.</summary>
    private static IProcessTreeTracker? TryCreateProcessTracker(IProcessLauncher launcher)
    {
        try
        {
            return ProcessTreeTracker.CreateForCurrentOS(launcher, TimeProvider.System);
        }
        catch (PlatformNotSupportedException)
        {
            return null;
        }
    }

    private const string DefaultMonoFonts = "Cascadia Mono, Consolas, Menlo, monospace";

    /// <summary>The Standard style's code font, Rider's: JetBrains Mono without ligatures, which Deventry ships.</summary>
    private const string RiderMonoFont = "avares://Deventry/Assets/Fonts#JetBrains Mono NL";

    /// <summary>The appearance settings last applied, so unchanged ones aren't applied again.</summary>
    private object? _appliedAppearance;

    /// <summary>Applies Settings → Appearance: theme, style, fonts and font sizes (DESIGN.md §14).</summary>
    /// <summary>
    /// Every window takes the "reducemotion" class while motion is reduced, which stops the busy dots' pulse (DESIGN.md
    /// §3, "Accessibility"); the OS's setting and Claude Code's are read in the background.
    /// </summary>
    private static void UseReducedMotion(IClassicDesktopStyleApplicationLifetime desktop, AppServices services)
    {
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => window.Classes.Set("reducemotion", services.ReduceMotion));
        services.MotionChanged += (_, _) =>
        {
            foreach (var window in desktop.Windows)
            {
                window.Classes.Set("reducemotion", services.ReduceMotion);
            }
        };
        _ = services.ReadMotionPreferencesAsync();
    }

    private void ApplyAppearance()
    {
        if (_services is null)
        {
            return;
        }
        var appearance = _services.Settings.Appearance;
        // Settings change often (every switch in Settings saves), and setting an application resource walks every
        // window's whole tree, every tab's conversation included: only when something here changed.
        _mainWindow?.UseZoom(Zoom.Clamp(appearance.Zoom));
        var applied = (appearance.Theme, appearance.Style, appearance.ConversationFontSize, appearance.CodeFontSize, appearance.ConversationFont, appearance.CodeFont);
        if (applied.Equals(_appliedAppearance))
        {
            return;
        }
        _appliedAppearance = applied;
        RequestedThemeVariant = appearance.Theme switch
        {
            ThemeChoice.Light => ThemeVariant.Light,
            ThemeChoice.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        Colors.Apply(appearance.Style);
        Resources["ConversationFontSize"] = appearance.ConversationFontSize;
        Resources["CodeFontSize"] = appearance.CodeFontSize;
        // A font that isn't installed falls back to the next name in the list. The Standard style's are Rider's, which
        // Deventry ships: Inter for the interface and JetBrains Mono for code (DESIGN.md §3, "Visual style").
        var ui = AppColors.UiFont(appearance.Style);
        Resources["UiFont"] = ui;
        Resources["ConversationFont"] = appearance.ConversationFont is { } conversation ? new FontFamily($"{conversation}, {FontFamily.DefaultFontFamilyName}") : ui;
        Resources["ReplyFont"] = AppColors.ReplyFont(appearance.Style, appearance.ConversationFont);
        var mono = appearance.Style == AppStyle.Standard ? $"{RiderMonoFont}, {DefaultMonoFonts}" : DefaultMonoFonts;
        Resources["MonoFont"] = new FontFamily(appearance.CodeFont is { } code ? $"{code}, {mono}" : mono);
    }


    /// <summary>Stops every Claude Code process before the window closes (interrupting a working turn first).</summary>
    private async void OnMainWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_shutdownComplete || sender is not Window window)
        {
            return;
        }
        e.Cancel = true;
        if (_shuttingDown)
        {
            // Closed again, by Alt+F4 or the Dock, while closing: it's under way.
            return;
        }
        _shuttingDown = true;
        window.IsEnabled = false;
        // Closing to shut the computer down, Claude being done: it does once everything is written (DESIGN.md §9).
        var shutDown = _services?.WhenDone is { ShutsDownOnClose: true } whenDone ? whenDone.Power : null;
        var shutDownLog = _services?.Loggers.CreateLogger("WhenDone");
        // A card over the window says what closing is doing, once it takes a moment (DESIGN.md §13).
        var closing = _mainViewModel?.BeginClosing();
        try
        {
            _chrome?.Dispose();
            if (_services is not null && _placement is not null)
            {
                // Saved with the state; after a restart handover, saving is suspended and the new build has it.
                _services.State.Window = _placement.Current();
                _services.SaveState();
            }
            try
            {
                if (_mainViewModel is not null)
                {
                    await _mainViewModel.DisposeAsync();
                }
            }
            finally
            {
                // Whatever closing the tabs met, the state, settings and usage are written.
                if (_services is not null)
                {
                    closing?.Saving(restart: _services.SuspendSaving);
                    try
                    {
                        await _services.FlushAsync();
                    }
                    finally
                    {
                        await _services.DisposeAsync();
                        closing?.Advance();
                    }
                }
            }
        }
        finally
        {
            if (shutDown is not null && shutDownLog is not null)
            {
                await ShutDownAsync(shutDown, shutDownLog);
            }
            _shutdownComplete = true;
            window.Close();
        }
    }

    /// <summary>
    /// Shuts the computer down, Deventry having closed its tabs and written what it keeps. It isn't forced, so an app with
    /// unsaved work can still hold it up; one that fails leaves Deventry closed, as it was asked to be, and says why in the
    /// log, which still writes once the services are gone.
    /// </summary>
    private static async Task ShutDownAsync(Core.Power.IComputerPower power, ILogger log)
    {
        try
        {
            if (await power.RunAsync(Core.Power.WhenDone.ShutDown) is { } why)
            {
                log.LogWarning("Couldn't shut the computer down: {Why}", why);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Couldn't shut the computer down.");
        }
    }
}
