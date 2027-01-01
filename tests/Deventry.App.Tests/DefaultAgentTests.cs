using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Tests;

/// <summary>
/// Settings → Tabs → Default agent (DESIGN.md §11, "The default agent"): the agent a new tab starts in a folder that
/// remembers none. The one Deventry opened on until another is chosen, and again when the chosen one can't start.
/// </summary>
public class DefaultAgentTests
{
    [Fact]
    public async Task Until_one_is_chosen_the_page_shows_Claude_Code_and_the_choices_are_every_agent_Deventry_knows()
    {
        await using var h = new TabTestHarness();
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.Tabs;

        // It's the Tabs page's first section, and not General's any more.
        Assert.Equal("newTabs", page.Groups.First().Key);
        Assert.Equal(["general.defaultAgent"], page.Groups.First().Items.Select(i => i.Key));
        Assert.Null(settings.General.FindSetting("general.defaultAgent"));
        Assert.Null(settings.General.FindGroup("newTabs"));
        Assert.Equal(AgentsService.AllTypes.Select(a => (a.Kind, a.Name)), page.DefaultAgentChoices.Select(c => (c.Value!, c.Label)));
        Assert.Equal(AgentKinds.ClaudeCode, page.DefaultAgent.Value);
        Assert.Null(h.Services.Settings.General.DefaultAgent);
        Assert.False(page.FindSetting("general.defaultAgent")!.IsChanged);
        Assert.Same(ClaudeCodeAgent.Instance, h.Services.NewTabAgent);
        Assert.Null(page.DefaultAgentNote);
    }

    [Fact]
    public async Task Until_one_is_chosen_new_tabs_follow_the_agent_Deventry_opened_on_and_showing_it_chooses_nothing()
    {
        await using var h = new TabTestHarness();
        h.Services.OpenedOnAgent = CodexAgent.Instance;
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.Tabs;
        var setting = page.FindSetting("general.defaultAgent")!;

        // The row says what new tabs start, and a list setting it as it reads, as it does when it's filled, chooses nothing.
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);
        Assert.Equal(CodexAgent.Instance.Kind, page.DefaultAgent.Value);
        page.DefaultAgent = page.DefaultAgentChoices.Single(c => c.Value == CodexAgent.Instance.Kind);
        Assert.Null(h.Services.Settings.General.DefaultAgent);
        Assert.False(setting.IsChanged);
        Assert.Null(page.DefaultAgentNote);

        // Choosing another does, though Claude Code isn't what Deventry opened on.
        page.DefaultAgent = page.DefaultAgentChoices.Single(c => c.Value == AgentKinds.ClaudeCode);
        Assert.Equal(AgentKinds.ClaudeCode, h.Services.Settings.General.DefaultAgent);
        Assert.True(setting.IsChanged);
        Assert.Same(ClaudeCodeAgent.Instance, h.Services.NewTabAgent);

