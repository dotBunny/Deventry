using Deventry.App.ViewModels;
using Deventry.Core.Agents;
using Deventry.Core.Power;
using Deventry.Core.RemoteControl;
using Deventry.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.Services;

/// <summary>
/// What Claude has on across the tabs, for <b>Keep this computer awake</b> (DESIGN.md §9, "Keeping the computer awake").
/// </summary>
/// <param name="Working">Tabs running a turn, not waiting on the user.</param>
/// <param name="Background">Tasks and agents Claude Code keeps running after a turn, in every tab.</param>
/// <param name="WaitingForLimit">Tabs waiting for a usage limit to reset, to carry on by themselves.</param>
public readonly record struct ClaudeWork(int Working, int Background, int WaitingForLimit)
{
    public bool Any => Working + Background + WaitingForLimit > 0;
}

/// <summary>
/// Keeps the computer from sleeping (DESIGN.md §9, "Keeping the computer awake"): while Settings → General's <b>Keep
/// this computer awake</b> is on, only while Claude has work to finish or whenever Deventry runs, and while tabs are
/// connected to the Claude app (DESIGN.md §18). Only system sleep: the screen can still turn off. The header has
/// a cup while it does, and its menu the setting. Owns the <see cref="ISleepBlocker"/>. Use on the UI thread.
/// </summary>
public sealed partial class KeepAwakeService : ObservableObject, IDisposable
{
    /// <summary>
    /// How long sleep stays held off after Claude's work ends, while only that held it: the next turn often starts
    /// straight after (a queued message, a check-in), and holding on is cheaper than letting go and taking it back.
    /// </summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(2);

    private readonly AppServices _services;
    private readonly ISleepBlocker _sleep;
    private readonly UiTimeout _grace;
    private readonly UiTimeout _timedGrace;
    private readonly UiTimeout _lettingSleep;
    private ClaudeWork _work;
    private bool _timedDue;
    private int _timedWorking;
    private int _connectedTabs;
    private bool _remoteClientOn;
    private WhenDone _whenDone;
    private string? _whenDoneLine;

    /// <summary>The user said to let it sleep, whatever holds it off: nothing does until something new asks to.</summary>
    private bool _released;

    /// <summary>What Settings say about it, as last seen: a change is something new asking.</summary>
    private (bool On, KeepAwakeWhen When, bool Connected, bool RemoteClient) _asked;

    public KeepAwakeService(AppServices services, ISleepBlocker sleep)
    {
        _services = services;
        _sleep = sleep;
        _grace = new UiTimeout(services.Time, services.Dispatcher);
        _timedGrace = new UiTimeout(services.Time, services.Dispatcher);
        _lettingSleep = new UiTimeout(services.Time, services.Dispatcher);
        _asked = Asked;
        Update();
    }

    private GeneralSettings Settings => _services.Settings.General;

    private (bool On, KeepAwakeWhen When, bool Connected, bool RemoteClient) Asked =>
        (Settings.KeepAwake, Settings.KeepAwakeWhen, _services.Settings.Agents.ClaudeCode().KeepAwakeWhileConnected, _services.Settings.RemoteClients.KeepAwake);

    /// <summary><b>Keep this computer awake</b> (Settings → General, and the header's menu). Saved, so it holds at the next launch too.</summary>
    public bool IsOn
    {
        get => Settings.KeepAwake;
        set
        {
            if (value != Settings.KeepAwake)
            {
                Settings.KeepAwake = value;
                _services.SaveSettings();
            }
        }
    }

    /// <summary>When it holds sleep off, while it's on.</summary>
    public KeepAwakeWhen When => Settings.KeepAwakeWhen;

    /// <summary>The header menu's <b>Keep awake</b>: which of its three is chosen.</summary>
    public bool IsOff => !IsOn;

    public bool WhileClaudeHasWork => IsOn && When == KeepAwakeWhen.ClaudeHasWork;

    public bool WhileDeventryRuns => IsOn && When == KeepAwakeWhen.DeventryRuns;

    /// <summary>The header menu's <b>Keep awake</b>: when to keep the computer awake, which turns it on too.</summary>
    [RelayCommand]
    private void Choose(KeepAwakeWhen when)
    {
        Settings.KeepAwakeWhen = when;
        Settings.KeepAwake = true;
        _services.SaveSettings();
    }

    /// <summary>
    /// The header's cup, clicked, and the menu's <b>Off</b>: the computer may sleep, whatever held it off. Turns <b>Keep this
    /// computer awake</b> off, and lets go for the rest (a remote client, tabs connected to the Claude app, a timed message's
    /// tab) until something new asks: one of them starting, a change in Settings, or Deventry starting again.
    /// </summary>
    public void Release()
    {
        _grace.Cancel();
        _timedGrace.Cancel();
        IsOn = false;
        _released = true;
        Update();
    }

    /// <summary>Sleep is held off now, for whatever reason: the header has its cup.</summary>
    public bool IsKeepingAwake => _sleep.IsBlocking;

