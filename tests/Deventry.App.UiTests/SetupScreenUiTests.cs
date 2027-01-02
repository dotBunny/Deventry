using Avalonia.Headless.XUnit;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Grok;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.Views;

namespace Deventry.App.UiTests;

/// <summary>
/// The start screen rendered (DESIGN.md §11, "The start screen"): the list of agents with the chosen one's panel, and
/// Claude Code's panel when it's missing and the Claude desktop app is installed (DESIGN.md §12, "Installing Claude
/// Code"): the note about the desktop app, the installer's command and Install Claude Code first.
/// </summary>
public class SetupScreenUiTests
{
    [AvaloniaFact]
    public async Task Missing_with_the_desktop_app_installed_explains_it_and_offers_the_installer()
    {
        var installer = new FakeClaudeInstaller();
        var setup = new ClaudeInstallViewModel(
            new ClaudeLocateResult(null, ClaudeInstallProblem.NotFound, "Claude Code wasn't found.", DesktopInstalled: true),
            new NoPlatform(),
            _ => Task.CompletedTask,
            install: new SetupInstall(installer.CommandText, output => installer.InstallAsync(output)));
        var window = UiText.Show(new ClaudeInstallView { DataContext = setup }, 900, 600);

        await setup.InstallCommand.ExecuteAsync(null);
        UiText.Settle(window);

        await Verify(UiText.Describe(window));
    }

    [AvaloniaFact]
    public async Task The_start_screen_shows_the_agent_closest_to_ready_with_its_panel()
    {
        var agents = new FakeAgents();
        await using var h = agents.Harness(dispatcher: new AvaloniaUiDispatcher());
        var main = new MainWindowViewModel(h.Services);
        await main.StartAsync();
        var start = Assert.IsType<StartViewModel>(main.CurrentPage);
        var window = UiText.Show(new StartView { DataContext = start }, 900, 800);
        UiText.Settle(window);
        var claude = UiText.Describe(window);

        start.Selected = start.Agents[1];
        UiText.Settle(window);

        await Verify($"{claude}\n---- Codex chosen ----\n{UiText.Describe(window)}");
    }

    /// <summary>Grok Build's panel with no <c>grok</c> to run: its installer's command, then what a failed install says.</summary>
    [AvaloniaFact]
    public async Task Grok_missing_shows_its_installer_and_a_failed_install_says_why()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.GrokInstaller.Fails = true;
        h.GrokInstaller.Output = ["Downloading Grok Build..."];
        await h.Services.Agents.Grok().LocateGrokAsync();
        using var setup = new GrokSetupViewModel(h.Services);
        var window = UiText.Show(new GrokSetupView { DataContext = setup }, 900, 700);
        UiText.Settle(window);
        var before = UiText.Describe(window);

        await setup.InstallCommand.ExecuteAsync(null);
        UiText.Settle(window);

        await Verify($"{before}\n---- After a failed install ----\n{UiText.Describe(window)}");
    }
}
