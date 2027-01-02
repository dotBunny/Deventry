using System.Globalization;
using System.Windows.Input;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Deventry.App.Services;
using Deventry.Core;
using Deventry.Core.Agents;
using Deventry.Usage;

namespace Deventry.App.ViewModels;

/// <summary>A limit in an agent's details: its name, how much of it is used, and when it resets.</summary>
public sealed record AgentLimitLine(string Label, double Percent, string PercentText, string? ResetText, bool IsWarning, bool IsCritical);

/// <summary>An action at the foot of an agent's details: its words, and what it does.</summary>
public sealed record AgentHeaderAction(string Text, ICommand Command, object? Parameter = null);

/// <summary>Another account an agent's tabs run under, in its details: its name and color, what it is, and its spend.</summary>
public sealed record AgentOtherAccount(string Name, IBrush? Brush, string Kind, string Spend);

/// <summary>
/// An agent in the header's right end (DESIGN.md §6, "The header's agents"): its line in the stack, or the card when it's
/// the only one, and its details, which clicking it opens. What every agent has is here: its provider's status, its
/// limits as it last said them, its tabs and its version. What only it knows, its account, its plan and what its
/// account menu does, is its App half's (<see cref="Agents.IAgentUi.CreateHeaderAgent"/>). Dispose it with the window.
/// </summary>
public abstract partial class AgentHeaderViewModel : ViewModelBase, IDisposable
{
    /// <summary>Numbers an agent reported longer ago than this are dimmed, and its details say when.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(1);

    protected AgentHeaderViewModel(MainWindowViewModel window, IAgentType agent)
    {
        Window = window;
        Services = window.Services;
        Agent = agent;
        Runtime = Services.Agents.For(agent);
        Status = window.ServiceStatus.For(agent);
        Runtime.Changed += Refresh;
        Status.Changed += Refresh;
    }

    protected MainWindowViewModel Window { get; }

    protected AppServices Services { get; }

    protected IAgentRuntime Runtime { get; }

    public IAgentType Agent { get; }

    public string Name => Agent.Name;

    public string ShortName => Agent.ShortName;

    public string IconKey => Agent.IconKey;

    /// <summary>Its provider's service status: its dot, and its details' first section.</summary>
    public ServiceStatusViewModel Status { get; }

    // ---- Its limits ------------------------------------------------------------------------------------------------

    /// <summary>What it last said about its limits: Claude Code's asked for, another's as its sessions report them.</summary>
    public virtual UsageSnapshot? Reading => Services.Usage?.ReadingOf(Agent);

    /// <summary>What a limit is called here and in the Usage window: as it was said, or more for an agent whose session and week are some models' alone.</summary>
    public virtual string LabelOf(LimitReading limit) => limit.Label;

    /// <summary>Its bar's limit: the session, else a month's allowance, as GitHub Copilot's premium requests (DESIGN.md §18).</summary>
    private LimitReading? Session => Reading?.Main;

    private LimitReading? Week => Reading?.WeeklyAll;

    public bool HasLimits => Session is not null || Week is not null;

    /// <summary>The line's bar: the session, or the week for an agent with only a week.</summary>
    public double BarPercent => (Session ?? Week)?.Percent ?? 0;

    public string BarText => Percent(BarPercent);

    public bool IsBarWarning => Level(BarPercent) == UsageLevel.Warning;

    public bool IsBarCritical => Level(BarPercent) == UsageLevel.Critical;

    /// <summary>The week beside the session's bar: <i>W 41%</i>; null without both.</summary>
    public string? WeekText => Session is not null && Week is { } week ? $"W {Percent(week.Percent)}" : null;

    /// <summary>The week beside the session on the card: <i>· week 41%</i>; null without both.</summary>
    public bool HasCardWeek => Session is not null && Week is not null;

    /// <summary>The week's percent, for the card's small bar under <b>Week</b>, beside the session's.</summary>
    public double WeekPercent => Week?.Percent ?? 0;

    public string WeekPercentText => Percent(WeekPercent);

    public bool IsWeekWarning => Week is not null && Level(WeekPercent) == UsageLevel.Warning;

    public bool IsWeekCritical => Week is not null && Level(WeekPercent) == UsageLevel.Critical;

    /// <summary>The higher of its limits, for its folded line.</summary>
    public double TighterPercent => Reading?.Limits.Count > 0 ? Reading.Limits.Max(l => l.Percent) : 0;

    public string TighterText => HasLimits ? Percent(TighterPercent) : "—";

    public bool IsTighterWarning => HasLimits && Level(TighterPercent) == UsageLevel.Warning;

    public bool IsTighterCritical => HasLimits && Level(TighterPercent) == UsageLevel.Critical;

    /// <summary>One of its limits is used up, and hasn't reset since: its tabs wait for the reset.</summary>
    public bool IsAtLimit => Reading?.Limits.Any(l => l.Percent >= 100 && !(l.ResetsAt <= Services.Time.GetUtcNow())) == true;

    /// <summary>It said them over an hour ago: they're dimmed.</summary>
    public bool IsStale => Reading is { } reading && Services.Time.GetUtcNow() - reading.AsOf > StaleAfter;

