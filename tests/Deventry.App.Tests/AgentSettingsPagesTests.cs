using Deventry.Agents.Antigravity;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.Agents.Grok;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.Settings;
using Deventry.Core.Agents;
using Deventry.Core.Processes;

namespace Deventry.App.Tests;

/// <summary>
/// Settings → Agents → each agent's page (DESIGN.md §14, "Each agent's page"): the same sections, keys and actions for
/// every agent, so one added later fits by declaring them.
/// </summary>
public sealed class AgentSettingsPagesTests
{
    [Fact]
    public async Task Every_agents_page_has_the_same_sections_in_the_same_order()
    {
        await using var h = new TabTestHarness();
        using var settings = new SettingsViewModel(h.Services, null);

        Assert.Equal(AgentsService.AllTypes.Select(a => a.Kind), settings.AgentPages.Select(p => p.Agent.Kind));
        foreach (var page in settings.AgentPages)
        {
            var kind = page.Agent.Kind;
            var sections = page.Groups.Select(g => g.Key).ToList();
            Assert.Equal("installed", sections[0]);
            Assert.True(sections.IndexOf("accounts") < sections.IndexOf("newTabs") && sections.IndexOf("newTabs") < sections.IndexOf("sessions"), kind);
            if (h.Services.Agents.For(page.Agent).Skills is not null)
            {
                Assert.Equal("skills", sections[sections.IndexOf("sessions") + 1]);
                Assert.True(page.FindGroup("skills")!.IsMachineOnly);
                Assert.Contains(page.SearchEntries, entry => entry.Key == "skills");
            }
            Assert.Equal([$"agents.{kind}.version", $"agents.{kind}.updates", $"agents.{kind}.path"], Keys(page, "installed"));
            Assert.Equal(AgentUpdateMode.Tell, page.UpdatesChoice.Mode);
            page.UpdatesChoice = AgentUpdateChoice.Of(AgentUpdateMode.Install);
            Assert.Equal(AgentUpdateMode.Install, page.Agent.SettingsIn(h.Services.Settings.Agents).Updates);
            Assert.Equal([$"agents.{kind}.newTabs.model", $"agents.{kind}.newTabs.effort", $"agents.{kind}.newTabs.mode"], Keys(page, "newTabs"));
            var extra = page.FindGroup("sessions")!.Items[^1];
            Assert.Equal((page.ExtraArgumentsKey, $"Extra arguments when a tab starts {page.ProgramName}"), (extra.Key, extra.Title));
            // Only an agent whose sessions stay on this machine says so.
            Assert.Equal(!page.Agent.SupportsSessionSync, Keys(page, "sessions").Contains($"agents.{kind}.sessions"));
        }
        Assert.Equal(["claude", "codex", "copilot", "agy", "grok"], settings.AgentPages.Select(p => p.ProgramName));
    }

    [Fact]
    public async Task Each_page_says_where_it_found_the_program_unless_its_path_box_does()
    {
        await using var h = new TabTestHarness();
        var program = Path.Combine(h.Root, "bin", "agent");
        h.Services.UseInstall(new ClaudeInstall(program, new Version(2, 1, 290)));
        h.Services.Agents.Codex().Find = _ => Task.FromResult(new CodexLocateResult(new CodexInstall(program, new Version(0, 179, 0)), null, null, program));
        h.Services.Agents.Copilot().Find = _ => Task.FromResult(new CopilotLocateResult(new CopilotInstall(program, new Version(1, 0, 129)), null, null, program));
        h.Services.Agents.Antigravity().Find = _ => Task.FromResult(new AntigravityLocateResult(new AntigravityInstall(program, new Version(1, 6, 7)), null, null, program));
        h.Services.Agents.Grok().Find = _ => Task.FromResult(new GrokLocateResult(new GrokInstall(program, new Version(2, 0, 31)), null, null, program));
        using var settings = new SettingsViewModel(h.Services, null);
        Assert.Null(settings.Codex.FoundAtPath);

        await InlineDispatcher.RunAsync(() => h.Services.Agents.Codex().LocateCodexAsync());
        await InlineDispatcher.RunAsync(() => h.Services.Agents.Copilot().LocateCopilotAsync());
        await InlineDispatcher.RunAsync(() => h.Services.Agents.Antigravity().LocateAntigravityAsync());
        await InlineDispatcher.RunAsync(() => h.Services.Agents.Grok().LocateGrokAsync());

        foreach (var page in settings.AgentPages)
        {
            Assert.Equal(program, page.FoundAtPath);
            var changed = new List<string?>();
            page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            page.ProgramPath = program;
            Assert.Null(page.FoundAtPath);
            Assert.Contains(nameof(page.FoundAtPath), changed);

            // Another path isn't used until Check now has looked there.
            page.ProgramPath = Path.Combine(h.Root, "other");
            Assert.Equal(program, page.FoundAtPath);
        }
    }

