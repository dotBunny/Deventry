using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.Antigravity;
using Deventry.App.Services;

namespace Deventry.App.ViewModels;

/// <summary>
/// Google Antigravity CLI found and signed in, as its panel on the start screen shows it (DESIGN.md §11, "The start
/// screen"; §18, "Google Antigravity CLI, a fourth agent"), and its page in Settings: its install panel while it isn't
/// found, and its <b>Default</b> row. Deventry doesn't install it: the panel gives the command for this system, and looks
/// again. Dispose it with what shows it.
/// </summary>
public sealed partial class AntigravitySetupViewModel : AgentSetupViewModel, IAgentSignIn
{
    /// <summary>Google's page on installing it.</summary>
    public const string InstallDocsUrl = "https://antigravity.google/docs/install";

    /// <summary>Its own update, for one that's too old for Deventry.</summary>
    public const string UpdateCommand = "agy update";

    internal const string UnavailableText = "Status unavailable. Antigravity couldn't say whether it's signed in.";

    private readonly AppServices _services;

    private AntigravityAuth? _auth;
    private bool _looking;
    private bool _signingIn;
    private bool _signingOut;

    public AntigravitySetupViewModel(AppServices services) : base(AntigravityAgent.Instance)
    {
        _services = services;
        services.Agents.Antigravity().Changed += OnAntigravityChanged;
        _auth = Runtime.Auth;
        UpdateState();
    }

    public override void Dispose()
    {
        Runtime.Changed -= OnAntigravityChanged;
        base.Dispose();
    }

    private AntigravityRuntime Runtime => _services.Agents.Antigravity();

    private void OnAntigravityChanged()
    {
        if (!ReferenceEquals(_auth, Runtime.Auth) || Runtime.SignInUnavailable || Runtime.SignedIn == false)
        {
            _auth = Runtime.Auth;
            Problem = null;
            SignOut.Cancel();
        }
        UpdateState();
    }

    /// <summary>Looks for Antigravity, as at launch, then asks whether it's signed in.</summary>
    public override async Task CheckAsync()
    {
        try
        {
            var found = await Runtime.LocateAntigravityAsync();
            if (!ReferenceEquals(Runtime.Found, found))
            {
                return;
            }
        }
        catch (Exception ex)
        {
            Problem = $"Couldn't look for Google Antigravity CLI: {ex.Message}";
            return;
        }
        await CheckSignInAsync();
    }

