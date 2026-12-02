using System.Globalization;
using Deventry.Core.Agents;
using Deventry.Core.Copilot;
using Deventry.Usage;

namespace Deventry.App.Services;

/// <summary>What an agent's usage offers beyond its limits' readings (DESIGN.md §6, "Each agent's usage").</summary>
[Flags]
public enum AgentUsageCapabilities
{
    None = 0,

    /// <summary>Its limits raise usage alerts: thresholds, the projection, and a limit resetting.</summary>
    Alerts = 1 << 0,

    /// <summary>
    /// The usage history keeps its plan's samples and its tabs' turns against them: the busiest tabs, and the samples
    /// other machines share (DESIGN.md §6, "Usage history").
    /// </summary>
    StoredHistory = 1 << 1,

    /// <summary>Usage credits pay past its limits (DESIGN.md §6, "Usage credits").</summary>
    Credits = 1 << 2,

    /// <summary>Its reading is asked for rather than reported with each turn, so it can be checked again.</summary>
    RefreshOnDemand = 1 << 3,

    /// <summary>A five-hour session window, which the session's charts and projection draw.</summary>
    SessionWindow = 1 << 4,

    /// <summary>Weekly limits of its own for some models, which Settings → Usage → Show model meters shows.</summary>
    ModelLimits = 1 << 5,

    /// <summary>
    /// The usage history keeps its limits' readings over time: the week's chart, the past sessions and weeks, and a
    /// quota's chart over its month.
    /// </summary>
    ReadingHistory = 1 << 6,
}

/// <summary>
/// One agent's usage, as the usage header and the Usage panel show it (DESIGN.md §6, "Each agent's usage"): its latest
/// reading of its limits, the session's readings so far, and what to say when it has none.
/// </summary>
public interface IAgentUsageSource : IDisposable
{
    IAgentType Agent { get; }

    AgentUsageCapabilities Capabilities { get; }

    /// <summary>The latest reading of its limits; null until it reports one.</summary>
    UsageSnapshot? Current { get; }

    /// <summary>The session window's readings, for the trendline and the projection.</summary>
    IReadOnlyList<UsagePoint> History { get; }

    /// <summary>Why there's no reading, while there isn't one: "Find and sign in to Copilot CLI…".</summary>
    string? Status { get; }

    /// <summary>What the meters don't show, such as limits that are unlimited and counters without a limit.</summary>
    string? Note { get; }

    /// <summary>A new reading of its limits arrived, which alerts look at.</summary>
    event Action<UsageSnapshot>? Reported;

    /// <summary>Something else changed: its status, its note, or its history.</summary>
    event Action? Changed;

    /// <summary>Asks for a new reading, when it's <see cref="AgentUsageCapabilities.RefreshOnDemand"/>; <paramref name="force"/> asks again at once.</summary>
    Task RefreshAsync(bool force = false);
}

/// <summary>Each agent's <see cref="IAgentUsageSource"/>, by its kind.</summary>
public static class AgentUsageSources
{
    /// <summary>The usage of <paramref name="agent"/>; one that reads nothing for an agent this Deventry doesn't know.</summary>
    public static IAgentUsageSource For(IAgentType agent, AppServices services, UsageTracker tracker) => agent.Kind switch
    {
        AgentKinds.ClaudeCode => new ClaudeUsageSource(agent, services, tracker),
        AgentKinds.Codex => new CodexUsageSource(agent, tracker),
        AgentKinds.Copilot => new CopilotUsageSource(agent, services, tracker),
        _ => new NullUsageSource(agent),
    };
}

/// <summary>Claude Code's plan, which the poller reads and the usage history keeps.</summary>
internal sealed class ClaudeUsageSource : IAgentUsageSource
{
    private static readonly TimeSpan SessionWindow = TimeSpan.FromHours(5);

    private readonly AppServices _services;
    private readonly UsageTracker _tracker;
    private List<UsagePoint> _history = [];

    public ClaudeUsageSource(IAgentType agent, AppServices services, UsageTracker tracker)
    {
        Agent = agent;
        _services = services;
        _tracker = tracker;
        _tracker.Updated += OnUpdated;
        _tracker.SamplesImported += OnSamplesImported;
        LoadHistory();
    }

