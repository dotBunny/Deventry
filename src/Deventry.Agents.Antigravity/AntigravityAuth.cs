using System.Text.RegularExpressions;
using Deventry.Core.Processes;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Antigravity;

/// <summary>What signing in or out said.</summary>
public sealed record AntigravitySignInResult(bool Succeeded, string Text);

/// <summary>Whether Antigravity is signed in, and what it says of it: <i>Signed in via Gemini API key (GEMINI_API_KEY).</i></summary>
public sealed partial record AntigravityAccountStatus(bool SignedIn, string Text)
{
    /// <summary>The account as the header shows it: the address it says, if it does, or how it's signed in.</summary>
    public AccountInfo? Account => SignedIn ? new AccountInfo(Address().Match(Text) is { Success: true } match ? match.Value : null, null, null, Text, null) : null;

    [GeneratedRegex(@"[^\s@<>()""']+@[^\s@<>()""']+\.[A-Za-z]{2,}")]
    private static partial Regex Address();
}

/// <summary>
/// Google Antigravity CLI's own sign-in (DESIGN.md §18, "Google Antigravity CLI, a fourth agent"), through its commands:
/// <c>agy login</c>, which opens the browser, <c>agy login --status</c> and <c>agy logout</c>. There's one sign-in on a
/// computer, which a terminal's <c>agy</c> shares. Deventry never reads or keeps its credentials.
/// </summary>
/// <param name="variables">What each command has in its environment besides (<see cref="AntigravityRuntime.Variables"/>).</param>
public sealed class AntigravityAuth(
    string agyPath,
    IProcessLauncher launcher,
    TimeProvider timeProvider,
    UserEnvironment? userEnvironment = null,
    IReadOnlyDictionary<string, string?>? variables = null)
{
    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(10);

    private readonly AntigravityCommand _command = new(agyPath, launcher, timeProvider, userEnvironment, variables);

    /// <summary>Antigravity's own sign-in in the browser, which ends once the user has signed in or the time runs out.</summary>
    public async Task<AntigravitySignInResult> SignInAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _command.RunAsync(["login"], SignInTimeout, cancellationToken).ConfigureAwait(false);
            // Its output can have the sign-in's address: never shown or logged, even when it fails.
            return result.ExitCode == 0 ? new(true, "Signed in")
                : new(false, $"Antigravity couldn't sign in (exit {result.ExitCode}). Try again, or run agy login in a terminal.");
        }
        catch (Exception ex) when (AntigravityCommand.IsRunFailure(ex))
        {
            return new(false, $"Couldn't run Antigravity's sign-in: {ex.Message}");
        }
    }

    /// <summary>Whether Antigravity is signed in: it exits with 0 when it is and 1 when it isn't, and anything else says neither.</summary>
    /// <exception cref="InvalidDataException">It didn't say.</exception>
    public async Task<AntigravityAccountStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var result = await _command.RunAsync(["login", "--status"], AntigravityCommand.Timeout, cancellationToken).ConfigureAwait(false);
        var text = (result.StandardOutput.Trim() is { Length: > 0 } said ? said : result.StandardError.Trim()).ReplaceLineEndings("\n").Split('\n')[0];
        return result.ExitCode is 0 or 1
            ? new AntigravityAccountStatus(result.ExitCode == 0, text)
            : throw new InvalidDataException($"Antigravity didn't say whether it's signed in (exit {result.ExitCode}).");
    }

    /// <summary>Signs <c>agy</c> out on this computer, in a terminal too. One that uses a key from the environment stays signed in with it.</summary>
    public async Task<AntigravitySignInResult> SignOutAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _command.RunAsync(["logout"], AntigravityCommand.Timeout, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0 ? new(true, "Signed out") : new(false, $"Antigravity couldn't sign out (exit {result.ExitCode}).");
        }
        catch (Exception ex) when (AntigravityCommand.IsRunFailure(ex))
        {
            return new(false, $"Couldn't run Antigravity's sign-out: {ex.Message}");
        }
    }
}
