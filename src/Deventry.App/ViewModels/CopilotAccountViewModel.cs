using Deventry.App.Services;
using Deventry.Core.Auth;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>
/// GitHub Copilot's account in the header while a Copilot tab is selected (DESIGN.md §18, "The header follows the
/// selected tab's agent"): its login and host, as Copilot last said them (<c>auth.getStatus</c>), in place of Claude
/// Code's. Copilot says no plan. Copilot signs itself in, so its menu leads to Settings → Agents → GitHub Copilot rather
/// than signing out here. Dispose it with the window.
/// </summary>
public sealed partial class CopilotAccountViewModel : ViewModelBase, IDisposable
{
    private const string GitHubUrl = "https://github.com";

    private readonly AppServices _services;

    public CopilotAccountViewModel(AppServices services)
    {
        _services = services;
        services.CopilotAccountChanged += OnChanged;
    }

    public void Dispose() => _services.CopilotAccountChanged -= OnChanged;

    private CopilotAccountStatus? Account => _services.CopilotAccount;

    public bool IsSignedIn => Account is { SignedIn: true };

    public string? Login => IsSignedIn && Account!.Login is { Length: > 0 } login ? login : null;

    /// <summary>The header's name: the login, or just GitHub Copilot until Copilot has said it.</summary>
    public string HeaderName => Login ?? "GitHub Copilot";

    /// <summary>The menu's first line.</summary>
    public string SignedInText => Account switch
    {
        null when _services.IsCheckingCopilotAccount => "Checking which account Copilot is signed in to…",
        null => "Copilot hasn't said which account it's signed in to. Open GitHub Copilot settings to check.",
        { SignedIn: false } => "GitHub Copilot isn't signed in.",
        _ when Login is null => "GitHub Copilot is signed in.",
        _ => "Signed in to GitHub Copilot as",
    };

    /// <summary>"on example.ghe.com" for a GitHub Enterprise host; null for github.com.</summary>
    public string? HostText => IsSignedIn && HostName is { } host && host != "github.com" ? $"on {host}" : null;

    /// <summary>Where the sign-in comes from when Copilot didn't make it, and so can't sign out of it.</summary>
    public string? SourceNote => !IsSignedIn ? null : Account!.AuthType switch
    {
        "env" => "Signed in with a token from an environment variable, such as GH_TOKEN. Remove it there to sign out.",
        "gh-cli" => "Signed in through GitHub CLI. Sign out there, with gh auth logout.",
        _ => null,
    };

    /// <summary>The account's Copilot plan and settings on its GitHub.</summary>
    public string? BillingUrl => IsSignedIn ? $"{(HostName is { } host ? $"https://{host}" : GitHubUrl)}/settings/copilot" : null;

    private string? HostName => Uri.TryCreate(Account?.Host, UriKind.Absolute, out var uri) ? uri.Host : null;

    [RelayCommand]
    private Task OpenBillingAsync() => BillingUrl is { } url ? _services.Platform.OpenUrlAsync(url) : Task.CompletedTask;

    private void OnChanged()
    {
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(Login));
        OnPropertyChanged(nameof(HeaderName));
        OnPropertyChanged(nameof(SignedInText));
        OnPropertyChanged(nameof(HostText));
        OnPropertyChanged(nameof(SourceNote));
        OnPropertyChanged(nameof(BillingUrl));
    }
}
