using Deventry.App.Services;
using Deventry.Core.Auth;
using Deventry.Core.Copilot;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>Finds Copilot CLI and starts its own sign-in flow, without reading its credentials.</summary>
public sealed partial class CopilotSetupViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;
    private readonly CancellationTokenSource _closing = new();
    private readonly bool _includeModels;
    private CancellationTokenSource? _probe;
    private bool _shown;

    public CopilotSetupViewModel(AppServices services, bool includeModels = false)
    {
        _services = services;
        services.CopilotChanged += OnCopilotChanged;
        services.CopilotUpdates.Changed += OnCopilotUpdatesChanged;
        _includeModels = includeModels;
        OnCopilotUpdatesChanged();
        if (!includeModels)
        {
            Refresh();
        }
    }

    public void Dispose()
    {
        if (_closing.IsCancellationRequested)
        {
            return;
        }
        _services.CopilotChanged -= OnCopilotChanged;
        _services.CopilotUpdates.Changed -= OnCopilotUpdatesChanged;
        _closing.Cancel();
        _closing.Dispose();
    }

    /// <summary>Checks the account the first time it's shown; <see cref="Refresh"/> checks again.</summary>
    public void EnsureChecked()
    {
        if (!_shown)
        {
            Refresh();
        }
    }

    public void Refresh()
    {
        if (!_services.Settings.Agents.Copilot)
        {
            return;
        }
        _shown = true;
        if (!IsSigningIn && !IsSigningOut)
        {
            _ = RefreshAccountAsync();
        }
    }

    /// <summary>The account type or Enterprise host changed; <paramref name="recheck"/> when Copilot now signs in to another GitHub.</summary>
    public void AccountChanged(bool recheck)
    {
        NotifyCommands();
        OnPropertyChanged(nameof(HostProblem));
        if (recheck && _shown)
        {
            Refresh();
        }
    }

    private string? Host => CopilotAccountTypes.Host(_services.Settings.Copilot);

    /// <summary>Why Copilot can't sign in to the GitHub Enterprise host the settings name, or null.</summary>
    public string? HostProblem => _services.Settings.Copilot.AccountType == CopilotAccountTypes.Enterprise && Host is null
        ? string.IsNullOrWhiteSpace(_services.Settings.Copilot.EnterpriseHost)
            ? "Enter your GitHub Enterprise host to sign in."
            : "That isn't a GitHub Enterprise host. Enter one like example.ghe.com."
        : null;

    private void NotifyCommands()
    {
        OnPropertyChanged(nameof(CanSignIn));
        OnPropertyChanged(nameof(CanSignOut));
        OnPropertyChanged(nameof(CanCheckAgain));
        SignInCommand.NotifyCanExecuteChanged();
        SignOutCommand.NotifyCanExecuteChanged();
        CheckAgainCommand.NotifyCanExecuteChanged();
    }

    private void OnCopilotChanged()
    {
        OnPropertyChanged(nameof(IsFound));
        OnPropertyChanged(nameof(FoundText));
        OnPropertyChanged(nameof(Summary));
        NotifyCommands();
        OnCopilotUpdatesChanged();
        if (_shown && _services.Settings.Agents.Copilot)
        {
            _ = RefreshAccountAsync();
        }
    }

    private void OnCopilotUpdatesChanged() =>
        VersionStatus = _services.CopilotUpdates.IsChecking ? "Checking for updates…" : _services.CopilotUpdates.Status;

    public bool IsFound => _services.CopilotInstall is not null;

    public string FoundText => _services.CopilotInstall is { } install
        ? $"GitHub Copilot CLI {install.Version}"
        : _services.CopilotFound?.Detail ?? "Looking for GitHub Copilot CLI…";

    public string Summary => !IsFound && _services.CopilotFound is null ? "Looking for GitHub Copilot CLI…"
        : !IsFound ? "GitHub Copilot CLI wasn't found."
        : "GitHub Copilot CLI is installed.";

    [ObservableProperty]
    public partial string? VersionStatus { get; private set; }

    [ObservableProperty]
    public partial string SignInText { get; private set; } = "Not checked yet";

    [ObservableProperty]
    public partial bool IsSignedIn { get; private set; }

    [ObservableProperty]
    public partial bool IsCheckingAccount { get; private set; }

    [ObservableProperty]
    public partial bool IsSigningIn { get; private set; }

    [ObservableProperty]
    public partial bool IsSigningOut { get; private set; }

    partial void OnIsSignedInChanged(bool value) => NotifyCommands();

    partial void OnIsCheckingAccountChanged(bool value) => NotifyCommands();

    partial void OnIsSigningInChanged(bool value) => NotifyCommands();

    partial void OnIsSigningOutChanged(bool value) => NotifyCommands();

    /// <summary>What signing out said when it couldn't, such as a sign-in that comes from GitHub CLI.</summary>
    [ObservableProperty]
    public partial string? SignOutNote { get; private set; }

    [ObservableProperty]
    public partial CopilotAccountStatus? Account { get; private set; }

    [ObservableProperty]
    public partial string? ModelNote { get; private set; }

    private bool IsBusy => IsCheckingAccount || IsSigningIn || IsSigningOut;

    public bool CanSignIn => IsFound && !IsSignedIn && !IsBusy && HostProblem is null;

    public bool CanSignOut => IsFound && IsSignedIn && !IsBusy;

    public bool CanCheckAgain => IsFound && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCheckAgain))]
    private void CheckAgain() => Refresh();

    [RelayCommand]
    private Task LookAgainAsync() => _services.LocateCopilotAsync();

    [RelayCommand]
    private async Task CheckVersionAsync()
    {
        await _services.CopilotUpdates.CheckNowAsync();
        if (!_closing.IsCancellationRequested)
        {
            Refresh();
        }
    }

    [RelayCommand]
    private Task OpenReleasesAsync() => _services.Platform.OpenUrlAsync("https://github.com/github/copilot-cli/releases");

    private async Task RefreshAccountAsync()
    {
        _probe?.Cancel();
        var previous = Account;
        Account = null;
        ModelNote = null;
        IsSignedIn = false;
        if (_services.CopilotAuth is not { } auth)
        {
            IsCheckingAccount = false;
            SignInText = "Copilot CLI hasn't been found.";
            return;
        }
        if (HostProblem is not null)
        {
            IsCheckingAccount = false;
            SignInText = "Not signed in";
            return;
        }
        IsCheckingAccount = true;
        SignInText = "Checking sign-in…";
        using var probe = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _probe = probe;
        try
        {
            var host = Host;
            var status = await Task.Run(() => auth.GetAccountAsync(_services.Paths.DataDirectory, _includeModels, host, probe.Token), probe.Token);
            if (!probe.IsCancellationRequested)
            {
                if (previous is null || (previous.SignedIn, previous.Login, previous.Host) != (status.SignedIn, status.Login, status.Host))
                {
                    _services.CopilotUsage.Invalidate();
                }
                IsSignedIn = status.SignedIn;
                SignInText = !IsSignedIn ? "Not signed in"
                    : status.Login is { Length: > 0 } login ? $"Signed in as {login}{OnHost(status.Host)}"
                    : $"Signed in{OnHost(status.Host)}";
                Account = status;
                _services.UseCopilotAccount(status);
                if (_includeModels)
                {
                    _services.RememberCopilotCatalog(status);
                }
                ModelNote = status.ModelError ?? (IsSignedIn && _includeModels && status.Models.Count == 0 ? "Copilot didn't offer any models." : null);
            }
        }
        catch (OperationCanceledException) when (probe.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (!probe.IsCancellationRequested)
            {
                SignInText = $"Couldn't check Copilot sign-in: {ex.Message}";
            }
        }
        finally
        {
            if (ReferenceEquals(_probe, probe))
            {
                _probe = null;
                IsCheckingAccount = false;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        if (_services.CopilotAuth is not { } auth)
        {
            return;
        }
        var token = _closing.Token;
        var host = Host;
        IsSigningIn = true;
        SignOutNote = null;
        SignInText = "Finish signing in in your browser…";
        try
        {
            var result = await Task.Run(() => auth.LoginAsync(host, token), token);
            if (!token.IsCancellationRequested && ReferenceEquals(auth, _services.CopilotAuth))
            {
                SignInText = result.Text;
                if (result.Succeeded)
                {
                    _services.CopilotUsage.Invalidate();
                    await RefreshAccountAsync();
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            IsSigningIn = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSignOut))]
    private async Task SignOutAsync()
    {
        if (_services.CopilotAuth is not { } auth)
        {
            return;
        }
        var token = _closing.Token;
        var host = Host;
        IsSigningOut = true;
        SignOutNote = null;
        try
        {
            var result = await Task.Run(() => auth.LogoutAsync(_services.Paths.DataDirectory, host, token), token);
            if (token.IsCancellationRequested || !ReferenceEquals(auth, _services.CopilotAuth))
            {
                return;
            }
            SignOutNote = result.Succeeded ? null : result.Text;
            IsSigningOut = false;
            if (result.Succeeded)
            {
                _services.CopilotUsage.Invalidate();
                await RefreshAccountAsync();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SignOutNote = $"Couldn't sign out of Copilot: {ex.Message}";
        }
        finally
        {
            IsSigningOut = false;
        }
    }

    private static string OnHost(string? host) =>
        host is { Length: > 0 } && Uri.TryCreate(host, UriKind.Absolute, out var uri) && uri.Host != "github.com" ? $" on {uri.Host}" : "";
}