    /// <summary>Its limits are read only now and then, and may have moved since, so wherever they're shown it says when that was.</summary>
    public virtual bool SaysWhenRead => false;

    /// <summary>Its details say when it said them.</summary>
    public bool ShowsAsOf => Reading is not null && (IsStale || SaysWhenRead);

    /// <summary>When it said them, for its details: <i>as of 10:41</i>, or for one that says them itself, <i>as Codex said at 9:12 AM</i>.</summary>
    public string? AsOfText => Reading is not { } reading ? null
        : Agent.Features.HasFlag(AgentFeatures.PolledUsage)
            ? $"as of {TimeZoneInfo.ConvertTime(reading.AsOf, Services.Time.LocalTimeZone).ToString("t", CultureInfo.CurrentCulture)}"
            : $"as {ShortName} said {Formats.When(reading.AsOf, Services.Time)}";

    /// <summary>Each of its limits, for its details.</summary>
    public IReadOnlyList<AgentLimitLine> Limits => Reading is not { } reading ? []
        : [.. reading.Limits.Select(l => new AgentLimitLine(LabelOf(l), Math.Clamp(l.Percent, 0, 100), Percent(l.Percent), ResetText(l.ResetsAt),
            Level(l.Percent) == UsageLevel.Warning, Level(l.Percent) == UsageLevel.Critical))];

    /// <summary>Its bar's limit in words, for the header's left side while an agent of its own line is selected; null without one.</summary>
    public AgentLimitLine? MainLimit => (Session ?? Week) is { } main ? Limits.FirstOrDefault(l => l.Label == LabelOf(main)) : null;

    /// <summary>A line under its limits: what's left of the week, and more for an agent that knows more.</summary>
    public virtual string? LimitsNote => Week is { } week ? $"{Percent(Math.Max(0, 100 - week.Percent))} of the week left." : null;

    /// <summary>What its details say in place of limits it doesn't report.</summary>
    public virtual string NoLimitsText => $"{Name} hasn't said its limits yet: it says them as its tabs work.";

    private string? ResetText(DateTimeOffset? resetsAt)
    {
        if (resetsAt is not { } at)
        {
            return null;
        }
        var left = at - Services.Time.GetUtcNow();
        return left <= TimeSpan.Zero ? SaysWhenRead ? "has reset since" : "resetting"
            : left < TimeSpan.FromDays(1) ? $"resets in {Formats.Duration(left)}"
            : $"resets {Formats.Upcoming(at, Services.Time)}";
    }

    private UsageLevel Level(double percent) =>
        percent >= Services.Settings.Usage.CriticalPercent ? UsageLevel.Critical
        : percent >= Services.Settings.Usage.WarnPercent ? UsageLevel.Warning
        : UsageLevel.Normal;