    [Fact]
    public async Task Each_agents_path_row_is_titled_with_the_agents_name_in_capitals()
    {
        await using var h = new TabTestHarness();
        using var settings = new SettingsViewModel(h.Services, null);

        Assert.Equal(["Path to Claude", "Path to Codex", "Path to Copilot", "Path to Antigravity", "Path to Grok"], settings.AgentPages.Select(p => p.FindSetting(p.PathKey)!.Title));
        Assert.Equal(["Path to Claude", "Path to Codex", "Path to Copilot", "Path to Antigravity", "Path to Grok"], settings.AgentPages.Select(p => p.ProgramPathLabel));
        // The program's own name stays as it's typed in a terminal.
        Assert.Equal(["claude", "codex", "copilot", "agy", "grok"], settings.AgentPages.Select(p => p.ProgramName));
    }

    [Fact]
    public async Task Extra_arguments_reach_only_the_program_each_tab_starts()
    {
        await using var h = new TabTestHarness();
        const string line = """--add-dir "my shared folder" --verbose""";
        string[] arguments = ["--add-dir", "my shared folder", "--verbose"];
        using (var settings = new SettingsViewModel(h.Services, null))
        {
            foreach (var page in settings.AgentPages)
            {
                page.ExtraArguments = line;
            }
        }

        await h.OpenTabAsync();
        await OpenAsync(h, CodexAgent.Instance);
        await OpenAsync(h, CopilotAgent.Instance);
        await OpenAsync(h, AntigravityAgent.Instance);
        await OpenAsync(h, GrokAgent.Instance);

        Assert.Equal(arguments, Assert.Single(h.Factory.Launches).AdditionalArguments.TakeLast(3));
        Assert.Equal(arguments, Assert.Single(h.CodexFactory.Launches).ExtraArguments);
        Assert.Equal(arguments, Assert.Single(h.CopilotFactory.Launches).ExtraArguments);
        Assert.Equal(arguments, Assert.Single(h.AntigravityFactory.Launches).ExtraArguments);
        Assert.Equal(arguments, Assert.Single(h.GrokFactory.Launches).ExtraArguments);
    }

    [Fact]
    public async Task Sign_out_asks_first()
    {
        await using var h = new TabTestHarness();
        using var settings = new SettingsViewModel(h.Services, null);

        // Claude Code's page draws its own accounts, which ask first too.
        Assert.Null(settings.ClaudeCode.SignIn);
        foreach (var page in settings.AgentPages.Where(p => p != settings.ClaudeCode))
        {
            var signOut = page.SignIn!.SignOut;
            Assert.False(signOut.IsOpen);

            signOut.AskCommand.Execute(null);
            Assert.True(signOut.IsOpen);
            Assert.Equal($"Sign out of {page.Agent.Name}?", page.SignOutTitle);

            signOut.CancelCommand.Execute(null);
            Assert.False(signOut.IsOpen);
        }
    }