    private void UpdateState()
    {
        Version = (Runtime.Install ?? Runtime.Found?.Install)?.Version.ToString();
        State = Runtime.Install is not null
            ? Runtime.SignedIn switch
            {
                true => AgentSetupState.Ready,
                false => AgentSetupState.SignedOut,
                null when Runtime.SignInUnavailable => AgentSetupState.StatusUnavailable,
                _ => AgentSetupState.Looking,
            }
            : Runtime.Found switch
            {
                null => AgentSetupState.Looking,
                { Problem: AntigravityInstallProblem.TooOld } => AgentSetupState.NeedsUpdate,
                { Problem: AntigravityInstallProblem.VersionUnreadable } => AgentSetupState.Unusable,
                _ => AgentSetupState.NotInstalled,
            };
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(InstallCommandText));
        OnPropertyChanged(nameof(LookAgainHint));
        OnPropertyChanged(nameof(CheckNowHint));
        OnSignInChanged();
    }

    private void UpdateActivity()
    {
        Activity = _signingIn ? "Signing in…" : _signingOut ? "Signing out…" : _looking ? "Looking…" : null;
        OnSignInChanged();
    }

    private void OnSignInChanged()
    {
        OnPropertyChanged(nameof(CanSignIn));
        OnPropertyChanged(nameof(CanSignOut));
        OnPropertyChanged(nameof(RetrySignInCheck));
        OnPropertyChanged(nameof(IsSigningIn));
        OnPropertyChanged(nameof(SignInText));
    }

    /// <summary>Where Antigravity stands, for its panel.</summary>
    public string Summary => State switch
    {
        AgentSetupState.Looking => Runtime.Install is null ? "Looking for Google Antigravity CLI…" : "Asking Antigravity whether it's signed in…",
        AgentSetupState.NotInstalled => "Google Antigravity CLI isn't installed.",
        AgentSetupState.NeedsUpdate => "Google Antigravity CLI needs an update.",
        AgentSetupState.Unusable => "Deventry can't use this Google Antigravity CLI.",
        AgentSetupState.SignedOut => "Google Antigravity CLI is installed, but not signed in. Sign in with your Google account.",
        AgentSetupState.StatusUnavailable => SignInText,
        _ => Runtime.Account?.Email is { } email ? $"Signed in to Google as {email}." : "Signed in.",
    };

    /// <summary>Why it can't be used, as looking for it said; null when there's nothing to add.</summary>
    public string? Detail => Runtime.Install is null && Runtime.Found is { Problem: not null, FoundPath: not null } found ? found.Detail : null;

    // ---- Found ---------------------------------------------------------------------------------------------------------

    /// <summary>It's found and usable: its panel signs it in rather than saying how to install it.</summary>
    public bool IsInstalled => Runtime.Install is not null;

    /// <summary>The command that installs it on this system, or updates one that's too old, for the user to run: Deventry doesn't.</summary>
    public string InstallCommandText => State == AgentSetupState.NeedsUpdate ? UpdateCommand : AntigravityLocator.InstallCommand;

    /// <summary>Where to run the command: Windows' is PowerShell's.</summary>
    private string RunIt => State == AgentSetupState.NeedsUpdate ? "Update it in a terminal"
        : OperatingSystem.IsWindows() ? "Install it in PowerShell" : "Install it in a terminal";

    /// <summary>Over the command, on the start screen.</summary>
    public string LookAgainHint => $"{RunIt}, then look again. It needs a Google account, or a Gemini API key.";

    /// <summary>Over the command, on its Settings page.</summary>
    public string CheckNowHint => $"{RunIt}, then choose Check now:";

    /// <summary><b>Copy</b>, beside the command on its Settings page.</summary>
    [RelayCommand]
    private Task CopyInstallCommandAsync() => _services.Platform.SetClipboardTextAsync(InstallCommandText);

    /// <summary><b>Look again</b>: as at launch, with the path Settings names, then its sign-in.</summary>
    [RelayCommand]
    private async Task LookAgainAsync()
    {
        _looking = true;
        UpdateActivity();
        try
        {
            await CheckAsync();
        }
        finally
        {
            _looking = false;
            UpdateActivity();
        }
    }

    /// <summary><b>Choose agy…</b>: Settings names the one chosen, and Deventry looks there.</summary>
    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (await _services.Platform.PickFileAsync("Choose the agy executable") is { } path)
        {
            _services.Settings.Agents.Antigravity().Path = path;
            _services.SaveSettings();
            await LookAgainAsync();
        }
    }

    [RelayCommand]
    private Task OpenInstallDocsAsync() => _services.Platform.OpenUrlAsync(InstallDocsUrl);

    // ---- Signed in -----------------------------------------------------------------------------------------------------

    public bool CanSignIn => IsInstalled && Runtime.SignedIn == false && !_signingIn && !_signingOut;

    public bool CanSignOut => IsInstalled && Runtime.SignedIn == true && !_signingIn && !_signingOut;

    public IAsyncRelayCommand? RetrySignInCheck => Runtime.SignInUnavailable ? CheckSignInAgainCommand : null;

    /// <summary>Antigravity's sign-in is open in the browser.</summary>
    public bool IsSigningIn => _signingIn;

    /// <summary>Who Antigravity says it's signed in as, or how; or that it isn't.</summary>
    public string SignInText => !IsInstalled ? "Antigravity signs in once Deventry has found it."
        : Runtime.SignInUnavailable ? UnavailableText
        : Runtime.SignedIn switch
        {
            null => "Antigravity hasn't said whether it's signed in yet.",
            false => "Antigravity isn't signed in.",
            true => Runtime.Account switch
            {
                { Email: { } email } => $"Signed in as {email}.",
                { TokenSource: { Length: > 0 } how } => how,
                _ => "Signed in.",
            },
        };

    /// <summary>What the last sign-in, or asking about it, said when it didn't work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SignInProblem))]
    public partial string? Problem { get; private set; }

    public string? SignInProblem => Problem;

    /// <summary><b>Sign out…</b>, which asks first: it signs Antigravity out on this computer, in a terminal too.</summary>
    public InlineConfirmation SignOut => field ??= new InlineConfirmation(SignOutAsync);

    /// <summary>Asks Antigravity whether it's signed in, and as whom.</summary>
    internal Task CheckSignInAsync()
    {
        Problem = null;
        return Runtime.CheckSignInAsync();
    }

    /// <summary><b>I've already signed in</b>: for a sign-in done in a terminal, asks Antigravity again.</summary>
    [RelayCommand]
    private Task CheckSignInAgainAsync() => CheckSignInAsync();

    /// <summary><b>Sign in</b>: Antigravity's own sign-in in the browser, then asking who it's signed in as.</summary>
    [RelayCommand]
    private async Task SignInAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        _signingIn = true;
        Runtime.InvalidateSignInChecks();
        UpdateActivity();
        Problem = null;
        try
        {
            var result = await Task.Run(() => auth.SignInAsync());
            if (!ReferenceEquals(auth, Runtime.Auth))
            {
                return;
            }
            if (!result.Succeeded)
            {
                Problem = result.Text;
                return;
            }
            await CheckSignInAsync();
        }
        finally
        {
            _signingIn = false;
            UpdateActivity();
        }
    }

    /// <summary>
    /// Antigravity's own sign-out, then asking it again: one with a Gemini API key in its environment stays signed in with
    /// that, and its panel says so.
    /// </summary>
    private async Task SignOutAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        _signingOut = true;
        Runtime.InvalidateSignInChecks();
        UpdateActivity();
        Problem = null;
        try
        {
            var result = await auth.SignOutAsync();
            if (!ReferenceEquals(auth, Runtime.Auth))
            {
                return;
            }
            if (!result.Succeeded)
            {
                Problem = result.Text;
                return;
            }
            var status = await Runtime.CheckSignInAsync();
            if (ReferenceEquals(auth, Runtime.Auth) && status?.SignedIn == true && Runtime.SignedIn == true)
            {
                Problem = "Antigravity still has another way to sign in, such as an API key in your environment.";
            }
        }
        finally
        {
            _signingOut = false;
            UpdateActivity();
        }
    }
}
