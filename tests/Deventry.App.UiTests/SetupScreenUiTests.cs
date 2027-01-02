using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Deventry.Agents.Antigravity;
using Deventry.Agents.ClaudeCode;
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
    public async Task An_unavailable_sign_in_offers_Retry_in_setup_Settings_and_the_header_without_opening_the_tabs()
    {
        var launcher = new FakeLauncher { OnStart = (_, process) => process.Exit(2) };
        await using var h = new TabTestHarness(launcher: launcher, dispatcher: new AvaloniaUiDispatcher());
        var runtime = h.Services.Agents.Antigravity();
        runtime.Find = _ => Task.FromResult(new AntigravityLocateResult(new AntigravityInstall("agy", new Version(1, 6, 7)), null, null));
        var main = new MainWindowViewModel(h.Services);
        await main.StartAsync();
        var start = Assert.IsType<StartViewModel>(main.CurrentPage);
        Assert.Equal("Google Antigravity, Status unavailable", start.Selected.ToString());
        var setup = UiText.Show(new StartView { DataContext = start }, 900, 800);
        using var header = new AntigravityHeaderViewModel(main);
        header.OnDetailsOpened();
        var details = UiText.Show(new AgentDetailsView { DataContext = header }, 420, 600);
        using var settings = new SettingsViewModel(h.Services, null);
        settings.Open(new SettingsOpening(AntigravityAgent.Instance.Name, Key: "accounts"));
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        foreach (var view in new[] { setup, details, window })
        {
            UiText.Settle(view);
            Assert.Contains("Status unavailable", UiText.Describe(view), StringComparison.Ordinal);
            Assert.DoesNotContain(Buttons(view), b => Equals(b.Content, "Sign in"));
            Assert.True(Assert.Single(Buttons(view), b => Equals(b.Content, "Retry")).IsEffectivelyEnabled);
        }

        launcher.OnStart = (_, process) => process.Exit(1);
        Assert.Single(Buttons(window), b => Equals(b.Content, "Retry")).Command!.Execute(null);
        await UiText.SettleUntilAsync(setup, () => Buttons(setup).Any(b => Equals(b.Content, "Sign in")), "the confirmed sign-out");
        Assert.Same(start, main.CurrentPage);
        Assert.DoesNotContain(Buttons(window), b => Equals(b.Content, "Retry"));
        Assert.Equal(2, launcher.Started.Count(s => s.Arguments is ["login", "--status"]));
        window.Close();
        details.Close();
        setup.Close();
        start.Dispose();

        static IEnumerable<Button> Buttons(Window view) => view.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible);
    }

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
}
