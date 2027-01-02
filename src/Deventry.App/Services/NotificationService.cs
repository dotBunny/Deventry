using Deventry.App.ViewModels;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;
using Deventry.Platform.Notifications;

namespace Deventry.App.Services;

/// <summary>The notification types of DESIGN.md §10, each turned on or off in Settings → Notifications.</summary>
public enum NotificationKind
{
    /// <summary>A tab finished its turn while you weren't looking at it.</summary>
    TurnFinished,
    /// <summary>A permission prompt, question or plan is waiting.</summary>
    NeedsInput,
    /// <summary>A tab's Claude Code stopped with an error or exited unexpectedly.</summary>
    ProcessError,
    UsageAlert,
    SignIn,
    UpdateReady,
    /// <summary>A check-in was sent (DESIGN.md §5); a check-in setting, so a tab can override it.</summary>
    CheckIn,
    /// <summary>A long project action, such as a build, finished or failed (DESIGN.md §18, "Project tools").</summary>
    ProjectAction,
    /// <summary>A timed message was sent, or skipped (DESIGN.md §18, "Timed messages").</summary>
    TimedMessage,
    /// <summary>
    /// The computer shuts down or sleeps in a minute, Claude being done (DESIGN.md §9, "When Claude is done"): always
    /// sent, as the user asked for it from the header's menu.
    /// </summary>
    WhenDone,
}

/// <summary>Where clicking a notification goes: a tab, or an app-wide screen.</summary>
/// <param name="Key">For an app-wide one, what tells it apart from others of its kind, such as the agent an update is for.</param>
public sealed record NotificationTarget(NotificationKind Kind, string? TabId, string? Key = null);

/// <summary>
/// Decides which OS notifications to send and routes clicks back (DESIGN.md §10), and keeps the Dock icon, taskbar
/// button or launcher entry: its badge, Deventry's animation or the system's bar, and its request for attention. A
/// notification is skipped when its type is off, or when Deventry is in front and already showing what it's about: the
/// tab it's about is selected, or, for app-wide ones, the header or screen that already says it. Use on the UI thread.
/// </summary>
public sealed class NotificationService : IDisposable
{
    private readonly AppServices _services;
    private readonly INotifier _notifier;
    private readonly Dictionary<string, NotificationTarget> _shown = new(StringComparer.Ordinal);
    private IAppBadge _badge = NullNotifier.Instance;
    private int _tabsNeedingInput;
    private LimitWait? _limitWait;
    private DateTimeOffset _limitWaitSeen;
    private int _tabsWorking;
    private (int Count, bool System)? _badgeShown;
    private bool _askingForAttention;
    private AppIconAnimation? _animation;
    private bool _still;
    private int _frame;
    private ITimer? _frameTimer;
    private (AppIconBar Bar, double Value)? _barShown;
    private ITimer? _barTimer;

    public NotificationService(AppServices services, INotifier notifier)
    {
        _services = services;
        _notifier = notifier;
        _notifier.Activated += OnNotifierActivated;
        _services.MotionChanged += (_, _) => UpdateBadge();
    }

    /// <summary>False when this machine can't show OS notifications (for example an unbundled macOS build).</summary>
    public bool IsAvailable => _notifier.IsAvailable;

    /// <summary>Whether Deventry's window is in front. Set by the main window.</summary>
    public bool IsAppActive { get; private set; }

    /// <summary>The ids of the tabs on screen: the selected tab, or the tabs side by side (DESIGN.md §18, "Split panes"). Set by the shell.</summary>
    public Func<IReadOnlyCollection<string>> ShownTabIds { get; set; } = () => [];

    /// <summary>Whether a tab, by its id, is private (DESIGN.md §4, "Private tabs"), so its notifications don't say what it's on. Set by the shell.</summary>
    public Func<string, bool> IsPrivateTab { get; set; } = _ => false;

    /// <summary>Raised on the UI thread when the user clicks one of Deventry's notifications.</summary>
    public event Action<NotificationTarget>? Activated;

