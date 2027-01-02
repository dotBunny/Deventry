using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.ToolWindows;
using Deventry.App.Views;

namespace Deventry.App.UiTests;

/// <summary>A private tab on the screen (DESIGN.md §4, "Private tabs"): nothing in the window gives it away, and Show brings it back.</summary>
public class PrivateTabUiTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nothing_in_the_window_says_what_a_private_tab_is_until_its_shown(bool rail)
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var tab = await ThreadScript.OpenAsync(h, "Starfall netcode");
        h.Shell.Layout.IsSidebarCollapsed = rail;
        h.ShowToolWindow(ToolWindowKinds.Tokens);
        var window = UiText.Show(new ShellView { DataContext = h.Shell }, 1400);
        h.Transport.EmitTurn("Starfall's dash checks the cooldown now.");
        await UiText.SettleUntilAsync(window, () => Says(window).Any(s => s.Contains("cooldown", StringComparison.Ordinal)), "the reply");
        bool NamesFolder(string s) => s == Path.GetFileName(h.WorkFolder) || s.Contains(h.WorkFolder, StringComparison.Ordinal);
        Assert.Contains(Says(window), s => s.Contains("Starfall netcode", StringComparison.Ordinal));
        Assert.Contains(Says(window), NamesFolder);
        // The row that says nothing is made only for a private tab: every other tab's would carry it for nothing.
        Assert.Empty(PrivateRows(window));

        tab.TogglePrivateCommand.Execute(null);
        UiText.Settle(window);

        var says = Says(window);
        Assert.DoesNotContain(says, s => s.Contains("Starfall", StringComparison.Ordinal) || s.Contains("cooldown", StringComparison.Ordinal) || NamesFolder(s));
        Assert.Contains(says, s => s == TabViewModel.PrivateName);
        Assert.Equal(rail ? 0 : 1, PrivateRows(window).Count(r => r.IsEffectivelyVisible));
        // Over the conversation and the tool window that follows it.
        var covers = window.GetVisualDescendants().OfType<PrivateCover>().Where(c => c.IsEffectivelyVisible).ToList();
        Assert.Equal(2, covers.Count);

        var show = covers[0].GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ShowTab");
        show.Command!.Execute(null);
        UiText.Settle(window);

        Assert.False(tab.IsPrivate);
        Assert.Contains(Says(window), s => s.Contains("Starfall netcode", StringComparison.Ordinal));
        Assert.Contains(Says(window), s => s.Contains("cooldown", StringComparison.Ordinal));
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<PrivateCover>(), c => c.IsEffectivelyVisible);
        Assert.Empty(PrivateRows(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_tabs_menu_has_Private_tab_ticked_while_it_is()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var tab = await ThreadScript.OpenAsync(h, "Starfall netcode");
        var window = UiText.Show(new ShellView { DataContext = h.Shell }, 1400);
        var row = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tabrow") && ReferenceEquals(b.DataContext, tab));
        var menu = row.ContextMenu!;
        menu.Open(row);
        UiText.Settle(window);
        MenuItem Entry(string header) => menu.Items.OfType<MenuItem>().Single(i => i.Header as string == header);

        Assert.False(Entry(TabViewModel.PrivateName).IsChecked);
        Assert.True(Entry("Rename").IsVisible);
        Entry(TabViewModel.PrivateName).Command!.Execute(null);
        UiText.Settle(window);

        Assert.True(tab.IsPrivate);
        Assert.True(Entry(TabViewModel.PrivateName).IsChecked);
        Assert.False(Entry("Rename").IsVisible);
        menu.Close();
        window.Close();
    }

    /// <summary>What's been made of the private rows, hidden or not.</summary>
    private static List<Control> PrivateRows(Window window) =>
        [.. window.GetVisualDescendants().OfType<ContentControl>().Where(c => c.Name == "PrivateRow").SelectMany(c => c.GetVisualDescendants().OfType<Grid>().Take(1))];

    /// <summary>All that can be read in the window: the texts on show, the tips a pointer would bring up, and what a screen reader says.</summary>
    private static List<string> Says(Window window)
    {
        List<string> says = [];
        foreach (var control in window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
        {
            if (control is TextBlock block)
            {
                says.Add(block.Text is { Length: > 0 } text ? text : string.Concat(block.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text) ?? []));
            }
            says.Add(AutomationProperties.GetName(control) ?? "");
            says.Add(ToolTip.GetTip(control) switch
            {
                string tip => tip,
                ContentControl { Content: TabViewModel tab } => string.Join('\n', tab.InfoRows.Select(r => r.Value).Prepend(tab.ShownName)),
                _ => "",
            });
        }
        return says;
    }
}
