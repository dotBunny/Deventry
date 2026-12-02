using System.Collections.ObjectModel;
using Deventry.App.Controls;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Usage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>One limit meter in the header: session, weekly, a model's weekly limit, or an agent's quota.</summary>
public sealed partial class MeterViewModel(string label, string shortLabel) : ObservableObject
{
    /// <summary>"Session", "Weekly", a model's name, or an agent's quota: "Premium requests".</summary>
    [ObservableProperty]
    public partial string Label { get; set; } = label;

    /// <summary>Its name in the compact header (DESIGN.md §6, "Compact header"): S, W, or a model's first letter.</summary>
    [ObservableProperty]
    public partial string ShortLabel { get; set; } = shortLabel;

    /// <summary>
    /// <paramref name="label"/> as short as it can be beside the <paramref name="taken"/> short names: its first letter, or
    /// as many as tell it apart (Sonnet beside the session is So).
    /// </summary>
    public static string ShortLabelOf(string label, IReadOnlyCollection<string> taken)
    {
        var text = label.Trim();
        for (var length = 1; length < text.Length; length++)
        {
            var candidate = char.ToUpperInvariant(text[0]) + text[1..length];
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
        return text;
    }

    [ObservableProperty]
    public partial double Percent { get; set; }

    [ObservableProperty]
    public partial string PercentText { get; set; } = "";

    [ObservableProperty]
    public partial string? ResetText { get; set; }

    [ObservableProperty]
    public partial string? Tooltip { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWarning), nameof(IsCritical))]
    public partial UsageLevel Level { get; set; }

    public bool IsWarning => Level == UsageLevel.Warning;

    public bool IsCritical => Level == UsageLevel.Critical;
}

