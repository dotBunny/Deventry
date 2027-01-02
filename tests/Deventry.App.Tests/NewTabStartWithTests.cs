using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.App.Tests;

/// <summary>
/// Choosing what a new tab starts with (DESIGN.md §4, "Opening a tab"): the picker's <b>Start with</b> bar, a group's tray
/// of agents on its <b>+</b>, and each folder's usual agent, account and model, which a choice in either becomes.
/// </summary>
public class NewTabStartWithTests
{
    private static string Folder(TabTestHarness h, string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(h.Root, name)).FullName;
        FolderHistory.Touch(h.Services.State, folder, h.Time.GetUtcNow(), 10);
        return folder;
    }

    private static NewTabPickerViewModel Open(TabTestHarness h)
    {
        h.Shell.NewTabCommand.Execute(null);
        return Assert.IsType<NewTabPickerViewModel>(h.Shell.Picker);
    }

    private static void KnownModels(TabTestHarness h) =>
        h.Services.State.Agents.Get<AgentState>(AgentKinds.ClaudeCode).KnownModels =
        [
            new ModelInfo("opus", "claude-opus-5-5", "Opus", null, true, ["low", "high"]),
            new ModelInfo("sonnet", "claude-sonnet-5-5", "Sonnet", null, true, ["low", "high"]),
        ];

    [Fact]
    public async Task The_bar_takes_the_highlighted_folders_usual_and_says_when_its_changed()
    {
        await using var h = new TabTestHarness();
        var api = Folder(h, "api");
        var web = Folder(h, "web");
        AgentsService.Remember(h.Services.State, FolderHistory.Normalize(api), CodexAgent.Instance);
        var picker = Open(h);

        picker.Selected = picker.All.Single(f => f.Name == "api");
        Assert.Same(CodexAgent.Instance, picker.StartAgent?.Agent);
        Assert.Equal("api's usual", picker.UsualText);

        picker.Selected = picker.All.Single(f => f.Name == "web");
        Assert.Same(ClaudeCodeAgent.Instance, picker.StartAgent?.Agent);

        // Alt+2, Codex: a change from the folder's usual, which moving the highlight puts back.
        picker.PickAgent(2);
        Assert.Same(CodexAgent.Instance, picker.StartAgent?.Agent);
        Assert.Equal("Changed from web's usual", picker.UsualText);
        picker.Selected = picker.All.Single(f => f.Name == "api");
        picker.Selected = picker.All.Single(f => f.Name == "web");
        Assert.Same(ClaudeCodeAgent.Instance, picker.StartAgent?.Agent);
        Assert.Equal("web's usual", picker.UsualText);
        Assert.Equal(["Claude Code", "Codex", "GitHub Copilot", "Google Antigravity", "Grok Build"], picker.AgentOptions.Select(o => o.Name));
        Assert.All(picker.AgentOptions, o => Assert.True(o.IsReady));
        Assert.EndsWith("Alt+1–5 the agent", picker.KeysHint, StringComparison.Ordinal);
        picker.PickAgent(4);
        Assert.Equal("Google Antigravity", picker.StartAgent?.Name);
        _ = web;
    }

    [Fact]
    public async Task Opening_with_another_agent_makes_it_the_folders_usual_and_the_rows_say_each_ones()
    {
        await using var h = new TabTestHarness();
        Folder(h, "web");
        var picker = Open(h);
        Assert.Equal("IconAgentClaudeCode", picker.Selected?.UsualIconKey);

        picker.PickAgent(2);
        await InlineDispatcher.RunAsync(() => picker.OpenCommand.ExecuteAsync(picker.Selected));

        Assert.Null(h.Shell.Picker);
        Assert.Same(CodexAgent.Instance, h.Shell.SelectedTab?.Agent);
        var again = Open(h);
        Assert.Same(CodexAgent.Instance, again.StartAgent?.Agent);
        Assert.Equal("IconAgentCodex", again.Selected?.UsualIconKey);
    }

    [Fact]
    public async Task An_account_chosen_in_the_bar_is_the_tabs_and_the_folders_from_then()
    {
        await using var h = new TabTestHarness();
        var web = Folder(h, "web");
        h.Services.Accounts.Credentials = new FakeCredentialStore();
        h.Services.Accounts.HelperExecutable = Path.Combine(h.Root, "deventry");
        var studio = await h.Services.Accounts.AddApiKeyAccountAsync("Studio", "sk-ant-studio");
        var picker = Open(h);
        Assert.True(picker.ShowsAccount);
        Assert.Equal(["Default", "Studio"], picker.AccountOptions.Select(o => o.Name));
        Assert.Null(picker.StartAccount?.Id);
        Assert.Null(picker.Selected?.UsualAccount);

        picker.StartAccount = picker.AccountOptions.Single(o => o.Name == "Studio");
        Assert.Equal("Changed from web's usual", picker.UsualText);
        await InlineDispatcher.RunAsync(() => picker.OpenCommand.ExecuteAsync(picker.Selected));

        Assert.Equal(studio.Id, h.Shell.SelectedTab?.State.AccountId);
        Assert.Equal(studio.Id, h.Services.Accounts.ForFolder(FolderHistory.Normalize(web)));
        Assert.Equal("Studio", Open(h).Selected?.UsualAccount?.Name);

        // An agent without accounts has no Account list.
        var next = Assert.IsType<NewTabPickerViewModel>(h.Shell.Picker);
        next.PickAgent(2);
        Assert.False(next.ShowsAccount);
    }

    [Fact]
    public async Task A_model_chosen_in_the_bar_is_the_folders_for_that_agent_and_Default_forgets_it()
    {
        await using var h = new TabTestHarness();
        KnownModels(h);
        var web = Folder(h, "web");
        var picker = Open(h);
        Assert.True(picker.ShowsModel);
        Assert.Equal(["Default model", "Opus", "Sonnet"], picker.ModelOptions.Select(o => o.Name));

        picker.StartModel = picker.ModelOptions.Single(o => o.Name == "Sonnet");
        await InlineDispatcher.RunAsync(() => picker.OpenCommand.ExecuteAsync(picker.Selected));
        Assert.Equal("sonnet", h.Shell.SelectedTab?.State.Overrides.Model);

        // The group's + starts the folder's next tab on it too.
        var group = h.Shell.Groups.Single();
        await InlineDispatcher.RunAsync(() => h.Shell.NewTabInGroupCommand.ExecuteAsync(group));
        Assert.Equal("sonnet", h.Shell.SelectedTab?.State.Overrides.Model);
        // Kept by its id even when the agent's offered list, which the tabs' start replaced, no longer has it.
        Assert.Equal("sonnet", Open(h).StartModel?.Value);

        var back = Assert.IsType<NewTabPickerViewModel>(h.Shell.Picker);
        back.StartModel = back.ModelOptions[0];
        await InlineDispatcher.RunAsync(() => back.OpenCommand.ExecuteAsync(back.Selected));
        Assert.Null(h.Shell.SelectedTab?.State.Overrides.Model);
        Assert.Null(AgentsService.ModelForFolder(h.Services.State, FolderHistory.Normalize(web), ClaudeCodeAgent.Instance));
    }

    [Fact]
    public async Task A_groups_tray_offers_every_ready_agent_its_usual_first()
    {
        await using var h = new TabTestHarness();
        Folder(h, "web");
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(Path.Combine(h.Root, "web"), agent: CodexAgent.Instance));
        var group = h.Shell.Groups.Single();

        var tray = h.Shell.NewTabTray(group);

        Assert.Equal(["Codex", "Claude Code", "GitHub Copilot", "Google Antigravity", "Grok Build"], tray.Select(i => i.Agent.Name));
        Assert.Equal([true, false, false, false, false], tray.Select(i => i.IsUsual));
        Assert.StartsWith("New Codex tab in web · its usual", tray[0].Tip, StringComparison.Ordinal);
        // No accounts besides Default: nothing to right-click for.
        Assert.All(tray, i => Assert.False(i.HasAccounts));

        await InlineDispatcher.RunAsync(() => h.Shell.OpenTrayAgentCommand.ExecuteAsync(tray[2]));
        Assert.Same(Deventry.Agents.Copilot.CopilotAgent.Instance, h.Shell.SelectedTab?.Agent);
        Assert.Equal("GitHub Copilot", h.Shell.NewTabTray(group)[0].Agent.Name);
    }

    [Fact]
    public async Task A_tray_agent_with_accounts_opens_under_the_one_picked_which_the_folder_keeps()
    {
        await using var h = new TabTestHarness();
        var web = Folder(h, "web");
        h.Services.Accounts.Credentials = new FakeCredentialStore();
        h.Services.Accounts.HelperExecutable = Path.Combine(h.Root, "deventry");
        var studio = await h.Services.Accounts.AddApiKeyAccountAsync("Studio", "sk-ant-studio");
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(web));
        var group = h.Shell.Groups.Single();
        var claude = h.Shell.NewTabTray(group).Single(i => i.Agent.Kind == AgentKinds.ClaudeCode);
        Assert.True(claude.HasAccounts);
        Assert.Equal(["Default", "Studio"], claude.Accounts.Select(a => a.Name));
        Assert.Contains("Right-click for another account", claude.Tip, StringComparison.Ordinal);

        await InlineDispatcher.RunAsync(() => h.Shell.OpenTrayAgentUnderAsync(claude, studio.Id));

        Assert.Equal(studio.Id, h.Shell.SelectedTab?.State.AccountId);
        Assert.Equal(studio.Id, h.Services.Accounts.ForFolder(FolderHistory.Normalize(web)));
    }

    [Fact]
    public async Task An_agent_whose_sessions_dont_sync_says_so()
    {
        await using var h = new TabTestHarness();

        Assert.Equal([true, true, false, false, false], AgentsService.AllTypes.Select(agent => agent.SupportsSessionSync));
        using var settings = new SettingsViewModel(h.Services, null);
        Assert.All(settings.AgentPages.Where(p => !p.Agent.SupportsSessionSync),
            page => Assert.Contains(page.Groups.SelectMany(g => g.Items), i => i.Key == $"agents.{page.Agent.Kind}.sessions" && i.Description!.Contains("don't sync", StringComparison.Ordinal)));
    }
}
