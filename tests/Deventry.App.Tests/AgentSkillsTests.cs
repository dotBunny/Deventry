using System.Text.Json.Nodes;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.Settings;
using Deventry.App.ViewModels.ToolWindows;
using Deventry.Core.Agents;
using Deventry.Core.Files;

namespace Deventry.App.Tests;

public sealed class AgentSkillsTests
{
    [Fact]
    public async Task Attach_requires_trust_and_only_changes_future_launches_of_this_agent()
    {
        await using var h = new TabTestHarness();
        var first = await OpenAsync(h, CopilotAgent.Instance, h.WorkFolder);
        var runtime = h.Services.Agents.Copilot();
        runtime.UseInstall(new CopilotInstall(Path.Combine(h.Root, "copilot"), new Version(1, 0, 129)));
        runtime.UseSessionFactory(h.CopilotFactory);
        using var context = new SettingsContext(h.Services) { Host = h.Shell };
        var provider = new Provider();
        var vm = new AgentSkillsViewModel(context, runtime, provider);
        var root = Path.Combine(h.Root, "shared skills");
        var file = MakeSkill(root, "lint");
        h.Platform.FolderToPick = root;
        await InlineDispatcher.RunAsync(vm.OpenAsync);
        await InlineDispatcher.RunAsync(() => vm.AttachFolderCommand.ExecuteAsync(null));
        Assert.True(vm.Confirmation.IsOpen);
        vm.Confirmation.Cancel();
        Assert.True(first.Agent.SettingsIn(h.Services.Settings.Agents).Skills.IsEmpty);

        await InlineDispatcher.RunAsync(() => vm.AttachFolderCommand.ExecuteAsync(null));
        await InlineDispatcher.RunAsync(() => vm.Confirmation.ConfirmCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => vm.HasResult && vm.Sources.Count == 1, "the new source");
        Assert.True(first.Skills.HasPendingChanges);
        Assert.Empty(Assert.Single(h.CopilotFactory.Launches).Start.Skills.Folders);
        Assert.True(CodexAgent.Instance.SettingsIn(h.Services.Settings.Agents).Skills.IsEmpty);
        await InlineDispatcher.RunAsync(() => vm.AttachFolderCommand.ExecuteAsync(null));
        Assert.Contains("already attached", vm.Error, StringComparison.Ordinal);
        Assert.False(vm.Confirmation.IsOpen);
        vm.Hide();

        await OpenAsync(h, CopilotAgent.Instance, Directory.CreateDirectory(Path.Combine(h.Root, "second")).FullName);
        Assert.True(RealPath.Same(root, Assert.Single(h.CopilotFactory.Launches.Last().Start.Skills.Folders)));
        using var settings = new SettingsViewModel(h.Services, null);
        var group = settings.Copilot.FindGroup("skills")!;
        InlineDispatcher.Run(() => group.ResetCommand.Execute(null));
        Assert.True(group.Confirmation.IsOpen);
        await InlineDispatcher.RunAsync(() => group.Confirmation.ConfirmCommand.ExecuteAsync(null));
        Assert.True(first.Agent.SettingsIn(h.Services.Settings.Agents).Skills.IsEmpty);
        Assert.True(File.Exists(file));
        Assert.Empty(provider.Writes);
    }

