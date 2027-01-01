using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.App.Controls;
using Deventry.App.Services;
using Deventry.Core;
using Deventry.Core.Agents;
using Deventry.Core.Settings;
using Deventry.Usage;

namespace Deventry.App.ViewModels;

/// <summary>An agent in the Usage window's <b>Agent</b> list, or <b>All agents</b> (DESIGN.md §6, "Each agent's usage").</summary>
public sealed record UsageAgentChoice(IAgentType? Agent)
{
    public string Name => Agent?.Name ?? "All agents";

    public string IconKey => Agent?.IconKey ?? "IconAgentsAll";

    public override string ToString() => Name;
}

/// <summary>A limit of an agent, as the window shows it: its name, its percent and when it resets.</summary>
public sealed record UsageLimitLine(string Label, double Percent, string PercentText, string? ResetText, bool IsWarning, bool IsCritical);

/// <summary>
/// An agent's card under <b>All agents</b>: its plan, its session's and week's limits, or its month's for one without them,
/// and its session so far as a small chart; or that it says none. Picking it shows the window for it.
/// </summary>
public sealed record UsageAgentCard(IAgentType Agent, string? Plan, IReadOnlyList<UsageLimitLine> Limits, string? NoLimitsText,
    IReadOnlyList<ChartPoint> Points, IReadOnlyList<ChartPoint> Projection, DateTimeOffset? WindowStart, DateTimeOffset? WindowEnd, IRelayCommand<UsageAgentCard?> Pick)
{
    public string Name => Agent.Name;

    public string IconKey => Agent.IconKey;

    public bool HasLimits => Limits.Count > 0;

    public bool HasChart => Points.Count > 1 && WindowStart is not null;
}

/// <summary>
/// An agent's row in <b>By agent</b>: its tokens, turns and cost over the period, from its own session window's start for
/// <b>This session window</b>, and its share of the tokens for the bar.
/// </summary>
public sealed record UsageAgentRow(string Name, string IconKey, string Tokens, string Turns, string Cost, string? Since, double Share);

public sealed partial class UsagePanelViewModel
{
    /// <summary>
    /// <b>All agents</b>, then each agent in use: one the header shows (signed in, or with a tab open), or that has said its
    /// limits or has turns in the last 30 days.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAgentChoice))]
    public partial IReadOnlyList<UsageAgentChoice> AgentChoices { get; private set; } = [];

    /// <summary>The window's agent, whose usage every section shows, or <b>All agents</b>. It opens on the selected tab's.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllAgents), nameof(IsOneAgent))]
    public partial UsageAgentChoice SelectedAgent { get; set; } = new(null);

    partial void OnSelectedAgentChanged(UsageAgentChoice value)
    {
        if (_ready)
        {
            RefreshAgents();
            Refresh();
        }
    }

    private readonly bool _ready;

    /// <summary>The list shows once more than one agent is in use; with one, the window is that agent's, as it always was.</summary>
    public bool ShowsAgentChoice => AgentChoices.Count > 2;

    public bool IsAllAgents => SelectedAgent.Agent is null;

    public bool IsOneAgent => SelectedAgent.Agent is not null;

    /// <summary>Agents seen in the history's turns, so one whose tab is gone still has its choice.</summary>
    private readonly HashSet<string> _agentsWithTurns = new(StringComparer.Ordinal);

    private void ReadAgentChoices()
    {
        var inUse = AgentsService.AllTypes
            .Where(a => (_headerOf?.Invoke(a) is { } header ? header.IsInUse : AgentsService.CanStart(_services, a))
                || _tracker.ReadingOf(a) is not null || _agentsWithTurns.Contains(a.Kind))
            .ToList();
        var choices = new List<UsageAgentChoice> { AgentChoices.FirstOrDefault(c => c.Agent is null) ?? new(null) };
        choices.AddRange(inUse.Select(a => AgentChoices.FirstOrDefault(c => c.Agent?.Kind == a.Kind) ?? new UsageAgentChoice(a)));
        if (!choices.SequenceEqual(AgentChoices))
        {
            var selected = SelectedAgent;
            AgentChoices = choices;
            // The same choice, so the list keeps it; with one agent, the window is its.
            SelectedAgent = ChoiceFor(selected.Agent);
        }
    }

    /// <summary>The agent's choice; with only one agent in use, that one's, as there's no list to choose another.</summary>
    private UsageAgentChoice ChoiceFor(IAgentType? agent) => AgentChoices.Count == 2
        ? AgentChoices[1]
        : AgentChoices.FirstOrDefault(c => c.Agent?.Kind == agent?.Kind) ?? AgentChoices[0];

