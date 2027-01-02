using Deventry.Agents.Grok;

namespace Deventry.App.Tests.Support;

/// <summary>
/// Plays Grok Build's installer for Settings → Agents → Grok Build (DESIGN.md §18, "xAI Grok Build, a fifth agent"), so no
/// test runs the real one: what it prints, whether it works, and what it does once it has.
/// </summary>
internal sealed class FakeGrokInstaller : IGrokInstaller
{
    public string CommandText => GrokInstaller.WindowsCommand;

    public int Installs { get; private set; }

    public string[] Output { get; set; } = ["Downloading Grok Build...", "Installed grok 2.0.31"];

    public bool Fails { get; set; }

    /// <summary>What installing does besides printing, such as making Deventry find a <c>grok</c>.</summary>
    public Action? OnInstall { get; set; }

    public Task<GrokInstallResult> InstallAsync(Action<string>? onOutput = null, CancellationToken cancellationToken = default)
    {
        Installs++;
        foreach (var line in Output)
        {
            onOutput?.Invoke(line);
        }
        if (Fails)
        {
            return Task.FromResult(new GrokInstallResult(false, $"'{CommandText}' failed (exit code 1). Couldn't download grok"));
        }
        OnInstall?.Invoke();
        return Task.FromResult(new GrokInstallResult(true, "Grok Build is installed."));
    }
}