    private static string Percent(double percent) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(percent):0}%");

    // ---- Its account, its App half's -------------------------------------------------------------------------------

    /// <summary>Whether it's signed in, as it last said; null until it has, or when it isn't found.</summary>
    public abstract bool? SignedIn { get; }

    /// <summary>Who it's signed in as: an email, or a GitHub login; null until it has said.</summary>
    public abstract string? AccountName { get; }

    /// <summary>Its plan, as its card and details name it: "Max plan"; null when it has none to say.</summary>
    public abstract string? PlanText { get; }

    /// <summary>A line under the account in its details: an organization, a host.</summary>
    public virtual string? AccountDetail => null;

    public bool NeedsSignIn => SignedIn == false;

    /// <summary>Its line's words where it has no limits to draw: who it's signed in as, or <i>Sign in</i>.</summary>
    public virtual string LineText => NeedsSignIn ? "Sign in" : AccountName ?? (SignedIn == true ? "Signed in" : "Checking…");

    /// <summary>Its line has words rather than a bar.</summary>
    public bool ShowsLineText => NeedsSignIn || !HasLimits;

    /// <summary>The links and actions at the foot of its details: what its account menu did.</summary>
    public virtual IReadOnlyList<AgentHeaderAction> Actions => [];

    /// <summary>The Usage window on this agent (DESIGN.md §6, "Each agent's usage"), first among its actions.</summary>
    protected AgentHeaderAction? UsageWindowAction => Window.Usage is { } usage ? new("Usage window", usage.OpenPanelCommand, Agent) : null;

    /// <summary>A link beside its limits: its plan's usage on its maker's site, or reading them again; null without one.</summary>
    public virtual AgentHeaderAction? LimitsLink => null;

    /// <summary>The link at the header's left side, which a click there follows: <see cref="LimitsLink"/>; null for the Usage window on this agent.</summary>
    public virtual AgentHeaderAction? LineLink => LimitsLink;

    /// <summary>What a click on the header's left side does: <see cref="LineLink"/>'s, or the Usage window on this agent without one.</summary>
    private AgentHeaderAction? LineAction => LineLink ?? UsageWindowAction;

    /// <summary>
    /// <see cref="LineAction"/>'s command and its parameter, which the button binds to: a null before the end of a binding's
    /// path is an error, and Avalonia disables a button whose command's binding has one.
    /// </summary>
    public ICommand? LineCommand => LineAction?.Command;

    public object? LineParameter => LineAction?.Parameter;

    /// <summary>The other accounts its tabs run under, read as its details open.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AgentOtherAccount> OtherAccounts { get; protected set; } = [];

    public bool HasOtherAccounts => OtherAccounts.Count > 0;

    partial void OnOtherAccountsChanged(IReadOnlyList<AgentOtherAccount> value) => OnPropertyChanged(nameof(HasOtherAccounts));

    /// <summary>Signed out, its details sign it in: its panel from the start screen, made as they open; null otherwise.</summary>
    [ObservableProperty]
    public partial AgentSetupViewModel? SignInPanel { get; private set; }

    public bool HasSignInPanel => SignInPanel is not null;

    partial void OnSignInPanelChanged(AgentSetupViewModel? value) => OnPropertyChanged(nameof(HasSignInPanel));

    /// <summary>Its panel from the start screen, to sign in from its details; null when it signs in another way (<see cref="SignInCommand"/>).</summary>
    protected virtual AgentSetupViewModel? CreateSignInPanel() => AgentsService.Ui(Agent).CreateSetup(Window);

    /// <summary><b>Sign in</b> in its details, for an agent with no panel there.</summary>
    public virtual ICommand? SignInCommand => null;

    public bool HasSignInCommand => NeedsSignIn && SignInCommand is not null;

    /// <summary>Its details opened: they're read now.</summary>
    public virtual void OnDetailsOpened()
    {
        if (NeedsSignIn && SignInPanel is null && CreateSignInPanel() is { } panel)
        {
            panel.BecameReady += _ => Refresh();
            SignInPanel = panel;
        }
        Refresh();
    }

    /// <summary>Its details closed.</summary>
    public void OnDetailsClosed()
    {
        SignInPanel?.Dispose();
        SignInPanel = null;
    }

    // ---- Its tabs, and the rest ------------------------------------------------------------------------------------

    private IEnumerable<TabViewModel> Tabs => Window.Shell?.AllTabs.Where(t => t.Agent.Kind == Agent.Kind) ?? [];

    public int TabCount => Tabs.Count();

    public virtual bool HasTabs => TabCount > 0;

    /// <summary><i>7 open · 2 working · 1 waiting on you</i>, or <i>none open</i>.</summary>
    public string TabsText
    {
        get
        {
            var tabs = Tabs.ToList();
            if (tabs.Count == 0)
            {
                return "none open";
            }
            var parts = new List<string> { $"{tabs.Count} open" };
            var working = tabs.Count(t => t.Status == TabStatus.Working);
            var waiting = tabs.Count(t => t.Status == TabStatus.NeedsInput);
            if (working > 0)
            {
                parts.Add($"{working} working");
            }
            if (waiting > 0)
            {
                parts.Add($"{waiting} waiting on you");
            }
            return string.Join(" · ", parts);
        }
    }

    public string? VersionText => Runtime.Installation.Current is { } install ? $"{Name} {install.Version}" : null;

    /// <summary>In the header: it's signed in, or has a tab open (DESIGN.md §6, "The header's agents").</summary>
    public bool IsInUse => SignedIn == true || HasTabs;

    /// <summary>It waits on the user: signed out, or at a limit. It takes a line before one that doesn't.</summary>
    public bool NeedsUser => NeedsSignIn || IsAtLimit;

    /// <summary>The selected tab's agent: the meters at the header's left are its.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Its details are open.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Its line in full, for its tooltip and a screen reader.</summary>
    public string Tooltip
    {
        get
        {
            var lines = new List<string> { string.Join(" · ", new[] { Name, PlanText, AccountName }.Where(s => s is not null)) };
            if (NeedsSignIn)
            {
                lines.Add("Not signed in");
            }
            lines.AddRange(Limits.Select(l => l.ResetText is null ? $"{l.Label} {l.PercentText}" : $"{l.Label} {l.PercentText}, {l.ResetText}"));
            if (IsStale && AsOfText is { } asOf)
            {
                lines.Add(Formats.Capitalize(asOf));
            }
            if (Status.IsVisible && Status.Level is not (Core.Status.ServiceLevel.Operational or Core.Status.ServiceLevel.Unknown))
            {
                lines.Add(Status.Incident is { } incident ? $"{Status.ShortText}: {incident}" : Status.ShortText);
            }
            lines.Add("Click for its details.");
            return string.Join('\n', lines);
        }
    }

    public string AccessibleName => $"{Name}: {(NeedsSignIn ? "sign-in needed" : HasLimits ? $"{BarText} used" : LineText)}";

    /// <summary>Raised when anything it shows changed, so the header can choose its lines again.</summary>
    public event Action? Changed;

    public virtual void Refresh()
    {
        OnPropertyChanged(string.Empty);
        Changed?.Invoke();
    }

    public virtual void Dispose()
    {
        Runtime.Changed -= Refresh;
        Status.Changed -= Refresh;
        OnDetailsClosed();
        GC.SuppressFinalize(this);
    }
}