    [Fact]
    public async Task Project_rows_are_read_only_and_shared_actions_require_a_current_confirmation()
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var context = new SettingsContext(h.Services);
        var provider = new Provider();
        var vm = new AgentSkillsViewModel(context, h.Services.Agents.ClaudeCode(), provider);
        await InlineDispatcher.RunAsync(vm.OpenAsync);
        vm.List.Filter = "PROJECT";
        Assert.Empty(Assert.Single(vm.List.Rows).Actions);
        vm.List.Filter = "";
        Assert.False(vm.CanAttachPlugin);
        var change = Assert.Single(Assert.Single(vm.Plugins).Actions);
        change.Command.Execute(null);
        Assert.Contains("format@tools", vm.Confirmation.Value!.Text, StringComparison.Ordinal);
        vm.Confirmation.Cancel();
        await vm.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Empty(provider.Writes);
        vm.MarketplaceId = "https://example.invalid/tools";
        vm.InstallCommand.Execute(null);
        Assert.NotNull(vm.Error);
        Assert.False(vm.Confirmation.IsOpen);
        change.Command.Execute(null);
        await InlineDispatcher.RunAsync(() => vm.Confirmation.ConfirmCommand.ExecuteAsync(null));
        Assert.Equal(new SkillAction(SkillOperation.DisablePlugin, "format@tools"), Assert.Single(provider.Writes));
        vm.MarketplaceId = "review@tools";
        vm.InstallCommand.Execute(null);
        vm.Hide();
        await vm.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Single(provider.Writes);
    }

    [Fact]
    public async Task Installation_uses_the_profile_that_offered_it_and_rechecks_on_confirmation()
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var context = new SettingsContext(h.Services);
        var provider = new Provider { Profile = Path.Combine(h.Root, "first") };
        var vm = new AgentSkillsViewModel(context, h.Services.Agents.ClaudeCode(), provider) { MarketplaceId = "review@tools" };
        await InlineDispatcher.RunAsync(vm.OpenAsync);
        provider.Profile = Path.Combine(h.Root, "second");
        vm.InstallCommand.Execute(null);
        Assert.False(vm.Confirmation.IsOpen);
        Assert.Contains("Refresh", vm.Error);
        await InlineDispatcher.RunAsync(vm.RefreshAsync);
        vm.InstallCommand.Execute(null);
        Assert.Contains(provider.Profile, vm.Confirmation.Value!.Text);
        provider.Profile = Path.Combine(h.Root, "third");
        await InlineDispatcher.RunAsync(() => vm.Confirmation.ConfirmCommand.ExecuteAsync(null));
        Assert.Contains("Refresh", vm.Error);
        Assert.Empty(provider.Writes);
        vm.Hide();
    }

    [Fact]
    public async Task Settings_windows_share_only_matching_reads_and_never_overlap_writes()
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var a = new SettingsContext(h.Services);
        using var b = new SettingsContext(h.Services);
        var delayed = new TaskCompletionSource<SkillCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider { Delayed = delayed.Task, Write = writing.Task };
        var first = new AgentSkillsViewModel(a, h.Services.Agents.ClaudeCode(), provider);
        var second = new AgentSkillsViewModel(b, h.Services.Agents.ClaudeCode(), provider);
        var opening = InlineDispatcher.RunAsync(first.OpenAsync);
        await provider.Started.Task.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
        var sharing = InlineDispatcher.RunAsync(second.OpenAsync);
        InlineDispatcher.Run(first.Hide);
        await opening.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
        Assert.False(provider.ReadToken.IsCancellationRequested);
        delayed.SetResult(new([], CanInstall: true));
        await sharing.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
        Assert.Equal(1, provider.Reads);
        Assert.False(first.HasResult);
        Assert.True(second.CanInstall);
        provider.Delayed = null;
        await InlineDispatcher.RunAsync(first.OpenAsync);
        Assert.Equal(2, provider.Reads);
        first.MarketplaceId = second.MarketplaceId = "review@tools";
        first.InstallCommand.Execute(null);
        second.InstallCommand.Execute(null);
        var write = InlineDispatcher.RunAsync(() => first.Confirmation.ConfirmCommand.ExecuteAsync(null));
        try
        {
            InlineDispatcher.Run(first.Hide);
            await InlineDispatcher.RunAsync(() => second.Confirmation.ConfirmCommand.ExecuteAsync(null));
            Assert.Contains("still in progress", second.Error);
        }
        finally
        {
            writing.TrySetResult();
        }
        await write;
        await TabTestHarness.Eventually(() => second.HasResult && second.Error is null, "the new profile inventory");
        Assert.Single(provider.Writes);
        Assert.False(first.HasResult);
        second.Hide();
    }

    [Fact]
    public async Task Only_opening_the_list_checks_for_plugin_updates_and_a_current_plugin_is_not_offered_one()
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var context = new SettingsContext(h.Services);
        var checking = new TaskCompletionSource<IReadOnlyDictionary<string, string?>>(TaskCreationOptions.RunContinuationsAsynchronously);
        static PluginEntry Plugin(string id, string version, bool inPlace = false) => new(id, "user plugin", true, version,
            [new(SkillOperation.DisablePlugin, id), .. inPlace ? Array.Empty<SkillAction>() : [new(SkillOperation.UpdatePlugin, id)], new(SkillOperation.RemovePlugin, id)],
            inPlace);
        var provider = new Provider
        {
            ChecksUpdates = true,
            Latest = checking.Task,
            Plugins = [Plugin("format@tools", "1.0"), Plugin("lint@tools", "2.0"), Plugin("remote@tools", "abc123"), Plugin("studio@local", "3.0", inPlace: true)],
        };
        var vm = new AgentSkillsViewModel(context, h.Services.Agents.ClaudeCode(), provider);
        InstalledPluginRow Row(string id) => Assert.Single(vm.Plugins, p => p.Name == id);
        static string[] Labels(InstalledPluginRow row) => [.. row.Actions.Select(a => a.Label)];

        var opening = InlineDispatcher.RunAsync(vm.OpenAsync);
        await TabTestHarness.Eventually(() => vm.IsCheckingUpdates && vm.Plugins.Count == 4, "the check to start");
        Assert.Equal("Checking for updates…", vm.UpdateNotice);
        Assert.All(vm.Plugins, row => Assert.DoesNotContain("Update", Labels(row)));
        Assert.Null(Row("format@tools").Update);
        Assert.Equal("Up to date", Row("studio@local").Update);
        Row("format@tools").Actions[0].Command.Execute(null);
        Assert.Contains("update check", vm.Error, StringComparison.Ordinal);
        Assert.False(vm.Confirmation.IsOpen);

        checking.SetResult(new Dictionary<string, string?> { ["format@tools"] = "1.1", ["lint@tools"] = "2.0", ["remote@tools"] = null });
        await opening.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
        Assert.False(vm.IsCheckingUpdates);
        Assert.Null(vm.UpdateNotice);
        Assert.Equal(("Update available: 1.1", true), (Row("format@tools").Update, Row("format@tools").UpdateAvailable));
        Assert.Equal(["Disable", "Update", "Uninstall"], Labels(Row("format@tools")));
        Assert.Equal(("Up to date", false), (Row("lint@tools").Update, Row("lint@tools").UpdateAvailable));
        Assert.Equal(["Disable", "Uninstall"], Labels(Row("lint@tools")));
        Assert.Equal(("Can't check for updates", false), (Row("remote@tools").Update, Row("remote@tools").UpdateAvailable));
        Assert.Equal(["Disable", "Update", "Uninstall"], Labels(Row("remote@tools")));
        Assert.Equal(["Disable", "Uninstall"], Labels(Row("studio@local")));
        Assert.Equal(1, provider.Checks);

        InlineDispatcher.Run(vm.ContextChanged);
        await TabTestHarness.Eventually(() => vm.HasResult, "the list read again");
        Assert.Equal(1, provider.Checks);
        Assert.Equal("Update available: 1.1", Row("format@tools").Update);

        provider.Plugins = [Plugin("format@tools", "1.1"), .. provider.Plugins.Skip(1)];
        Row("format@tools").Actions[1].Command.Execute(null);
        Assert.DoesNotContain("can't tell", vm.Confirmation.Value!.Text, StringComparison.Ordinal);
        provider.Outcome = SkillOutcome.Updated;
        await InlineDispatcher.RunAsync(() => vm.Confirmation.ConfirmCommand.ExecuteAsync(null));
        Assert.Equal(new SkillAction(SkillOperation.UpdatePlugin, "format@tools"), Assert.Single(provider.Writes));
        Assert.Equal("Updated format@tools to 1.1.", vm.Result);
        Assert.Equal("Up to date", Row("format@tools").Update);
        Assert.Equal(["Disable", "Uninstall"], Labels(Row("format@tools")));
        Assert.Equal(1, provider.Checks);

        provider.Latest = Task.FromResult<IReadOnlyDictionary<string, string?>>(
            new Dictionary<string, string?> { ["format@tools"] = "1.2", ["lint@tools"] = "2.0", ["remote@tools"] = null });
        await InlineDispatcher.RunAsync(vm.RefreshAsync);
        Assert.Equal(1, provider.Checks);
        Assert.Equal("Up to date", Row("format@tools").Update);

        vm.MarketplaceId = "review@tools";
        vm.InstallCommand.Execute(null);
        provider.Plugins = [.. provider.Plugins, Plugin("review@tools", "1.0")];
        await InlineDispatcher.RunAsync(() => vm.Confirmation.ConfirmCommand.ExecuteAsync(null));
        Assert.Equal(new SkillAction(SkillOperation.InstallPlugin, "review@tools"), provider.Writes.Last());
        Assert.Equal(1, provider.Checks);
        Assert.Equal(["Disable", "Uninstall"], Labels(Row("review@tools")));
        Assert.Equal("Not checked", Row("review@tools").Update);

        InlineDispatcher.Run(vm.Hide);
        Assert.Empty(vm.Plugins);
        await InlineDispatcher.RunAsync(vm.OpenAsync);
        Assert.Equal(2, provider.Checks);
        Assert.Equal("Update available: 1.2", Row("format@tools").Update);
        Assert.Equal("Up to date", Row("lint@tools").Update);
        vm.Hide();
    }

    [Theory]
    [InlineData("2.10.0", "2.9.0", "Up to date")]
    [InlineData("1.0", "1.0.0", "Up to date")]
    [InlineData("1.0.0-beta.2", "1.0.0", "Update available: 1.0.0")]
    [InlineData("abc123", "def456", "Can't check for updates")]
    [InlineData(null, "1.0.0", "Can't check for updates")]
    [InlineData("1.0", "", "Can't check for updates")]
    public async Task Update_requires_comparable_versions(string? installed, string latest, string expected)
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var context = new SettingsContext(h.Services);
        var provider = new Provider
        {
            ChecksUpdates = true,
            Plugins = [new("pack@tools", "Installed", Version: installed, Actions: [new(SkillOperation.UpdatePlugin, "pack@tools")])],
            Latest = Task.FromResult<IReadOnlyDictionary<string, string?>>(new Dictionary<string, string?> { ["pack@tools"] = latest }),
        };
        var vm = new AgentSkillsViewModel(context, h.Services.Agents.ClaudeCode(), provider);
        await InlineDispatcher.RunAsync(vm.OpenAsync);
        var row = Assert.Single(vm.Plugins);
        Assert.Equal(expected, row.Update);
        Assert.Equal(expected.StartsWith("Update available", StringComparison.Ordinal), row.UpdateAvailable);
        Assert.Equal(expected != "Up to date", row.Actions.Any(a => a.Label == "Update"));
        vm.Hide();
    }

    [Theory]
    [InlineData(SkillOutcome.UpToDate, "1.0", "1.0", "pack@tools is already up to date.", "Up to date")]
    [InlineData(SkillOutcome.Updated, "1.0", "1.1", "Updated pack@tools to 1.1.", "Up to date")]
    [InlineData(SkillOutcome.Updated, "1.0", "1.0", "Updated pack@tools to 1.0.", "Up to date")]
    [InlineData(SkillOutcome.Updated, null, null, "Updated pack@tools.", "Up to date")]
    [InlineData(SkillOutcome.Done, "1.0", "1.0", "Claude Code finished updating pack@tools.", "Can't check for updates")]
    public async Task An_update_nobody_could_check_says_what_the_agent_did(SkillOutcome outcome, string? before, string? after, string says, string status)
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var context = new SettingsContext(h.Services);
        PluginEntry Plugin(string? version) => new("pack@tools", "Installed", true, version, [new(SkillOperation.UpdatePlugin, "pack@tools")]);
        var provider = new Provider { Plugins = [Plugin(before)], Outcome = outcome };
        var vm = new AgentSkillsViewModel(context, h.Services.Agents.ClaudeCode(), provider);
        await InlineDispatcher.RunAsync(vm.OpenAsync);

        Assert.Single(Assert.Single(vm.Plugins).Actions).Command.Execute(null);
        Assert.Contains("can't tell whether there's a newer version", vm.Confirmation.Value!.Text, StringComparison.Ordinal);
        Assert.Empty(provider.Writes);
        provider.Plugins = [Plugin(after)];
        await InlineDispatcher.RunAsync(() => vm.Confirmation.ConfirmCommand.ExecuteAsync(null));

        Assert.Equal(new SkillAction(SkillOperation.UpdatePlugin, "pack@tools"), Assert.Single(provider.Writes));
        Assert.Equal(says, vm.Result);
        Assert.Null(vm.Error);
        var row = Assert.Single(vm.Plugins);
        Assert.Equal(status, row.Update);
        Assert.Equal(outcome == SkillOutcome.Done, row.Actions.Any(a => a.Label == "Update"));

        // Read again, the version it was current at still is. One changed since isn't known to be.
        await InlineDispatcher.RunAsync(vm.RefreshAsync);
        Assert.Null(vm.Result);
        Assert.Equal(status, Assert.Single(vm.Plugins).Update);
        provider.Plugins = [Plugin("0.9")];
        await InlineDispatcher.RunAsync(vm.RefreshAsync);
        Assert.Equal("Can't check for updates", Assert.Single(vm.Plugins).Update);
        provider.Plugins = [Plugin(after)];
        InlineDispatcher.Run(vm.Hide);
        await InlineDispatcher.RunAsync(vm.OpenAsync);
        Assert.Equal("Can't check for updates", Assert.Single(vm.Plugins).Update);
        vm.Hide();
    }

    [Fact]
    public async Task An_update_that_failed_says_why_and_can_be_tried_again()
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var context = new SettingsContext(h.Services);
        var provider = new Provider
        {
            Plugins = [new("pack@tools", "Installed", true, "1.0", [new(SkillOperation.UpdatePlugin, "pack@tools")])],
            Write = Task.FromException(new InvalidOperationException("The marketplace couldn't be reached.")),
        };
        var vm = new AgentSkillsViewModel(context, h.Services.Agents.ClaudeCode(), provider);
        await InlineDispatcher.RunAsync(vm.OpenAsync);
        Assert.Single(Assert.Single(vm.Plugins).Actions).Command.Execute(null);
        await InlineDispatcher.RunAsync(() => vm.Confirmation.ConfirmCommand.ExecuteAsync(null));
        Assert.Contains("The marketplace couldn't be reached.", vm.Error, StringComparison.Ordinal);
        Assert.Null(vm.Result);
        Assert.Equal("Can't check for updates", Assert.Single(vm.Plugins).Update);
        Assert.Equal("Update", Assert.Single(Assert.Single(vm.Plugins).Actions).Label);
        vm.Hide();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_unsupported_or_failed_check_still_offers_update(bool supportsCheck)
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var context = new SettingsContext(h.Services);
        var provider = new Provider
        {
            ChecksUpdates = supportsCheck,
            Plugins = [new("pack@tools", "Installed", Version: "1.0", Actions: [new(SkillOperation.UpdatePlugin, "pack@tools")])],
        };
        if (supportsCheck)
        {
            provider.Latest = Task.FromException<IReadOnlyDictionary<string, string?>>(new IOException("Offline"));
        }
        var vm = new AgentSkillsViewModel(context, h.Services.Agents.ClaudeCode(), provider);
        await InlineDispatcher.RunAsync(vm.OpenAsync);
        var row = Assert.Single(vm.Plugins);
        Assert.Equal("Can't check for updates", row.Update);
        Assert.False(row.UpdateAvailable);
        Assert.Equal("Update", Assert.Single(row.Actions).Label);
        Assert.Equal(supportsCheck ? 1 : 0, provider.Checks);
        vm.Hide();
    }

    [Fact]
    public async Task A_late_read_cannot_replace_a_newer_inventory()
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var context = new SettingsContext(h.Services);
        var delayed = new TaskCompletionSource<SkillCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider { Delayed = delayed.Task };
        var vm = new AgentSkillsViewModel(context, h.Services.Agents.ClaudeCode(), provider);
        var first = InlineDispatcher.RunAsync(vm.OpenAsync);
        await provider.Started.Task.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
        var oldRead = provider.ReadToken;
        provider.Delayed = null;
        await InlineDispatcher.RunAsync(vm.RefreshAsync).WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
        await first.WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
        Assert.True(oldRead.IsCancellationRequested);
        delayed.SetResult(new([], Notice: "Old project"));
        Assert.NotEmpty(vm.List.Rows);
        Assert.NotEqual("Old project", vm.Notice);
        vm.Hide();
    }

    [Fact]
    public async Task Skills_follows_the_selected_Copilot_session_and_its_own_project()
    {
        await using var h = new TabTestHarness();
        var shared = Path.Combine(h.Root, "shared");
        MakeSkill(shared, "playtest");
        CopilotAgent.Instance.SettingsIn(h.Services.Settings.Agents).Skills = new() { Folders = [shared] };
        var project = Path.Combine(h.WorkFolder, ".github", "skills");
        foreach (var name in new[] { "issues", "ci-failures", "review-pr" })
        {
            MakeSkill(project, name);
        }
        var first = await OpenAsync(h, CopilotAgent.Instance, h.WorkFolder);
        Assert.False(first.Skills.HasResult);
        h.ShowToolWindow(ToolWindowKinds.Skills);
        Assert.True(first.Skills.CanInspect);
        Assert.Empty(first.Skills.List.Rows);
        Report("issues", "ci-failures", "review-pr", "playtest", "compact");
        await TabTestHarness.Eventually(() => first.Skills.List.Rows.Count == 4, "Copilot's advertised skills");
        var second = await OpenAsync(h, CopilotAgent.Instance, Directory.CreateDirectory(Path.Combine(h.Root, "second")).FullName);
        Report("playtest", "compact");
        await TabTestHarness.Eventually(() => second.Skills.List.Rows.Count == 1, "the second tab's skills");
        Assert.Equal("playtest", second.Skills.List.Rows[0].Name);
        InlineDispatcher.Run(() => h.Shell.SelectTab(first.Id));
        await TabTestHarness.Eventually(() => first.Skills.HasResult && first.ShowsToolWindow(ToolWindowKinds.Skills), "the first tab again");
        Assert.Equal(3, first.Skills.List.Rows.Count(row => row.Source.StartsWith("Project", StringComparison.Ordinal)));
        Assert.False(first.Skills.OffersReload);
        SettingsOpening? opening = null;
        h.Shell.ShowSettingsWindow = o => { opening = o; return Task.CompletedTask; };
        await InlineDispatcher.RunAsync(() => first.Skills.ManageCommand.ExecuteAsync(null));
        using var settings = new SettingsViewModel(h.Services, null, opening: opening);
        Assert.Same(settings.Copilot, settings.CurrentPage);
        Assert.True(settings.Copilot.FindGroup("skills")!.IsHighlighted);

        void Report(params string[] names) => h.Transport.EmitCopilotUpdate(new JsonObject
        {
            ["sessionUpdate"] = "available_commands_update",
            ["availableCommands"] = new JsonArray([.. names.Select(name => new JsonObject { ["name"] = name, ["description"] = name })]),
        });
    }

    [Fact]
    public async Task Refresh_does_not_apply_pending_roots_and_reload_needs_the_focused_idle_session()
    {
        await using var h = new TabTestHarness();
        h.Transport.RpcAnswers["skills/list"] = p => new JsonObject
        {
            ["data"] = new JsonArray(new JsonObject { ["cwd"] = p["cwds"]![0]!.DeepClone(), ["skills"] = new JsonArray() }),
        };
        var tab = await OpenAsync(h, CodexAgent.Instance, h.WorkFolder);
        Assert.DoesNotContain("skills/list", h.Transport.SentRpcMethods);
        h.ShowToolWindow(ToolWindowKinds.Skills);
        await TabTestHarness.Eventually(() => tab.Skills.HasResult, "the empty list");
        Assert.Equal("No skills reported.", tab.Skills.List.EmptyText);
        var root = Path.Combine(h.Root, "skills");
        MakeSkill(root, "report");
        tab.Agent.SettingsIn(h.Services.Settings.Agents).Skills = new() { Folders = [root] };
        await InlineDispatcher.RunAsync(tab.Skills.RefreshAsync);
        Assert.True(tab.Skills.HasPendingChanges);
        Assert.DoesNotContain("skills/extraRoots/set", h.Transport.SentRpcMethods);
        tab.ComposerText = "hello";
        await InlineDispatcher.RunAsync(() => tab.SendCommand.ExecuteAsync(null));
        Assert.False(tab.Skills.ReloadCommand.CanExecute(null));
        await InlineDispatcher.RunAsync(() => tab.Skills.ReloadCommand.ExecuteAsync(null));
        Assert.DoesNotContain("skills/extraRoots/set", h.Transport.SentRpcMethods);
        h.Transport.EmitCodexTurn();
        await TabTestHarness.Eventually(() => tab.IsSettled && tab.Skills.ReloadCommand.CanExecute(null), "the idle session");
        await InlineDispatcher.RunAsync(() => tab.Skills.ReloadCommand.ExecuteAsync(null));
        Assert.False(tab.Skills.HasPendingChanges);
        Assert.Single(h.Transport.SentRpcMethods, m => m == "skills/extraRoots/set");
        Assert.Contains(h.Transport.Sent, m => m["method"]?.ToString() == "skills/list" && m["params"]?["forceReload"]?.GetValue<bool>() == true);
        // A skill or plugin changed in Codex's profile waits for a rescan too, which reads the profile again.
        InlineDispatcher.Run(() => h.Services.OnSkillProfileChanged(h.Services.Agents.For(tab.Agent).Skills!));
        Assert.True(tab.Skills.HasPendingChanges);
        h.Transport.RpcAnswers["skills/extraRoots/set"] = _ => ScriptedTransport.RpcError("Not now");
        await InlineDispatcher.RunAsync(() => tab.Skills.ReloadCommand.ExecuteAsync(null));
        Assert.NotNull(tab.Skills.Error);
        Assert.True(tab.Skills.HasPendingChanges);
        h.Transport.RpcAnswers["skills/extraRoots/set"] = _ => [];
        await InlineDispatcher.RunAsync(() => tab.Skills.ReloadCommand.ExecuteAsync(null));
        Assert.False(tab.Skills.HasPendingChanges);
        var sets = h.Transport.SentRpcMethods.Count(m => m == "skills/extraRoots/set");
        await OpenAsync(h, ClaudeCodeAgent.Instance, h.WorkFolder);
        await InlineDispatcher.RunAsync(() => tab.Skills.ReloadCommand.ExecuteAsync(null));
        Assert.Equal(sets, h.Transport.SentRpcMethods.Count(m => m == "skills/extraRoots/set"));
    }

    [Fact]
    public async Task The_list_can_be_opened_again_while_an_update_check_it_was_hidden_from_still_runs()
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)));
        using var context = new SettingsContext(h.Services);
        var checking = new TaskCompletionSource<IReadOnlyDictionary<string, string?>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider
        {
            ChecksUpdates = true,
            Latest = checking.Task,
            Plugins = [new("pack@tools", "Installed", Version: "1.0", Actions: [new(SkillOperation.UpdatePlugin, "pack@tools")])],
        };
        var vm = new AgentSkillsViewModel(context, h.Services.Agents.ClaudeCode(), provider);
        var first = InlineDispatcher.RunAsync(() => vm.OpenCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => vm.IsCheckingUpdates, "the check to start");
        InlineDispatcher.Run(vm.Hide);
        Assert.True(vm.OpenCommand.CanExecute(null));
        var second = InlineDispatcher.RunAsync(() => vm.OpenCommand.ExecuteAsync(null));
        await TabTestHarness.Eventually(() => vm.HasResult && vm.IsCheckingUpdates, "the list again");
        checking.SetResult(new Dictionary<string, string?> { ["pack@tools"] = "1.1" });
        await Task.WhenAll(first, second).WaitAsync(Waiting.Timeout, TestContext.Current.CancellationToken);
        Assert.Equal("Update available: 1.1", Assert.Single(vm.Plugins).Update);
        vm.Hide();
    }

    [Fact]
    public async Task Another_tab_of_the_same_project_keeps_the_list_and_the_question_and_another_project_reads_its_own()
    {
        await using var h = new TabTestHarness();
        var runtime = h.Services.Agents.Copilot();
        await OpenAsync(h, CopilotAgent.Instance, h.WorkFolder);
        var second = await OpenAsync(h, CopilotAgent.Instance, h.WorkFolder);
        var elsewhere = await OpenAsync(h, CopilotAgent.Instance, Directory.CreateDirectory(Path.Combine(h.Root, "second")).FullName);
        runtime.UseInstall(new CopilotInstall(Path.Combine(h.Root, "copilot"), new Version(1, 0, 129)));
        runtime.UseSessionFactory(h.CopilotFactory);
        using var context = new SettingsContext(h.Services) { Host = h.Shell };
        var provider = new Provider();
        var vm = new AgentSkillsViewModel(context, runtime, provider);
        InlineDispatcher.Run(() => h.Shell.SelectTab(h.Shell.AllTabs.First().Id));
        await InlineDispatcher.RunAsync(vm.OpenAsync);
        vm.MarketplaceId = "review@tools";
        vm.InstallCommand.Execute(null);
        Assert.True(vm.Confirmation.IsOpen);

        InlineDispatcher.Run(() => h.Shell.SelectTab(second.Id));
        Assert.Equal(1, provider.Reads);
        Assert.True(vm.Confirmation.IsOpen);
        Assert.Same(second.Skills, vm.Session);

        InlineDispatcher.Run(() => h.Shell.SelectTab(elsewhere.Id));
        await TabTestHarness.Eventually(() => vm.HasResult && provider.Reads == 2, "the other project's list");
        Assert.False(vm.Confirmation.IsOpen);
        vm.Hide();
    }

    [Fact]
    public void A_list_reported_again_keeps_the_rows_that_are_still_true_and_whats_unfolded()
    {
        var list = new SkillListViewModel();
        SkillEntry lint = new("lint", "Check the code", "Personal", "lint.md", Enabled: true), build = new("build", "Build it", "Personal", "build.md");
        list.Show(new([lint, build]));
        var row = list.Rows.Single(r => r.Name == "lint");
        row.ToggleCommand.Execute(null);
        var changes = 0;
        list.PropertyChanged += (_, _) => changes++;

        list.Show(new([lint with { }, build with { }]));
        Assert.Equal(0, changes);
        Assert.Same(row, list.Rows.Single(r => r.Name == "lint"));

        // What's said of it changed: a new row, still unfolded. The other's the same.
        var other = list.Rows.Single(r => r.Name == "build");
        list.Show(new([lint with { Description = "Check it all" }, build]));
        row = list.Rows.Single(r => r.Name == "lint");
        Assert.Equal(("Check it all", true), (row.Description, row.IsExpanded));
        Assert.Same(other, list.Rows.Single(r => r.Name == "build"));

        list.Show(new([]));
        list.Show(new([lint]));
        Assert.False(Assert.Single(list.Rows).IsExpanded);
    }

    private static async Task<TabViewModel> OpenAsync(TabTestHarness h, IAgentType agent, string folder)
    {
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(folder, agent: agent));
        var tab = h.Shell.SelectedTab!;
        await TabTestHarness.Eventually(() => tab.Status == TabStatus.Idle && tab.IsSettled, "the session to settle");
        return tab;
    }

    private static string MakeSkill(string root, string name)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(root, name)).FullName, "SKILL.md");
        File.WriteAllText(path, $"---\nname: {name}\ndescription: Test {name}.\n---\n");
        return path;
    }

    private sealed class Provider : IAgentSkills
    {
        public string? Profile { get; set; }
        public bool SupportsFolders => true;
        public bool SupportsPlugins => false;
        public string SourceHint => "Skill roots";
        public string? ValidateSource(string path, bool plugin) => null;
        public List<SkillAction> Writes { get; } = [];
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<SkillCatalog>? Delayed { get; set; }
        public CancellationToken ReadToken { get; private set; }
        public Task Write { get; init; } = Task.CompletedTask;
        public int Reads;
        public bool ChecksUpdates { get; init; }
        public IReadOnlyList<PluginEntry>? Plugins { get; set; }
        public Task<IReadOnlyDictionary<string, string?>> Latest { get; set; } = Task.FromResult<IReadOnlyDictionary<string, string?>>(new Dictionary<string, string?>());
        public int Checks;

        public Task<SkillCatalog> ListAsync(SkillQuery query, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Reads);
            ReadToken = cancellationToken;
            var result = Delayed ?? Task.FromResult(new SkillCatalog(
                [new("lint", "Review", "repository", Project: true, Actions: [new(SkillOperation.DisableSkill, "lint")])],
                Plugins ?? [new("format@tools", "Installed", true, Actions: [new(SkillOperation.DisablePlugin, "format@tools")])], CanInstall: true));
            Started.TrySetResult();
            return result;
        }

        public Task<IReadOnlyDictionary<string, string?>> LatestVersionsAsync(SkillQuery query, IReadOnlyList<PluginEntry> plugins,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Checks);
            return Latest;
        }

        public SkillOutcome Outcome { get; set; }

        public async Task<SkillOutcome> ApplyAsync(SkillQuery query, SkillAction action, CancellationToken cancellationToken)
        {
            Writes.Add(action);
            await Write;
            return Outcome;
        }
    }
}