    /// <summary>Shows the agent, as its own <b>Usage window</b> in the header does.</summary>
    public void Show(IAgentType agent) => SelectedAgent = ChoiceFor(agent);

    [RelayCommand]
    private void PickCard(UsageAgentCard? card)
    {
        if (card is not null && AgentChoices.FirstOrDefault(c => c.Agent?.Kind == card.Agent.Kind) is { } choice)
        {
            SelectedAgent = choice;
        }
    }

    // ---- One agent: its session and week ----------------------------------------------------------------------------

    /// <summary>*Codex: this session (5-hour window)*, named while more than one agent is in use.</summary>
    [ObservableProperty]
    public partial string SessionTitle { get; private set; } = "This session (5-hour window)";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoLimits))]
    public partial bool HasSession { get; private set; }

    /// <summary>What the agent says instead of its limits, for one that has none to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoLimits))]
    public partial string? NoLimitsText { get; private set; }

    public bool HasNoLimits => !HasSession && NoLimitsText is not null;

    [ObservableProperty]
    public partial string SessionPercentText { get; private set; } = "";

    [ObservableProperty]
    public partial string? SessionResetText { get; private set; }

    [ObservableProperty]
    public partial string? ProjectionText { get; private set; }

    [ObservableProperty]
    public partial bool IsProjectionWarning { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> SessionPoints { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> SessionProjection { get; private set; } = [];

    [ObservableProperty]
    public partial DateTimeOffset? WindowStart { get; private set; }

    [ObservableProperty]
    public partial DateTimeOffset? WindowEnd { get; private set; }

    /// <summary>The agent's weekly limits: across its models, then each model's own.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWeek))]
    public partial IReadOnlyList<UsageLimitLine> WeekLimits { get; private set; } = [];

    public bool HasWeek => IsOneAgent && WeekLimits.Count > 0;

    /// <summary>The 5-hour limits some of the agent's models have to themselves, beside its session's.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<UsageLimitLine> SessionLimits { get; private set; } = [];

    /// <summary>When the agent said its limits, for one whose limits are read only now and then (<see cref="AgentHeaderViewModel.SaysWhenRead"/>); null for the others.</summary>
    [ObservableProperty]
    public partial string? LimitsAsOf { get; private set; }

    public double WarnPercent => _services.Settings.Usage.WarnPercent;

    public double CriticalPercent => _services.Settings.Usage.CriticalPercent;

    // ---- All agents: the cards and By agent ---------------------------------------------------------------------------

    [ObservableProperty]
    public partial IReadOnlyList<UsageAgentCard> Cards { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAgentRows))]
    public partial IReadOnlyList<UsageAgentRow> AgentRows { get; private set; } = [];

    public bool HasAgentRows => IsAllAgents && AgentRows.Count > 1;

    /// <summary>
    /// Under the token sections, when some of the period's turns have no record of each model call: findings such as an
    /// expired cache are made from those records, which only Claude Code's turns have.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFindingsNote))]
    public partial string? FindingsNote { get; private set; }

    public bool HasFindingsNote => FindingsNote is not null;

    /// <summary>Under the costs: whose prices they are, and that they're estimates.</summary>
    [ObservableProperty]
    public partial string CostNote { get; private set; } = "";

    /// <summary>Shows the agent's limits now, or each agent's card. On the UI thread.</summary>
    private void RefreshAgents()
    {
        ReadAgentChoices();
        var now = _services.Time.GetUtcNow();
        var several = AgentChoices.Count > 2;
        if (SelectedAgent.Agent is not { } agent)
        {
            Cards = [.. AgentChoices.Select(c => c.Agent).OfType<IAgentType>().Select(a => CardOf(a, now))];
            HasSession = false;
            NoLimitsText = null;
            WeekLimits = [];
            SessionLimits = [];
            LimitsAsOf = null;
            CostNote = "Costs are estimates at each maker's list price, not your bill: a plan's usage counts against its limits instead.";
            return;
        }
        Cards = [];
        CostNote = agent.Pricing is { } pricing
            ? $"Costs are {agent.Name}'s tokens at {pricing.Source}: estimates, not your bill. A plan's usage counts against its limits instead."
            : agent.BillsBy is null ? $"Deventry doesn't have {agent.Name}'s prices, so it has no costs here."
            : $"{agent.Name} doesn't price its usage by the token, so it has no costs here.";
        var reading = _tracker.ReadingOf(agent);
        // Named as the agent's details name it, when its session is some of its models' alone.
        var sessionName = reading?.Session is { } named && NameOf(agent, named) is var name && name != named.Label ? name : "this session";
        SessionTitle = $"{(several ? $"{agent.Name}: {sessionName}" : Formats.Capitalize(sessionName))} (5-hour window)";
        WeekLimits = reading is null ? [] : [.. reading.Limits.Where(l => l.Kind is not (LimitKind.Session or LimitKind.SessionModel)).Select(l => Line(agent, l, now))];
        SessionLimits = reading is null ? [] : [.. reading.Limits.Where(l => l.Kind == LimitKind.SessionModel).Select(l => Line(agent, l, now))];
        LimitsAsOf = reading is not null && _headerOf?.Invoke(agent) is { SaysWhenRead: true, AsOfText: { } said } ? Formats.Capitalize(said) : null;
        if (reading?.Session is not { } session)
        {
            HasSession = false;
            NoLimitsText = reading is null ? NoLimitsOf(agent) : null;
            SessionPoints = [];
            SessionProjection = [];
            return;
        }
        var history = HistoryOf(agent, now);
        var projection = BurnRate.Project(history, session.Percent, session.ResetsAt, now, TimeSpan.FromMinutes(_services.Settings.Usage.BurnRateWindowMinutes));
        HasSession = true;
        NoLimitsText = null;
        SessionPercentText = $"{session.Percent:0}%";
        SessionResetText = session.ResetsAt is not { } resets ? null
            : resets > now ? $"resets in {BurnRate.FormatCountdown(resets - now)}"
            : LimitsAsOf is null ? null : "has reset since";
        ProjectionText = projection.Describe();
        IsProjectionWarning = projection.HitsLimitBeforeReset;
        WindowEnd = session.ResetsAt;
        WindowStart = session.ResetsAt - BurnRate.SessionLength;
        SessionPoints = [.. history.Select(p => new ChartPoint(p.Time, p.Percent)), new ChartPoint(now, session.Percent)];
        SessionProjection = UsageViewModel.ProjectionLine(projection, session.ResetsAt, now);
    }

    /// <summary>The agent's session readings since its window began: the history's for Claude Code's plan, the tracker's for one that reports.</summary>
    private IReadOnlyList<UsagePoint> HistoryOf(IAgentType agent, DateTimeOffset now)
    {
        if (!agent.Features.HasFlag(AgentFeatures.PolledUsage))
        {
            return _tracker.HistoryOf(agent);
        }
        try
        {
            return BurnRate.SessionHistory(_tracker.Store.GetSamples(now - BurnRate.SessionLength, now));
        }
        catch (Exception)
        {
            return [];
        }
    }

    private UsageAgentCard CardOf(IAgentType agent, DateTimeOffset now)
    {
        var header = _headerOf?.Invoke(agent);
        var plan = header?.PlanText;
        if (_tracker.ReadingOf(agent) is not { } reading || (reading.Session ?? reading.WeeklyAll ?? reading.Monthly) is null)
        {
            return new UsageAgentCard(agent, plan, [], NoLimitsOf(agent), [], [], null, null, PickCardCommand);
        }
        var limits = new List<UsageLimitLine>();
        if (reading.Session is { } session)
        {
            limits.Add(Short(session, "Session"));
        }
        if (reading.WeeklyAll is { } week)
        {
            limits.Add(Short(week, "Week"));
        }
        if (limits.Count == 0 && reading.Monthly is { } month)
        {
            // What it's an allowance of, such as GitHub Copilot's premium requests, is in its tip: the bars' names are short.
            limits.Add(Named(Line(agent, month, now), "Month"));
        }
        IReadOnlyList<ChartPoint> points = [];
        IReadOnlyList<ChartPoint> projected = [];
        if (reading.Session is { } current)
        {
            var history = HistoryOf(agent, now);
            points = [.. history.Select(p => new ChartPoint(p.Time, p.Percent)), new ChartPoint(now, current.Percent)];
            projected = UsageViewModel.ProjectionLine(
                BurnRate.Project(history, current.Percent, current.ResetsAt, now, TimeSpan.FromMinutes(_services.Settings.Usage.BurnRateWindowMinutes)), current.ResetsAt, now);
        }
        return new UsageAgentCard(agent, plan, limits, null, points, projected, reading.Session?.ResetsAt - BurnRate.SessionLength, reading.Session?.ResetsAt, PickCardCommand);

        UsageLimitLine Short(LimitReading limit, string name) =>
            NameOf(agent, limit) == limit.Label ? Line(agent, limit, now) with { Label = name } : Named(Line(agent, limit, now), name);

        static UsageLimitLine Named(UsageLimitLine line, string name) =>
            line with { Label = name, ResetText = line.ResetText is { } resets ? $"{line.Label}, {resets}" : line.Label };
    }

    /// <summary>What the agent's details in the header call the limit: <i>Gemini week</i>.</summary>
    private string NameOf(IAgentType agent, LimitReading limit) => _headerOf?.Invoke(agent)?.LabelOf(limit) ?? limit.Label;

    /// <summary>What the agent's details in the header say while it has no limits to show.</summary>
    private string NoLimitsOf(IAgentType agent) =>
        _headerOf?.Invoke(agent)?.NoLimitsText ?? $"{agent.Name} hasn't said its limits yet: it says them as its tabs work.";

    private UsageLimitLine Line(IAgentType agent, LimitReading reading, DateTimeOffset now)
    {
        var name = NameOf(agent, reading);
        var usage = _services.Settings.Usage;
        var level = BurnRate.Level(reading.Percent, usage.WarnPercent, usage.CriticalPercent);
        var reset = reading.ResetsAt is not { } resets ? null
            : resets <= now && _headerOf?.Invoke(agent)?.SaysWhenRead == true ? "has reset since"
            : reading.Kind is LimitKind.Session or LimitKind.SessionModel ? $"resets in {BurnRate.FormatCountdown(resets - now)}"
            : $"resets {resets.ToLocalTime():ddd} {resets.ToLocalTime():t}";
        return new UsageLimitLine(reading.Kind == LimitKind.WeeklyAll && name == reading.Label ? "Weekly" : name, Math.Clamp(reading.Percent, 0, 100),
            $"{reading.Percent:0}%", reset, level == UsageLevel.Warning, level == UsageLevel.Critical);
    }

    /// <summary>
    /// Where the period starts for <paramref name="agent"/>: its own session window's or week's, as its limits say them,
    /// or the last 5 hours or 7 days for one that says none; the last 30 days for every agent.
    /// </summary>
    private DateTimeOffset StartOf(IAgentType agent, UsagePanelPeriod period, DateTimeOffset now)
    {
        var reading = _tracker.ReadingOf(agent);
        return period switch
        {
            UsagePanelPeriod.SessionWindow => reading?.Session?.ResetsAt is { } resets && resets > now ? resets - BurnRate.SessionLength : now - BurnRate.SessionLength,
            UsagePanelPeriod.Month => now - TimeSpan.FromDays(30),
            _ => (reading?.WeeklyAll?.ResetsAt is { } weekResets && weekResets > now ? weekResets : now) - TimeSpan.FromDays(7),
        };
    }

    /// <summary>Each agent's tokens, turns and cost over the period, in the App's order, for <b>By agent</b>.</summary>
    private IReadOnlyList<UsageAgentRow> AgentRowsOf(TokenBreakdown b, UsagePanelPeriod period, DateTimeOffset now)
    {
        var total = Math.Max(1, b.Tokens.Total);
        var rows = new List<UsageAgentRow>();
        foreach (var agent in AgentsService.AllTypes)
        {
            var stored = UsageAgents.Stored(agent.Kind);
            var turns = b.Turns.Where(t => t.Records.FirstOrDefault()?.Agent == stored).ToList();
            if (turns.Count == 0)
            {
                continue;
            }
            var tokens = turns.Sum(t => t.Tokens.Total);
            var cost = turns.Sum(t => t.CostUsd);
            var since = period == UsagePanelPeriod.SessionWindow ? $"since {StartOf(agent, period, now).ToLocalTime():t}" : null;
            rows.Add(new UsageAgentRow(agent.Name, agent.IconKey, tokens.ToString("N0", CultureInfo.CurrentCulture), TabBurnRow.TurnsText(turns.Count),
                CostText(agent, cost), since, (double)tokens / total));
        }
        return rows;
    }

    /// <summary>
    /// An agent's cost as the window says it: about so much at its list price, in its plan when it's on one, or not
    /// reported for an agent that doesn't price its usage.
    /// </summary>
    private string CostText(IAgentType agent, double cost)
    {
        if (agent.Pricing is null)
        {
            return "not reported";
        }
        var dollars = $"about {Formats.Dollars(cost)}";
        return _headerOf?.Invoke(agent)?.PlanText is { Length: > 0 } plan ? $"in your {plan} · {dollars} at list price" : dollars;
    }
}