    /// <summary>This machine can be kept awake. When it can't, the menu's <b>Keep awake</b> is disabled and says why.</summary>
    public bool IsAvailable => _sleep.UnavailableReason is null;

    /// <summary>Why this machine can't be kept awake, for the menu and Settings; null when it can.</summary>
    public string? UnavailableText => _sleep.UnavailableReason is { } reason ? $"Deventry can't keep this computer awake here: {reason}" : null;

    /// <summary>
    /// The line under the menu's <b>Keep awake</b>: why it can't be, or that it's on with no work to hold sleep off for, when
    /// the header has no cup to say so. Null while it's off, and while the cup says the rest.
    /// </summary>
    public string? MenuNote => UnavailableText
        ?? (WhileClaudeHasWork && !IsKeepingAwake ? $"This computer can sleep: {Who.Has} no work to finish." : null);

    /// <summary>What the cup's tip says: why the computer is kept awake, and what a click does.</summary>
    public string Tooltip => string.Join("\n",
    [
        "Keeping this computer awake. The screen can still turn off.",
        .. Reasons(),
        _whenDone == WhenDone.Nothing ? "Click to let it sleep." : "Click to cancel that and let it sleep.",
    ]);

    /// <summary>Who has the work, as the tip says it: the tabs' agents (<see cref="WorkingAgents"/>), which the shell keeps current.</summary>
    public WorkingAgents Who
    {
        get;
        set
        {
            if (value != field)
            {
                field = value;
                OnPropertyChanged(nameof(Tooltip));
                OnPropertyChanged(nameof(MenuNote));
                OnPropertyChanged(nameof(WhileWorkText));
                OnPropertyChanged(nameof(WhenDoneText));
            }
        }
    } = WorkingAgents.Default;

    /// <summary>The header menu's first choice of when: "Only while Claude has work to finish", "Only while the agents have…".</summary>
    public string WhileWorkText => $"Only while {Who.Has} work to finish";

    /// <summary>The header menu's entry for shutting down or sleeping: "When Claude is done", "When the agents are done".</summary>
    public string WhenDoneText => $"When {Who.IsDone}";

    /// <summary>Why sleep is held off, a line each.</summary>
    private IEnumerable<string> Reasons()
    {
        if (WhileDeventryRuns)
        {
            yield return "While Deventry runs, as Settings → General says.";
        }
        else if (IsOn && _work.Any)
        {
            yield return $"While {Who.Has} work to finish: {DescribeWork(_work)}.";
        }
        else if (IsOn && _grace.IsPending)
        {
            yield return $"{Who.Capitalized} just finished: it can sleep again in a couple of minutes.";
        }
        if (_connectedTabs > 0 && _services.Settings.Agents.ClaudeCode().KeepAwakeWhileConnected)
        {
            yield return _connectedTabs == 1 ? "1 tab is connected to the Claude app." : $"{_connectedTabs} tabs are connected to the Claude app.";
        }
        if (WhileRemoteClient)
        {
            yield return "A remote client is on: a sleeping computer can't answer it.";
        }
        if (_timedDue)
        {
            yield return "A timed message is due.";
        }
        if (_timedWorking > 0 || _timedGrace.IsPending)
        {
            yield return _timedWorking > 1 ? $"{_timedWorking} timed messages' tabs are working." : "A timed message's tab is working.";
        }
        if (_whenDoneLine is { } whenDone)
        {
            yield return whenDone;
        }
    }

    /// <summary>"2 tabs working, 1 waiting for a usage limit to reset".</summary>
    internal static string DescribeWork(ClaudeWork work)
    {
        var parts = new List<string>(3);
        if (work.Working > 0)
        {
            parts.Add(work.Working == 1 ? "1 tab working" : $"{work.Working} tabs working");
        }
        if (work.Background > 0)
        {
            parts.Add(work.Background == 1 ? "1 task running in the background" : $"{work.Background} tasks running in the background");
        }
        if (work.WaitingForLimit > 0)
        {
            parts.Add(work.WaitingForLimit == 1 ? "1 tab waiting for a usage limit to reset" : $"{work.WaitingForLimit} tabs waiting for a usage limit to reset");
        }
        return string.Join(", ", parts);
    }

    /// <summary>
    /// What Claude has on, from the tabs. When the last of it ends, sleep is held off for <see cref="Grace"/> more, in
    /// case more starts.
    /// </summary>
    public void SetWork(ClaudeWork work)
    {
        if (work == _work)
        {
            return;
        }
        if (_work.Any && !work.Any)
        {
            _grace.Restart(Grace, Update);
        }
        else if (work.Any)
        {
            _grace.Cancel();
        }
        _work = work;
        Update();
    }

    /// <summary>How many tabs are connected to the Claude app (DESIGN.md §18, "Remote Control").</summary>
    public void SetConnectedTabs(int count)
    {
        if (count != _connectedTabs)
        {
            _released &= count < _connectedTabs;
            _connectedTabs = count;
            Update();
        }
    }

