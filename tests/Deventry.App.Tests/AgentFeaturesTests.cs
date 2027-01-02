using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.Settings;
using Deventry.Core.Agents;

namespace Deventry.App.Tests;

/// <summary>
/// What a tab shows for what its agent can't do (DESIGN.md §18, "Agents side by side"): its menu and Tab settings leave
/// it out and say so in a line, its composer bar has what only some agents have after a divider, and Settings → Agents
/// → All agents has the table of what each agent can do.
/// </summary>
public sealed class AgentFeaturesTests
{
    private static async Task<TabViewModel> OpenAsync(TabTestHarness h, IAgentType agent)
    {
        await InlineDispatcher.RunAsync(() => h.Shell.OpenFolderAsync(h.WorkFolder, agent: agent));
        return h.Shell.SelectedTab!;
    }

    [Fact]
    public async Task A_tabs_menu_ends_with_what_its_agent_cant_do()
    {
        await using var h = new TabTestHarness();
        var claude = await OpenAsync(h, ClaudeCodeAgent.Instance);
        var codex = await OpenAsync(h, CodexAgent.Instance);
        var copilot = await OpenAsync(h, CopilotAgent.Instance);

        Assert.False(claude.HasMissingFeatures);
        Assert.Equal("Codex can't connect to the Claude app or use usage credits.", codex.MissingFeaturesLine);
        Assert.Equal("GitHub Copilot can't go back to an earlier message or duplicate the tab, sync to other machines, be a thread, "
            + "connect to the Claude app or use usage credits.", copilot.MissingFeaturesLine);
    }

    [Fact]
    public async Task What_each_agent_can_do_opens_Settings_at_its_table()
    {
        await using var h = new TabTestHarness();
        SettingsOpening? opening = null;
        h.Shell.ShowSettingsWindow = o =>
        {
            opening = o;
            return Task.CompletedTask;
        };

        await h.Shell.ShowAgentFeaturesCommand.ExecuteAsync(null);

        Assert.Equal((SettingsCategory.AllAgents, AllAgentsPage.FeaturesKey), (opening!.Category, opening.Key));
        using var settings = new SettingsViewModel(h.Services, null, opening: opening);
        Assert.True(settings.AllAgents.FindGroup(AllAgentsPage.FeaturesKey)!.IsHighlighted);
    }

    [Fact]
    public async Task The_table_has_a_row_for_each_feature_with_each_agents_mark()
    {
        await using var h = new TabTestHarness();
        using var settings = new SettingsViewModel(h.Services, null);

        var rows = settings.AllAgents.Features;
        Assert.Equal(AgentFeatureList.All.Count, rows.Count);
        var copies = rows[0];
        Assert.Equal(["Claude Code can", "Codex can", "GitHub Copilot can't", "Google Antigravity can", "Grok Build can't"], copies.Cells.Select(c => c.Tip));
        Assert.Equal(["✓", "✓", "—", "✓", "—"], copies.Cells.Select(c => c.Mark));
        Assert.Equal("https://deventry.app/conversation/rewind-and-branch/", copies.GuideUrl);
        Assert.Equal("Go back to an earlier message, branch and open a copy", copies.Name);
        // Codex runs under an API key too, but on no cloud provider or local model
        Assert.Equal(["✓", "✓", "—", "—", "—"], rows.Single(r => r.Name == "Run a folder or a tab under an API key").Cells.Select(c => c.Mark));
        Assert.Equal(["✓", "—", "—", "—", "—"], rows.Single(r => r.Name == "Run on a cloud provider or a local model").Cells.Select(c => c.Mark));
        Assert.Equal(["✓", "—", "—", "—", "—"], rows.Single(r => r.Name == "Show its MCP servers, and sign in to them").Cells.Select(c => c.Mark));
        // The rows describe the agents: search finds their section, not a feature before the settings it shares a word with
        settings.SearchText = "worktree";
        Assert.NotEqual(SettingsCategory.AllAgents, settings.SearchResults[0].Category);
        settings.SearchText = "what each agent";
        Assert.Equal((SettingsCategory.AllAgents, "What each agent can do"), (settings.SearchResults[0].Category, settings.SearchResults[0].Label));
        // Claude Code has everything the table lists
        Assert.All(rows, row => Assert.True(row.Cells[0].Has));
    }

    [Fact]
    public async Task Tab_settings_names_the_agent_and_shows_only_what_applies_to_it()
    {
        await using var h = new TabTestHarness();
        var claude = await OpenAsync(h, ClaudeCodeAgent.Instance);
        var codex = await OpenAsync(h, CodexAgent.Instance);
        var copilot = await OpenAsync(h, CopilotAgent.Instance);

        var forClaude = new TabSettingsViewModel(h.Services, claude, () => { });
        var forCodex = new TabSettingsViewModel(h.Services, codex, () => { });
        var forCopilot = new TabSettingsViewModel(h.Services, copilot, () => { });

        Assert.EndsWith(" · GitHub Copilot", forCopilot.Title, StringComparison.Ordinal);
        Assert.Equal((true, true, true, true), (forClaude.ShowsLimits, forClaude.ShowsContinueAfterLimitReset, forClaude.ShowsSyncToLibrary, forClaude.ShowsRemoteControl));
        Assert.Null(forClaude.MissingFeaturesLine);
        Assert.Equal((true, true, true, false), (forCodex.ShowsLimits, forCodex.ShowsContinueAfterLimitReset, forCodex.ShowsSyncToLibrary, forCodex.ShowsRemoteControl));
        Assert.Equal("Usage credits and the Claude app aren't Codex's.", forCodex.MissingFeaturesLine);
        Assert.Equal((false, false, false, false), (forCopilot.ShowsLimits, forCopilot.ShowsContinueAfterLimitReset, forCopilot.ShowsSyncToLibrary, forCopilot.ShowsRemoteControl));
        Assert.Equal("Limits, usage credits, syncing and the Claude app aren't GitHub Copilot's.", forCopilot.MissingFeaturesLine);
    }

    [Fact]
    public async Task The_composer_bar_has_the_agents_own_controls_after_a_divider_only_for_an_agent_that_has_them()
    {
        await using var h = new TabTestHarness();
        var claude = await OpenAsync(h, ClaudeCodeAgent.Instance);
        var codex = await OpenAsync(h, CodexAgent.Instance);
        var copilot = await OpenAsync(h, CopilotAgent.Instance);

        Assert.Equal([true, false, false], new[] { claude, codex, copilot }.Select(t => t.HasAgentOwnControls));
        Assert.Equal("Default effort", claude.EffortLevelName);
    }
}