/// <summary>
/// The usage header (DESIGN.md §6, "Header meters" and "Burn trendline"): the shown agent's limits as meters, with the
/// session's countdown, sparkline and projection where its plan has a session window, and in-app usage alerts for every
/// agent. Each agent's usage comes from its <see cref="IAgentUsageSource"/> (DESIGN.md §6, "Each agent's usage"). Click
/// to open the Usage panel. Its chevron draws it taller with charts: see <c>UsageViewModel.Details.cs</c>.
/// </summary>
public sealed partial class UsageViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan SessionWindow = TimeSpan.FromHours(5);

    private readonly AppServices _services;
    private readonly UsageTracker _tracker;
    private readonly Dictionary<string, IAgentUsageSource> _sources = [];
    private readonly Dictionary<string, UsageAlerts> _alerts = [];
    // The line under the header is the shown agent's alert; the other agents' wait here until they're shown again.
    private readonly Dictionary<string, UsageAlert?> _hiddenAlerts = [];
    private readonly ITimer _clock;
    // Usage credits pay by the latest reading, whether or not their notice shows.
    private bool _creditsPaying;
    private bool _creditsNoticeDismissed;

    public UsageViewModel(AppServices services, UsageTracker tracker)
    {
        _services = services;
        _tracker = tracker;
        foreach (var agent in AgentsService.AllTypes)
        {
            SourceOf(agent);
        }
        _tracker.TurnRecorded += OnTurnRecorded;
        _tracker.TurnsImported += OnTurnsImported;
        _services.SettingsChanged += (_, _) => Refresh();
        _services.StateChanged += OnStateChanged;
        _services.UsageHistoryCleared += OnUsageHistoryCleared;
        // The countdown and projection move on even when nothing new arrives, and a reading that's asked for is asked again.
        _clock = services.Time.CreateTimer(_ => services.Dispatcher.Post(() =>
        {
            Refresh();
            if (CanRefreshUsage)
            {
                _ = ShownSource.RefreshAsync();
            }
        }), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        Refresh();
        IsDetailed = services.State.DetailedUsageHeader;
    }

    public MeterViewModel Session { get; } = new("Session", "S");

    /// <summary>
    /// The agent whose usage the header shows: the selected tab's (DESIGN.md §18, "The usage header follows the selected
    /// tab's agent"). Claude Code until a tab of another agent is selected.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AgentName), nameof(ShowsStoredHistory), nameof(ShowsReadingHistory), nameof(ShowsPastWindows), nameof(ShowsQuotaChart), nameof(CanRefreshUsage))]
    public partial IAgentType ShownAgent { get; private set; } = ClaudeCodeAgent.Instance;

    /// <summary>Tabs of more than one agent are open: the Usage panel names whose plan its session is, and gives the others a line.</summary>
    [ObservableProperty]
    public partial bool HasSeveralAgents { get; set; }

    public string AgentName => ShownAgent.Name;

    /// <summary>The shown agent's usage.</summary>
    public IAgentUsageSource ShownSource => SourceOf(ShownAgent);

    /// <summary><paramref name="agent"/>'s usage, which the header shows while one of its tabs is selected.</summary>
    public IAgentUsageSource SourceOf(IAgentType agent)
    {
        if (!_sources.TryGetValue(agent.Kind, out var source))
        {
            source = AgentUsageSources.For(agent, _services, _tracker);
            var created = source;
            created.Reported += snapshot => OnReported(created, snapshot);
            created.Changed += () => OnChanged(created);
            _sources[agent.Kind] = source;
        }
        return source;
    }

    private bool Shows(AgentUsageCapabilities capability) => ShownSource.Capabilities.HasFlag(capability);

    /// <summary>The session's sparkline and chart: the shown agent's plan has a session window to draw them against.</summary>
    public bool ShowsQuotaChart => Shows(AgentUsageCapabilities.SessionWindow);

    /// <summary>The busiest tabs, which the usage history keeps against the shown agent's plan.</summary>
    public bool ShowsStoredHistory => Shows(AgentUsageCapabilities.StoredHistory);

    /// <summary>The week's chart, which the usage history keeps the shown agent's readings for.</summary>
    public bool ShowsReadingHistory => Shows(AgentUsageCapabilities.ReadingHistory);

    /// <summary>The past sessions and weeks: the history keeps the shown agent's readings, and its plan has sessions.</summary>
    public bool ShowsPastWindows => Shows(AgentUsageCapabilities.ReadingHistory) && Shows(AgentUsageCapabilities.SessionWindow);

    /// <summary>The shown agent's reading is asked for rather than reported, so it can be asked for again.</summary>
    public bool CanRefreshUsage => Shows(AgentUsageCapabilities.RefreshOnDemand);

    /// <summary>Why the shown agent has no reading, while it hasn't: "Find and sign in to Copilot CLI…".</summary>
    [ObservableProperty]
    public partial string? UsageStatus { get; set; }

    /// <summary>What the shown agent's meters don't say: quotas that are unlimited, and counters without a limit.</summary>
    [ObservableProperty]
    public partial string? UsageNote { get; set; }

    /// <summary>The shown agent's reading has limits to draw as meters.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsFullMeters), nameof(ShowsCompactMeters))]
    public partial bool HasMeters { get; set; }

    public bool ShowsFullMeters => HasMeters && !IsCompact;

    public bool ShowsCompactMeters => HasMeters && IsCompact;

    /// <summary>The header can be drawn taller with charts: the shown agent's plan has a session or a week to chart.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails))]
    public partial bool CanShowDetails { get; set; }

    /// <summary>An agent's usage changed, shown or not: the Usage panel's lines for the others follow it.</summary>
    public event Action? AgentUsageChanged;

    /// <summary>Shows <paramref name="agent"/>'s usage: the selected tab changed to one of another agent.</summary>
    public void ShowAgent(IAgentType agent)
    {
        var source = SourceOf(agent);
        if (source.Capabilities.HasFlag(AgentUsageCapabilities.RefreshOnDemand))
        {
            _ = source.RefreshAsync();
        }
        if (agent.Kind == ShownAgent.Kind)
        {
            return;
        }
        _hiddenAlerts[ShownAgent.Kind] = Alert;
        ShownAgent = agent;
        Alert = _hiddenAlerts.Remove(agent.Kind, out var alert) ? alert : null;
        Weekly.Clear();
        Refresh();
        if (IsDetailed)
        {
            // The week's chart is the shown agent's, so it's read again for the agent now shown.
            QueryDetails();
        }
    }

    /// <summary>The session readings the sparkline and projection go by: the shown agent's.</summary>
    private IReadOnlyList<UsagePoint> History => ShownSource.History;

    /// <summary>The weekly limit across all models, then each model-specific weekly limit, then the agent's other quotas.</summary>
    public ObservableCollection<MeterViewModel> Weekly { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails))]
    public partial bool HasData { get; set; }

    [ObservableProperty]
    public partial string? ProjectionText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProjectionWarning))]
    public partial bool HitsLimitBeforeReset { get; set; }

    public bool IsProjectionWarning => HitsLimitBeforeReset;

    /// <summary>Usage over the current session window, for the sparkline.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> SessionPoints { get; set; } = [];

    /// <summary>The dotted line that continues the current rate.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> SessionProjection { get; set; } = [];

    [ObservableProperty]
    public partial DateTimeOffset? WindowStart { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? WindowEnd { get; set; }

    public double WarnPercent => _services.Settings.Usage.WarnPercent;

    public double CriticalPercent => _services.Settings.Usage.CriticalPercent;

    /// <summary>The meters on one line, without the countdown, the trendline and the line under them (DESIGN.md §6, "Compact header").</summary>
    public bool IsCompact => _services.Settings.Usage.CompactHeader;

    /// <summary>"as of 14:02" when the values are old, for example after a restart before the first poll.</summary>
    [ObservableProperty]
    public partial string? AsOfText { get; set; }

    /// <summary>
    /// The latest usage alert, shown under the header until dismissed. A threshold alert's numbers follow the session
    /// meter until its window resets, a projection alert's the projection until it stops saying the limit will be hit,
    /// and a reset alert's the limit that reset (<see cref="UsageAlerts.Refresh"/>). The session's threshold and
    /// projection alerts go once the session is used up, and while usage credits pay they give way to their notice
    /// (<see cref="UsageAlert.GivesWayToCredits"/>).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlert))]
    public partial UsageAlert? Alert { get; set; }

    public bool HasAlert => Alert is not null;

    [RelayCommand]
    private void DismissAlert() => Alert = null;

    /// <summary>
    /// While usage credits pay for Claude, what the notice under the header says: which limit is used up, until when,
    /// and what's been spent (DESIGN.md §6, "Usage credits"). It goes when they stop paying, or when dismissed, until
    /// they start paying again.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUsingCredits))]
    public partial string? CreditsNotice { get; set; }

    /// <summary>Whether the notice shows: credits are paying, and it hasn't been dismissed since they started.</summary>
    public bool IsUsingCredits => CreditsNotice is not null;

    [RelayCommand]
    private void DismissCreditsNotice()
    {
        _creditsNoticeDismissed = true;
        CreditsNotice = null;
    }

    /// <summary>The notice's button: the plan's usage on claude.ai, where usage credits are turned off or capped.</summary>
    [RelayCommand]
    private Task OpenCreditsSettingsAsync() => _services.Platform.OpenUrlAsync(AccountViewModel.ClaudeUsageUrl);

    /// <summary>Set by the view: opens the Usage panel.</summary>
    public Func<Task>? ShowUsagePanel { get; set; }

    [RelayCommand]
    private Task OpenPanelAsync()
    {
        // The panel shows every agent's usage: the readings that are asked for are asked for again.
        foreach (var source in _sources.Values.Where(s => s.Capabilities.HasFlag(AgentUsageCapabilities.RefreshOnDemand)).ToList())
        {
            _ = source.RefreshAsync();
        }
        return ShowUsagePanel?.Invoke() ?? Task.CompletedTask;
    }

    /// <summary>The Usage panel's <b>Refresh usage</b>: asks for the shown agent's reading again now.</summary>
    [RelayCommand]
    private Task RefreshUsageAsync() => ShownSource.RefreshAsync(force: true);

    /// <summary>
    /// An agent's limits were read: the header follows them while it's shown, and its alerts go out whether or not it
    /// is (DESIGN.md §6, "Each agent's usage").
    /// </summary>
    private void OnReported(IAgentUsageSource source, UsageSnapshot snapshot)
    {
        Refresh();
        if (ReferenceEquals(source, ShownSource) && source.Capabilities.HasFlag(AgentUsageCapabilities.ReadingHistory))
        {
            QueryDetailsIfDue(snapshot);
        }
        if (source.Capabilities.HasFlag(AgentUsageCapabilities.Alerts))
        {
            RaiseAlerts(source, snapshot);
        }
        AgentUsageChanged?.Invoke();
    }

    /// <summary>
    /// An agent's status, note or history changed, such as another machine's readings arriving (DESIGN.md §6, "Sharing
    /// across machines"): the trendline, the projection and the charts take them in.
    /// </summary>
    private void OnChanged(IAgentUsageSource source)
    {
        Refresh();
        if (IsDetailed && ReferenceEquals(source, ShownSource) && source.Capabilities.HasFlag(AgentUsageCapabilities.ReadingHistory))
        {
            QueryDetails();
        }
        AgentUsageChanged?.Invoke();
    }

    /// <summary>
    /// The line under the header, and an OS notification when Deventry isn't in front (DESIGN.md §6, §10), for each
    /// alert <paramref name="snapshot"/> raises. Each agent's limits have alerts of their own, which name it while
    /// another agent is in use (DESIGN.md §18, "A limit alert names its agent").
    /// </summary>
    private void RaiseAlerts(IAgentUsageSource source, UsageSnapshot snapshot)
    {
        var agent = source.Agent;
        if (!_alerts.TryGetValue(agent.Kind, out var alerts))
        {
            _alerts[agent.Kind] = alerts = new UsageAlerts(_services.Time);
        }
        var usage = _services.Settings.Usage;
        var isClaude = agent.Kind == AgentKinds.ClaudeCode;
        var credits = source.Capabilities.HasFlag(AgentUsageCapabilities.Credits);
        foreach (var alert in alerts.Observe(snapshot, Projection(snapshot, source.History), usage.WarnPercent, usage.CriticalPercent))
        {
            // Usage credits have their notice under the header already, which says more than the session's alerts
            // while they pay.
            if (alert.Kind != UsageAlertKind.UsingCredits && !(credits && _creditsPaying && alert.GivesWayToCredits))
            {
                // As it is now: a warning of the limit raised as the session is used up gets no line, only its notification.
                ShowAlert(agent, UsageAlerts.Refresh(alert, snapshot, Projection(snapshot, source.History), _services.Time.GetUtcNow()));
            }
            // Claude Code's keep the titles and keys they had before there were other agents, while it's the only one in use.
            var named = !isClaude || _sources.Values.Any(s => s != source && s.Current is not null);
            var title = named ? $"{agent.ShortName}: {alert.Title}" : alert.Title;
            _services.Notifications.Notify(NotificationKind.UsageAlert, title, alert.Message, key: isClaude ? alert.Kind.ToString() : $"{agent.Kind}:{alert.Kind}");
        }
    }

    /// <summary>The line under the header while <paramref name="agent"/>'s usage is shown; kept for when it is, otherwise.</summary>
    private void ShowAlert(IAgentType agent, UsageAlert? alert)
    {
        if (agent.Kind == ShownAgent.Kind)
        {
            Alert = alert;
        }
        else
        {
            _hiddenAlerts[agent.Kind] = alert;
        }
    }

    private BurnProjection? Projection(UsageSnapshot snapshot, IReadOnlyList<UsagePoint> history) =>
        snapshot.Session is { } session
            ? BurnRate.Project(history, session.Percent, session.ResetsAt, _services.Time.GetUtcNow(), TimeSpan.FromMinutes(_services.Settings.Usage.BurnRateWindowMinutes))
            : null;

    private void Refresh()
    {
        OnPropertyChanged(nameof(WarnPercent));
        OnPropertyChanged(nameof(CriticalPercent));
        OnPropertyChanged(nameof(IsCompact));
        OnPropertyChanged(nameof(ShowsFullMeters));
        OnPropertyChanged(nameof(ShowsCompactMeters));
        var source = ShownSource;
        var snapshot = source.Current;
        UsageStatus = source.Status;
        UsageNote = source.Note;
        HasMeters = snapshot is not null && (snapshot.Session is not null || snapshot.WeeklyAll is not null || snapshot.Quotas.Count > 0);
        CanShowDetails = snapshot is not null && (snapshot.Session is not null || snapshot.WeeklyAll is not null);
        HasData = HasMeters || UsageStatus is not null || UsageNote is not null;
        var now = _services.Time.GetUtcNow();
        // Usage credits are Claude's plan's (DESIGN.md §6).
        RefreshCredits(source.Capabilities.HasFlag(AgentUsageCapabilities.Credits) ? snapshot : null, now);
        if (snapshot is null)
        {
            // Nothing to measure: the line under the meters says what's known without a limit, or why there's nothing.
            ProjectionText = UsageNote ?? UsageStatus;
            HitsLimitBeforeReset = false;
            ClearSession();
            Weekly.Clear();
            AsOfText = null;
            return;
        }
        var usage = _services.Settings.Usage;
        AsOfText = now - snapshot.AsOf > TimeSpan.FromMinutes(10) ? $"as of {snapshot.AsOf.ToLocalTime():t}" : null;

        BurnProjection? projection = null;
        var quotas = snapshot.Quotas;
        // Without a session window, the agent's first quota takes the session meter's place, and the rest follow it.
        var quotaFirst = snapshot.Session is null && snapshot.WeeklyAll is null && quotas.Count > 0;
        if (snapshot.Session is { } session)
        {
            NameSession("Session", "S");
            Fill(Session, session, now, weekly: false);
            projection = Projection(snapshot, History)!;
            ProjectionText = projection.Describe();
            HitsLimitBeforeReset = projection.HitsLimitBeforeReset;
            WindowEnd = session.ResetsAt;
            WindowStart = session.ResetsAt - SessionWindow;
            SessionPoints = History.Select(p => new ChartPoint(p.Time, p.Percent)).Append(new ChartPoint(now, session.Percent)).ToArray();
            SessionProjection = ProjectionLine(projection, session.ResetsAt, now);
        }
        else
        {
            if (quotaFirst)
            {
                NameSession(quotas[0].Label, MeterViewModel.ShortLabelOf(quotas[0].Label, []));
                Fill(Session, quotas[0], now, weekly: false);
            }
            else
            {
                NameSession("Session", "S");
                ClearSession();
            }
            ProjectionText = UsageNote ?? UsageStatus;
            HitsLimitBeforeReset = false;
            SessionPoints = [];
            SessionProjection = [];
            WindowStart = null;
            WindowEnd = null;
        }
        if (Alert is { } alert)
        {
            // The line under the header keeps saying what the meters and the projection say.
            Alert = UsageAlerts.Refresh(alert, snapshot, projection, now);
        }

        var weekly = new List<LimitReading>();
        if (snapshot.WeeklyAll is { } all)
        {
            weekly.Add(all);
        }
        if (source.Capabilities.HasFlag(AgentUsageCapabilities.ModelLimits) && usage.ShowModelMeters && _tracker.ModelLimitsAvailable)
        {
            weekly.AddRange(snapshot.WeeklyModels);
        }
        weekly.AddRange(quotaFirst ? quotas.Skip(1) : quotas);
        // Keep meter objects stable so the header doesn't flicker.
        var labels = weekly.Select(r => WeeklyLabel(r)).ToList();
        for (var i = Weekly.Count - 1; i >= 0; i--)
        {
            if (!labels.Contains(Weekly[i].Label))
            {
                Weekly.RemoveAt(i);
            }
        }
        foreach (var reading in weekly)
        {
            var label = WeeklyLabel(reading);
            var meter = Weekly.FirstOrDefault(m => m.Label == label);
            if (meter is null)
            {
                meter = new MeterViewModel(label, MeterViewModel.ShortLabelOf(label, [Session.ShortLabel, .. Weekly.Select(m => m.ShortLabel)]));
                Weekly.Add(meter);
            }
            Fill(meter, reading, now, weekly: true);
        }

        if (IsDetailed && CanShowDetails)
        {
            RefreshDetails(snapshot, projection, now);
        }
    }

    /// <summary>The first meter's names: the session's, or the quota that takes its place.</summary>
    private void NameSession(string label, string shortLabel)
    {
        Session.Label = label;
        Session.ShortLabel = shortLabel;
    }

    private void ClearSession()
    {
        Session.Percent = 0;
        Session.PercentText = "";
        Session.Level = UsageLevel.Normal;
        Session.ResetText = null;
        Session.Tooltip = null;
        SessionPoints = [];
        SessionProjection = [];
        WindowStart = null;
        WindowEnd = null;
    }

    /// <summary>
    /// The credits notice from the latest reading. It ends once the limit resets, without waiting for a reading to say so.
    /// When credits start paying, the session's alerts give way to it; once they stop, a dismissed notice can show again.
    /// </summary>
    private void RefreshCredits(UsageSnapshot? snapshot, DateTimeOffset now)
    {
        var use = CreditUse.From(snapshot, now);
        if (use is not null && !_creditsPaying && Alert is { GivesWayToCredits: true })
        {
            Alert = null;
        }
        _creditsPaying = use is not null;
        _creditsNoticeDismissed &= _creditsPaying;
        CreditsNotice = _creditsNoticeDismissed ? null : use?.Describe(_services.Time);
    }

    /// <summary>
    /// The dotted line that carries the rate on from now: to where it hits the limit, or to the reset. None when
    /// there's no rate, or the reset isn't known.
    /// </summary>
    private static IReadOnlyList<ChartPoint> ProjectionLine(BurnProjection projection, DateTimeOffset? resetsAt, DateTimeOffset now) =>
        projection is { IsIdle: false, RatePerHour: > 0 } && resetsAt is { } end
            ? [new ChartPoint(now, projection.CurrentPercent), new ChartPoint(projection.LimitAt is { } limit && limit < end ? limit : end, Math.Min(100, projection.PercentAtReset ?? 100))]
            : [];

    private void Fill(MeterViewModel meter, LimitReading reading, DateTimeOffset now, bool weekly)
    {
        var usage = _services.Settings.Usage;
        meter.Percent = Math.Clamp(reading.Percent, 0, 100);
        meter.PercentText = $"{reading.Percent:0}%";
        meter.Level = BurnRate.Level(reading.Percent, usage.WarnPercent, usage.CriticalPercent);
        if (reading.ResetsAt is { } resets)
        {
            var local = resets.ToLocalTime();
            // A quota's month resets on a day; a week's at a time on a weekday; the session's soon enough to count down.
            meter.ResetText = reading.Kind == LimitKind.Quota ? $"resets {local:MMM d}"
                : weekly ? $"resets {local:ddd} {local:t}"
                : $"resets in {BurnRate.FormatCountdown(resets - now)}";
            meter.Tooltip = $"{meter.Label}: {reading.Percent:0}% used. Resets {local:dddd, MMM d} at {local:t}.";
        }
        else
        {
            meter.ResetText = null;
            meter.Tooltip = $"{meter.Label}: {reading.Percent:0}% used.";
        }
    }

    private static string WeeklyLabel(LimitReading reading) => reading.Kind == LimitKind.WeeklyAll ? "Weekly" : reading.Label;

    public void Dispose()
    {
        _tracker.TurnRecorded -= OnTurnRecorded;
        _tracker.TurnsImported -= OnTurnsImported;
        _services.StateChanged -= OnStateChanged;
        _services.UsageHistoryCleared -= OnUsageHistoryCleared;
        foreach (var source in _sources.Values)
        {
            source.Dispose();
        }
        // A read of the history still running is dropped.
        _detailsQueries++;
        _clock.Dispose();
    }
}
