using Deventry.Agents.Antigravity;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Codex;
using Deventry.Agents.Copilot;
using Deventry.Agents.Grok;
using Deventry.App.Demo;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.Core;
using Deventry.Core.Settings;
using Deventry.Platform;

namespace Deventry.App.Tests;

/// <summary>
/// Demo mode (DESIGN.md §11, "Demo mode"): Try the demo writes one into a folder of its own and starts a second Deventry
/// on it; the demo's claude is Deventry standing in for Claude Code; Leave demo closes it.
/// </summary>
public class DemoModeTests
{
    [Fact]
    public async Task Try_the_demo_writes_one_and_starts_a_Deventry_on_its_own_folders()
    {
        var launcher = new FakeLauncher();
        await using var h = new TabTestHarness(launcher: launcher);
        h.Services.DemoFolderRoot = Path.Combine(h.Root, "temp");
        var starter = new DemoStarter(h.Services);
        Assert.True(starter.IsOffered);

        await starter.TryCommand.ExecuteAsync(null);

        var spec = Assert.Single(launcher.Started);
        Assert.True(spec.Detached);
        var environment = spec.Environment!;
        var folder = environment[DemoMode.Variable];
        Assert.StartsWith(Path.Combine(h.Root, "temp", DemoLaunch.FolderPrefix), folder, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(folder, "home"), environment["DEVENTRY_HOME"]);
        Assert.Equal(Path.Combine(folder, "claude-config"), environment["CLAUDE_CONFIG_DIR"]);
        Assert.Equal("1", environment["DEVENTRY_RUN_IN_PLACE"]);
        // Not the stand-in itself: only the demo's claude is.
        Assert.DoesNotContain(environment.Keys, k => k is StandInClaude.Variable or StandInCodex.Variable or StandInCopilot.Variable or StandInAntigravity.Variable);
        // Its claude is the Deventry it started, and the stand-in has the demo's plan usage to answer with.
        var settings = new JsonFileStore<AppSettings>(AppPaths.Under(Path.Combine(folder, "home")).SettingsFile).Load();
        var withoutDemo = AgentsService.AllUis.Skip(1).Where(ui => ui.Demo(spec.FileName) is null).Select(ui => ui.Type).ToList();
        Assert.Equal([GrokAgent.Instance], withoutDemo);
        Assert.All(AgentsService.AllTypes.Except(withoutDemo), agent => Assert.Equal(spec.FileName, agent.SettingsIn(settings.Agents).Path));
        // An agent the demo has nothing of names a file that isn't there, so the demo never runs the user's own.
        Assert.All(withoutDemo, agent => Assert.False(File.Exists(agent.SettingsIn(settings.Agents).Path)));
        Assert.Equal(Path.Combine(folder, "copilot-home"), environment["COPILOT_HOME"]);
        Assert.Equal(Path.Combine(folder, "antigravity-home"), environment[AntigravityDemo.Home]);
        // A tab of each agent's.
        var tabs = new JsonFileStore<AppState>(AppPaths.Under(Path.Combine(folder, "home")).StateFile).Load().Tabs;
        Assert.Equal([null, AntigravityAgent.KindName, CodexAgent.KindName, CopilotAgent.KindName], tabs.Select(t => t.Agent).Distinct());
        Assert.True(File.Exists(Path.Combine(folder, "claude-config", StandInClaude.UsageFile)));
        Assert.True(File.Exists(AppPaths.Under(Path.Combine(folder, "home")).UsageDatabase));
        Assert.Equal((false, false), (starter.IsStarting, starter.IsProblem));
        Assert.Contains("window of its own", starter.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_demo_left_behind_goes_when_the_next_starts_and_one_still_running_stays()
    {
        var launcher = new FakeLauncher();
        await using var h = new TabTestHarness(launcher: launcher);
        var temp = h.Services.DemoFolderRoot = Path.Combine(h.Root, "temp");
        string Leftover(string name)
        {
            var folder = Path.Combine(temp, DemoLaunch.FolderPrefix + name);
            var data = AppPaths.Under(Path.Combine(folder, "home")).DataDirectory;
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, SingleInstance.ClaimFileName), "");
            return folder;
        }
        var crashed = Leftover("crashed");
        var running = Leftover("running");
        // A running Deventry holds its data folder's claim.
        using (new FileStream(Path.Combine(AppPaths.Under(Path.Combine(running, "home")).DataDirectory, SingleInstance.ClaimFileName), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await h.Services.StartDemoAsync();
        }

        Assert.False(Directory.Exists(crashed));
        Assert.True(Directory.Exists(running));
    }

    [Fact]
    public async Task Only_a_demos_claude_stands_in_and_Leave_demo_closes_it()
    {
        await using (var h = new TabTestHarness())
        {
            Assert.DoesNotContain(StandInClaude.Variable, h.Services.ClaudeVariables.Keys);
            Assert.Empty(h.Services.Agents.Copilot().Variables);
            Assert.Empty(h.Services.Agents.Antigravity().Variables);
            Assert.False(new MainWindowViewModel(h.Services).IsDemo);
            Assert.False(new MainWindowViewModel(h.Services).ShowsDemoBanner);
        }

        await using var demo = new TabTestHarness(demo: new DemoMode(Path.Combine(Path.GetTempPath(), "deventry-demo-test")));
        Assert.Equal("1", demo.Services.ClaudeVariables[StandInClaude.Variable]);
        Assert.Equal("1", demo.Services.Agents.Copilot().Variables[StandInCopilot.Variable]);
        Assert.Equal("1", demo.Services.Agents.Antigravity().Variables[StandInAntigravity.Variable]);
        // There's no demo of the demo.
        Assert.False(new DemoStarter(demo.Services).IsOffered);
        var main = new MainWindowViewModel(demo.Services);
        Assert.True(main.IsDemo);
        Assert.True(main.ShowsDemoBanner);
        main.DismissDemoBannerCommand.Execute(null);
        Assert.False(main.ShowsDemoBanner);
        Assert.True(main.IsDemo);
        var left = false;
        main.ExitRequested += () => left = true;
        main.LeaveDemoCommand.Execute(null);
        Assert.True(left);
    }
}