    [Fact]
    public async Task Check_now_refreshes_Copilots_account_and_only_checks_the_program_it_found()
    {
        var launcher = new FakeLauncher
        {
            OnStart = (spec, process) =>
            {
                if (spec.Arguments is ["--headless", "--stdio", "--no-auto-update"])
                {
                    process.WriteOutput("""{"id":1,"result":{"isAuthenticated":true,"login":"octocat"}}""");
                    process.WriteOutput("""{"id":2,"result":{"models":[]}}""");
                }
                process.Exit(0);
            },
        };
        await using var h = new TabTestHarness(launcher: launcher);
        var runtime = h.Services.Agents.Copilot();
        var program = Path.Combine(h.Root, "copilot");
        var updater = new FakeClaudeUpdater(new Version(1, 0, 129)) { Available = new Version(1, 0, 130) };
        runtime.Find = path => Task.FromResult(path == program
            ? new CopilotLocateResult(new CopilotInstall(program, updater.Installed), null, null)
            : new CopilotLocateResult(null, CopilotInstallProblem.NotFound, "That path doesn't exist.", path));
        h.Services.UpdaterFactory = (agent, _) => agent == CopilotAgent.Instance ? updater : null;
        using var updates = new AgentUpdateViewModel(h.Services, h.Services.UpdatesFor(CopilotAgent.Instance), () => []);
        using var settings = new SettingsViewModel(h.Services, null, [updates]);
        var page = settings.Copilot;
        page.ProgramPath = program;
        page.ExtraArguments = "--verbose";

        await InlineDispatcher.RunAsync(() => updates.CheckNowCommand.ExecuteAsync(null));

        await TabTestHarness.Eventually(() => page.SignIn.CanSignOut, "the account of the Copilot just found");
        Assert.Equal("Signed in as octocat.", page.SignIn.SignInText);
        Assert.Equal(program, Assert.Single(launcher.Started, s => s.ContentLengthFraming).FileName);
        Assert.True(updates.CanUpdateNow);

        page.ProgramPath = Path.Combine(h.Root, "missing");
        await InlineDispatcher.RunAsync(() => updates.CheckNowCommand.ExecuteAsync(null));

        Assert.Equal("That path doesn't exist.", page.Setup.Detail);
        Assert.Null(runtime.Account);
        Assert.False(page.SignIn.CanSignOut);
        Assert.False(updates.CanUpdateNow);
        Assert.False(updates.HasBadge);
        Assert.Equal(1, updater.Checks);
    }

    [Fact]
    public async Task Codexs_updates_show_and_install_as_Claude_Codes_do()
    {
        await using var h = new TabTestHarness();
        var codex = new FakeInstallation(new Version(0, 179, 0), new Version(0, 180, 0));
        await codex.FindAsync(h);
        var service = h.Services.UpdatesFor(CodexAgent.Instance);
        using var updates = new AgentUpdateViewModel(h.Services, service, () => h.Shell.RunningVersions(CodexAgent.Instance));
        using var settings = new SettingsViewModel(h.Services, null, [updates]);

        await service.CheckNowAsync();

        Assert.Same(updates, settings.Codex.Updates);
        Assert.Equal("Codex 0.180.0 is ready", updates.BadgeText);
        Assert.Equal("Codex update", updates.BadgeName);
        Assert.True(updates.CanUpdateNow);
        var shown = Assert.Single(h.Notifier.Shown);
        Assert.Equal("UpdateReady:codex", shown.Id);

        await updates.UpdateNowCommand.ExecuteAsync(null);

        Assert.Equal("Codex 0.180.0 is installed. New tabs use it.", updates.ResultText);
        Assert.Equal(new Version(0, 180, 0), h.Services.InstalledVersion(CodexAgent.Instance));
        // Codex was looked for again, so new tabs start the version installed.
        Assert.Equal(2, codex.Looked);
        Assert.Equal(new Version(0, 180, 0), h.Services.Agents.Codex().Install!.Version);
        Assert.False(updates.CanUpdateNow);
        Assert.False(updates.HasBadge);
    }