    /// <summary>
    /// A remote client is on, or not (DESIGN.md §18, "Remote clients"): while one is, sleep is held off, if Settings →
    /// General allows, since a sleeping computer can't answer it.
    /// </summary>
    public void SetRemoteClientOn(bool on)
    {
        if (on != _remoteClientOn)
        {
            _released &= !on;
            _remoteClientOn = on;
            Update();
        }
    }

    private bool WhileRemoteClient => _remoteClientOn && _services.Settings.RemoteClients.KeepAwake;

    /// <summary>
    /// A timed message is due within a couple of minutes, and how many timed messages' tabs are working on their first
    /// turn (DESIGN.md §18, "Timed messages", "Keeping the computer awake for it"). Sleep is held off for them, and two
    /// minutes after, whatever <b>Keep this computer awake</b> says: Windows puts a computer a timer woke back to sleep
    /// a couple of minutes later unless something holds it.
    /// </summary>
    public void SetTimedMessages(bool due, int working)
    {
        if (due == _timedDue && working == _timedWorking)
        {
            return;
        }
        _released &= !((due && !_timedDue) || working > _timedWorking);
        if (_timedWorking > 0 && working == 0 && !_released)
        {
            _timedGrace.Restart(Grace, Update);
        }
        else if (working > 0)
        {
            _timedGrace.Cancel();
        }
        _timedDue = due;
        _timedWorking = working;
        Update();
    }

    private bool ForTimedMessages => _timedDue || _timedWorking > 0 || _timedGrace.IsPending;

    /// <summary>
    /// <b>When Claude is done</b> is on, or off (DESIGN.md §9, "When Claude is done"): until it happens, sleep is held off,
    /// so the computer gets there, whatever <b>Keep this computer awake</b> says; <paramref name="line"/> is the tip's line
    /// for it, what it waits for.
    /// </summary>
    public void SetWhenDone(WhenDone choice, string? line)
    {
        if (choice != _whenDone || line != _whenDoneLine)
        {
            _released &= choice == _whenDone || choice == WhenDone.Nothing;
            _whenDone = choice;
            _whenDoneLine = choice == WhenDone.Nothing ? null : line;
            Update();
        }
    }

    /// <summary>Settings → General's <b>Keeping the computer awake</b> may have changed.</summary>
    public void OnSettingsChanged()
    {
        if (Asked != _asked)
        {
            _asked = Asked;
            _released = false;
        }
        Update();
    }

    /// <summary>
    /// <b>Sleep</b> when Claude is done is putting the computer to sleep (DESIGN.md §9, "When Claude is done"): for
    /// <paramref name="span"/>, nothing of Deventry's holds sleep off, whatever else would (a remote client on, say), so a
    /// computer that sleeps once its display is off does. Then, on waking or when it didn't sleep, they hold it again.
    /// </summary>
    public void LetSleep(TimeSpan span)
    {
        _lettingSleep.Restart(span, Update);
        Update();
    }

    private bool Wanted => !_lettingSleep.IsPending && !_released && (
        (IsOn && (WhileDeventryRuns || _work.Any || _grace.IsPending))
        || (_connectedTabs > 0 && _services.Settings.Agents.ClaudeCode().KeepAwakeWhileConnected)
        || WhileRemoteClient
        || ForTimedMessages
        || _whenDone != WhenDone.Nothing);

    private void Update()
    {
        _sleep.SetBlocking(Wanted);
        // The cup follows, its tip, and the menu's checks.
        OnPropertyChanged(string.Empty);
    }

    /// <summary>For Settings → Advanced → Diagnostics.</summary>
    public string Describe()
    {
        var setting = !IsOn ? "Keep this computer awake is off."
            : WhileDeventryRuns ? "Keep this computer awake is on, while Deventry runs."
            : _work.Any ? $"Keep this computer awake is on, while {Who.Has} work to finish: {DescribeWork(_work)}."
            : _grace.IsPending ? $"Keep this computer awake is on, while {Who.Has} work to finish: it just finished."
            : $"Keep this computer awake is on, while {Who.Has} work to finish: none now.";
        var tabs = _connectedTabs switch
        {
            0 => "No tab is connected to the Claude app.",
            1 => "1 tab is connected to the Claude app.",
            var n => $"{n} tabs are connected to the Claude app.",
        };
        var connected = _services.Settings.Agents.ClaudeCode().KeepAwakeWhileConnected ? "" : " Keeping the computer awake for them is turned off in Settings → General.";
        var remote = !_remoteClientOn ? "" : _services.Settings.RemoteClients.KeepAwake
            ? " A remote client is on."
            : " A remote client is on; keeping the computer awake for it is turned off in Settings → General.";
        var timed = !ForTimedMessages ? "" : _timedDue ? " A timed message is due." : " A timed message's tab is working.";
        var whenDone = _whenDoneLine is { } line ? $" {line}" : "";
        return $"{setting} {tabs}{connected}{remote}{timed}{whenDone} {_sleep.Describe()}";
    }

    /// <summary>At exit: the computer can sleep again.</summary>
    public void Dispose()
    {
        _grace.Dispose();
        _timedGrace.Dispose();
        _lettingSleep.Dispose();
        _sleep.SetBlocking(false);
        _sleep.Dispose();
    }
}
