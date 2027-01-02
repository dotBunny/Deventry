using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Deventry.Agents.Grok;
using Deventry.App.Services;

namespace Deventry.App.ViewModels;

/// <summary>
/// Grok Build found, installed and signed in (DESIGN.md §18, "xAI Grok Build, a fifth agent"): Settings → Agents → Grok
/// Build (its install panel while it isn't found, and its <b>Default</b> row), and its panel on the start screen (DESIGN.md
/// §11, "The start screen"). <b>Install Grok Build</b> runs SpaceXSI's own installer, as the command shown says, when it's
/// clicked and not before. Whether it's signed in comes from Grok's own answer; when it can't say, Grok is used as if it is,
/// and a tab says if it isn't. Dispose it with what shows it.
/// </summary>
public sealed partial class GrokSetupViewModel : AgentSetupViewModel, IAgentSignIn
{
    /// <summary>SpaceXSI's page on Grok Build, which has its install line.</summary>
    public const string InstallDocsUrl = "https://docs.grok.com/build/overview";

    /// <summary>How many of the installer's last lines show as it runs.</summary>
    private const int OutputLines = 12;

    private readonly AppServices _services;
    private readonly Queue<string> _output = new();

    // Bumped by every look at the sign-in, so an earlier one that finishes later doesn't undo it.
    private int _signInChecks;
    private bool _checked;
    private bool? _signedIn;
    private bool _looking;
    private bool _installing;
    private bool _signingIn;
    private bool _signingOut;
    private CancellationTokenSource? _installCancellation;

    public GrokSetupViewModel(AppServices services) : base(GrokAgent.Instance)
    {
        _services = services;
        services.Agents.Grok().Changed += OnGrokChanged;
        _signedIn = Runtime.SignedIn;
        _checked = Runtime.SignedIn is not null;
        UpdateState();
    }

    public override void Dispose()
    {
        Runtime.Changed -= OnGrokChanged;
        _installCancellation?.Cancel();
        base.Dispose();
    }

    private GrokRuntime Runtime => _services.Agents.Grok();

    private void OnGrokChanged()
    {
        if (Runtime.SignedIn is { } known)
        {
            (_signedIn, _checked) = (known, true);
        }
        else if (Runtime.Install is null)
        {
            (_signedIn, _checked) = (null, false);
        }
        UpdateState();
    }

    /// <summary>Looks for Grok, as at launch, then asks whether it's signed in.</summary>
    public override async Task CheckAsync()
    {
        try
        {
            var found = await Runtime.LocateGrokAsync();
            await WhenRuntimeHasAsync(found);
        }
        catch (Exception ex)
        {
            Problem = $"Couldn't look for Grok Build: {ex.Message}";
        }
        await CheckSignInAsync();
    }

    /// <summary>Once the runtime has taken <paramref name="found"/>, or anything since.</summary>
    private Task WhenRuntimeHasAsync(GrokLocateResult found)
    {
        if (ReferenceEquals(Runtime.Found, found))
        {
            return Task.CompletedTask;
        }
        var taken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged()
        {
            Runtime.Changed -= OnChanged;
            taken.TrySetResult();
        }
        Runtime.Changed += OnChanged;
        return taken.Task;
    }