    [Fact]
    public async Task An_update_that_installs_nothing_newer_is_not_offered_again_once_Codex_is_found_again()
    {
        // The GitHub release can be ahead of what Codex's installer gets: the update runs, and the version stays.
        await using var h = new TabTestHarness();
        var codex = new FakeInstallation(new Version(0, 179, 0), new Version(0, 180, 0), installs: new Version(0, 179, 0)) { HoldChecksAfterUpdate = true };
        await codex.FindAsync(h);
        var service = h.Services.UpdatesFor(CodexAgent.Instance);
        using var updates = new AgentUpdateViewModel(h.Services, service, () => h.Shell.RunningVersions(CodexAgent.Instance));
        service.Start();
        await TabTestHarness.Eventually(() => updates.CanUpdateNow, "the check to find 0.180.0");

        // A real check takes a while (brew outdated, the feed): the one after the update is still running when Update now
        // says Codex is up to date, which it mustn't undo.
        var updating = updates.UpdateNowCommand.ExecuteAsync(null);
        await TabTestHarness.Eventually(() => codex.Held > 0, "the check after the update");
        codex.Release();
        await updating;
        await TabTestHarness.Eventually(() => service.LastCheck is { IsCompleted: true } && !updates.IsBusy, "the check after the update to end");

        Assert.Equal(2, codex.Looked);
        Assert.Equal("Codex 0.179.0 is up to date.", updates.ResultText);
        Assert.False(updates.CanUpdateNow);
        Assert.False(updates.HasBadge);
    }

    private static IReadOnlyList<string> Keys(AgentSettingsPage page, string section) => [.. page.FindGroup(section)!.Items.Select(i => i.Key)];

    private static async Task OpenAsync(TabTestHarness h, IAgentType agent)
    {
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: agent));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle, $"the {agent.Name} tab to start");
    }

    /// <summary>
    /// A Codex installation for update tests: what checks find and what updating installs. Each time Codex is found it
    /// gets a new updater, as the real runtime makes one for the program found.
    /// </summary>
    private sealed class FakeInstallation(Version installed, Version? latest, Version? installs = null)
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _looked;
        private int _held;
        private volatile bool _updated;

        public Version Installed { get; private set; } = installed;

        /// <summary>Checks after the update wait for <see cref="Release"/>, as a slow package manager's would.</summary>
        public bool HoldChecksAfterUpdate { get; init; }

        public int Held => Volatile.Read(ref _held);

        public void Release() => _released.TrySetResult();

        public int Looked => Volatile.Read(ref _looked);

        public async Task FindAsync(TabTestHarness h)
        {
            var path = Path.Combine(h.Root, "bin", "codex");
            var runtime = h.Services.Agents.Codex();
            runtime.Find = _ =>
            {
                Interlocked.Increment(ref _looked);
                return Task.FromResult(new CodexLocateResult(new CodexInstall(path, Installed), null, null));
            };
            h.Services.UpdaterFactory = (agent, _) => agent == CodexAgent.Instance ? new Updates(this) : null;
            await runtime.LocateCodexAsync();
        }

        private sealed class Updates(FakeInstallation installation) : IAgentUpdater
        {
            private static readonly AgentUpdatePlan Route = new(AgentUpdateKind.Homebrew, "Homebrew (codex)", new ProcessStartSpec("brew", ["upgrade", "--cask", "codex"]));

            public async Task<AgentUpdateCheck> CheckAsync(CancellationToken cancellationToken = default)
            {
                if (installation.HoldChecksAfterUpdate && installation._updated)
                {
                    Interlocked.Increment(ref installation._held);
                    await installation._released.Task;
                }
                return new AgentUpdateCheck(installation.Installed, Route, installation.Latest,
                    DateTimeOffset.Parse("2026-09-28T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
            }

            public Task<AgentUpdateResult> UpdateAsync(AgentUpdatePlan plan, Action<string>? onOutput = null, CancellationToken cancellationToken = default)
            {
                installation.Installed = installation.Installs ?? installation.Installed;
                installation._updated = true;
                return Task.FromResult(new AgentUpdateResult(true, installation.Installed, $"Codex {installation.Installed} is installed."));
            }
        }

        private Version? Latest => latest;

        private Version? Installs => installs ?? latest;
    }
}