    public IAgentType Agent { get; }

    public AgentUsageCapabilities Capabilities =>
        AgentUsageCapabilities.Alerts | AgentUsageCapabilities.StoredHistory | AgentUsageCapabilities.ReadingHistory
        | AgentUsageCapabilities.Credits | AgentUsageCapabilities.SessionWindow | AgentUsageCapabilities.ModelLimits;

    public UsageSnapshot? Current => _tracker.Current;

    public IReadOnlyList<UsagePoint> History => _history;

    public string? Status => null;

    public string? Note => null;

    public event Action<UsageSnapshot>? Reported;

    public event Action? Changed;

    public Task RefreshAsync(bool force = false) => Task.CompletedTask;

    private void OnUpdated(UsageSnapshot snapshot)
    {
        if (snapshot.Session is { } session)
        {
            _history.Add(new UsagePoint(snapshot.AsOf, session.Percent));
            var cutoff = snapshot.AsOf - SessionWindow;
            _history.RemoveAll(p => p.Time < cutoff);
        }
        Reported?.Invoke(snapshot);
    }

    /// <summary>Another machine's readings arrived (DESIGN.md §6, "Sharing across machines"): the trendline takes them in.</summary>
    private void OnSamplesImported()
    {
        LoadHistory();
        Changed?.Invoke();
    }

    /// <summary>Samples from this session window, so the trendline survives a restart.</summary>
    private void LoadHistory()
    {
        var now = _services.Time.GetUtcNow();
        try
        {
            _history = BurnRate.SessionHistory(_tracker.Store.GetSamples(now - SessionWindow, now));
        }
        catch (Exception)
        {
            _history = [];
        }
    }

    public void Dispose()
    {
        _tracker.Updated -= OnUpdated;
        _tracker.SamplesImported -= OnSamplesImported;
    }
}

/// <summary>
/// Codex's plan, which its tabs report with each turn (DESIGN.md §18, "The usage header"), and which the usage history
/// keeps as its readings.
/// </summary>
internal sealed class CodexUsageSource : IAgentUsageSource
{
    private readonly UsageTracker _tracker;

    public CodexUsageSource(IAgentType agent, UsageTracker tracker)
    {
        Agent = agent;
        _tracker = tracker;
        _tracker.CodexUpdated += OnUpdated;
    }

    public IAgentType Agent { get; }

    public AgentUsageCapabilities Capabilities =>
        AgentUsageCapabilities.Alerts | AgentUsageCapabilities.SessionWindow | AgentUsageCapabilities.ReadingHistory;

    public UsageSnapshot? Current => _tracker.CodexCurrent;

    public IReadOnlyList<UsagePoint> History => _tracker.CodexHistory;

    public string? Status => null;

    public string? Note => null;

    public event Action<UsageSnapshot>? Reported;

    public event Action? Changed
    {
        add { }
        remove { }
    }

    public Task RefreshAsync(bool force = false) => Task.CompletedTask;

    private void OnUpdated(UsageSnapshot snapshot) => Reported?.Invoke(snapshot);

    public void Dispose() => _tracker.CodexUpdated -= OnUpdated;
}

/// <summary>
/// GitHub Copilot's account quotas, which Deventry asks Copilot CLI for (DESIGN.md §18, "GitHub Copilot"), as meters
/// without a session window, kept in the usage history as its readings; and a session's counters, which have no limit to
/// measure against.
/// </summary>
internal sealed class CopilotUsageSource : IAgentUsageSource
{
    private readonly AppServices _services;
    private readonly UsageTracker _tracker;
    private IReadOnlyList<CopilotQuota>? _quotas;
    private UsageSnapshot? _current;

    public CopilotUsageSource(IAgentType agent, AppServices services, UsageTracker tracker)
    {
        Agent = agent;
        _services = services;
        _tracker = tracker;
        _services.CopilotUsage.Changed += OnQuotasChanged;
        _tracker.CopilotUpdated += OnCountersUpdated;
        Read();
    }

    public IAgentType Agent { get; }

