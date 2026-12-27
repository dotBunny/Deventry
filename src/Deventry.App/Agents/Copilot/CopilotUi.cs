using Deventry.Agents.Copilot;
using Deventry.App.Services;
using Deventry.App.ViewModels;
using Deventry.Core.Agents;

namespace Deventry.App.Agents.Copilot;

/// <summary>
/// GitHub Copilot's half in the App (DESIGN.md §13, "Agents as plugins"; §18, "GitHub Copilot CLI, a third agent"): its
/// folder, its Settings page (<c>CopilotPage</c>), and nothing else of its own. Its tabs start with no steps of their own,
/// and its account shows in the header, as any agent's do through the contracts.
/// </summary>
public sealed class CopilotUi : IAgentUi
{
    public IAgentType Type => CopilotAgent.Instance;

    /// <summary>
    /// Its folder, which History reads its sessions from: <c>COPILOT_HOME</c>, the login shell's on macOS and Linux as
    /// copilot gets it, or <c>.copilot</c> in the user's profile.
    /// </summary>
    public void Prepare(AppServices services) =>
        AgentHome.Follow(services, "COPILOT_HOME", home => services.Agents.Copilot().Home = CopilotLocator.HomeFor(home, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

    public AgentHeaderViewModel CreateHeaderAgent(MainWindowViewModel window) => new CopilotHeaderViewModel(window);

    /// <summary>No limits to meter: a line of who it's signed in as, and where its usage is.</summary>
    public ViewModelBase? HeaderUsage(MainWindowViewModel window, TabViewModel? tab) => window.HeaderAgents?.For(Type);

    /// <summary>Its headless endpoint's account, once Copilot is found.</summary>
    public Task CheckSignInAsync(AppServices services) => services.Agents.Copilot().CheckSignInAsync(services.Paths.DataDirectory);

    /// <summary>Its tab in orbit-game, which Deventry answers as Copilot (<c>StandInCopilotLaunch</c>), and its past sessions.</summary>
    public AgentDemoChoice? Demo(string app) => new(CopilotDemo.Instance, app);

    public AgentSetupViewModel CreateSetup(MainWindowViewModel window) => new CopilotSetupViewModel(window.Services);

    public Avalonia.Controls.Control CreateSetupView() => new Views.CopilotSetupView();

    public ViewModels.Settings.AgentSettingsPage CreateSettingsPage(ViewModels.Settings.SettingsContext context, AgentUpdateViewModel? updates) =>
        new ViewModels.Settings.CopilotPage(context, updates);

    public Avalonia.Controls.Control CreateSettingsPageView() => new Views.Settings.CopilotPageView();

    /// <summary>None: Copilot doesn't say its plan's limits over ACP.</summary>
    public Usage.UsageSnapshot? ReadLimits(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;

    public System.Text.Json.Nodes.JsonObject? LimitReached(System.Text.Json.Nodes.JsonObject raw, DateTimeOffset now) => null;
}