    /// <summary>Sends a notification, unless its type is off or the user is already looking at it.</summary>
    /// <param name="tabId">The tab it's about, or null for app-wide ones.</param>
    /// <param name="key">Tells apart app-wide notifications of the same kind, such as different usage alerts.</param>
    /// <param name="checkIns">The tab's check-in settings, for <see cref="NotificationKind.CheckIn"/>.</param>
    /// <returns>Whether it was sent.</returns>
    public bool Notify(NotificationKind kind, string title, string body, string? tabId = null, string? key = null, CheckInSettings? checkIns = null)
    {
        // The remote clients have switches of their own for these (DESIGN.md §18, "Remote clients"); the tabs tell them
        // the rest themselves.
        _services.RemoteClients.OnAppNotification(kind, title, body, tabId);
        if (!IsEnabled(kind, checkIns) || !_notifier.IsAvailable)
        {
            return false;
        }
        // A project action's end is news whichever tab is showing, until Deventry is in front: the sidebar already says it.
        if (IsAppActive && (tabId is null || ShownTabIds().Contains(tabId) || kind == NotificationKind.ProjectAction))
        {
            return false;
        }
        var id = Id(kind, tabId ?? key);
        _shown[id] = new NotificationTarget(kind, tabId, tabId is null ? key : null);
        if (tabId is not null && IsPrivateTab(tabId))
        {
            (title, body) = (TabViewModel.PrivateName, PrivateBody(kind));
        }
        // The OS draws it, over whatever screen is shared (DESIGN.md §3, "Privacy mode").
        _notifier.Show(new OsNotification(id, _services.Privacy.Hide(title), _services.Privacy.Hide(body)));
        return true;
    }

    /// <summary>What a private tab's notification says: what happened, and nothing of what it's on.</summary>
    private static string PrivateBody(NotificationKind kind) => kind switch
    {
        NotificationKind.TurnFinished => "Your agent finished.",
        NotificationKind.NeedsInput => "Waiting for you.",
        NotificationKind.ProcessError => "Your agent stopped with an error.",
        NotificationKind.CheckIn => "Your agent has been at this a while, so Deventry asked how it's going.",
        NotificationKind.ProjectAction => "A project action ended.",
        NotificationKind.TimedMessage => "A timed message's time came.",
        _ => "Something changed in it.",
    };

    public bool IsEnabled(NotificationKind kind, CheckInSettings? checkIns = null)
    {
        var settings = _services.Settings.Notifications;
        return kind switch
        {
            NotificationKind.TurnFinished => settings.TurnFinished,
            NotificationKind.NeedsInput => settings.NeedsInput,
            NotificationKind.ProcessError => settings.ProcessErrors,
            NotificationKind.UsageAlert => settings.UsageAlerts,
            NotificationKind.SignIn => settings.SignIn,
            NotificationKind.UpdateReady => settings.UpdateReady,
            NotificationKind.CheckIn => (checkIns ?? _services.Settings.CheckIns).Notify,
            NotificationKind.ProjectAction => settings.ProjectActions,
            NotificationKind.TimedMessage => settings.TimedMessages,
            NotificationKind.WhenDone => true,
            _ => false,
        };
    }

    /// <summary>Takes away a tab's notifications of one kind, or all of them: the user has seen what they were about.</summary>
    public void ClearTab(string tabId, NotificationKind? kind = null) =>
        Clear(target => target.TabId == tabId && (kind is null || target.Kind == kind));

    /// <summary>Takes away app-wide notifications of one kind, for example once signed in again.</summary>
    public void Clear(NotificationKind kind) => Clear(target => target.TabId is null && target.Kind == kind);

    private void Clear(Func<NotificationTarget, bool> match)
    {
        foreach (var id in _shown.Where(s => match(s.Value)).Select(s => s.Key).ToArray())
        {
            _shown.Remove(id);
            _notifier.Remove(id);
        }
    }