    public AgentUsageCapabilities Capabilities =>
        AgentUsageCapabilities.Alerts | AgentUsageCapabilities.RefreshOnDemand | AgentUsageCapabilities.ReadingHistory;

    public UsageSnapshot? Current => _current;

    public IReadOnlyList<UsagePoint> History => [];

    public string? Status => _current is null ? _services.CopilotUsage.Status : null;

    public string? Note
    {
        get
        {
            var parts = new List<string>();
            foreach (var quota in _services.CopilotUsage.Quotas)
            {
                if (quota.Unlimited)
                {
                    parts.Add($"{quota.Name}: unlimited");
                }
                else if (quota.Used is { } used && quota.Entitlement is { } total)
                {
                    parts.Add(string.Create(CultureInfo.CurrentCulture, $"{quota.Name}: {used:N0} of {total:N0}"));
                }
            }
            if (_tracker.CopilotCurrent is { } counters)
            {
                parts.Add(CountersText(counters));
            }
            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }
    }

    public event Action<UsageSnapshot>? Reported;

    public event Action? Changed;

    public Task RefreshAsync(bool force = false) => _services.CopilotUsage.RefreshAsync(force);

    /// <summary>Copilot's cumulative counters for a session, without percentages or projections it doesn't report.</summary>
    internal static string CountersText(CopilotUsageReported usage)
    {
        var counts = new List<string>(2);
        if (usage.TotalNanoAiu is { } nanoAiu)
        {
            counts.Add($"{nanoAiu.ToString("N0", CultureInfo.CurrentCulture)} nano-AIU");
        }
        if (usage.TotalPremiumRequests is { } premiumRequests)
        {
            counts.Add($"{premiumRequests.ToString("N0", CultureInfo.CurrentCulture)} premium requests");
        }
        return counts.Count == 0 ? "Copilot hasn't reported usage counters yet." : $"Last reported session usage: {string.Join(" · ", counts)}";
    }

    private void OnQuotasChanged()
    {
        if (Read() is { } snapshot)
        {
            Reported?.Invoke(snapshot);
        }
        Changed?.Invoke();
    }

    private void OnCountersUpdated(CopilotUsageReported usage) => Changed?.Invoke();

    /// <summary>
    /// The quotas as a reading, each limited one a meter; the same reading until the quotas change. Returns the reading
    /// when it's new, after saving it in the usage history.
    /// </summary>
    private UsageSnapshot? Read()
    {
        var quotas = _services.CopilotUsage.Quotas;
        if (ReferenceEquals(quotas, _quotas))
        {
            return null;
        }
        _quotas = quotas;
        List<LimitReading> limits = [.. quotas
            .Where(q => !q.Unlimited && q.PercentUsed is not null)
            .Select(q => new LimitReading(LimitKind.Quota, q.Name, q.PercentUsed!.Value, q.ResetsAt, null, true))];
        _current = limits.Count == 0 ? null : new UsageSnapshot(limits, _services.CopilotUsage.CheckedAt ?? _services.Time.GetUtcNow(), UsageSource.GetUsage);
        if (_current is not null)
        {
            _tracker.RecordAgentReading(AgentKinds.Copilot, _current);
        }
        return _current;
    }

    public void Dispose()
    {
        _services.CopilotUsage.Changed -= OnQuotasChanged;
        _tracker.CopilotUpdated -= OnCountersUpdated;
    }
}

/// <summary>An agent this Deventry has no reading of usage for.</summary>
internal sealed class NullUsageSource(IAgentType agent) : IAgentUsageSource
{
    public IAgentType Agent { get; } = agent;

    public AgentUsageCapabilities Capabilities => AgentUsageCapabilities.None;

    public UsageSnapshot? Current => null;

    public IReadOnlyList<UsagePoint> History => [];

    public string? Status => "This agent doesn't report usage.";

    public string? Note => null;

    public event Action<UsageSnapshot>? Reported
    {
        add { }
        remove { }
    }

    public event Action? Changed
    {
        add { }
        remove { }
    }

    public Task RefreshAsync(bool force = false) => Task.CompletedTask;

    public void Dispose()
    {
    }
}
