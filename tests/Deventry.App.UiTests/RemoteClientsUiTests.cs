using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.Views;
using Deventry.Core.Remote;
using Deventry.Core.Settings;

namespace Deventry.App.UiTests;

/// <summary>Settings → Remote clients rendered headlessly (DESIGN.md §18, "Remote clients").</summary>
public class RemoteClientsUiTests
{
    private static async Task<(TabTestHarness H, SettingsWindow Window, SettingsViewModel Settings)> ShowAsync(string category = "Telegram")
    {
        var h = new TabTestHarness(settings => settings.RemoteClients.SetEnabled("telegram", true), dispatcher: new AvaloniaUiDispatcher());
        h.Services.RemoteClients.Credentials = new FakeCredentialStore { Secrets = { [h.Services.RemoteClients.CredentialKeyOf("telegram")] = "123456789:token" } };
        h.Services.RemoteClients.ClientFactory = (_, _, _) => new FakeRemoteClient();
        h.Services.State.RemoteClients.Identities["telegram"] = "deventry_bot";
        var pairing = h.Services.RemoteClients.PairingOf("telegram");
        Assert.Equal(PairingOutcome.Paired, pairing.TryPair(pairing.Start().Code, 11, "Matt", "reapazor"));
        await h.OpenTabAsync();
        h.Services.RemoteClients.Start(h.Shell);
        await Waiting.UntilAsync(() => h.Services.RemoteClients.IsActive, "the bot to start", poll: () => Avalonia.Threading.Dispatcher.UIThread.RunJobs());
        var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = category };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 900 };
        window.Show();
        await UiText.SettleUntilAsync(window, () => settings.Client("telegram").HasSecret && settings.Client("telegram").Accounts.Count > 0,
            "the token read and the account listed");
        return (h, window, settings);
    }

    [AvaloniaFact]
    public async Task Telegrams_page_shows_the_bot_and_who_it_answers()
    {
        var (h, window, settings) = await ShowAsync();
        await using var _ = h;
        using var __ = settings;

        var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");

        await Verify(UiText.Describe(page, (h.Root, "{root}"), (Environment.MachineName, "{machine}")));
    }

    [AvaloniaFact]
    public async Task All_clients_says_what_they_can_do_and_when_they_send()
    {
        var (h, window, settings) = await ShowAsync(SettingsCategory.AllClients);
        await using var _ = h;
        using var __ = settings;

        var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");

        await Verify(UiText.Describe(page, (h.Root, "{root}"), (Environment.MachineName, "{machine}")));
    }

    [AvaloniaTheory]
    [InlineData(AppStyle.Standard, "Light")]
    [InlineData(AppStyle.Standard, "Dark")]
    [InlineData(AppStyle.Claude, "Light")]
    [InlineData(AppStyle.Claude, "Dark")]
    [InlineData(AppStyle.Codex, "Light")]
    [InlineData(AppStyle.Codex, "Dark")]
    public async Task What_Telegram_can_read_is_said_in_the_caution_colors(AppStyle style, string variant)
    {
        var app = (App)Application.Current!;
        var before = app.RequestedThemeVariant;
        var (h, window, settings) = await ShowAsync();
        await using var _ = h;
        using var __ = settings;
        try
        {
            app.Colors.Apply(style);
            app.RequestedThemeVariant = variant == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
            h.Services.Settings.Appearance.Style = style;
            h.Services.SaveSettings();
            UiText.Settle(window);

            // What the bot shares, and above Send the images Claude makes, that the images go to a service Deventry doesn't control.
            var notes = window.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("settingsnote") && b.Classes.Contains("caution")).ToList();
            Assert.Equal(2, notes.Count);
            foreach (var note in notes)
            {
                Assert.True(note.IsEffectivelyVisible);
                Assert.Equal(Brush(window, "CautionBackgroundBrush"), Assert.IsAssignableFrom<ISolidColorBrush>(note.Background).Color);
                Assert.Equal(Brush(window, "CautionBorderBrush"), Assert.IsAssignableFrom<ISolidColorBrush>(note.BorderBrush).Color);
                Assert.Contains("aren't end-to-end encrypted", note.GetVisualDescendants().OfType<TextBlock>().Single().Text);
            }
            Assert.Contains("a service Deventry doesn't control", notes[1].GetVisualDescendants().OfType<TextBlock>().Single().Text);
        }
        finally
        {
            app.Colors.Apply(AppStyle.Standard);
            app.RequestedThemeVariant = before;
            window.Close();
        }
    }

    private static Color Brush(Window window, string key) =>
        Assert.IsAssignableFrom<ISolidColorBrush>(window.FindResource(window.ActualThemeVariant, key)).Color;

    /// <summary>
    /// The header's menu (DESIGN.md §18, "In the header's menu"): each client that's on with its state, the quiet, and a dot
    /// on the menu's button while one needs the user. With none on, only the way to their settings.
    /// </summary>
    [AvaloniaFact]
    public async Task The_headers_menu_has_the_clients_that_are_on_and_a_dot_while_one_needs_you()
    {
        var h = new TabTestHarness(settings => settings.RemoteClients.SetEnabled("telegram", true), dispatcher: new AvaloniaUiDispatcher());
        await using var _ = h;
        h.Services.RemoteClients.Credentials = new FakeCredentialStore { Secrets = { [h.Services.RemoteClients.CredentialKeyOf("telegram")] = "123456789:token" } };
        h.Services.RemoteClients.ClientFactory = (_, _, _) => new FakeRemoteClient();
        await h.OpenTabAsync();
        var main = new MainWindowViewModel(h.Services);
        main.UseShell(h.Shell);
        var window = new MainWindow { DataContext = main, Width = 1100, Height = 700 };
        window.Show();
        h.Services.RemoteClients.Start(h.Shell);

        // Connected, with no account to send to.
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MainMenu");
        await UiText.SettleUntilAsync(window, () => button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Any(e => e.IsEffectivelyVisible), "the dot");
        var dot = button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single();
        Assert.Equal(Brush(window, "WarningTextBrush"), Assert.IsAssignableFrom<ISolidColorBrush>(dot.Fill).Color);
        Assert.Equal("Menu, a remote client needs you", Avalonia.Automation.AutomationProperties.GetName(button));
        Assert.Equal("Menu\nTelegram: connected, but no account is paired", ToolTip.GetTip(button));
        var (entries, notes) = Open(window, button);
        Assert.Equal(["Telegram settings…", "Connected, but no account is paired", "Quiet for an hour", "Remote clients settings…"], entries.Select(Words));
        Assert.Equal([Brush(window, "WarningTextBrush")], notes);
        Assert.Equal("Telegram#telegram", entries[0].CommandParameter);
        Assert.Same(h.Shell.OpenSettingCommand, entries[0].Command);
        Assert.All(entries.Where(e => e.Header is string), e => Assert.NotNull(Assert.IsType<Avalonia.Controls.Shapes.Path>(e.Icon).Data));

        // Paired, nothing needs the user; and quiet, the menu resumes messages.
        var pairing = h.Services.RemoteClients.PairingOf("telegram");
        Assert.Equal(PairingOutcome.Paired, pairing.TryPair(pairing.Start().Code, 11, "Matt", null));
        entries[2].Command!.Execute(null);
        await UiText.SettleUntilAsync(window, () => !dot.IsEffectivelyVisible && main.RemoteClients.IsQuiet, "the account paired, and the quiet");
        Assert.Equal("Menu", ToolTip.GetTip(button));
        (entries, notes) = Open(window, button);
        Assert.Equal(["Telegram settings…", "Connected", "Resume messages", main.RemoteClients.SharedLine, "Remote clients settings…"], entries.Select(Words));
        Assert.All(notes, n => Assert.Equal(Brush(window, "MutedTextBrush"), n));

        // None on.
        h.Services.Settings.RemoteClients.SetEnabled("telegram", false);
        h.Services.SaveSettings();
        entries = Open(window, button).Entries;
        Assert.Equal(["Remote clients settings…"], entries.Select(Words));
        window.Close();
    }

    /// <summary>Opens the header's menu, reads its remote clients' section (its entries, and the colors of the lines under them), and closes it.</summary>
    private static (List<MenuItem> Entries, List<Color> Notes) Open(Window window, Button button)
    {
        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        menu.ShowAt(button);
        UiText.Settle(window);
        var items = menu.Items.ToList();
        var title = items.FindIndex(i => i is MenuItem { Header: "Remote clients" });
        var section = items.Skip(title + 1).TakeWhile(i => i is not Separator).Cast<MenuItem>().ToList();
        Assert.All(section, i => Assert.True(i.IsEffectivelyVisible));
        // Read while it's open: closed, its styles are gone.
        var notes = section.Select(i => i.Header).OfType<TextBlock>().Select(t => Assert.IsAssignableFrom<ISolidColorBrush>(t.Foreground).Color).ToList();
        menu.Hide();
        return (section, notes);
    }

    private static string? Words(MenuItem item) => item.Header is TextBlock words ? words.Text : item.Header as string;
}
