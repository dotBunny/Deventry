using Deventry.Core.Installation;
using Deventry.Core.Processes;
using Deventry.Core.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Deventry.Core.Tests.Installation;

public sealed class CopilotLocatorTests
{
    [Fact]
    public async Task Locates_a_configured_executable_and_reads_its_version()
    {
        using var temp = new TempFolder("copilot-locator");
        var executable = temp.Write("copilot.exe", "");
        var launcher = new FakeProcessLauncher
        {
            Respond = _ => new ProcessResult(0, "GitHub Copilot CLI 1.2.3\n", ""),
        };
        var locator = new CopilotLocator(launcher, new FakeTimeProvider());

        var result = await locator.LocateAsync(executable, TestContext.Current.CancellationToken);

        Assert.True(result.IsUsable);
        Assert.Equal(executable, result.Install!.Path);
        Assert.Equal(new Version(1, 2, 3), result.Install.Version);
        Assert.Equal(["--version"], Assert.Single(launcher.Started).Arguments);
    }

    [Fact]
    public async Task Reports_a_missing_configured_executable_without_starting_a_process()
    {
        using var temp = new TempFolder("copilot-locator");
        var launcher = new FakeProcessLauncher();
        var locator = new CopilotLocator(launcher, new FakeTimeProvider());

        var result = await locator.LocateAsync(temp.Combine("missing.exe"), TestContext.Current.CancellationToken);

        Assert.False(result.IsUsable);
        Assert.Equal(CopilotInstallProblem.NotFound, result.Problem);
        Assert.Empty(launcher.Started);
    }
}