    private void UpdateState()
    {
        Version = (Runtime.Install ?? Runtime.Found?.Install)?.Version.ToString();
        State = Runtime.Install is not null
            ? !_checked ? AgentSetupState.Looking : _signedIn == false ? AgentSetupState.SignedOut : AgentSetupState.Ready
            : Runtime.Found switch
            {
                null => AgentSetupState.Looking,
                { Problem: GrokInstallProblem.VersionUnreadable } => AgentSetupState.Unusable,
                _ => AgentSetupState.NotInstalled,
            };
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(HasLooked));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CheckNowHint));
        OnSignInChanged();
    }

    private void UpdateActivity()
    {
        Activity = _installing ? "Installing…" : _signingIn ? "Signing in…" : _signingOut ? "Signing out…" : _looking ? "Looking…" : null;
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(IsInstalling));
        OnSignInChanged();
    }

    private void OnSignInChanged()
    {
        OnPropertyChanged(nameof(CanSignIn));
        OnPropertyChanged(nameof(CanSignOut));
        OnPropertyChanged(nameof(IsSigningIn));
        OnPropertyChanged(nameof(SignInText));
    }

    /// <summary>Where Grok stands, for its panel: what's left to do before Grok tabs can start.</summary>
    public string Summary => State switch
    {
        AgentSetupState.Looking => Runtime.Install is null ? "Looking for Grok Build…" : "Asking Grok whether it's signed in…",
        AgentSetupState.NotInstalled => "Grok Build isn't installed.",
        AgentSetupState.Unusable => "Deventry can't use this Grok Build.",
        AgentSetupState.SignedOut => "Grok Build is installed, but not signed in. Sign in with your Grok account.",
        _ => _signedIn is null ? "Grok Build is installed. Deventry couldn't tell whether it's signed in: a tab says if it isn't." : "Grok Build is ready: a folder group's menu opens Grok tabs.",
    };

    /// <summary>Why it can't be used, as looking for it said; null when there's nothing to add.</summary>
    public string? Detail => Runtime.Install is null && Runtime.Found is { Problem: not null, FoundPath: not null } found ? found.Detail : null;

    // ---- Found ---------------------------------------------------------------------------------------------------------

    /// <summary>It's found and usable: its panel signs it in rather than offering to install it.</summary>
    public bool IsInstalled => Runtime.Install is not null;

    /// <summary>Deventry has looked for Grok at least once, so not finding it means it isn't there.</summary>
    public bool HasLooked => Runtime.Found is not null;

    /// <summary>"Grok Build 2.0.31, at C:\…\grok.exe", or why it can't be used.</summary>
    public string FoundText => Runtime.Install is { } install
        ? $"Grok Build {install.Version}, at {install.Path}"
        : Runtime.Found?.Detail ?? "Looking for Grok Build…";

    /// <summary>Over the path, on its Settings page.</summary>
    public string CheckNowHint => "Install it, then choose Check now.";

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

    /// <summary><b>Choose grok…</b>: Settings names the one chosen, and Deventry looks there.</summary>
    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (await _services.Platform.PickFileAsync("Choose the grok executable") is { } path)
        {
            _services.Settings.Agents.Grok().Path = path;
            _services.SaveSettings();
            await LookAgainAsync();
        }
    }

    // ---- Installing ----------------------------------------------------------------------------------------------------

    public bool CanInstall => !IsInstalled && !IsBusy;

    public bool IsInstalling => _installing;

    /// <summary>The command <b>Install Grok Build</b> runs, shown before it does.</summary>
    public string InstallCommandText => Runtime.CreateInstaller().CommandText;

    /// <summary>The last lines the installer printed, or what it said when it ended.</summary>
    [ObservableProperty]
    public partial string? InstallOutput { get; private set; }

    /// <summary><b>Install Grok Build</b>: SpaceXSI's own installer, then looking again.</summary>
    [RelayCommand]
    private async Task InstallAsync()
    {
        if (!CanInstall)
        {
            return;
        }
        _installing = true;
        UpdateActivity();
        _output.Clear();
        InstallOutput = null;
        using var cancellation = new CancellationTokenSource();
        _installCancellation = cancellation;
        try
        {
            var installer = Runtime.CreateInstaller();
            var result = await Task.Run(() => installer.InstallAsync(line => _services.Dispatcher.Post(() => Append(line)), cancellation.Token));
            // Posted behind the lines it printed, which are posted too, so none comes after it and puts the words before it back.
            _services.Dispatcher.Post(() => InstallOutput = result.Succeeded ? result.Message : Join(result.Message));
            if (result.Succeeded)
            {
                // The PATH Deventry started with doesn't have it: the locator looks where the installer puts it.
                await Runtime.LocateGrokAsync();
                await CheckSignInAsync();
            }
        }
        finally
        {
            _installCancellation = null;
            _installing = false;
            UpdateActivity();
        }
    }

    /// <summary><b>Cancel</b>, while it installs.</summary>
    [RelayCommand]
    private void CancelInstall() => _installCancellation?.Cancel();

    private void Append(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }
        _output.Enqueue(line.TrimEnd());
        while (_output.Count > OutputLines)
        {
            _output.Dequeue();
        }
        InstallOutput = string.Join('\n', _output);
    }

    /// <summary>What the installer printed, then how it ended.</summary>
    private string Join(string message) => _output.Count == 0 ? message : $"{string.Join('\n', _output)}\n{message}";

    /// <summary><b>Install instructions</b>: SpaceXSI's page on Grok Build.</summary>
    [RelayCommand]
    private Task OpenInstallDocsAsync() => _services.Platform.OpenUrlAsync(InstallDocsUrl);

    // ---- Signed in -----------------------------------------------------------------------------------------------------

    public bool CanSignIn => IsInstalled && _signedIn != true && !IsBusy;

    public bool CanSignOut => IsInstalled && _signedIn == true && !IsBusy;

    /// <summary>Grok's sign-in is open in the browser.</summary>
    public bool IsSigningIn => _signingIn;

    /// <summary>How Grok says it's signed in, or that it isn't.</summary>
    public string SignInText => !IsInstalled ? "Grok signs in once Deventry has found it."
        : !_checked ? "Asking Grok whether it's signed in…"
        : _signedIn switch
        {
            null => "Deventry couldn't tell whether Grok is signed in.",
            false => "Grok isn't signed in.",
            true => Runtime.Account?.TokenSource is { Length: > 0 } how ? how : "Signed in.",
        };

    /// <summary>What the last sign-in, or asking about it, said when it didn't work.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SignInProblem))]
    public partial string? Problem { get; private set; }

    public string? SignInProblem => Problem;

    /// <summary><b>Sign out…</b>, which asks first: it signs Grok out on this computer, in a terminal too.</summary>
    public InlineConfirmation SignOut => field ??= new InlineConfirmation(SignOutAsync);

    /// <summary>Asks Grok whether it's signed in. One that can't say is used as if it were, and a tab says if it isn't.</summary>
    internal async Task CheckSignInAsync()
    {
        var check = ++_signInChecks;
        if (Runtime.Install is null)
        {
            (_signedIn, _checked) = (null, false);
            UpdateState();
            return;
        }
        var status = await Task.Run(() => Runtime.CheckSignInAsync());
        if (check != _signInChecks)
        {
            return;
        }
        Problem = status is null ? "Grok couldn't say whether it's signed in. Try again, or run grok login in a terminal." : null;
        (_signedIn, _checked) = (status?.SignedIn, true);
        UpdateState();
    }

    /// <summary><b>I've already signed in</b>: for a sign-in done in a terminal, asks Grok again.</summary>
    [RelayCommand]
    private Task CheckSignInAgainAsync() => CheckSignInAsync();

    /// <summary><b>Sign in</b>: Grok's own sign-in in the browser, then asking whether it's signed in.</summary>
    [RelayCommand]
    private async Task SignInAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        _signingIn = true;
        UpdateActivity();
        Problem = null;
        try
        {
            var result = await Task.Run(() => auth.SignInAsync());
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
    /// Grok's own sign-out, then asking it again: one with an <c>XAI_API_KEY</c> in its environment stays signed in with that,
    /// and its panel says so.
    /// </summary>
    private async Task SignOutAsync()
    {
        if (Runtime.Auth is not { } auth)
        {
            return;
        }
        _signingOut = true;
        UpdateActivity();
        Problem = null;
        try
        {
            var result = await auth.SignOutAsync();
            if (!result.Succeeded)
            {
                Problem = result.Text;
                return;
            }
            await CheckSignInAsync();
            if (_signedIn == true)
            {
                Problem = "Grok still has another way to sign in, such as an XAI_API_KEY in your environment.";
            }
        }
        finally
        {
            _signingOut = false;
            UpdateActivity();
        }
    }
}
