using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Deventry.App.ViewModels;

/// <summary>
/// An agent's own sign-in, as the <b>Default</b> row of its page in Settings → Agents shows it, alike for every agent that
/// signs in by itself (DESIGN.md §14, "Each agent's page"): who it's signed in as, <b>Sign in</b>, and <b>Sign out…</b>,
/// which asks first, as Claude Code's does. Claude Code's own is the header's account menu's (<see cref="AccountViewModel"/>).
/// </summary>
public interface IAgentSignIn : INotifyPropertyChanged
{
    /// <summary>Who it's signed in as, or that it isn't, under <b>Default</b>.</summary>
    string SignInText { get; }

    /// <summary>What the last sign-in or sign-out said when it didn't work; null when there's nothing to say.</summary>
    string? SignInProblem { get; }

    /// <summary>It's found, not signed in, and not busy: the row offers <b>Sign in</b>.</summary>
    bool CanSignIn { get; }

    /// <summary>It's found, signed in, and not busy: the row offers <b>Sign out…</b>.</summary>
    bool CanSignOut { get; }

    /// <summary>Checks an unavailable sign-in status again without starting a login.</summary>
    IAsyncRelayCommand? RetrySignInCheck => null;

    IAsyncRelayCommand SignInCommand { get; }

    /// <summary><b>Sign out…</b>: the confirmation in place, then signing out.</summary>
    InlineConfirmation SignOut { get; }
}
