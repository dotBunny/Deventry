using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Deventry.Agents.ClaudeCode;
using Deventry.Agents.Copilot;
using Deventry.Agents.Grok;
using Deventry.App.Controls;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.ViewModels.Settings;
using Deventry.App.Views;
using Deventry.Core.Agents;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.App.UiTests;

/// <summary>The Settings window rendered headlessly, a page at a time (DESIGN.md §14).</summary>
public class SettingsWindowTests
{
    [AvaloniaFact]
    public async Task Skills_navigation_shows_the_shared_section_and_only_supported_attachment_choices()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null);
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        // Google Antigravity's page has no such section: Deventry doesn't read its skills.
        foreach (var page in settings.AgentPages.Where(p => p.Skills is not null))
        {
            settings.Open(new SettingsOpening(page.Agent.Name, Key: "skills"));
            UiText.Settle(window);
            var section = window.GetVisualDescendants().OfType<SettingsSection>().Single(s => s.IsEffectivelyVisible && s.Key == "skills");
            bool Shows(string text) => section.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && Equals(b.Content, text));
            Assert.True(Shows("View skills and plugins"));
            var vm = page.Skills!;
            await vm.OpenCommand.ExecuteAsync(null);
            UiText.Settle(window);
            Assert.False(Shows("View skills and plugins"));
            Assert.Equal(vm.CanAttachFolder, Shows("Attach skills folder…"));
            Assert.Equal(vm.CanAttachPlugin, Shows("Attach plugin…"));
            Assert.False(Shows("Install…"));
            Assert.NotNull(vm.Error);
            var hide = section.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && Equals(b.Content, "Hide skills and plugins"));
            hide.Command!.Execute(null);
            UiText.Settle(window);
            Assert.True(Shows("View skills and plugins"));
            Assert.False(Shows("Refresh"));
            Assert.False(hide.IsEffectivelyVisible);
            await vm.OpenCommand.ExecuteAsync(null);
            UiText.Settle(window);
            Assert.True(Shows("Refresh"));
            Assert.True(hide.IsEffectivelyVisible);
        }
        window.Close();
    }

    /// <summary>Grok's page while there's no <c>grok</c> (DESIGN.md §18, "xAI Grok Build, a fifth agent"): its sections, and its own installer offered.</summary>
    [AvaloniaFact]
    public async Task The_Grok_page_offers_its_installer_while_grok_is_missing()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        await h.Services.Agents.Grok().LocateGrokAsync();
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = GrokAgent.Instance.Name };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);

        var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");

        Assert.Contains(page.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && Equals(b.Content, "Install Grok Build") && b.IsEnabled);
        Assert.Contains("accounts", page.GetVisualDescendants().OfType<SettingsSection>().Where(s => s.IsEffectivelyVisible).Select(s => s.Key));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Check_now_only_shows_Update_now_for_a_confirmed_newer_version()
    {
        var updater = new FakeClaudeUpdater(new Version(2, 1, 350));
        await using var h = new TabTestHarness(updater: updater, dispatcher: new AvaloniaUiDispatcher());
        using var updates = new AgentUpdateViewModel(h.Services, h.Services.ClaudeUpdates!, () => []);
        using var settings = new SettingsViewModel(h.Services, null, [updates]) { SelectedCategory = SettingsCategory.ClaudeCode };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");
        Button ButtonNamed(string name) => page.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, name));
        var check = ButtonNamed("Check now");
        var update = ButtonNamed("Update now");
        Assert.True(check.IsEffectivelyVisible);
        Assert.False(update.IsEffectivelyVisible);

        await updates.CheckNowCommand.ExecuteAsync(null);
        UiText.Settle(window);
        Assert.False(update.IsEffectivelyVisible);
        updater.Available = new Version(2, 1, 351);
        await updates.CheckNowCommand.ExecuteAsync(null);
        UiText.Settle(window);
        Assert.True(update.IsEffectivelyVisible);
        updater.Available = null;
        updater.KnowsLatest = false;
        await updates.CheckNowCommand.ExecuteAsync(null);
        UiText.Settle(window);
        Assert.True(update.IsEffectivelyVisible);
        Assert.True(check.IsEffectivelyVisible);

        var runtime = h.Services.Agents.ClaudeCode();
        var locate = runtime.Locate;
        runtime.Locate = _ => Task.FromResult(new ClaudeLocateResult(null, ClaudeInstallProblem.NotFound, "That file doesn't exist."));
        await updates.CheckNowCommand.ExecuteAsync(null);
        UiText.Settle(window);
        Assert.False(update.IsEffectivelyVisible);
        Assert.Single(page.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Install Claude Code") && b.IsEffectivelyVisible);
        runtime.Locate = locate;
        await updates.CheckNowCommand.ExecuteAsync(null);
        UiText.Settle(window);
        Assert.DoesNotContain(page.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Install Claude Code") && b.IsEffectivelyVisible);
        Assert.True(check.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_agents_page_shows_where_its_program_was_found()
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 350)), dispatcher: new AvaloniaUiDispatcher());
        using var updates = new AgentUpdateViewModel(h.Services, h.Services.ClaudeUpdates!, () => []);
        using var settings = new SettingsViewModel(h.Services, null, [updates]) { SelectedCategory = SettingsCategory.ClaudeCode };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        PrivateText? Found() => window.GetVisualDescendants().OfType<PrivateText>().SingleOrDefault(t => t.Prefix == "Found at " && t.IsEffectivelyVisible);
        Assert.Equal("claude", Found()?.Value);

        settings.ClaudeCode.ProgramPath = "claude";
        UiText.Settle(window);

        Assert.Null(Found());
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("General")]
    [InlineData("Tabs")]
    [InlineData("Appearance")]
    [InlineData("Sessions")]
    [InlineData("All agents")]
    public async Task A_page_shows_its_sections_and_settings(string category)
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var favorite = Directory.CreateDirectory(Path.Combine(h.Root, "projects-favorite", "api")).FullName;
        h.Services.State.FavoriteFolders.Add(favorite);
        var settings = new SettingsViewModel(h.Services, "me@example.com") { SelectedCategory = category };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        // Sessions measures the library off the UI thread as it shows.
        await Waiting.UntilAsync(() => settings.Sessions.Measuring.IsCompleted, "the library's size", poll: () => Dispatcher.UIThread.RunJobs());
        UiText.Settle(window);

        var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");

        await Verify(UiText.Describe(page, (h.Root, "{root}"), (Environment.MachineName, "{machine}"))).UseParameters(category);
    }

    /// <summary>
    /// Files and diffs has the explorer's <b>Ignored files</b>, which was Git's, beside <b>Hidden files</b>, both dimmed by
    /// default (DESIGN.md §18, "The explorer"). The page lists the diff tools installed here, so it isn't a snapshot.
    /// </summary>
    [AvaloniaFact]
    public async Task Files_and_diffs_has_Ignored_files_and_Hidden_files_for_the_explorer()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.Files };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        string Row(string key) => UiText.Describe(window.GetVisualDescendants().OfType<SettingRow>().Single(r => r.Key == key));

        var ignored = Row("git.ignoredFiles");
        var hidden = Row("editor.hiddenFiles");

        Assert.Contains("\"Ignored files\"", ignored, StringComparison.Ordinal);
        Assert.Contains("[toggle on] Dimmed", ignored, StringComparison.Ordinal);
        Assert.Contains("\"Hidden files\"", hidden, StringComparison.Ordinal);
        Assert.Contains("[toggle on] Dimmed", hidden, StringComparison.Ordinal);
        window.Close();
    }

    /// <summary>
    /// A page is a column at most 720 pixels wide (DESIGN.md §14): it fills a window narrower than that, so its rows use
    /// the room, and is centred in a wider one, so a control stays near its name.
    /// </summary>
    [AvaloniaFact]
    public async Task The_page_fills_a_narrow_window_and_is_centred_in_a_wide_one()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null);
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "PageScroller");
        var page = Assert.IsAssignableFrom<Control>(scroller.Content);
        (double Left, double Right) Gaps()
        {
            var room = page.GetVisualParent()!.Bounds.Width;
            return (page.Bounds.X, room - page.Bounds.Right);
        }

        Assert.True(page.Bounds.Width < 720);
        Assert.Equal((40d, 40d), Gaps());

        window.Width = 1800;
        UiText.Settle(window);
        Assert.Equal(720, page.Bounds.Width);
        var (left, right) = Gaps();
        Assert.True(left > 40);
        Assert.Equal(left, right, 1);
        window.Close();
    }

    /// <summary>
    /// A setting that isn't at its default has a bar at its left (DESIGN.md §14), drawn in the room the row reaches out
    /// by; one at its default has none.
    /// </summary>
    [AvaloniaFact]
    public async Task A_changed_setting_has_its_bar_and_one_at_its_default_none()
    {
        await using var h = new TabTestHarness(s => s.Appearance.Theme = ThemeChoice.Dark, dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null, host: h.Shell) { SelectedCategory = SettingsCategory.Appearance };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);

        Border Bar(string key) => window.GetVisualDescendants().OfType<SettingRow>().Single(r => r.Key == key)
            .GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_ChangedBar");
        var theme = Bar("appearance.theme");
        Assert.True(theme.IsEffectivelyVisible);
        Assert.True(theme.Bounds.Width > 0 && theme.Bounds.Height > 0);
        // Avalonia clips a templated control to its bounds: nothing around the bar may cut it off.
        foreach (var clipping in theme.GetVisualAncestors().Where(v => v.ClipToBounds))
        {
            var at = theme.TranslatePoint(default, clipping)!.Value;
            Assert.True(at.X >= 0 && at.Y >= 0, $"{clipping.GetType().Name} {(clipping as Control)?.Name} cuts off the changed bar");
        }
        Assert.False(Bar("appearance.density").IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>
    /// Git, the first page of Source control (DESIGN.md §14): the branch switch, worktrees, the git Deventry runs with
    /// its version under it, and the Files tab's two choices; This computer by each section's heading but Tab rows', which
    /// syncs. The sidebar has Source control after Project tools, with Git's branch icon.
    /// </summary>
    [AvaloniaFact]
    public async Task Gits_page_shows_the_git_found_and_this_computer_by_its_sections()
    {
        var launcher = new FakeLauncher
        {
            OnStart = (_, process) =>
            {
                process.WriteOutput("git version 2.50.1");
                process.Exit(0);
            },
        };
        await using var h = new TabTestHarness(launcher: launcher, dispatcher: new AvaloniaUiDispatcher());
        var git = Path.Combine(Directory.CreateDirectory(Path.Combine(h.Root, "tools")).FullName, "git");
        File.WriteAllText(git, "");
        h.Services.Settings.Git.Path = git;
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.Git };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        await Waiting.UntilAsync(() => settings.Git.Checking.IsCompleted, "git's version", poll: () => Dispatcher.UIThread.RunJobs());
        UiText.Settle(window);

        var sidebar = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "SidebarList");
        // The list draws only the rows in view.
        sidebar.ScrollIntoView(settings.NavEntries.Single(e => e.Title == SettingsCategory.Perforce));
        UiText.Settle(window);
        ListBoxItem Item(string title) => sidebar.GetVisualDescendants().OfType<ListBoxItem>().Single(i => (i.Content as SettingsNavEntry)?.Title == title);
        Assert.True(Item(SettingsCategory.Git).IsSelected);
        Assert.Contains(sidebar.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("navheading") && t.Text == SettingsSidebar.SourceControl && t.IsEffectivelyVisible);
        Assert.True(window.TryFindResource("IconBranch", out var branch));
        Assert.Same(branch, Item(SettingsCategory.Git).GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single().Data);
        var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");
        var text = UiText.Describe(page, (h.Root, "{root}"));
        window.Close();

        await Verify(text);
    }

    /// <summary>
    /// The search box's entries go somewhere (DESIGN.md §14, "Search"): each page, rendered, has a row or section for the
    /// key of each of its entries, which picking the entry scrolls to. And each row with a key finds its setting, so its
    /// words, its marks and its Reset come from the page. Rows a page holds while hidden count, since some only show in
    /// some states, such as a custom diff tool's command or an update to install.
    /// </summary>
    [AvaloniaFact]
    public async Task Every_search_entry_has_its_row_and_every_row_its_setting()
    {
        await using var h = new TabTestHarness(updater: new FakeClaudeUpdater(new Version(2, 1, 284)), dispatcher: new AvaloniaUiDispatcher());
        UnrealFixture.Write(h.Root, h.WorkFolder);
        var tab = await h.OpenTabAsync();
        await Waiting.UntilAsync(() => tab.ProjectTools.Project is not null, "the project", poll: () => Dispatcher.UIThread.RunJobs());
        using var updates = new AgentUpdateViewModel(h.Services, h.Services.ClaudeUpdates!, () => h.Shell.RunningVersions(AgentsService.Default));
        await h.Services.ClaudeUpdates!.CheckNowAsync();
        using var settings = new SettingsViewModel(h.Services, "me@example.com", [updates], host: h.Shell);
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();

        var missing = new List<string>();
        var lost = new List<string>();
        foreach (var page in settings.Pages)
        {
            settings.SelectedCategory = page.Title;
            UiText.Settle(window);
            var host = window.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "PageHost");
            var rows = host.GetVisualDescendants().OfType<SettingRow>().ToList();
            // A row hidden in another's details isn't drawn, so look through the page's logical tree.
            var keys = host.GetLogicalDescendants().OfType<SettingRow>().Select(r => r.Key).Concat(host.GetLogicalDescendants().OfType<SettingsSection>().Select(s => s.Key)).OfType<string>().ToHashSet();
            missing.AddRange(page.SearchEntries.Where(entry => entry.Key is null || !keys.Contains(entry.Key)).Select(entry => $"{entry.Where}: {entry.Label} ({entry.Key})"));
            lost.AddRange(rows.Where(r => r.Key is not null && r.IsVisible && r.Setting is null).Select(r => $"{page.Title}: {r.Key}"));
        }
        window.Close();

        Assert.Equal(settings.Categories, settings.Pages.Select(p => p.Title));
        Assert.Empty(missing);
        Assert.Empty(lost);
    }

    /// <summary>
    /// A screen reader names every setting's control (DESIGN.md §3, "Accessibility"): a switch or a dropdown beside a
    /// title is named by the row's title, unless it has a name of its own.
    /// </summary>
    [AvaloniaFact]
    public async Task Every_settings_control_has_a_name()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null);
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();

        var nameless = new List<string>();
        foreach (var category in settings.Categories)
        {
            settings.SelectedCategory = category;
            UiText.Settle(window);
            nameless.AddRange(window.GetVisualDescendants().OfType<SettingRow>()
                .Where(r => r.IsEffectivelyVisible && r.Content is Control control && control is not Panel && control is not Button)
                .Where(r => AutomationProperties.GetName((Control)r.Content!) is not { Length: > 0 })
                .Select(r => $"{category}: {r.Key ?? r.Title}"));
        }
        window.Close();

        Assert.Empty(nameless);
    }

    /// <summary>
    /// A page's view is made when its page is picked and dropped when another is: none of its dropdowns or boxes writes a
    /// setting back as it goes.
    /// </summary>
    [AvaloniaFact]
    public async Task Going_through_every_page_changes_no_setting()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var appearance = h.Services.Settings.Appearance;
        appearance.Density = Density.Compact;
        appearance.Motion = MotionSetting.Reduce;
        appearance.Zoom = 125;
        h.Services.SaveSettings();
        var before = JsonFileStore<AppSettings>.Serialize(h.Services.Settings);
        var settings = new SettingsViewModel(h.Services, "me@example.com");
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();

        foreach (var category in settings.Categories.Concat(settings.Categories.Reverse()))
        {
            settings.SelectedCategory = category;
            UiText.Settle(window);
        }

        Assert.Equal(before, JsonFileStore<AppSettings>.Serialize(h.Services.Settings));
        window.Close();
    }

    /// <summary>
    /// Typing in a text setting doesn't save and apply it on every keystroke, which refreshed every tab each time; it
    /// takes effect when the box loses focus.
    /// </summary>
    [AvaloniaFact]
    public async Task A_text_setting_takes_effect_when_the_box_loses_focus_not_on_each_keystroke()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.ClaudeCode };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var changes = 0;
        h.Services.SettingsChanged += (_, _) => changes++;
        var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "for example --add-dir ../shared");

        box.Focus();
        window.KeyTextInput("--verbose");
        UiText.Settle(window);
        Assert.Equal(0, changes);

        window.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText == "Search settings").Focus();
        UiText.Settle(window);
        Assert.Equal(1, changes);
        Assert.Equal("--verbose", settings.ClaudeCode.ExtraArguments);
    }

    /// <summary>
    /// The Model of a new Copilot tab is a dropdown of the account's models (DESIGN.md §14, "New tabs"): the first choice is
    /// Copilot's own default, and picking one saves it at once. A model that's saved but isn't offered is in the list too, so
    /// the box shows what a new tab starts with.
    /// </summary>
    [AvaloniaFact]
    public async Task A_new_tabs_model_is_picked_from_a_dropdown_of_the_models_offered()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.Services.State.Agents.Get<AgentState>(CopilotAgent.KindName).KnownModels =
        [
            new ModelInfo("auto", "auto", "Auto (Fusion)", null, true, ["standard", "high", "max"]) { EffortLabel = "Tier" },
            new ModelInfo("sonnet", "sonnet", "Claude Sonnet", null, true, ["low", "high"]),
        ];
        h.Services.Settings.Agents.Copilot().NewTabs.Model = "claude-new";
        var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.Copilot };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var newTabs = h.Services.Settings.Agents.Copilot().NewTabs;
        var box = window.GetVisualDescendants().OfType<ComboBox>().Single(b => AutomationProperties.GetName(b) == "Model");

        Assert.Equal(["Copilot's default", "Auto (Fusion)", "Claude Sonnet", "claude-new"], box.Items.Cast<Choice>().Select(c => c.Label));
        Assert.Equal("claude-new", ((Choice)box.SelectedItem!).Value);

        box.SelectedItem = box.Items.Cast<Choice>().Single(c => c.Label == "Auto (Fusion)");
        UiText.Settle(window);
        Assert.Equal("auto", newTabs.Model);
        Assert.Equal("auto", ((Choice)box.SelectedItem!).Value);

        box.SelectedItem = box.Items.Cast<Choice>().First();
        UiText.Settle(window);
        Assert.Null(newTabs.Model);

        // Typing a name's start on the focused box picks the model, as it does in any dropdown.
        box.Focus();
        window.KeyTextInput("Claude S");
        UiText.Settle(window);
        Assert.Equal("sonnet", newTabs.Model);
        window.Close();
    }

    /// <summary>
    /// Picking a search result shows its page and brings its row into view, picked out for a moment (DESIGN.md §14,
    /// "Search"): here a setting on the long Keyboard page, far below the top.
    /// </summary>
    [AvaloniaFact]
    public async Task Picking_a_search_result_scrolls_to_its_row_and_picks_it_out()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null);
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 500 };
        window.Show();
        UiText.Settle(window);

        settings.SearchText = "snippets";
        settings.SelectedSearchResult = settings.SearchResults.First(r => r.Key == "quickSuffixes");
        await Waiting.UntilAsync(() => settings.ScrollToKey is null, "the window to scroll", poll: () => UiText.Settle(window));
        UiText.Settle(window);

        var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "PageScroller");
        var row = window.GetVisualDescendants().OfType<SettingRow>().First(r => r.Key == "quickSuffixes");
        Assert.Same(settings.Keyboard, settings.CurrentPage);
        Assert.True(scroller.Offset.Y > 0);
        var top = row.TranslatePoint(default, scroller)!.Value.Y;
        Assert.InRange(top, -1, scroller.Viewport.Height);
        Assert.Contains(":highlighted", row.Classes);

        h.Time.Advance(SettingsViewModel.HighlightFor);
        UiText.Settle(window);
        Assert.DoesNotContain(":highlighted", row.Classes);
        window.Close();
    }

    /// <summary>
    /// About Deventry (DESIGN.md §14, "About") thanks the people outside dotBunny whose work is in Deventry: a row each,
    /// after Deventry's own, with what they brought, and their GitHub profile and pull requests in the browser.
    /// </summary>
    [AvaloniaFact]
    public async Task About_lists_its_contributors_with_their_GitHub_and_pull_requests()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var about = new AboutPage(new SettingsContext(h.Services));
        var window = new AboutWindow { DataContext = about, Width = 720, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var sections = window.GetVisualDescendants().OfType<SettingsSection>().Select(s => s.Key).ToList();
        Assert.Equal(["deventry", "contributors", "trademarks", "licenses"], sections);

        var rows = window.GetVisualDescendants().OfType<SettingsSection>().Single(s => s.Key == "contributors").GetVisualDescendants().OfType<SettingRow>().ToList();
        Assert.Equal(AboutPage.ContributorList.Select(c => c.Name), rows.Select(r => r.Title));
        var row = rows.Single(r => r.Title == "Steklorez");
        Assert.StartsWith("Claude Code's projects in the sidebar", row.Description, StringComparison.Ordinal);
        var links = row.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("settingslink") && b.IsEffectivelyVisible).ToList();
        Assert.Equal(["GitHub", "Pull requests"], links.Select(b => b.Content as string));

        foreach (var link in links)
        {
            await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)link.Command!).ExecuteAsync(null);
        }
        Assert.Equal(["https://github.com/Steklorez", "https://github.com/dotBunny/Deventry/pulls?q=is%3Apr+author%3ASteklorez"], h.Platform.OpenedUrls);
        window.Close();
    }

    /// <summary>
    /// About opens over the window in front, in front itself (DESIGN.md §14, "About"): the macOS app menu asks for it over
    /// the main window while Settings, which that owns, may be in front, and opened over the main window it was out of
    /// sight behind Settings, with only Esc to close it.
    /// </summary>
    [AvaloniaFact]
    public async Task About_opens_over_the_window_in_front_and_in_front_itself()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var main = new Window { Width = 1200, Height = 800 };
        main.Show();
        var settings = new Window { Width = 800, Height = 600 };
        settings.Show(main);
        UiText.Settle(settings);
        Assert.True(settings.IsActive);

        _ = AboutWindow.ShowAsync(h.Services, main);
        UiText.Settle(settings);

        var about = Assert.Single(settings.OwnedWindows.OfType<AboutWindow>());
        Assert.True(about.IsActive);
        Assert.Empty(main.OwnedWindows.OfType<AboutWindow>());
        about.Close();
        settings.Close();
        main.Close();
    }

    /// <summary>
    /// Try the demo, at About's foot (DESIGN.md §11, "Demo mode"), shows only while Ctrl is held, whichever control has
    /// the focus.
    /// </summary>
    [AvaloniaFact]
    public async Task About_shows_Try_the_demo_only_while_Ctrl_is_held()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var window = new AboutWindow { DataContext = new AboutPage(new SettingsContext(h.Services)), Width = 720, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var foot = window.FindControl<Border>("AboutFoot")!;
        Assert.False(foot.IsVisible);

        window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
        Assert.True(foot.IsVisible);
        window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(foot.IsVisible);

        window.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
        Assert.False(foot.IsVisible);
        window.Close();
    }

    /// <summary>
    /// About Deventry, a window of its own (DESIGN.md §14, "About"), lists every library with its license, which shows
    /// under its row on request; a license that asks only for a link, such as the Godot logo's, is a link. Godot's page in
    /// Settings' sidebar has its logo, filled, where the other pages' icons are strokes.
    /// </summary>
    [AvaloniaFact]
    public async Task About_shows_each_librarys_license_under_its_row_and_Godots_page_has_its_logo()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var about = new AboutPage(new SettingsContext(h.Services));
        var aboutWindow = new AboutWindow { DataContext = about, Width = 720, Height = 700 };
        aboutWindow.Show();
        UiText.Settle(aboutWindow);
        Assert.Equal("About Deventry", aboutWindow.Title);
        SettingRow Row(string title) => aboutWindow.GetVisualDescendants().OfType<SettingRow>().Single(r => r.Title == title);
        IEnumerable<Button> Links(SettingRow row) => row.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("settingslink") && b.IsEffectivelyVisible);

        var avalonia = about.Libraries.Single(r => r.Library.Name == "Avalonia");
        var row = Row(avalonia.Title);
        Assert.Equal(["Website", "License"], Links(row).Select(b => b.Content as string));
        // Not drawn until it's shown, so it's in the row's logical tree.
        var text = row.GetLogicalDescendants().OfType<SelectableTextBlock>().Single(t => t.Text == avalonia.Library.LicenseText);
        Assert.False(text.GetLogicalAncestors().OfType<Border>().First().IsVisible);

        Links(row).OfType<ToggleButton>().Single().IsChecked = true;
        UiText.Settle(aboutWindow);

        Assert.True(text.IsAttachedToVisualTree());
        Assert.True(text.IsEffectivelyVisible);
        var logo = Row("Godot Engine logo");
        Assert.Equal(["Website", "License"], Links(logo).Select(b => b.Content as string));
        Assert.IsNotType<ToggleButton>(Links(logo).Last());
        Assert.Equal(AboutPage.TrademarkNotices.Select(t => t.Names), AboutPage.TrademarkNotices.Select(t => Row(t.Names).Title));
        aboutWindow.Close();

        using var settings = new SettingsViewModel(h.Services, null);
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var sidebar = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "SidebarList");
        // The list draws only the rows in view.
        sidebar.ScrollIntoView(settings.NavEntries.Single(e => e.Title == "Godot"));
        UiText.Settle(window);
        Avalonia.Controls.Shapes.Path Icon(string page) => sidebar.GetVisualDescendants().OfType<ListBoxItem>().Single(i => (i.Content as SettingsNavEntry)?.Title == page)
            .GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
        var godot = Icon("Godot");
        Assert.Contains("filled", godot.Classes);
        Assert.NotNull(godot.Fill);
        Assert.Null(godot.Stroke);
        var unity = Icon("Unity");
        Assert.DoesNotContain("filled", unity.Classes);
        Assert.NotNull(unity.Stroke);
        window.Close();
    }

    /// <summary>
    /// Perforce's page (DESIGN.md §14, "About") has Perforce's logo for its title, as its brand guidelines say: at least
    /// 110 pixels wide, with clear space of half its height around it, and named for a screen reader as the title is. Its
    /// icon in the sidebar is Perforce's symbol, in Perforce's mono black or white until the page is selected, then in
    /// Perforce's full color, where the other pages' icons take the accent.
    /// </summary>
    [AvaloniaFact]
    public async Task Perforces_page_has_its_logo_for_a_title_and_its_symbol_is_in_full_color_when_selected()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.Perforce };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var title = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("pagetitle"));
        var logo = window.GetVisualDescendants().OfType<Viewbox>().Single(v => v.Classes.Contains("perforcelogo"));
        var description = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == settings.CurrentPage!.Description);
        var chip = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("settingchip") && b.IsEffectivelyVisible);
        Rect Place(Visual v) => new(v.TranslatePoint(default, window)!.Value, v.Bounds.Size);

        Assert.False(title.IsEffectivelyVisible);
        Assert.True(logo.IsEffectivelyVisible);
        Assert.Equal("Perforce", AutomationProperties.GetName(logo));
        Assert.InRange(logo.Bounds.Width, 110, 200);
        var clear = logo.Bounds.Height / 2;
        Assert.True(Place(description).Top - Place(logo).Bottom >= clear);
        Assert.True(Place(chip).Left - Place(logo).Right >= clear);

        var sidebar = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "SidebarList");
        // The list draws only the rows in view.
        sidebar.ScrollIntoView(settings.NavEntries.Single(e => e.Title == "Perforce"));
        UiText.Settle(window);
        ListBoxItem Item(string page) => sidebar.GetVisualDescendants().OfType<ListBoxItem>().Single(i => (i.Content as SettingsNavEntry)?.Title == page);
        Avalonia.Controls.Shapes.Path Icon(string page) => Item(page).GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
        Assert.True(Item("Perforce").IsSelected);
        Assert.True(window.TryFindResource("PerforceSymbolBrush", window.ActualThemeVariant, out var perforceColor));
        Assert.True(window.TryFindResource("PerforceMonoBrush", window.ActualThemeVariant, out var perforceMono));
        Assert.True(window.TryFindResource("AccentStatusBrush", window.ActualThemeVariant, out var accent));
        var symbol = Icon("Perforce");
        Assert.Contains("filled", symbol.Classes);
        Assert.Same(perforceColor, symbol.Fill);

        settings.SelectedCategory = "Unity";
        UiText.Settle(window);

        Assert.Same(perforceMono, Icon("Perforce").Fill);
        Assert.Same(accent, Icon("Unity").Stroke);
        // Another page has its name for its title.
        Assert.True(title.IsEffectivelyVisible);
        Assert.False(logo.IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>
    /// Unreal Engine's page (DESIGN.md §14, "About") has Epic's horizontal logo for its title, named for a screen reader as
    /// the title is, with the clear space Epic asks for; its icon in the sidebar is Epic's, in its black or white whether
    /// the page is selected or not.
    /// </summary>
    [AvaloniaFact]
    public async Task Unreal_Engines_page_has_Epics_logo_for_a_title_and_its_icon_in_Epics_black_or_white()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = "Unreal Engine" };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var logo = window.GetVisualDescendants().OfType<Viewbox>().Single(v => v.Classes.Contains("unreallogo"));
        var description = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == settings.CurrentPage!.Description);
        Rect Place(Visual v) => new(v.TranslatePoint(default, window)!.Value, v.Bounds.Size);

        Assert.True(logo.IsEffectivelyVisible);
        Assert.False(window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("pagetitle")).IsEffectivelyVisible);
        Assert.Equal("Unreal Engine", AutomationProperties.GetName(logo));
        Assert.True(Place(description).Top - Place(logo).Bottom >= logo.Bounds.Height);

        var sidebar = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "SidebarList");
        sidebar.ScrollIntoView(settings.NavEntries.Single(e => e.Title == "Unreal Engine"));
        UiText.Settle(window);
        Avalonia.Controls.Shapes.Path Icon() => sidebar.GetVisualDescendants().OfType<ListBoxItem>().Single(i => (i.Content as SettingsNavEntry)?.Title == "Unreal Engine")
            .GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
        Assert.True(window.TryFindResource("UnrealLogoBrush", window.ActualThemeVariant, out var epics));
        Assert.Same(epics, Icon().Fill);

        settings.SelectedCategory = "Unity";
        UiText.Settle(window);

        Assert.Same(epics, Icon().Fill);
        Assert.False(logo.IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>
    /// Godot's page (DESIGN.md §14, "About") has Godot's whole logo for its title, named for a screen reader as the title
    /// is, its word in the theme's color for it; another page has its name.
    /// </summary>
    [AvaloniaFact]
    public async Task Godots_page_has_Godots_logo_for_a_title()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = "Godot" };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);
        var logo = window.GetVisualDescendants().OfType<Viewbox>().Single(v => v.Classes.Contains("godotlogo"));
        var title = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("pagetitle"));

        Assert.True(logo.IsEffectivelyVisible);
        Assert.False(title.IsEffectivelyVisible);
        Assert.Equal("Godot", AutomationProperties.GetName(logo));
        Assert.True(window.TryFindResource("GodotWordmarkBrush", window.ActualThemeVariant, out var word));
        Assert.Same(word, logo.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First().Fill);

        settings.SelectedCategory = "Unity";
        UiText.Settle(window);

        Assert.False(logo.IsEffectivelyVisible);
        Assert.True(title.IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>A Deventry built from a checkout says in About whether it's a Debug or a Release build; an installed one has no tag.</summary>
    [AvaloniaTheory]
    [InlineData(true, "Debug", "Debug")]
    [InlineData(true, "Release", "Release")]
    [InlineData(false, "Release", null)]
    public async Task Abouts_version_is_tagged_with_which_build_of_a_checkout_it_is(bool isSourceBuild, string configuration, string? tag)
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.Services.BuildCommit = "842169b";
        h.Services.BuildConfiguration = configuration;
        h.Services.IsSourceBuild = isSourceBuild;
        var window = new AboutWindow { DataContext = new AboutPage(new SettingsContext(h.Services)), Width = 720, Height = 700 };
        window.Show();
        UiText.Settle(window);

        var version = window.GetVisualDescendants().OfType<SettingRow>().Single(r => r.Key == "about.version");
        var chip = Assert.IsType<Border>(version.Content);
        Assert.Equal(h.Services.Build.Label, version.Title);
        Assert.Equal(tag is not null, chip.IsEffectivelyVisible);
        Assert.Equal(tag, Assert.IsType<TextBlock>(chip.Child).Text);
        Assert.Equal(tag is null ? null : $"Built from source, in {configuration}.", ToolTip.GetTip(chip));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_sidebar_ends_with_the_version_and_Help_with_the_guide_Discord_Report_an_issue_and_About()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        h.Services.BuildCommit = "842169b";
        h.Services.IsSourceBuild = true;
        var settings = new SettingsViewModel(h.Services, null);
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 700 };
        window.Show();
        UiText.Settle(window);

        var version = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Copy version details");
        var help = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Help");
        var sidebar = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "SidebarList");
        Assert.True(version.IsEffectivelyVisible);
        Assert.True(help.IsEffectivelyVisible);
        Assert.Equal("Deventry 0.1.0 · 842169b", version.GetVisualDescendants().OfType<TextBlock>().Single().Text);
        // The foot sits below the pages, not over them.
        var pagesBottom = sidebar.TranslatePoint(new Point(0, sidebar.Bounds.Height), window)!.Value.Y;
        Assert.True(version.TranslatePoint(default, window)!.Value.Y >= pagesBottom);
        // Help's menu: the guide, Discord, a bug report, and About.
        var menu = Assert.IsType<MenuFlyout>(help.Flyout);
        menu.ShowAt(help);
        UiText.Settle(window);
        Assert.Equal(["User Guide", "Ask on Discord", "Report an issue", "About Deventry"], menu.Items.OfType<MenuItem>().Select(i => i.Header as string));
        Assert.Equal([settings.OpenGuideCommand, settings.OpenDiscordCommand, settings.ReportIssueCommand, settings.ShowAboutCommand],
            menu.Items.OfType<MenuItem>().Select(i => i.Command));
        menu.Hide();

        version.Command!.Execute(null);
        UiText.Settle(window);

        Assert.Equal("Copied", version.GetVisualDescendants().OfType<TextBlock>().Single().Text);
        Assert.StartsWith("Deventry: 0.1.0 (source build 842169b)", h.Platform.Clipboard, StringComparison.Ordinal);
    }
}
