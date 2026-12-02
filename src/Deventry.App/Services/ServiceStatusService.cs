using Deventry.Core.Agents;
using Deventry.Core.Status;
using Microsoft.Extensions.Logging;

namespace Deventry.App.Services;

/// <summary>
/// One agent's service status (DESIGN.md §18, "Service status"): reads its status page (<see cref="StatusPage"/>:
/// status.claude.com for Claude Code, status.openai.com for Codex, githubstatus.com for GitHub Copilot) at launch and
/// every 5 minutes, and straight away (at most once a minute) when a tab's request fails on the provider's side. A
/// failed read backs off, 5 minutes, then 10, up to 30, and the status is unknown meanwhile. Runs only while the agent
/// is turned on and Settings → General → Show service status is on. The header's Status button and the banner are
/// <c>ServiceStatusesViewModel</c>.
/// </summary>
public sealed class ServiceStatusService : IDisposable
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(5);

    /// <summary>The longest wait between checks while the page can't be read.</summary>
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(30);

    /// <summary>A tab's API errors bring the next check forward, but no nearer than this to the last one.</summary>
    public static readonly TimeSpan TroubleInterval = TimeSpan.FromMinutes(1);

    private readonly AppServices _services;
    private readonly StatusFeed _feed;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private ITimer? _timer;
    private Task? _checking;
    private DateTimeOffset? _lastStarted;
    private DateTimeOffset? _nextDue;
    private int _failures;

    /// <summary>Counts each time checking is turned on or off, so an answer that arrives afterwards is dropped.</summary>
    private int _generation;

    private bool _started;
    private bool _disposed;

    public ServiceStatusService(AppServices services, StatusPage page, StatusFeed? feed = null)
    {
        _services = services;
        Page = page;
        _feed = feed ?? new StatusFeed(services.Http, services.UserAgent, page);
        _logger = services.Loggers.CreateLogger<ServiceStatusService>();
    }

    /// <summary>The page this reads, and the agent it's for.</summary>
    public StatusPage Page { get; }

    /// <summary>Started, and the setting and the agent are on: the agent's status shows.</summary>
    public bool IsActive { get; private set; }

    /// <summary>The last check's answer, null before the first. Its level is <see cref="ServiceLevel.Unknown"/> when it failed.</summary>
    public ServiceStatusReport? Report { get; private set; }

    /// <summary>Why the last check failed, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>Raised on the UI thread when anything above changes, or the banner is dismissed.</summary>
    public event Action? Changed;

    /// <summary>The banner shows: something watched isn't well, and the user hasn't dismissed it.</summary>
    public bool ShowsBanner => IsActive && Report is { ShowsBanner: true } report && Dismissal?.Covers(report) != true;

    /// <summary>The banner the user dismissed for this page, kept with this machine's state.</summary>
    private ServiceStatusDismissal? Dismissal
    {
        get => Page.AgentKind == AgentKinds.ClaudeCode
            ? _services.State.DismissedServiceStatus
            : _services.State.DismissedServiceStatuses.GetValueOrDefault(Page.AgentKind);
        set
        {
            if (Page.AgentKind == AgentKinds.ClaudeCode)
            {
                _services.State.DismissedServiceStatus = value;
            }
            else if (value is null)
            {
                _services.State.DismissedServiceStatuses.Remove(Page.AgentKind);
            }
            else
            {
                _services.State.DismissedServiceStatuses[Page.AgentKind] = value;
            }
        }
    }

    /// <summary>At launch: checks now and every 5 minutes after, if Settings allows.</summary>
    public void Start()
    {
        _started = true;
        OnSettingsChanged();
    }

    /// <summary>Turning the setting or the agent off stops the checks and hides its status; on checks straight away.</summary>
    public void OnSettingsChanged()
    {
        var on = _started && !_disposed && AgentsService.IsEnabled(_services.Settings, Page.AgentKind) && _services.Settings.General.ShowServiceStatus;
        if (on == IsActive)
        {
            return;
        }
        lock (_lock)
        {
            _generation++;
            _timer?.Dispose();
            _timer = null;
            _nextDue = null;
            _lastStarted = null;
            _failures = 0;
            if (on)
            {
                _timer = _services.Time.CreateTimer(_ => OnTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }
        IsActive = on;
        Report = null;
        Error = null;
        Changed?.Invoke();
        if (on)
        {
            _ = CheckNowAsync();
        }
    }

    /// <summary>
    /// A tab's request failed on the provider's side (<see cref="ApiTrouble"/>): check now, unless a check is under way
    /// or the last one started less than a minute ago, when the next is brought forward to a minute after it.
    /// </summary>
    public void OnApiTrouble()
    {
        DateTimeOffset now;
        lock (_lock)
        {
            if (_timer is null || _checking is { IsCompleted: false })
            {
                return;
            }
            now = _services.Time.GetUtcNow();
            if (_lastStarted is { } last && now - last < TroubleInterval)
            {
                var due = last + TroubleInterval;
                if (_nextDue is null || due < _nextDue)
                {
                    ScheduleLocked(due, now);
                }
                return;
            }
        }
        _ = CheckNowAsync();
    }

    /// <summary>For tests: the check under way or last run, to wait for it to finish.</summary>
    internal Task? LastCheck
    {
        get
        {
            lock (_lock)
            {
                return _checking;
            }
        }
    }

    /// <summary>When the next check is due, for tests.</summary>
    internal DateTimeOffset? NextCheck
    {
        get
        {
            lock (_lock)
            {
                return _nextDue;
            }
        }
    }

    /// <summary>Checks now. A check already under way is shared rather than started twice.</summary>
    public Task CheckNowAsync()
    {
        lock (_lock)
        {
            if (_timer is null)
            {
                return Task.CompletedTask;
            }
            if (_checking is { IsCompleted: false } running)
            {
                return running;
            }
            _lastStarted = _services.Time.GetUtcNow();
            _nextDue = null;
            return _checking = RunCheckAsync(_generation);
        }
    }

    /// <summary>
    /// <b>Dismiss</b> on the banner: hidden until a different incident arrives or things get worse. Kept with this
    /// machine's state.
    /// </summary>
    public void Dismiss()
    {
        if (Report is { ShowsBanner: true } report)
        {
            Dismissal = ServiceStatusDismissal.Of(report);
            _services.SaveState();
            Changed?.Invoke();
        }
    }

    private void OnTimer() => _ = CheckNowAsync();

    private async Task RunCheckAsync(int generation)
    {
        ServiceStatusReport? report = null;
        string? error = null;
        try
        {
            // Off the caller's thread: a timer tick, a tab's event on the UI thread, or the setting.
            var summary = await Task.Run(() => _feed.GetSummaryAsync()).ConfigureAwait(false);
            report = ServiceStatusReport.From(Page, summary, _services.Time.GetUtcNow());
        }
        catch (StatusFeedException ex)
        {
            error = ex.Message;
        }
        catch (Exception ex)
        {
            // Whatever went wrong, the status is only unknown.
            error = $"Couldn't read {Page.Host}: {ex.Message}";
        }
        if (error is not null)
        {
            _logger.LogInformation("Service status check ({Host}): {Error}", Page.Host, error);
        }
        lock (_lock)
        {
            if (generation != _generation)
            {
                return;
            }
            _failures = report is null ? _failures + 1 : 0;
            var now = _services.Time.GetUtcNow();
            var wait = report is null ? Backoff(_failures) : CheckInterval;
            // A tab's API error may already have asked for a sooner check.
            if (_nextDue is not { } sooner || sooner > now + wait)
            {
                ScheduleLocked(now + wait, now);
            }
        }
        var asOf = _services.Time.GetUtcNow();
        _services.Dispatcher.Post(() =>
        {
            if (generation != Volatile.Read(ref _generation))
            {
                return;
            }
            Report = report ?? ServiceStatusReport.Unknown(Page, asOf);
            Error = error;
            if (report is { IsAllClear: true } && Dismissal is not null)
            {
                // Back to normal: the next incident shows, whatever it is.
                Dismissal = null;
                _services.SaveState();
            }
            Changed?.Invoke();
        });
    }

    /// <summary>After <paramref name="failures"/> failed checks in a row: 5 minutes, then 10, 20, and 30 from then on.</summary>
    public static TimeSpan Backoff(int failures) =>
        TimeSpan.FromTicks(Math.Min(MaxBackoff.Ticks, CheckInterval.Ticks << Math.Clamp(failures - 1, 0, 16)));

    private void ScheduleLocked(DateTimeOffset due, DateTimeOffset now)
    {
        _nextDue = due;
        var wait = due - now;
        _timer?.Change(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_lock)
        {
            _generation++;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
