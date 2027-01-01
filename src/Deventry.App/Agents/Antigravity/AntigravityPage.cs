using Deventry.Agents.Antigravity;

namespace Deventry.App.ViewModels.Settings;

/// <summary>
/// Settings → Agents → Google Antigravity (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"), in the sections every
/// agent's page shares (<see cref="AgentSettingsPage"/>): the <c>agy</c> Deventry found and its updates; its own sign-in;
/// how a new Antigravity tab starts; and its sessions, which stay on this machine. What applies to every agent is All
/// agents' (<see cref="AllAgentsPage"/>). Dispose it with the window.
/// </summary>
public sealed class AntigravityPage : AgentSettingsPage
{
    private AntigravityAuth? _auth;

    public AntigravityPage(SettingsContext context, AgentUpdateViewModel? updates) : base(context, AntigravityAgent.Instance, updates)
    {
        InstalledSection("Google's coding agent. Deventry runs its CLI, agy, through its Agent Client Protocol endpoint, a tab at a time.", ["antigravity cli", "agy", "gemini"]);
        Section("accounts", "Accounts",
        [
            Info("agents.antigravity.account", "Default", "Antigravity signs itself in, as agy login does in a terminal: with your Google account in the browser.",
                keywords: ["sign in", "sign out", "login", "logout", "google"]),
        ], description: "What Antigravity tabs run under: your own sign-in.");
        NewTabsSection("Mode", "What Antigravity may do without asking. Each tab can change it.", ["ask", "plan", "accept edits", "approval"],
            modelKeywords: ["gemini"]);
        SessionsSection([]);
        Setup = new AntigravitySetupViewModel(Services);
        _auth = Services.Agents.Antigravity().Auth;
    }

    /// <summary>Another <c>agy</c> was found: whether it's signed in is asked again.</summary>
    protected override void OnRuntimeChanged()
    {
        base.OnRuntimeChanged();
        var auth = Services.Agents.Antigravity().Auth;
        if (!ReferenceEquals(_auth, auth))
        {
            _auth = auth;
            _ = Setup.CheckSignInAsync();
        }
    }

    public override string IconKey => Agent.IconKey;

    public override string Description => "Google Antigravity CLI: finding and updating it, its sign-in, and how its tabs start.";

    public override string ProgramName => "agy";

    public override string ExtraArgumentsExample => "for example --add-dir ../shared";

    protected override string PathDescription => "Empty finds Google Antigravity CLI by itself: on your PATH, or where its installer puts it. Check now looks again after a change.";

    /// <summary>Finding Antigravity, and its sign-in, as its panel on the start screen offers them.</summary>
    public AntigravitySetupViewModel Setup { get; }

    public override IAgentSignIn SignIn => Setup;

    /// <summary>While Antigravity isn't found, or is too old: the command that installs or updates it, and its instructions.</summary>
    public override object NotFound => Setup;

    public override void Dispose()
    {
        base.Dispose();
        Setup.Dispose();
    }
}