    /// <summary>
    /// Deventry's window came to the front or went to the back. The presence file follows it, so Remote Control pushes
    /// to the phone only while the user is away from Deventry (DESIGN.md §10).
    /// </summary>
    public void SetAppActive(bool active)
    {
        IsAppActive = active;
        _services.RemoteControl.SetAppActive(active);
        // Deventry at the back counts as away for the remote clients (DESIGN.md §18).
        _services.RemoteClients.SetAppActive(active);
        if (active)
        {
            AskForAttention(false);
            foreach (var shown in ShownTabIds())
            {
                ClearTab(shown);
            }
        }
    }

    /// <summary>The Dock icon, taskbar button or launcher entry to badge and animate. Set once the main window exists.</summary>
    public void UseBadge(IAppBadge badge)
    {
        Animate(null);
        _badge = badge;
        _badgeShown = null;
        _barShown = null;
        UpdateBadge();
    }

    /// <summary>
    /// The number of tabs with a waiting prompt, question or plan, the wait for a usage limit that resets first of the
    /// tabs a limit stopped, and the number of tabs working. When more tabs need input while Deventry isn't in front, the
    /// icon asks for attention, if that notification is on.
    /// </summary>
    public void SetTabActivity(int needingInput, LimitWait? limitWait, int working)
    {
        if (needingInput > _tabsNeedingInput && !IsAppActive && IsEnabled(NotificationKind.NeedsInput))
        {
            AskForAttention(true);
        }
        else if (needingInput == 0)
        {
            AskForAttention(false);
        }
        _tabsNeedingInput = needingInput;
        if (limitWait?.ResetsAt != _limitWait?.ResetsAt)
        {
            // Where a wait saved before it kept its start fills from.
            _limitWaitSeen = _services.Time.GetUtcNow();
        }
        _limitWait = limitWait;
        _tabsWorking = working;
        UpdateBadge();
    }

    /// <summary>Settings changed: the badge may have been turned on or off, or the icon's style changed.</summary>
    public void OnSettingsChanged() => UpdateBadge();

    /// <summary>
    /// <b>Show what tabs are doing with</b>, as this OS can show it: Linux has nowhere for Deventry's animation, and shows
    /// the system's instead.
    /// </summary>
    private AppIconStyle Style => _services.Settings.Notifications.IconStyle is AppIconStyle.Deventry && _badge.Surface == AppIconSurface.None
        ? AppIconStyle.System
        : _services.Settings.Notifications.IconStyle;

    private void UpdateBadge()
    {
        var style = Style;
        var count = _services.Settings.Notifications.Badge ? _tabsNeedingInput : 0;
        var system = style == AppIconStyle.System;
        if (_badgeShown != (count, system))
        {
            _badgeShown = (count, system);
            _badge.SetCount(count, system);
        }
        // A tab needing input comes first. Then a usage limit, over other tabs working: it stopped a task, and the
        // rest are likely to run into it too.
        Animate(style != AppIconStyle.Deventry ? null : _badge.Surface switch
        {
            AppIconSurface.Overlay when count > 0 => null,
            AppIconSurface.Overlay => _limitWait is not null ? AppIconAnimations.Hourglass : _tabsWorking > 0 ? AppIconAnimations.Chevrons : null,
            AppIconSurface.Icon => _tabsNeedingInput > 0 ? AppIconAnimations.Asking
                : _limitWait is not null ? AppIconAnimations.Waiting
                : _tabsWorking > 0 ? AppIconAnimations.Working : null,
            _ => null,
        });
        ShowBar(style != AppIconStyle.System ? AppIconBar.None
            : _tabsNeedingInput > 0 ? AppIconBar.NeedsInput
            : _limitWait is not null ? AppIconBar.Waiting
            : _tabsWorking > 0 ? AppIconBar.Working
            : AppIconBar.None);
    }