        // A kind this Deventry doesn't know, such as one a newer Deventry wrote, is passed over.
        h.Services.Settings.General.DefaultAgent = "not-an-agent";
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);
        Assert.Null(page.DefaultAgentNote);
    }

    [Fact]
    public async Task Choosing_an_agent_saves_it_and_a_folder_that_remembers_none_starts_it_at_once()
    {
        await using var h = new TabTestHarness();
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.Tabs;
        var setting = page.FindSetting("general.defaultAgent")!;

        page.DefaultAgent = page.DefaultAgentChoices.Single(c => c.Value == CodexAgent.Instance.Kind);

        Assert.Equal(CodexAgent.Instance.Kind, h.Services.Settings.General.DefaultAgent);
        Assert.True(setting.IsChanged);
        Assert.True(setting.IsMachineOnly);
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);
        Assert.Same(CodexAgent.Instance, AgentsService.ForFolder(h.Services.State, h.WorkFolder, h.Services.NewTabAgent));
        // A folder whose last new tab used an agent keeps it.
        AgentsService.Remember(h.Services.State, h.WorkFolder, CopilotAgent.Instance);
        Assert.Same(CopilotAgent.Instance, AgentsService.ForFolder(h.Services.State, h.WorkFolder, h.Services.NewTabAgent));

        // Reset goes back to none chosen, so Claude Code (what Deventry opened on), and the dropdown follows.
        setting.ResetCommand.Execute(null);
        Assert.Null(h.Services.Settings.General.DefaultAgent);
        Assert.Equal(AgentKinds.ClaudeCode, page.DefaultAgent.Value);
        Assert.Same(ClaudeCodeAgent.Instance, h.Services.NewTabAgent);
    }

    [Fact]
    public async Task A_default_that_cant_start_says_so_and_new_tabs_start_the_agent_Deventry_opened_on_until_it_can()
    {
        await using var h = new TabTestHarness();
        var copilot = h.Services.Agents.Copilot();
        var program = Path.Combine(h.Root, "bin", "copilot");
        // Found, then lost: a Copilot Deventry hasn't found has no way to start a tab.
        copilot.Find = _ => Task.FromResult(new CopilotLocateResult(new CopilotInstall(program, new Version(1, 0, 129)), null, null, program));
        await InlineDispatcher.RunAsync(() => copilot.LocateCopilotAsync());
        copilot.Find = _ => Task.FromResult(new CopilotLocateResult(null, CopilotInstallProblem.NotFound, "GitHub Copilot CLI wasn't found."));
        await InlineDispatcher.RunAsync(() => copilot.LocateCopilotAsync());
        Assert.False(copilot.IsReady);
        h.Services.OpenedOnAgent = CodexAgent.Instance;
        using var settings = new SettingsViewModel(h.Services, null);
        var page = settings.Tabs;
        var changed = new List<string?>();
        page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        page.DefaultAgent = page.DefaultAgentChoices.Single(c => c.Value == CopilotAgent.Instance.Kind);

        Assert.Equal(CopilotAgent.Instance.Kind, h.Services.Settings.General.DefaultAgent);
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);
        Assert.Equal("GitHub Copilot wasn't found, so new tabs start Codex until it is.", page.DefaultAgentNote);
        Assert.True(page.HasDefaultAgentNote);

        // Found again, while the window is open: the note goes, and new tabs start it.
        copilot.Find = _ => Task.FromResult(new CopilotLocateResult(new CopilotInstall(program, new Version(1, 0, 129)), null, null, program));
        changed.Clear();
        await InlineDispatcher.RunAsync(() => copilot.LocateCopilotAsync());

        Assert.Contains(nameof(page.DefaultAgentNote), changed);
        Assert.Null(page.DefaultAgentNote);
        Assert.Same(CopilotAgent.Instance, h.Services.NewTabAgent);
    }

    [Fact]
    public async Task A_default_the_launch_cant_tell_from_the_agent_it_opened_on_has_nothing_to_say()
    {
        await using var h = new TabTestHarness();
        var codex = h.Services.Agents.Codex();
        var program = Path.Combine(h.Root, "bin", "codex");
        codex.Find = _ => Task.FromResult(new CodexLocateResult(new CodexInstall(program, new Version(0, 179, 0)), null, null, program));
        await InlineDispatcher.RunAsync(() => codex.LocateCodexAsync());
        codex.Find = _ => Task.FromResult(new CodexLocateResult(null, CodexInstallProblem.NotFound, "Codex wasn't found."));
        await InlineDispatcher.RunAsync(() => codex.LocateCodexAsync());
        h.Services.Settings.General.DefaultAgent = CodexAgent.Instance.Kind;
        h.Services.OpenedOnAgent = CodexAgent.Instance;
        using var settings = new SettingsViewModel(h.Services, null);

        Assert.False(codex.IsReady);
        Assert.Same(CodexAgent.Instance, h.Services.NewTabAgent);
        Assert.Null(settings.Tabs.DefaultAgentNote);
    }

    [Fact]
    public async Task Use_in_every_folder_asks_first_then_each_folder_forgets_its_usual_agent_and_the_sidebar_follows()
    {
        await using var h = new TabTestHarness();
        var other = Directory.CreateDirectory(Path.Combine(h.Root, "other")).FullName;
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: ClaudeCodeAgent.Instance));
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(other, agent: CopilotAgent.Instance));
        var work = h.Shell.Groups.Single(g => g.Folder == h.WorkFolder);
        Assert.Equal(ClaudeCodeAgent.Instance.Kind, work.UsualAgent?.Kind);
        using var settings = new SettingsViewModel(h.Services, null, host: h.Shell);
        var page = settings.Tabs;
        page.DefaultAgent = page.DefaultAgentChoices.Single(c => c.Value == CodexAgent.Instance.Kind);
        Assert.True(page.CanUseDefaultAgentEverywhere);
        Assert.Equal(2, h.Services.State.FolderAgents.Count);

        // Asks first: nothing changes until it's confirmed, and Cancel leaves it all as it was.
        page.UseDefaultAgentEverywhereCommand.Execute(null);
        Assert.True(page.UseEverywhereConfirmation.IsOpen);
        Assert.Contains("Codex", page.UseEverywhereText, StringComparison.Ordinal);
        Assert.Equal(2, h.Services.State.FolderAgents.Count);
        page.UseEverywhereConfirmation.CancelCommand.Execute(null);
        Assert.False(page.UseEverywhereConfirmation.IsOpen);
        Assert.Equal(2, h.Services.State.FolderAgents.Count);
        Assert.Null(page.UsedEverywhereText);

        page.UseDefaultAgentEverywhereCommand.Execute(null);
        await InlineDispatcher.RunAsync(() => page.UseEverywhereConfirmation.ConfirmCommand.ExecuteAsync(null));

        Assert.Empty(h.Services.State.FolderAgents);
        Assert.Equal("2 folders forgot their usual agent.", page.UsedEverywhereText);
        Assert.False(page.UseEverywhereConfirmation.IsOpen);
        Assert.False(page.CanUseDefaultAgentEverywhere);
        Assert.False(page.UseDefaultAgentEverywhereCommand.CanExecute(null));
        // Their next new tabs start Codex, and the sidebar's labels say so. Tabs that are open keep their agents.
        Assert.All(h.Shell.Groups, g => Assert.Equal(CodexAgent.Instance.Kind, g.UsualAgent?.Kind));
        Assert.Equal([ClaudeCodeAgent.Instance.Kind, CopilotAgent.Instance.Kind], h.Shell.AllTabs.Select(t => t.Agent.Kind));
        Assert.Same(CodexAgent.Instance, h.Shell.UsualAgentFor(other));
        Assert.Same(CodexAgent.Instance, h.Shell.UsualAgentFor(h.WorkFolder));
    }

    [Fact]
    public async Task Choosing_another_default_moves_the_labels_of_folders_that_remember_none()
    {
        await using var h = new TabTestHarness();
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder));
        var group = Assert.Single(h.Shell.Groups);
        Assert.Equal(ClaudeCodeAgent.Instance.Kind, group.UsualAgent?.Kind);
        using var settings = new SettingsViewModel(h.Services, null, host: h.Shell);
        var page = settings.Tabs;

        page.DefaultAgent = page.DefaultAgentChoices.Single(c => c.Value == CodexAgent.Instance.Kind);

        Assert.Equal(CodexAgent.Instance.Kind, group.UsualAgent?.Kind);
        Assert.Equal("New tabs here start Codex", group.UsualAgentTip);

        // Reset puts Claude Code back, and the labels follow that too.
        page.FindSetting("general.defaultAgent")!.ResetCommand.Execute(null);

        Assert.Equal(ClaudeCodeAgent.Instance.Kind, group.UsualAgent?.Kind);
        Assert.Equal("New tabs here start Claude Code", group.UsualAgentTip);
    }

    [Fact]
    public async Task The_page_is_found_by_the_names_of_the_agents_and_of_what_it_does()
    {
        await using var h = new TabTestHarness();
        using var settings = new SettingsViewModel(h.Services, null);

        foreach (var words in new[] { "default agent", "which agent", "copilot", "codex", "new tab" })
        {
            settings.SearchText = words;
            Assert.Contains(settings.SearchResults, r => r.Key == "general.defaultAgent");
        }
    }
}
