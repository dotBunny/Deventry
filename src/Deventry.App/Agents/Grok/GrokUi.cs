using Deventry.Agents.Grok;
using Deventry.App.Services;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents.Grok;

/// <summary>
/// Grok Build's half in the App (DESIGN.md §13, "Agents as plugins"; §18, "xAI Grok Build, a fifth agent"): its panels and
/// its Settings page, with its installer. Nothing of a tab's start is its own: its tabs start with no steps beyond every
/// agent's.
/// </summary>
public sealed class GrokUi : IAgentUi
{
    public IAgentType Type => GrokAgent.Instance;

    /// <summary>Nothing: Grok's own folder isn't read yet (DESIGN.md §18, "What's built").</summary>
    public void Prepare(AppServices services)
    {
    }

    public AgentHeaderViewModel CreateHeaderAgent(MainWindowViewModel window) => new GrokHeaderViewModel(window);

    /// <summary>A line of its own: whether it's signed in, which it says no more of than how.</summary>
    public ViewModelBase? HeaderUsage(MainWindowViewModel window, TabViewModel? tab) => window.HeaderAgents?.For(Type);

    /// <summary>The methods <c>grok agent stdio</c> offers as it initializes, once Grok is found.</summary>
    public Task CheckSignInAsync(AppServices services) => services.Agents.Grok().CheckSignInAsync();

    public AgentSetupViewModel CreateSetup(MainWindowViewModel window) => new GrokSetupViewModel(window.Services);

    public Avalonia.Controls.Control CreateSetupView() => new Views.GrokSetupView();

    public ViewModels.Settings.AgentSettingsPage CreateSettingsPage(ViewModels.Settings.SettingsContext context, AgentUpdateViewModel? updates) =>
        new ViewModels.Settings.GrokPage(context, updates);

    public Avalonia.Controls.Control CreateSettingsPageView() => new Views.Settings.GrokPageView();

    /// <summary>None: Grok doesn't say its plan's limits to Deventry yet.</summary>
    public Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;

    public System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;
}
