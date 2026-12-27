using Deventry.Core.Accounts;
using Deventry.Core.Agents;
using Deventry.Core.Development;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.Core.Demo;

/// <summary>How a demo is written: which <c>claude</c> its tabs run, and how it looks.</summary>
public sealed record DemoOptions
{
    /// <summary>
    /// The demo's Claude Code: <c>fake-claude</c> for the screenshots, Deventry itself in the app's demo, which stands in
    /// for it (DESIGN.md §11, "Demo mode").
    /// </summary>
    public required string ClaudePath { get; init; }

    /// <summary>
    /// The other agents in the demo, each with its own folder and tabs (<see cref="IAgentDemo"/>): Codex's and GitHub
    /// Copilot's, with <c>fake-codex</c> and <c>fake-copilot</c> for the screenshots and Deventry itself in the app's demo.
    /// None for a demo of Claude Code alone.
    /// </summary>
    public IReadOnlyList<AgentDemoChoice> Agents { get; init; } = [];

    /// <summary>
    /// The agents the demo has nothing of (<see cref="IAgentDemo"/>): each one's path names a file that isn't there, so the
    /// demo never finds the user's own and runs it, to ask whether it's signed in (DESIGN.md §11, "Demo mode").
    /// </summary>
    public IReadOnlyList<IAgentType> WithoutStandIn { get; init; } = [];

    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    public AppStyle Style { get; init; } = AppStyle.Standard;

    /// <summary>Motion reduced, so Joulene on the composer stands still for a screenshot.</summary>
    public bool Still { get; init; }

    /// <summary>The OS's notifications off, which a Deventry kept behind other windows would send.</summary>
    public bool Quiet { get; init; }

    /// <summary>
    /// Writes the usage history (<c>Deventry.Usage</c>'s <c>DemoUsage</c>), given Deventry's folders, Claude Code's and the
    /// tabs: before the tabs are saved, so a tab whose turns it records takes its token totals from them, as a real tab's
    /// agree with its records (DESIGN.md §18, "Token breakdown").
    /// </summary>
    public Action<AppPaths, string, IReadOnlyList<TabState>>? WriteUsage { get; init; }

    /// <summary>Where the window opens; where the OS puts it when null.</summary>
    public WindowPlacement? Window { get; init; }
}

/// <summary>What a demo was written as: Deventry's folders, Claude Code's, each other agent's by its kind, and the tabs.</summary>
public sealed record DemoWritten(AppPaths Paths, string ClaudeConfig, IReadOnlyList<TabState> Tabs, IReadOnlyDictionary<string, string> Homes);

/// <summary>
/// A demo's folder, but for its usage history, which <c>Deventry.Usage</c>'s <c>DemoUsage</c> writes through
/// <see cref="DemoOptions.WriteUsage"/>: Deventry's settings
/// and state under <c>home</c> (as <c>DEVENTRY_HOME</c>), the tabs' and History's transcripts under <c>claude-config</c>
/// (as <c>CLAUDE_CONFIG_DIR</c>), and the projects. <c>tools/Deventry.Demo</c> writes it for the screenshots, with git
/// repositories and <c>fake-claude</c>; the app's demo with empty folders and Deventry standing in for Claude Code
/// (DESIGN.md §11, "Demo mode").
/// </summary>
public static class DemoHome
{
    /// <summary>The demo's account, which every agent standing in for itself says it's signed in to.</summary>
    public const string Email = "demo@example.com";