    private void AskForAttention(bool on)
    {
        // The Dock icon's own animation asks while a tab needs input, so it doesn't bounce as well.
        if (on && Style == AppIconStyle.Deventry && _badge.Surface == AppIconSurface.Icon)
        {
            return;
        }
        // Asking again restarts it, for another tab needing input.
        if (on || _askingForAttention)
        {
            _askingForAttention = on;
            _badge.RequestAttention(on);
        }
    }

    // ---- The system's bar ----------------------------------------------------------------------------------------

    /// <summary>
    /// Shows the system's bar. While a tab waits for a usage limit, it fills up to the reset, looked at again every
    /// hundredth of the wait, but not more often than every second nor less than every minute.
    /// </summary>
    private void ShowBar(AppIconBar bar)
    {
        var value = 0d;
        if (bar == AppIconBar.Waiting && _limitWait is { } wait)
        {
            var since = wait.Since ?? _limitWaitSeen;
            var length = wait.ResetsAt - since;
            value = length <= TimeSpan.Zero ? 1 : Math.Round(Math.Clamp((_services.Time.GetUtcNow() - since) / length, 0, 1), 3);
            _barTimer ??= _services.Time.CreateTimer(_ => _services.Dispatcher.Post(() =>
            {
                if (_barTimer is not null)
                {
                    UpdateBadge();
                }
            }), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _barTimer.Change(TimeSpan.FromTicks(Math.Clamp(length.Ticks / 100, TimeSpan.TicksPerSecond, TimeSpan.TicksPerMinute)), Timeout.InfiniteTimeSpan);
        }
        else
        {
            _barTimer?.Dispose();
            _barTimer = null;
        }
        if (_barShown != (bar, value))
        {
            _barShown = (bar, value);
            _badge.ShowBar(bar, value);
        }
    }

    // ---- The icon's animation -----------------------------------------------------------------------------------

    /// <summary>
    /// Shows <paramref name="animation"/> on the icon. With motion reduced (DESIGN.md §3, "Accessibility"), its first
    /// frame stays: still, but still saying what the tabs are doing.
    /// </summary>
    private void Animate(AppIconAnimation? animation)
    {
        var still = _services.ReduceMotion;
        if (ReferenceEquals(animation, _animation) && still == _still)
        {
            return;
        }
        _frameTimer?.Dispose();
        _frameTimer = null;
        _animation = animation;
        _still = still;
        _frame = 0;
        if (animation is null)
        {
            _badge.ShowFrame(null, null, null);
            return;
        }
        if (still)
        {
            ShowFrame();
            return;
        }
        // One timer per animation, so a tick queued before it changed does nothing.
        _frameTimer = _services.Time.CreateTimer(_ => _services.Dispatcher.Post(() => NextFrame(animation)), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        ShowFrame();
    }

    private void NextFrame(AppIconAnimation animation)
    {
        if (!ReferenceEquals(animation, _animation))
        {
            return;
        }
        _frame = (_frame + 1) % animation.Frames.Count;
        ShowFrame();
    }

    private void ShowFrame()
    {
        if (_animation is not { } animation)
        {
            return;
        }
        var frame = animation.Frames[_frame];
        _badge.ShowFrame(frame.Png, frame.OnDark, animation.Description);
        _frameTimer?.Change(frame.Duration, Timeout.InfiniteTimeSpan);
    }

    private void OnNotifierActivated(string id) => _services.Dispatcher.Post(() =>
    {
        if (_shown.Remove(id, out var target))
        {
            Activated?.Invoke(target);
        }
    });

    private static string Id(NotificationKind kind, string? subject) => subject is null ? kind.ToString() : $"{kind}:{subject}";

    public void Dispose()
    {
        _frameTimer?.Dispose();
        _frameTimer = null;
        _barTimer?.Dispose();
        _barTimer = null;
        // Windows keeps its own badge after Deventry quits, and a dock may keep the launcher entry's.
        if (_badge is IDisposable badge && !ReferenceEquals(_badge, _notifier))
        {
            badge.Dispose();
        }
        _notifier.Activated -= OnNotifierActivated;
        _notifier.Dispose();
    }
}
