using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.Antigravity;
using Deventry.Usage;

namespace Deventry.App.ViewModels;

/// <summary>
/// Google Antigravity in the header's agents (DESIGN.md §6, "The header's agents"): who <c>agy</c> says it's signed in as,
/// and its plan's limits. It's asked for them after a turn the user sent, at most every few minutes, when the user opens its
/// details, and when they say <b>Read again</b> there; never on a timer, as Google asks that nothing polls them unattended
/// (DESIGN.md §18, "Google Antigravity CLI, a fourth agent", step 6). It signs in, from its details, with its panel from the
/// start screen.
/// </summary>
public sealed class AntigravityHeaderViewModel : AgentHeaderViewModel
{
    /// <summary>Opening its details again within this time shows the limits just read, rather than asking for them again.</summary>
    internal static readonly TimeSpan ReadAgainAfter = TimeSpan.FromMinutes(1);

    /// <summary>A turn the user sent reads them when they were last asked for at least this long ago, however that was.</summary>
    internal static readonly TimeSpan ReadAfterTurnEvery = TimeSpan.FromMinutes(5);

    /// <summary>The same once it said it has none to show: an account without limits, such as an API key's, isn't asked all day.</summary>
    internal static readonly TimeSpan ReadAfterTurnWithoutLimits = TimeSpan.FromHours(1);

    private readonly AsyncRelayCommand _readAgain;
    private readonly AsyncRelayCommand _retrySignInCheck;
    private bool _isReading;
    private string? _problem;
    private DateTimeOffset? _readAt;

    /// <summary>Who it was signed in as when it last said, and since when: an earlier account's limits aren't this one's.</summary>
    private string? _who;
    private DateTimeOffset? _since;
    private bool _wasSignedOut;

    public AntigravityHeaderViewModel(MainWindowViewModel window) : base(window, AntigravityAgent.Instance)
    {
        _readAgain = new AsyncRelayCommand(ReadLimitsAsync);
        _retrySignInCheck = new AsyncRelayCommand(() => Antigravity.CheckSignInAsync());
        _who = Who;
        _wasSignedOut = NeedsSignIn;
        Runtime.Changed += OnAntigravityChanged;
        Antigravity.UserTurnEnded += OnUserTurnEnded;
    }

    private AntigravityRuntime Antigravity => (AntigravityRuntime)Runtime;

    public override bool? SignedIn => Antigravity.Install is null ? null : Antigravity.SignedIn;

    public override string LineText => Antigravity.SignInUnavailable ? "Status unavailable" : base.LineText;

    /// <summary>The address of the Google account it's signed in to, when it says one.</summary>
    public override string? AccountName => Antigravity.Account?.Email;

    /// <summary>None: <c>agy</c> doesn't say its plan.</summary>
    public override string? PlanText => null;

    /// <summary>How it's signed in, in its own words, when that isn't an account with an address: through an API key, say.</summary>
    public override string? AccountDetail => Antigravity.SignInUnavailable ? AntigravitySetupViewModel.UnavailableText
        : Antigravity.Account is { Email: null, TokenSource: { } how } ? how : null;

    // ---- Its limits ------------------------------------------------------------------------------------------------

    /// <summary>As it last said them, but for another account it was signed in to since this window opened.</summary>
    public override UsageSnapshot? Reading => !Antigravity.SignInUnavailable && base.Reading is { } reading
        && (_since is not { } since || reading.AsOf > since) ? reading : null;

    /// <summary>Its session and week are the Gemini models'; the others' limits are beside them.</summary>
    public override string LabelOf(LimitReading limit) => limit.Kind switch
    {
        LimitKind.Session => "Gemini session",
        LimitKind.WeeklyAll => "Gemini week",
        LimitKind.SessionModel => $"{limit.Label} session",
        LimitKind.WeeklyModel => $"{limit.Label} week",
        _ => limit.Label,
    };

    public override bool SaysWhenRead => true;

