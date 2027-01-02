using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Deventry.Agents.Copilot;
using Deventry.App.Controls;
using Deventry.App.Services;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.Views;
using Deventry.Core.Privacy;

namespace Deventry.App.UiTests;

/// <summary>
/// Private text (DESIGN.md §14, "Private text"): in Privacy mode, a path that has the user's name in it shows as bullets
/// until its Show, blue and in the look of More, is pressed, so a shared screen doesn't give it away. Out of it, it's text.
/// </summary>
public class PrivateTextUiTests
{
    private const string PrivatePath = @"C:\Users\someone\AppData\Local\copilot\copilot.exe";

    [AvaloniaFact]
    public void Text_shows_as_bullets_until_Show_is_pressed_and_Hide_brings_them_back()
    {
        using var privacy = new PrivacyOn();
        var text = new PrivateText { Prefix = "Found at ", Value = PrivatePath, Subject = "where Copilot was found" };
        var window = UiText.Show(new StackPanel { Children = { text } });
        var show = ShowOf(text);

        Assert.Equal("Found at " + PrivateText.Mask, Shown(text));
        Assert.False(text.IsRevealed);
        Assert.Equal("Show", show.Content);
        Assert.Equal("Show where Copilot was found", AutomationProperties.GetName(show));
        Assert.DoesNotContain("someone", UiText.Describe(window), StringComparison.Ordinal);

        Click(window, show);

        Assert.True(text.IsRevealed);
        Assert.Equal("Found at " + PrivatePath, Shown(text));
        Assert.Equal("Hide", show.Content);
        Assert.Equal("Hide where Copilot was found", AutomationProperties.GetName(show));
        Assert.Contains(PrivatePath.Replace('\\', '/'), UiText.Describe(window), StringComparison.Ordinal);

        Click(window, show);

        Assert.False(text.IsRevealed);
        Assert.Equal("Found at " + PrivateText.Mask, Shown(text));
        Assert.Equal("Show", show.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void The_width_of_the_text_follows_what_it_shows_and_Show_stays_after_it()
    {
        using var privacy = new PrivacyOn();
        var text = new PrivateText { Prefix = "Found at ", Value = PrivatePath, Subject = "where Copilot was found", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        var window = UiText.Show(new StackPanel { Children = { text } });
        var show = ShowOf(text);
        var hiddenWidth = text.Bounds.Width;
        var hiddenShow = show.TranslatePoint(default, text)!.Value;

        text.IsRevealed = true;
        UiText.Settle(window);

        Assert.True(text.Bounds.Width > hiddenWidth, $"Shown, the text is {text.Bounds.Width} wide, and hidden {hiddenWidth}.");
        Assert.True(show.TranslatePoint(default, text)!.Value.X > hiddenShow.X, "Show follows the longer text.");
        window.Close();
    }

    [AvaloniaFact]
    public void Text_with_no_value_shows_nothing_and_has_no_Show()
    {
        using var privacy = new PrivacyOn();
        var text = new PrivateText { Prefix = "Found at ", Subject = "where Copilot was found" };
        var window = UiText.Show(new StackPanel { Children = { text } });

        Assert.Empty(text.Inlines ?? []);
        Assert.Empty(text.GetVisualDescendants().OfType<ToggleButton>());

        text.Value = PrivatePath;
        UiText.Settle(window);
        Assert.Single(text.GetVisualDescendants().OfType<ToggleButton>());
        Assert.Equal("Found at " + PrivateText.Mask, Shown(text));

        text.Value = null;
        UiText.Settle(window);
        Assert.Empty(text.Inlines ?? []);
        Assert.Empty(text.GetVisualDescendants().OfType<ToggleButton>());
        window.Close();
    }

    [AvaloniaFact]
    public void Text_is_hidden_again_each_time_it_is_drawn()
    {
        using var privacy = new PrivacyOn();
        var text = new PrivateText { Prefix = "Found at ", Value = PrivatePath };
        var content = new StackPanel { Children = { text } };
        var window = UiText.Show(content);
        Click(window, ShowOf(text));
        Assert.True(text.IsRevealed);

        // Leaving the window, as a page does when another is chosen.
        content.Children.Clear();
        UiText.Settle(window);
        content.Children.Add(text);
        UiText.Settle(window);

        Assert.False(text.IsRevealed);
        Assert.Equal("Found at " + PrivateText.Mask, Shown(text));
        window.Close();
    }

    [AvaloniaFact]
    public void The_text_takes_the_style_it_is_given_as_any_text_does()
    {
        using var privacy = new PrivacyOn();
        var hidden = new PrivateText { Classes = { "muted", "small", "mono" }, Prefix = "Found at ", Value = PrivatePath };
        var plain = new TextBlock { Classes = { "muted", "small", "mono" }, Text = "Found at" };
        var other = new TextBlock { Text = "Found at" };
        var window = UiText.Show(new StackPanel { Children = { hidden, plain, other } });

        Assert.Equal(plain.FontSize, hidden.FontSize);
        Assert.NotEqual(other.FontSize, hidden.FontSize);
        Assert.Equal(plain.FontFamily, hidden.FontFamily);
        Assert.NotEqual(other.FontFamily, hidden.FontFamily);
        Assert.Same(plain.Foreground, hidden.Foreground);
        Assert.NotSame(other.Foreground, hidden.Foreground);
        window.Close();
    }

    [AvaloniaFact]
    public void Show_is_blue_and_looks_as_More_does()
    {
        using var privacy = new PrivacyOn();
        var more = new ToggleButton { Classes = { "morelink" } };
        var text = new PrivateText { Prefix = "Found at ", Value = PrivatePath };
        var box = new PrivateTextBox { Text = PrivatePath };
        var window = UiText.Show(new StackPanel { Children = { more, text, box } });
        Assert.True(window.TryFindResource("AccentStatusBrush", window.ActualThemeVariant, out var accent));
        var blue = ColorOf((IBrush)accent!);

        foreach (var show in new[] { ShowOf(text), ShowOf(box) })
        {
            Assert.Equal(blue, ColorOf(show.Foreground));
            Assert.Equal(ColorOf(more.Foreground), ColorOf(show.Foreground));
            Assert.Equal(more.FontSize, show.FontSize);
            Assert.Equal(more.Padding, show.Padding);
            Assert.Equal(more.MinHeight, show.MinHeight);
            Assert.Equal(more.BorderThickness, show.BorderThickness);
            // One style sets both, so they share its hand.
            Assert.NotNull(show.Cursor);
            Assert.Same(more.Cursor, show.Cursor);
            Assert.Equal(ColorOf(more.Background), ColorOf(show.Background));
            var moreBox = Presenter(more);
            var showBox = Presenter(show);
            Assert.Equal(ColorOf(moreBox.Foreground), ColorOf(showBox.Foreground));
            Assert.Equal(ColorOf(moreBox.Background), ColorOf(showBox.Background));
        }

        // Under the pointer, it does what More does: one style is for both.
        Assert.Equal(HoverLook(window, more), HoverLook(window, ShowOf(text)));
        Assert.Equal(HoverLook(window, more), HoverLook(window, ShowOf(box)));
        window.Close();
    }

    [AvaloniaFact]
    public void A_box_shows_bullets_and_cant_be_copied_from_until_Show_is_pressed()
    {
        using var privacy = new PrivacyOn();
        var box = new PrivateTextBox { Text = PrivatePath, Classes = { "mono" }, Width = 400 };
        AutomationProperties.SetName(box, "Path to Copilot");
        var window = UiText.Show(new StackPanel { Children = { box } });
        var show = ShowOf(box);

        Assert.Equal(PrivateText.Mask[0], box.PasswordChar);
        Assert.Equal(PrivatePath, box.Text);
        box.SelectAll();
        Assert.False(box.CanCopy);
        Assert.True(show.IsEffectivelyVisible);
        Assert.Equal("Show Path to Copilot", AutomationProperties.GetName(show));
        Assert.DoesNotContain("someone", UiText.Describe(window), StringComparison.Ordinal);

        Click(window, show);

        Assert.True(box.IsRevealed);
        Assert.Equal('\0', box.PasswordChar);
        Assert.Equal(PrivatePath, box.Text);
        Assert.True(box.CanCopy);
        Assert.Equal("Hide", show.Content);
        Assert.Equal("Hide Path to Copilot", AutomationProperties.GetName(show));
        Assert.Contains(PrivatePath.Replace('\\', '/'), UiText.Describe(window), StringComparison.Ordinal);

        Click(window, show);

        Assert.False(box.IsRevealed);
        Assert.Equal(PrivateText.Mask[0], box.PasswordChar);
        window.Close();
    }

    [AvaloniaFact]
    public void A_box_offers_Show_only_while_it_has_text_and_is_hidden_again_each_time_it_is_drawn()
    {
        using var privacy = new PrivacyOn();
        var box = new PrivateTextBox { PlaceholderText = "Found automatically", Width = 400 };
        var content = new StackPanel { Children = { box } };
        var window = UiText.Show(content);
        var show = ShowOf(box);
        Assert.False(show.IsEffectivelyVisible);

        box.Text = PrivatePath;
        UiText.Settle(window);
        Assert.True(show.IsEffectivelyVisible);
        Click(window, show);
        Assert.True(box.IsRevealed);

        content.Children.Clear();
        UiText.Settle(window);
        content.Children.Add(box);
        UiText.Settle(window);
        Assert.False(box.IsRevealed);
        Assert.Equal(PrivateText.Mask[0], box.PasswordChar);

        box.Text = "";
        UiText.Settle(window);
        Assert.False(show.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_agents_page_hides_the_paths_it_shows_until_Show_is_pressed()
    {
        using var privacy = new PrivacyOn();
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        var configured = Path.Combine(h.Root, "Users", "someone", "configured", "copilot");
        var found = Path.Combine(h.Root, "Users", "someone", "found", "copilot");
        h.Services.Agents.Copilot().UseInstall(new CopilotInstall(found, new Version(1, 0, 129)));
        h.Services.Settings.Agents.Copilot().Path = configured;
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.Copilot };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 900 };
        window.Show();
        UiText.Settle(window);
        var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");
        var box = page.GetVisualDescendants().OfType<PrivateTextBox>().Single(b => AutomationProperties.GetName(b) == "Path to Copilot");
        var line = page.GetVisualDescendants().OfType<PrivateText>().Single(t => t.Prefix == "Found at " && t.IsEffectivelyVisible);

        Assert.Equal(configured, box.Text);
        Assert.Equal(found, line.Value);
        var hidden = UiText.Describe(page, (h.Root, "{root}"));
        Assert.DoesNotContain("someone", hidden, StringComparison.Ordinal);
        Assert.Contains("\"Path to Copilot\"", hidden, StringComparison.Ordinal);
        Assert.Contains(PrivateText.Mask, hidden, StringComparison.Ordinal);
        Assert.Contains("[toggle] Show Path to Copilot: Show", hidden, StringComparison.Ordinal);
        Assert.Contains("[toggle] Show where the agent was found: Show", hidden, StringComparison.Ordinal);

        Click(window, ShowOf(box));
        Click(window, ShowOf(line));

        var shown = UiText.Describe(page, (h.Root, "{root}"));
        Assert.Contains("[field] \"{root}/Users/someone/configured/copilot\"", shown, StringComparison.Ordinal);
        Assert.Contains("\"Found at {root}/Users/someone/found/copilot\"", shown, StringComparison.Ordinal);

        // Another page and back: hidden again.
        settings.SelectedCategory = SettingsCategory.General;
        UiText.Settle(window);
        settings.SelectedCategory = SettingsCategory.Copilot;
        UiText.Settle(window);
        page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");
        Assert.DoesNotContain("someone", UiText.Describe(page, (h.Root, "{root}")), StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_Git_and_ffmpeg_pages_hide_their_paths_and_where_they_were_found()
    {
        using var privacy = new PrivacyOn();
        var launcher = new FakeLauncher
        {
            OnStart = (_, process) =>
            {
                process.WriteOutput("git version 2.50.1");
                process.Exit(0);
            },
        };
        await using var h = new TabTestHarness(launcher: launcher, dispatcher: new AvaloniaUiDispatcher());
        h.UseFfmpeg();
        var git = Path.Combine(Directory.CreateDirectory(Path.Combine(h.Root, "Users", "someone", "git")).FullName, "git");
        File.WriteAllText(git, "");
        h.Services.Settings.Git.Path = git;
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.Git };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 900 };
        window.Show();
        await Waiting.UntilAsync(() => settings.Git.Checking.IsCompleted, "git's version", poll: () => Dispatcher.UIThread.RunJobs());
        UiText.Settle(window);
        ScrollViewer Page() => window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "PageScroller");

        Assert.Equal(git, Page().GetVisualDescendants().OfType<PrivateTextBox>().Single(b => AutomationProperties.GetName(b) == "Path to Git").Text);
        var found = Page().GetVisualDescendants().OfType<PrivateText>().Single(t => t.IsEffectivelyVisible);
        Assert.Equal("git 2.50.1 at ", found.Prefix);
        Assert.Equal(git, found.Value);
        Assert.DoesNotContain("someone", UiText.Describe(Page(), (h.Root, "{root}")), StringComparison.Ordinal);

        settings.SelectedCategory = SettingsCategory.Attachments;
        await UiText.SettleUntilAsync(window, () => settings.Attachments.FfmpegFoundPath is not null, "the ffmpeg check");

        Assert.Single(Page().GetVisualDescendants().OfType<PrivateTextBox>(), b => AutomationProperties.GetName(b) == "Path to FFmpeg");
        var ffmpeg = Page().GetVisualDescendants().OfType<PrivateText>().Single(t => t.IsEffectivelyVisible);
        Assert.StartsWith("ffmpeg ", ffmpeg.Prefix, StringComparison.Ordinal);
        Assert.Equal(settings.Attachments.FfmpegFoundPath, ffmpeg.Value);
        Assert.DoesNotContain(FakeFfmpeg.FfmpegPath.Replace('\\', '/'), UiText.Describe(Page()), StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public void Out_of_Privacy_mode_its_a_text_and_a_box_like_any_other_with_no_Show()
    {
        var text = new PrivateText { Prefix = "Found at ", Value = PrivatePath, Subject = "where Copilot was found" };
        var box = new PrivateTextBox { Classes = { "mono" }, Width = 400 };
        var window = UiText.Show(new StackPanel { Children = { text, box } });
        Assert.Equal("Found at " + PrivatePath, Shown(text));
        Assert.Empty(text.GetVisualDescendants().OfType<ToggleButton>());

        // Typed into, it shows what's typed.
        box.Focus();
        window.KeyTextInput(PrivatePath);
        UiText.Settle(window);
        Assert.Equal(PrivatePath, box.Text);
        Assert.Equal('\0', box.PasswordChar);
        Assert.False(ShowOf(box).IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Turning_Privacy_mode_on_hides_what_shows_and_off_brings_it_back_and_a_Show_doesnt_outlast_it()
    {
        var text = new PrivateText { Prefix = "Found at ", Value = PrivatePath };
        var box = new PrivateTextBox { Text = PrivatePath, Classes = { "mono" }, Width = 400 };
        // The same path in words of Deventry's own, which has no Show.
        var error = new TextBlock { Text = $"'{PrivatePath}' doesn't exist." };
        var window = UiText.Show(new StackPanel { Children = { text, box, error } });

        using (new PrivacyOn())
        {
            UiText.Settle(window);
            Assert.Equal("Found at " + PrivateText.Mask, Shown(text));
            Assert.Equal(PrivateText.Mask[0], box.PasswordChar);
            Assert.DoesNotContain("someone", Laid(error), StringComparison.Ordinal);

            Click(window, ShowOf(text));
            Click(window, ShowOf(box));
            // Shown, it's shown whole: what hides paths wherever they're drawn leaves this one.
            Assert.Contains(PrivatePath, Laid(text), StringComparison.Ordinal);
            Assert.Equal('\0', box.PasswordChar);
            Assert.Contains(PrivatePath, string.Concat(box.GetVisualDescendants().OfType<TextPresenter>().Single().TextLayout.TextLines
                .SelectMany(l => l.TextRuns).Select(r => r.Text.ToString())), StringComparison.Ordinal);
        }

        UiText.Settle(window);
        Assert.False(text.IsRevealed);
        Assert.False(box.IsRevealed);
        Assert.Equal("Found at " + PrivatePath, Shown(text));
        Assert.Equal('\0', box.PasswordChar);
        Assert.Contains(PrivatePath, Laid(error), StringComparison.Ordinal);

        using (new PrivacyOn())
        {
            UiText.Settle(window);
            Assert.Equal("Found at " + PrivateText.Mask, Shown(text));
            Assert.Equal(PrivateText.Mask[0], box.PasswordChar);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Show_is_in_the_interfaces_font_beside_a_path_in_the_monospace_one()
    {
        using var privacy = new PrivacyOn();
        var text = new PrivateText { Classes = { "mono" }, Prefix = "Found at ", Value = PrivatePath };
        var box = new PrivateTextBox { Classes = { "mono" }, Text = PrivatePath };
        var more = new ToggleButton { Classes = { "morelink" } };
        var window = UiText.Show(new StackPanel { Children = { text, box, more } });

        Assert.NotEqual(more.FontFamily, text.FontFamily);
        Assert.Equal(more.FontFamily, ShowOf(text).FontFamily);
        Assert.Equal(more.FontFamily, ShowOf(box).FontFamily);
        window.Close();
    }

    /// <summary>Privacy mode on until it's disposed.</summary>
    private sealed class PrivacyOn : IDisposable
    {
        public PrivacyOn() => PrivacyText.Show(new PrivacyFilter());

        public void Dispose() => PrivacyText.Show(null);
    }

    /// <summary>A text's words as they were laid out.</summary>
    private static string Laid(TextBlock text) => string.Concat(text.TextLayout.TextLines.SelectMany(l => l.TextRuns).Select(r => r.Text.ToString()));

    private static string Shown(PrivateText text) => string.Concat(text.Inlines!.OfType<Run>().Select(r => r.Text).Take(1));

    private static ToggleButton ShowOf(Visual owner) => owner.GetVisualDescendants().OfType<ToggleButton>().Single(t => t.Classes.Contains("showlink"));

    private static ContentPresenter Presenter(ToggleButton button) =>
        button.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    /// <summary>Moves the pointer over the button and says how its words are drawn then: its pseudo-classes and text decorations.</summary>
    private static string HoverLook(Window window, ToggleButton button)
    {
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        UiText.HitTest(window, center);
        window.MouseMove(center);
        UiText.Settle(window);
        Assert.Contains(":pointerover", button.Classes);
        var words = Presenter(button).GetVisualDescendants().OfType<TextBlock>().Single();
        return string.Join(",", (words.TextDecorations ?? []).Select(d => d.Location));
    }

    private static void Click(Window window, Control target)
    {
        var center = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        UiText.HitTest(window, center);
        window.MouseMove(center);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        UiText.Settle(window);
    }
}
