using Deventry.Agents.Copilot;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → GitHub Copilot (DESIGN.md §18, "GitHub Copilot CLI, a third agent"), in the sections every agent's
/// page shares (<see cref="AgentSettingsPage"/>): the Copilot CLI Deventry found and its updates; its own sign-in and the
/// GitHub host it signs in to; how a new Copilot tab starts; and its sessions, which stay on this machine. What applies to
/// every agent is All agents' (<see cref="AllAgentsPage"/>). Dispose it with the window.
/// </summary>
public sealed partial class CopilotPage : AgentSettingsPage
{
    private CopilotAuth? _auth;

    public CopilotPage(SettingsContext context, AgentUpdateViewModel? updates) : base(context, CopilotAgent.Instance, updates)
    {
        InstalledSection("GitHub's coding agent. Deventry runs it through its Agent Client Protocol endpoint, a tab at a time.", ["copilot cli", "github"]);
        Section("accounts", "Accounts",
        [
            Info("agents.copilot.account", "Default", "Copilot signs itself in, as copilot login does in a terminal: with your GitHub account in the browser.",
                keywords: ["sign in", "sign out", "login", "logout", "github"]),
            Setting("agents.copilot.host", "GitHub host", s => s.Agents.Copilot().Host, (s, v) => s.Agents.Copilot().Host = v,
                "Empty signs in to github.com. A GitHub Enterprise Cloud host with data residency, such as example.ghe.com, signs in there instead.",
                keywords: ["enterprise", "ghe", "data residency", "server"]),
        ], description: "What Copilot tabs run under: your own sign-in.");
        NewTabsSection("Mode", "What Copilot may do without asking. Each tab can change it.", ["agent", "plan", "autopilot", "approval"],
            modelKeywords: ["auto", "fusion"]);
        SessionsSection([]);
        SkillsSection();
        Setup = new CopilotSetupViewModel(Services);
        _auth = Services.Agents.Copilot().Auth;
    }

    protected override void OnRuntimeChanged()
    {
        base.OnRuntimeChanged();
        // Check now replaces Look again, including its account check. Account and model events don't start another.
        var auth = Services.Agents.Copilot().Auth;
        if (!ReferenceEquals(_auth, auth))
        {
            _auth = auth;
            _ = Setup.CheckSignInAsync();
        }
    }

    public override string IconKey => "IconAgentCopilot";

    public override string Description => "GitHub Copilot CLI: finding and updating it, its sign-in, and how its tabs start.";

    public override string ProgramName => "copilot";

    public override string ExtraArgumentsExample => "for example --add-dir ../shared";

    protected override string PathDescription => "Empty finds GitHub Copilot CLI by itself: on your PATH, or where its installers put it. Check now looks again after a change.";

    /// <summary>Finding Copilot, and its sign-in, as its panel on the start screen offers them.</summary>
    public CopilotSetupViewModel Setup { get; }

    public override IAgentSignIn SignIn => Setup;

    /// <summary>While Copilot isn't found: the command that installs it on this system, and its instructions.</summary>
    public override object NotFound => Setup;

    public override void Dispose()
    {
        base.Dispose();
        Setup.Dispose();
    }

    public string? Host
    {
        get => Settings.Agents.Copilot().Host;
        set => Set(string.IsNullOrWhiteSpace(value) ? null : CopilotHost.Normalize(value) ?? value.Trim(), v => Settings.Agents.Copilot().Host = v);
    }
}