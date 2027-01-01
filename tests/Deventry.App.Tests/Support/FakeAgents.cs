using Deventry.Agents.Codex;
using Deventry.App.Services;
using Deventry.Core.Agents;
using Deventry.Core.Processes;

namespace Deventry.App.Tests.Support;

/// <summary>
/// The agents a launch finds (DESIGN.md §11, "The start screen"), as a <see cref="FakeLauncher"/> answers for them: a
/// <c>claude</c> at a file of its own that's installed or not and signed in or out, and a <c>codex</c> the same. Each
/// is read as it's asked, so a test can sign one in on the start screen.
/// </summary>
internal sealed class FakeAgents
{
    public const string ClaudeVersion = "2.1.332";

    public FakeAgents() => Launcher.OnStart = Answer;

    public FakeLauncher Launcher { get; } = new();

    /// <summary>Claude Code is installed: its file is there, and it answers <c>--version</c>.</summary>
    public bool ClaudeInstalled { get; set; } = true;

    public bool ClaudeSignedIn { get; set; }

    /// <summary>Codex is found.</summary>
    public bool CodexInstalled { get; set; }

    public bool CodexSignedIn { get; set; }

    /// <summary><c>codex login status</c> never answers, as one that's slow to say.</summary>
    public bool CodexSignInHangs { get; set; }

    /// <summary><c>codex login</c> waits for the test to finish it, as the browser would: it signs Codex in.</summary>
    public TaskCompletionSource CodexLogin { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The programs it was asked to run, by their arguments, such as <c>codex login status</c>.</summary>
    public IReadOnlyList<string> Runs => [.. Launcher.Started.Select(s => $"{Path.GetFileNameWithoutExtension(s.FileName)} {string.Join(' ', s.Arguments)}")];

    private string? _claude;
    private string? _codex;

    /// <summary>A harness on <see cref="Launcher"/>, with Claude Code's path in Settings and Codex found as these say.</summary>
    public TabTestHarness Harness(HttpMessageHandler? http = null, IUiDispatcher? dispatcher = null)
    {
        var h = new TabTestHarness(launcher: Launcher, http: http, dispatcher: dispatcher);
        _claude = Path.Combine(h.Root, "bin", OperatingSystem.IsWindows() ? "claude.exe" : "claude");
        _codex = Path.Combine(h.Root, "bin", OperatingSystem.IsWindows() ? "codex.exe" : "codex");
        Directory.CreateDirectory(Path.GetDirectoryName(_claude)!);
        if (ClaudeInstalled)
        {
            File.WriteAllText(_claude, "");
        }
        h.Services.Settings.Agents.ClaudeCode().Path = _claude;
        h.Services.Agents.Codex().Find = _ => Task.FromResult(CodexInstalled
            ? new CodexLocateResult(new CodexInstall(_codex, new Version(0, 169, 0)), null, null)
            : new CodexLocateResult(null, CodexInstallProblem.NotFound, "Codex wasn't found."));
        return h;
    }

    private void Answer(ProcessStartSpec spec, FakeProcess process)
    {
        if (spec.FileName == _codex)
        {
            switch (spec.Arguments)
            {
                case ["login", "status"] when CodexSignInHangs:
                    break;
                case ["login", "status"]:
                    process.WriteOutput(CodexSignedIn ? "Logged in using ChatGPT" : "Not logged in");
                    process.Exit(CodexSignedIn ? 0 : 1);
                    break;
                case ["login"]:
                    _ = CodexLogin.Task.ContinueWith(_ =>
                    {
                        CodexSignedIn = true;
                        process.Exit(0);
                    }, TaskScheduler.Default);
                    break;
            }
            return;
        }
        switch (spec.Arguments)
        {
            case ["--version"]:
                process.WriteOutput($"{ClaudeVersion} (Claude Code)");
                process.Exit(0);
                break;
            case ["auth", "status", ..]:
                process.WriteOutput(ClaudeSignedIn
                    ? """{"loggedIn": true, "authMethod": "claude.ai", "apiProvider": "firstParty", "email": "you@example.com", "subscriptionType": "max"}"""
                    : """{"loggedIn": false, "authMethod": "none", "apiProvider": "firstParty"}""");
                process.Exit(ClaudeSignedIn ? 0 : 1);
                break;
        }
    }
}
