using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.Views;

namespace Deventry.App.UiTests;

/// <summary>A group's tray of agents (DESIGN.md §4, "Opening a tab"), which resting the pointer on its <b>+</b> shows.</summary>
public class NewTabTrayUiTests
{
    [AvaloniaFact]
    public async Task Resting_on_a_groups_plus_shows_a_tray_of_its_agents_and_one_opens_a_tab_of_it()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var view = new ShellView { DataContext = h.Shell };
        var window = UiText.Show(view, 1100, 800);
        await h.Shell.OpenFolderAsync(h.WorkFolder);
        UiText.Settle(window);
        var plus = window.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "New tab in this folder");

        window.MouseMove(plus.TranslatePoint(new Point(plus.Bounds.Width / 2, plus.Bounds.Height / 2), window)!.Value);
        await UiText.SettleUntilAsync(window, () => view.OpenTray is { IsOpen: true }, "the tray");

        var tray = Assert.IsType<NewTabTrayView>(view.OpenTray!.Content);
        var agents = tray.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("trayagent")).ToList();
        Assert.Equal(["New Claude Code tab in work", "New Codex tab in work", "New GitHub Copilot tab in work", "New Google Antigravity tab in work", "New Grok Build tab in work"], agents.Select(AutomationProperties.GetName));
        Assert.Contains("usual", agents[0].Classes);

        // A click on Codex's: the tray goes, and a Codex tab opens in the folder. The pointer goes to the tray to click it, as
        // a person's does. A headless window draws the tray over itself, which can take the pointer from the +, and a
        // pointer left resting there comes back to the + as the tray closes: the tray then shows again once its wait is up.
        var codex = agents[1].TranslatePoint(new Point(agents[1].Bounds.Width / 2, agents[1].Bounds.Height / 2), window)!.Value;
        window.MouseMove(codex);
        window.MouseDown(codex, MouseButton.Left);
        window.MouseUp(codex, MouseButton.Left);
        await UiText.SettleUntilAsync(window, () => h.Shell.SelectedTab?.Agent.Name == "Codex", "the Codex tab");
        Assert.False(view.OpenTray?.IsOpen ?? false);
    }
}