    /// <summary>
    /// Writes the demo into <paramref name="folder"/>, with its projects under <paramref name="projects"/>, made by
    /// <paramref name="make"/>, as of <paramref name="now"/>.
    /// </summary>
    public static async Task<DemoWritten> WriteAsync(string folder, string projects, DateTimeOffset now, DemoOptions options, Func<string, DemoProject, string> make)
    {
        var paths = AppPaths.Under(Path.Combine(folder, "home"));
        var config = Path.Combine(folder, "claude-config");
        var transcripts = Path.Combine(config, "projects", "demo");
        Directory.CreateDirectory(transcripts);
        Directory.CreateDirectory(paths.DataDirectory);
        Directory.CreateDirectory(paths.SettingsDirectory);

        var tabs = DemoContent.Write(projects, transcripts, now, make);
        var sessionMarks = DemoHistory.Write(projects, transcripts, now);
        // Each other agent's own folder, the demo's (its tabs' conversations, never the user's own), and its tabs.
        var homes = new Dictionary<string, string>(StringComparer.Ordinal);
        var offered = new Dictionary<string, IReadOnlyList<ModelInfo>>(StringComparer.Ordinal);
        foreach (var (demo, _) in options.Agents)
        {
            var home = homes[demo.Type.Kind] = Path.Combine(folder, $"{demo.Type.Kind}-home");
            Directory.CreateDirectory(home);
            var part = demo.Write(home, tabs, now);
            foreach (var (tab, before) in part.Tabs)
            {
                var at = before is null ? -1 : tabs.FindIndex(t => t.Id == before);
                tabs.Insert(at < 0 ? tabs.Count : at, tab);
            }
            offered[demo.Type.Kind] = part.Offered;
        }

        var settings = new AppSettings();
        settings.General.CheckForAppUpdates = false;
        settings.General.ShowServiceStatus = false;
        settings.Agents.ClaudeCode().Path = options.ClaudePath;
        settings.Agents.ClaudeCode().Updates = AgentUpdateMode.Off;
        settings.Agents.UseLoginShellEnvironment = false;
        foreach (var (demo, path) in options.Agents)
        {
            demo.Type.SettingsIn(settings.Agents).Path = path;
            demo.Type.SettingsIn(settings.Agents).Updates = AgentUpdateMode.Off;
        }
        foreach (var agent in options.WithoutStandIn)
        {
            agent.SettingsIn(settings.Agents).Path = NotInTheDemo(agent);
        }
        settings.Appearance.Theme = options.Theme;
        settings.Appearance.Style = options.Style;
        if (options.Still)
        {
            // Screenshots catch her standing on the composer rather than part-way through falling off it.
            settings.Appearance.Motion = MotionSetting.Reduce;
        }
        if (options.Quiet)
        {
            var notifications = settings.Notifications;
            notifications.TurnFinished = notifications.NeedsInput = notifications.ProcessErrors = notifications.UsageAlerts = false;
            notifications.SignIn = notifications.UpdateReady = notifications.ProjectActions = false;
        }
        settings.Sessions.RestoreUnpinnedTabs = true;
        await new JsonFileStore<AppSettings>(paths.SettingsFile).SaveAsync(settings);
        options.WriteUsage?.Invoke(paths, config, tabs);

        var state = new AppState
        {
            Tabs = [.. tabs],
            SelectedTabId = tabs[0].Id,
            SidebarWidth = 300,
            // Wide enough for the plan on the Tasks page, with Tasks beside Agents so both pages' tabs show.
            SidePanelWidth = 420,
            SidePanelPages = ["Files", "Agents", "Tasks", "Project", "Processes", "Mcp", "ScratchPad"],
            TrustedFolders = [.. tabs.Select(t => t.Folder).Distinct()],
            // The older projects, which the new tab picker lists as recent folders.
            RecentFolders =
            [
                .. new[] { "shader-lab", "build-farm", "lighthouse-launcher", "pixel-tools" }
                    .Select((name, i) => new RecentFolder { Path = Path.Combine(projects, name), LastUsed = now.AddDays(-2 - 3 * i) }),
            ],
            SessionMarks = sessionMarks,
            // The studio's API key, which orbit-game's group uses (DESIGN.md §4, "Accounts"). Its key isn't stored: the
            // demo's Claude Code never runs the key helper. And its Amazon Bedrock account, which no tab uses, signing
            // in with an AWS profile, so Settings → Agents → Claude Code → Accounts shows a cloud provider's too, and an Ollama
            // account, which no tab uses either, since the demo has no Ollama to run its model (DESIGN.md §18).
            Accounts =
            [
                new ClaudeAccount { Id = DemoContent.StudioAccount, Name = "Studio", Color = "#A66BFF", DailySpendAlert = 20 },
                new ClaudeAccount
                {
                    Id = "demo-render-farm",
                    Name = "Render farm",
                    Kind = AccountKinds.Bedrock,
                    Color = "#25B8B8",
                    Cloud = new CloudAccountSettings { SignIn = CloudSignIns.Profile, Region = "us-east-1", Profile = "studio-sso", RefreshSignIn = true },
                },
                new ClaudeAccount
                {
                    Id = DemoContent.LocalAccount,
                    Name = "Workstation",
                    Kind = AccountKinds.Ollama,
                    Color = "#F29B38",
                    Local = new LocalServerSettings { Address = LocalServers.Ollama.DefaultAddress, Model = "qwen3-coder:30b", Window = LocalServers.DefaultWindow },
                },
            ],
            FolderAccounts = { [tabs.Single(t => t.Id == "tab-pool").Folder] = DemoContent.StudioAccount },
            Window = options.Window,
            // Answered, so the sidebar doesn't offer Claude Code's projects over the demo (DESIGN.md §4, "Claude Code's projects").
            ClaudeProjectsOffered = true,
        };
        // The models Claude Code's stand-in offers, so the new tab picker's Start with bar lists them before a tab starts.
        state.Agents.Get<AgentState>(AgentKinds.ClaudeCode).KnownModels =
        [
            new ModelInfo("opus", "claude-opus-5-5", "Opus 5.5", null, true, ["low", "medium", "high", "max"]),
            new ModelInfo("sonnet", "claude-sonnet-5-5", "Sonnet 5.5", null, true, ["low", "medium", "high", "max"]),
            new ModelInfo("haiku", "claude-haiku-5-5", "Haiku 5.5", null, true, ["low", "medium", "high"]),
        ];
        // What each other agent offers, so its tabs' rows name their models before they start.
        foreach (var (kind, models) in offered)
        {
            state.Agents.Get<AgentState>(kind).KnownModels = [.. models];
        }
        await new JsonFileStore<AppState>(paths.StateFile).SaveAsync(state);
        return new DemoWritten(paths, config, tabs, homes);

        // A path that isn't there, so the demo never finds the user's own and runs it.
        string NotInTheDemo(IAgentType agent) => Path.Combine(folder, $"{agent.Kind}-not-in-the-demo", agent.Kind);
    }
}
