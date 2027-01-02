using CommunityToolkit.Mvvm.ComponentModel;
using Deventry.Core.Agents;

namespace Deventry.App.ViewModels;

/// <summary>Where an agent stands on this computer, as the start screen's list says it (DESIGN.md §11, "The start screen").</summary>
public enum AgentSetupState
{
    /// <summary>Deventry is still looking for it, or asking whether it's signed in.</summary>
    Looking,

    /// <summary>It wasn't found.</summary>
    NotInstalled,

    /// <summary>It was found, but Deventry can't use it: a version that doesn't answer, or an install it doesn't support.</summary>
    Unusable,

    /// <summary>It was found, but it's older than Deventry needs.</summary>
    NeedsUpdate,

    /// <summary>It was found, and isn't signed in.</summary>
    SignedOut,

    /// <summary>It was found and is signed in: its tabs can start, and Deventry can open.</summary>
    Ready,

    /// <summary>It was found but couldn't confirm whether it's signed in.</summary>
    StatusUnavailable,
}

/// <summary>
/// An agent's panel on the start screen (DESIGN.md §11, "The start screen"): finding it, installing or updating it, and
/// signing it in, in its own App half's words (DESIGN.md §13, "Agents as plugins"). The start screen's list shows each
/// one's <see cref="State"/>; Deventry opens once one is <see cref="AgentSetupState.Ready"/>. Dispose it with the screen.
/// </summary>
public abstract partial class AgentSetupViewModel(IAgentType agent) : ViewModelBase, IDisposable
{
    public IAgentType Agent { get; } = agent;

    public string Name => Agent.Name;

    public string IconKey => Agent.IconKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(IsLooking), nameof(NeedsSignIn), nameof(IsNotInstalled), nameof(StateText), nameof(Closeness),
        nameof(NeedsUser), nameof(IsMissing))]
    public partial AgentSetupState State { get; protected set; }

    /// <summary>The version found, under its name: "2.1.340"; null until it's found.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Byline))]
    public partial string? Version { get; protected set; }

    /// <summary>Under its name in the list: its maker, and its version once found.</summary>
    public string Byline => Version is null ? Agent.Maker : $"{Agent.Maker} · {Version}";

    /// <summary>
    /// What it's doing for the user, such as <i>Signing in…</i>, which the list says in place of its state; null when it's
    /// doing nothing. While it's set, the start screen keeps this agent chosen.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(StateText), nameof(NeedsUser))]
    public partial string? Activity { get; protected set; }

    public bool IsBusy => Activity is not null;

    public bool IsReady => State == AgentSetupState.Ready;

    /// <summary>It's being looked for, or asked whether it's signed in.</summary>
    public bool IsLooking => State == AgentSetupState.Looking;

    /// <summary>It's found and waits to be signed in: its panel offers the sign-in.</summary>
    public bool NeedsSignIn => State == AgentSetupState.SignedOut;

    /// <summary>It can't be used as it is: its panel says how to install or update it, or point Deventry at it.</summary>
    public bool IsNotInstalled => State is AgentSetupState.NotInstalled or AgentSetupState.Unusable or AgentSetupState.NeedsUpdate;

    /// <summary>What the list says beside its name.</summary>
    public string StateText => Activity ?? State switch
    {
        AgentSetupState.Looking => "Looking…",
        AgentSetupState.NotInstalled => "Not installed",
        AgentSetupState.Unusable => "Can't be used",
        AgentSetupState.NeedsUpdate => "Needs an update",
        AgentSetupState.SignedOut => "Sign-in needed",
        AgentSetupState.StatusUnavailable => "Status unavailable",
        _ => "Ready",
    };

    /// <summary>It's found and waits on the user, to sign in or update, or is busy with them: the list marks it so.</summary>
    public bool NeedsUser => IsBusy || State is AgentSetupState.SignedOut or AgentSetupState.NeedsUpdate or AgentSetupState.StatusUnavailable;

    /// <summary>It isn't there to use: the list marks it as out of the way.</summary>
    public bool IsMissing => !IsBusy && State is AgentSetupState.Looking or AgentSetupState.NotInstalled or AgentSetupState.Unusable;

    /// <summary>How close it is to ready, for the agent the start screen chooses first: the higher, the closer.</summary>
    public int Closeness => (int)(State == AgentSetupState.StatusUnavailable ? AgentSetupState.SignedOut : State);

    /// <summary>How the list reads it out, and a screen reader with it: "Claude Code, Sign-in needed".</summary>
    public override string ToString() => $"{Name}, {StateText}";

    /// <summary>Looks for the agent and asks whether it's signed in, as Deventry starts. Never throws: a failure is a state.</summary>
    public abstract Task CheckAsync();

    /// <summary>Raised on the UI thread once it becomes ready, as the user sets it up: the start screen opens Deventry.</summary>
    public event Action<AgentSetupViewModel>? BecameReady;

    partial void OnStateChanged(AgentSetupState value)
    {
        if (value == AgentSetupState.Ready)
        {
            BecameReady?.Invoke(this);
        }
    }

    public virtual void Dispose()
    {
        BecameReady = null;
        GC.SuppressFinalize(this);
    }
}
