using Deventry.Core.Protocol;

namespace Deventry.Core.Sessions;

/// <summary>What the tab can offer for a startup failure, besides saying why (DESIGN.md §4, "Why it couldn't start").</summary>
public enum StartupFailureFix
{
    /// <summary>Nothing Deventry can do here: the explanation says what to change.</summary>
    None,

    /// <summary>The folder is gone or unreadable: choose where it is now, as for a missing folder.</summary>
    ChooseFolder,
}

/// <summary>
/// Why Claude Code refused to start: the <c>startup_failure_reason</c> on the <c>error_during_execution</c> result it
/// writes before exiting, with <c>CLAUDE_CODE_STARTUP_FAILURE_RESULTS=1</c> (documented), and its <c>errors</c>, the same
/// text as its error output. A reason Deventry doesn't know is shown by its errors alone.
/// </summary>
public sealed record StartupFailure(string Reason, string Errors)
{
    /// <summary>The variable that makes Claude Code write the result for every startup failure, not just a few.</summary>
    public const string ResultsVariable = "CLAUDE_CODE_STARTUP_FAILURE_RESULTS";

    /// <summary>The failure a result reports, or null for any other result.</summary>
    public static StartupFailure? From(ResultMessage result) =>
        result.Raw.GetString("startup_failure_reason") is { Length: > 0 } reason
            ? new StartupFailure(reason, string.Join('\n', result.Raw.GetStringList("errors")).Trim())
            : null;

    /// <summary>Why it couldn't start, in a sentence or two, with what to do; null for a reason Deventry doesn't know.</summary>
    public string? Explanation => Reason switch
    {
        "org_pin_api_key_conflict" => "Your organization's settings require signing in with its account, but an API key, auth token or apiKeyHelper is set. Remove it, then restart the tab.",
        "provider_not_allowed" => "Your organization's settings don't allow the API provider or endpoint this session is set up for.",
        "org_verify_failed" => "Claude Code couldn't check your sign-in's organization against your organization's settings, for example because of a network failure or a revoked sign-in.",
        "org_pin_mismatch" => "You're signed in to an organization your organization's settings don't allow. Sign in with another account.",
        "managed_settings_invalid" => "Your organization's managed settings couldn't be read, or they leave no model to use.",
        "remote_settings_required_unavailable" => "Settings your organization requires couldn't be loaded. Check the network, then restart the tab.",
        "gateway_signin_required" => "The Claude apps gateway ended this sign-in. Sign in again.",
        "gateway_access_denied" => "The Claude apps gateway refused access to your organization's settings.",
        "proxy_invalid" => "A proxy setting isn't a complete URL. Fix or unset it, then restart the tab.",
        "temp_dir_unusable" => "Claude Code's temporary folder is unsafe or couldn't be created.",
        "cwd_unavailable" => "The tab's folder was deleted or moved, or can't be read.",
        "shell_tool_missing" => "Claude Code needs Git for Windows (Git Bash) to run commands, and it isn't installed. Install it from https://git-scm.com/downloads/win, then restart the tab.",
        "session_held_by_background" => "This conversation is running as a background session in Claude Code. Stop it there, or open a copy from History.",
        "worktree_resume_refused" => "Claude Code wouldn't resume this session in its worktree.",
        "worktree_unverified" => "Claude Code couldn't check this session's worktree just now. Restarting the tab may work.",
        "cli_version_too_old" => "This Claude Code is older than Anthropic allows. Update it (Settings → Agents → Claude Code), then restart the tab.",
        "bypass_root" => "Bypass permissions mode can't be used while running as root. Choose another permission mode in Tab settings, then restart the tab.",
        "org_config_required_unavailable" => "Your organization's policy and settings, which it requires before a session starts, couldn't be loaded. Check the network or proxy, then restart the tab.",
        "org_config_refused" => "Anthropic refused your organization's policy and settings for this sign-in: it expired or was revoked, or your organization doesn't allow Claude Code for this account. Sign in again, or ask an admin.",
        "config_file_invalid" => "One of Claude Code's configuration files isn't valid JSON, and Claude Code won't start until it's repaired. What Claude Code said names the file, and how to restore it. Fix it, then restart the tab.",
        "sandbox_required_unavailable" => "Your settings require Claude Code's sandbox, and it can't run here, for example because bubblewrap isn't installed or this system isn't supported. Make it available, or have the requirement changed, then restart the tab.",
        "consumer_terms_review_in_terminal" => "Anthropic's Consumer Terms have changed, and Claude Code can only ask you about them in a terminal. Run claude in a terminal and answer them, then restart the tab.",
        "consumer_terms_accept_on_web" => "Anthropic's Consumer Terms have changed, and you haven't accepted them yet. Accept them on claude.ai, then restart the tab.",
        "org_signin_ended" => "Your organization's sign-in has ended, and Claude Code has signed you out. Sign in again, then restart the tab.",
        "resume_target_not_found" => "Claude Code couldn't find this conversation to resume. Start a new session, or open it again from History.",
        _ => null,
    };

    /// <summary>The line the tab's row and info card show.</summary>
    public string Summary => Explanation ?? (Errors.Length > 0 ? Errors.Split('\n')[0] : $"Claude Code refused to start ({Reason.Replace('_', ' ')}).");

    /// <summary>The note in the conversation: why, then what Claude Code said, when that adds something.</summary>
    public string Message => Explanation is { } explanation && Errors.Length > 0 ? $"{explanation}\nClaude Code said: {Errors}" : Explanation ?? (Errors.Length > 0 ? Errors : Summary);

    public StartupFailureFix Fix => Reason == "cwd_unavailable" ? StartupFailureFix.ChooseFolder : StartupFailureFix.None;
}