    public override string NoLimitsText => Antigravity.SignInUnavailable ? "Check Antigravity's sign-in before reading its limits."
        : _isReading ? "Reading Antigravity's limits…"
        : _problem ?? (NeedsSignIn ? "Antigravity says its limits once it's signed in." : "Deventry reads Antigravity's limits after your next turn, or when you open its details in the header.");

    /// <summary>Why they couldn't be read again, under the ones it said before.</summary>
    public override string? LimitsNote => HasLimits ? _problem : null;

    public override AgentHeaderAction? LimitsLink => SignedIn == true ? new(_isReading ? "Reading…" : "Read again", _readAgain) : null;

    /// <summary>None: reading them is its details' to do, and a click on the header's left side opens the Usage window.</summary>
    public override AgentHeaderAction? LineLink => null;

    public override void OnDetailsOpened()
    {
        base.OnDetailsOpened();
        if (SignedIn == true && !(Services.Time.GetUtcNow() - _readAt < ReadAgainAfter))
        {
            _readAgain.Execute(null);
        }
    }

    /// <summary>
    /// A turn the user sent ended, so its limits have moved. One that ends too soon after the last reading reads nothing, and
    /// nothing waits to read them later: the next turn does.
    /// </summary>
    private void OnUserTurnEnded()
    {
        var wait = _problem is null || HasLimits ? ReadAfterTurnEvery : ReadAfterTurnWithoutLimits;
        if (SignedIn == true && !_isReading && !(Services.Time.GetUtcNow() - _readAt < wait))
        {
            _readAgain.Execute(null);
        }
    }

    private async Task ReadLimitsAsync()
    {
        var who = _who;
        var auth = Antigravity.Auth;
        _isReading = true;
        _problem = null;
        Refresh();
        try
        {
            var limits = await Antigravity.ReadLimitsAsync();
            if (SignedIn != true || who != _who || !ReferenceEquals(auth, Antigravity.Auth))
            {
                // Signed in as someone else meanwhile: these are the other account's.
                return;
            }
            _readAt = Services.Time.GetUtcNow();
            _problem = limits?.Problem;
            if (limits?.Reading is { } reading)
            {
                // A fresh reading can have the same timestamp as the account change.
                _since = null;
                Services.Usage?.OnAgentLimits(Agent, reading);
            }
        }
        finally
        {
            _isReading = false;
            Refresh();
        }
    }

    private string? Who => SignedIn == true ? Antigravity.Account?.Email ?? Antigravity.Account?.TokenSource ?? "" : null;

    /// <summary>Signed out, or in as someone else: what it said before was about another account's plan.</summary>
    private void OnAntigravityChanged()
    {
        var wasSignedOut = _wasSignedOut;
        _wasSignedOut = NeedsSignIn;
        if (Antigravity.SignInUnavailable || Who == _who)
        {
            // A failed status check doesn't prove that the account changed.
            return;
        }
        if (_who is not null)
        {
            _since = Services.Time.GetUtcNow();
            _readAt = null;
            _problem = null;
        }
        _who = Who;
        Refresh();
        if (wasSignedOut && _who is not null && HasSignInPanel)
        {
            // Signed in from its details, which are open.
            _readAgain.Execute(null);
        }
    }

    // ---- What its details do ---------------------------------------------------------------------------------------

    public override IReadOnlyList<AgentHeaderAction> Actions =>
    [
        .. Antigravity.SignInUnavailable ? [new AgentHeaderAction("Retry", _retrySignInCheck)] : Array.Empty<AgentHeaderAction>(),
        .. UsageWindowAction is { } usage ? [usage] : Array.Empty<AgentHeaderAction>(),
        .. Window.Shell is { } shell ? [new AgentHeaderAction("Settings", shell.OpenSettingCommand, $"{Agent.Name}#accounts")] : Array.Empty<AgentHeaderAction>(),
    ];

    public override void Dispose()
    {
        Runtime.Changed -= OnAntigravityChanged;
        Antigravity.UserTurnEnded -= OnUserTurnEnded;
        base.Dispose();
    }
}
