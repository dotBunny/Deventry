using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.Views;

namespace Deventry.App.UiTests;

/// <summary>
/// The sidebar's menus for a tab and a group, in the full sidebar and the rail (DESIGN.md §4, "Sidebar"): in sections
/// under small titles, as the header's ≡ menu, with an icon before each entry.
/// </summary>
public class SidebarMenusUiTests
{
    /// <summary>Entries that follow the one they belong to, and go without an icon of their own.</summary>
    private static readonly string[] Secondary = ["Reset name", "Clear mark", "Close pane", "Sync now", "Open in the Claude app", "Close other tabs"];

    [AvaloniaFact]
    public async Task A_tabs_menu_is_in_sections_with_an_icon_before_each_entry()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell });
        var menu = window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("tabrow")).ContextMenu!;

        Assert.Contains("sectioned", menu.Classes);
        Assert.Equal(["Tab", "View", "Session", "Other devices"], Sections(menu));
        Assert.Equal("Tab", SectionOf(menu, "Rename"));
        Assert.Equal("Tab", SectionOf(menu, "Tab settings…"));
        Assert.Equal("View", SectionOf(menu, "Steps"));
        Assert.Equal("View", SectionOf(menu, "Move down"));
        Assert.Equal("Session", SectionOf(menu, "Thread"));
        Assert.Equal("Session", SectionOf(menu, "Copy session ID"));
        Assert.Equal("Other devices", SectionOf(menu, "Connect to the Claude app"));
        Assert.Null(SectionOf(menu, "Close"));
        AssertIcons(menu);

        // The rail's is in the same sections, less what it leaves out.
        h.Shell.Layout.ToggleSidebarCommand.Execute(null);
        UiText.Settle(window);
        var rail = window.GetVisualDescendants().OfType<MarkIcon>().Single(m => m.Name == "RailMark").FindAncestorOfType<Button>()!.ContextMenu!;
        Assert.Equal(["Tab", "View", "Session", "Other devices"], Sections(rail));
        Assert.Null(SectionOf(rail, "Close"));
        AssertIcons(rail);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_groups_menu_is_in_sections_with_an_icon_before_each_entry()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell });
        var menu = GroupLabel(window).ContextMenu!;

        Assert.Contains("sectioned", menu.Classes);
        Assert.Equal(["Tabs", "Folder", "Group"], Sections(menu));
        Assert.Equal("Tabs", SectionOf(menu, "New tab here"));
        Assert.Equal("Folder", SectionOf(menu, "History for this folder"));
        Assert.Equal("Group", SectionOf(menu, "Rename…"));
        Assert.Null(SectionOf(menu, "Close group"));
        AssertIcons(menu);
        // The group's color and icon are on its project's Group page, which Project settings… opens (issue #109).
        Assert.Equal("Folder", SectionOf(menu, "Project settings…"));
        Assert.DoesNotContain(menu.Items.OfType<MenuItem>(), m => m.Header as string is "Change color…" or "Change icon…");

        h.Shell.Layout.ToggleSidebarCommand.Execute(null);
        UiText.Settle(window);
        var rail = GroupLabel(window).ContextMenu!;
        Assert.NotSame(menu, rail);
        Assert.Equal(["Tabs", "Folder", "Group"], Sections(rail));
        AssertIcons(rail);
        window.Close();
    }

    private static Button GroupLabel(Window window) =>
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("grouplabel") && b.IsEffectivelyVisible);

    /// <summary>The menu has an entry for each agent found, listed as it opens rather than written for each (DESIGN.md §18, "A tab's agent").</summary>
    [AvaloniaFact]
    public async Task A_groups_menu_lists_the_agents_found_and_one_opens_a_tab_of_it()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell });
        var label = GroupLabel(window);
        var menu = label.ContextMenu!;

        menu.Open(label);
        UiText.Settle(window);
        var after = menu.Items.OfType<MenuItem>().Select(i => i.Header as string).SkipWhile(t => t != "New tab here").Skip(1).Take(4);
        Assert.Equal(["New Claude Code tab here", "New Codex tab here", "New GitHub Copilot tab here", "New Google Antigravity tab here"], after);
        Assert.Equal("Tabs", SectionOf(menu, "New Google Antigravity tab here"));
        AssertIcons(menu);
        menu.Close();

        // Opened again, it lists them once.
        menu.Open(label);
        UiText.Settle(window);
        var antigravity = Assert.Single(menu.Items.OfType<MenuItem>(), i => i.Header is "New Google Antigravity tab here");
        antigravity.Command!.Execute(antigravity.CommandParameter);
        await UiText.SettleUntilAsync(window, () => h.Shell.SelectedTab?.Agent.Name == "Google Antigravity", "the Antigravity tab");
        Assert.Equal(h.WorkFolder, h.Shell.SelectedTab!.State.Folder);
        window.Close();
    }

    private static List<string?> Sections(ContextMenu menu) =>
        [.. menu.Items.OfType<MenuItem>().Where(m => m.Classes.Contains("menusection")).Select(m => m.Header as string)];

    /// <summary>The title of the section the entry is in, or none after the last line.</summary>
    private static string? SectionOf(ContextMenu menu, string header)
    {
        string? section = null;
        foreach (var item in menu.Items)
        {
            switch (item)
            {
                case Separator:
                    section = null;
                    break;
                case MenuItem title when title.Classes.Contains("menusection"):
                    section = title.Header as string;
                    break;
                case MenuItem entry when entry.Header as string == header:
                    return section;
            }
        }
        throw new InvalidOperationException($"The menu has no {header}.");
    }

    /// <summary>Each entry has an icon, check items too (their tick goes before it), but those that follow their main one.</summary>
    private static void AssertIcons(ContextMenu menu)
    {
        // A section's title and a note of words (what the tab's agent can't do) aren't entries
        var entries = menu.Items.OfType<MenuItem>().Where(m => !m.Classes.Contains("menusection") && !m.Classes.Contains("menunote")).ToList();
        Assert.NotEmpty(entries);
        Assert.All(entries, m => Assert.True(m.Icon is null == Secondary.Contains(m.Header as string), $"{m.Header} has {(m.Icon is null ? "no icon" : "an icon")}"));
    }
}
