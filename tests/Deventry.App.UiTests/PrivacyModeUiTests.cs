using System.Text;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using AvaloniaEdit.Rendering;
using Deventry.App.Services;
using Deventry.App.Tests;
using Deventry.App.Tests.Support;
using Deventry.App.ViewModels;
using Deventry.App.Views;
using Deventry.Core.Auth;
using Deventry.Core.Privacy;

namespace Deventry.App.UiTests;

/// <summary>
/// Privacy mode on the screen (DESIGN.md §3, "Privacy mode"): what's drawn has its private parts as dots, whatever draws it,
/// while the text behind it stays as it is, and turning it off draws the very same words as before.
/// </summary>
public class PrivacyModeUiTests
{
    private const string Folder = @"C:\Users\someone\Games\Starfall";

    private static readonly PrivacyFilter Someone = new(@"C:\Users\someone", ["someone"]);

    [AvaloniaFact]
    public void A_text_is_drawn_with_its_folders_as_dots_and_as_it_was_once_its_off()
    {
        var plain = new TextBlock { Text = $"See {Folder}\\Player.cs, or ask me@example.com." };
        // A path in several runs, as one with a bold or colored word in it is.
        var runs = new TextBlock { Inlines = [new Run(@"See C:\Users\some"), new Run(@"one\Games\") { FontWeight = Avalonia.Media.FontWeight.Bold }, new Run("Player.cs")] };
        var box = new TextBox { Text = Folder };
        var selectable = new SelectableTextBlock { Text = $"{Folder}\\Player.cs" };
        var window = UiText.Show(new StackPanel { Children = { plain, runs, box, selectable } });
        var before = Drawn(window);
        Assert.Contains("someone", before, StringComparison.Ordinal);

        using (Hiding(window))
        {
            Assert.Equal("See •••••\\Player.cs, or ask •••••.", Drawn(plain));
            Assert.Equal("See •••••\\Player.cs", Drawn(runs));
            Assert.Equal("•••••\\Starfall", Drawn(box));
            // Selected and copied, it's the text itself, character for character.
            selectable.SelectAll();
            Assert.Equal($"{Folder}\\Player.cs", selectable.SelectedText);
            Assert.Equal(Folder, box.Text);
            Assert.Equal($"See {Folder}\\Player.cs, or ask me@example.com.", plain.Text);
        }

        UiText.Settle(window);
        Assert.Equal(before, Drawn(window));
        window.Close();
    }

    /// <summary>
    /// LiveMarkdown keeps the glyphs of inline code, so dots in them would stay once Privacy mode is off. Here every letter
    /// has the same glyph, which can't show it: this holds the name <see cref="PrivacyText"/> knows that source by.
    /// </summary>
    [Fact]
    public void LiveMarkdown_still_shapes_inline_code_from_the_source_thats_left_alone() =>
        Assert.Contains(typeof(LiveMarkdown.Avalonia.MarkdownRenderer).Assembly.GetTypes(),
            t => t.Name == PrivacyText.InlineCodeSource && typeof(ITextSource).IsAssignableFrom(t));

    [AvaloniaFact]
    public void A_wrapped_path_is_hidden_on_every_line_and_a_narrow_text_never_shows_a_part_of_it()
    {
        var text = new TextBlock { Text = $"It's in {Folder}\\Source\\Characters\\Player.cs now, with its tests.", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var trimmed = new TextBlock { Text = $"{Folder}\\Source\\Characters\\Player.cs", TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
        var window = UiText.Show(new StackPanel { Width = 160, Children = { text, trimmed } });
        Assert.True(text.TextLayout.TextLines.Count > 2);

        using (Hiding(window))
        {
            Assert.Equal("It's in •••••\\Player.cs now, with its tests.", Drawn(text));
            Assert.DoesNotContain("someone", Drawn(window), StringComparison.Ordinal);
            Assert.DoesNotContain("Characters", Drawn(window), StringComparison.Ordinal);
        }
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_conversation_its_tool_calls_and_an_open_file_hide_paths_and_show_them_again()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        await h.OpenTabAsync();
        var window = UiText.Show(new ShellView { DataContext = h.Shell }, 1400);
        await SayAsync(h, window);
        var before = Drawn(window);
        Assert.Contains("someone", before, StringComparison.Ordinal);
        Assert.Contains("Starfall", before, StringComparison.Ordinal);

        using (Hiding(window))
        {
            var hidden = Drawn(window);
            Assert.DoesNotContain("someone", hidden, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("me@example.com", hidden, StringComparison.Ordinal);
            // Which file it is still shows, in the reply, the code block and the command's output.
            Assert.Contains(@"•••••\Player.cs", hidden, StringComparison.Ordinal);
            Assert.Contains("•••••/Enemy.cs", hidden, StringComparison.Ordinal);

            // What arrives while it's on is hidden from the start.
            h.Transport.EmitTurn(@"Also C:\Users\someone\later\Boss.cs.");
            await UiText.SettleUntilAsync(window, () => Drawn(window).Contains("Boss.cs", StringComparison.Ordinal), "the later reply");
            Assert.DoesNotContain("someone", Drawn(window), StringComparison.OrdinalIgnoreCase);
        }

        UiText.Settle(window);
        var after = Drawn(window);
        Assert.Contains(@"C:\Users\someone\later\Boss.cs", after, StringComparison.Ordinal);
        foreach (var line in before.Split('\n').Where(l => l.Contains("someone", StringComparison.Ordinal)))
        {
            Assert.Contains(line, after, StringComparison.Ordinal);
        }
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_open_file_is_drawn_with_its_paths_hidden_and_keeps_its_text()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        await h.OpenTabAsync();
        var path = Path.Combine(h.WorkFolder, "settings.ini");
        const string content = "[paths]\ncache=C:\\Users\\someone\\cache\\shaders\nmail=me@example.com\n";
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        h.Shell.OpenProjectFilesCommand.Execute(h.Shell.Groups.Single());
        var files = h.Shell.Groups.Single().Files!;
        var window = UiText.Show(new ShellView { DataContext = h.Shell }, 1400);
        var file = await files.OpenFileAsync(path, preview: false);
        TextView? Editor() => window.GetVisualDescendants().OfType<TextView>().FirstOrDefault(v => v.IsEffectivelyVisible && v.Document?.TextLength > 0);
        await UiText.SettleUntilAsync(window, () => Editor()?.VisualLinesValid == true, "the open file");
        var before = Drawn(Editor()!);
        Assert.Contains(@"C:\Users\someone\cache\shaders", before, StringComparison.Ordinal);

        using (Hiding(window))
        {
            var hidden = Drawn(Editor()!);
            Assert.Contains(@"cache=•••••\shaders", hidden, StringComparison.Ordinal);
            Assert.Contains("mail=•••••", hidden, StringComparison.Ordinal);
            Assert.Equal(content, Editor()!.Document.Text);
            Assert.False(file.IsModified);
        }

        UiText.Settle(window);
        Assert.Equal(before, Drawn(Editor()!));
        window.Close();
    }

    [AvaloniaFact]
    public void A_tip_over_the_window_is_hidden_too_and_changes_with_it()
    {
        var target = new Border { Width = 50, Height = 50, Background = Avalonia.Media.Brushes.Red };
        var tip = new ToolTip { Content = $"{Folder}\\Player.cs" };
        ToolTip.SetTip(target, tip);
        var window = UiText.Show(new StackPanel { Children = { target } });
        ToolTip.SetIsOpen(target, true);
        UiText.Settle(window);
        var words = tip.GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.Equal($"{Folder}\\Player.cs", Drawn(words));

        using (Hiding(window))
        {
            tip.UpdateLayout();
            Assert.Equal(@"•••••\Player.cs", Drawn(words));
        }
        ToolTip.SetIsOpen(target, false);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_headers_menu_its_eye_and_the_shortcut_turn_it_on_and_off()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        await h.OpenTabAsync();
        var main = new MainWindowViewModel(h.Services);
        main.UseShell(h.Shell);
        main.Account.Status = new AuthStatus(true, "claude.ai", null, "me@example.com", null, "max", null, null);
        var window = new MainWindow { DataContext = main, Width = 1200, Height = 800 };
        window.Show();
        using var used = PrivacyText.Use(h.Services.Privacy);
        await UiText.SettleUntilAsync(window, () => window.GetVisualDescendants().OfType<Button>().Any(b => b is { Name: "MainMenu", IsEffectivelyVisible: true }), "the menu");
        var eye = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PrivacyButton");
        var menu = Assert.IsType<MenuFlyout>(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MainMenu").Flyout);
        var entry = menu.Items.OfType<MenuItem>().Single(i => i.Header as string == "Privacy mode");

        // Off by default, with nothing said of it.
        Assert.False(h.Services.Privacy.IsOn);
        Assert.False(PrivacyText.IsOn);
        Assert.False(eye.IsEffectivelyVisible);

        menu.ShowAt(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MainMenu"));
        await UiText.SettleUntilAsync(window, () => entry.Command is not null && entry.IsEffectivelyVisible, "the open menu");
        Assert.False(entry.IsChecked);
        entry.Command!.Execute(null);
        UiText.Settle(window);
        Assert.True(entry.IsChecked);
        menu.Hide();
        UiText.Settle(window);

        Assert.True(h.Services.Settings.General.PrivacyMode);
        Assert.True(PrivacyText.IsOn);
        Assert.True(eye.IsEffectivelyVisible);
        Assert.Equal("Turn off Privacy mode", AutomationProperties.GetName(eye));
        Assert.DoesNotContain("me@example.com", Drawn(window), StringComparison.Ordinal);

        eye.Command!.Execute(null);
        UiText.Settle(window);
        Assert.False(PrivacyText.IsOn);
        Assert.False(eye.IsEffectivelyVisible);

        // The shortcut, in any of Deventry's windows.
        window.KeyPress(Key.OemPeriod, Primary | RawInputModifiers.Shift, PhysicalKey.Period, ".");
        UiText.Settle(window);
        Assert.True(h.Services.Privacy.IsOn);
        var other = new Window { Width = 200, Height = 200, Content = new TextBox() };
        other.Show();
        other.KeyPress(Key.OemPeriod, Primary | RawInputModifiers.Shift, PhysicalKey.Period, ".");
        UiText.Settle(other);
        Assert.False(h.Services.Privacy.IsOn);
        other.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task General_has_the_switch_and_follows_the_shortcut()
    {
        await using var h = new TabTestHarness(dispatcher: new AvaloniaUiDispatcher());
        using var settings = new SettingsViewModel(h.Services, null) { SelectedCategory = SettingsCategory.General };
        var window = new SettingsWindow { DataContext = settings, Width = 900, Height = 900 };
        window.Show();
        UiText.Settle(window);
        ToggleSwitch Switch() => window.GetVisualDescendants().OfType<Controls.SettingRow>().Single(r => r.Key == "general.privacyMode")
            .GetVisualDescendants().OfType<ToggleSwitch>().Single();
        Assert.False(Switch().IsChecked);

        h.Services.Privacy.Toggle();
        UiText.Settle(window);
        Assert.True(Switch().IsChecked);

        Switch().IsChecked = false;
        UiText.Settle(window);
        Assert.False(h.Services.Privacy.IsOn);
        Assert.Null(h.Services.Privacy.Filter);
        window.Close();
    }

    /// <summary>A turn that names private things: a reply, a code block, and a command with its output.</summary>
    private static async Task SayAsync(TabTestHarness h, Window window)
    {
        h.Transport.Emit(Wire.Tool(null, "t1", "Bash", new JsonObject { ["command"] = @"type C:\Users\someone\notes.txt", ["description"] = "Read the notes" }));
        h.Transport.Emit(Wire.Result("t1", "/home/someone/game/Enemy.cs\nsent by me@example.com"));
        h.Transport.EmitTurn($"I changed **{Folder}\\Player.cs**, see `{Folder}\\Player.cs`:\n\n```\n{Folder}\\Player.cs\n/home/someone/game/Enemy.cs\n```\n\nThat's someone's.");
        await UiText.SettleUntilAsync(window, () => Drawn(window).Contains("That's someone's", StringComparison.Ordinal), "the reply");
        // The command's detail, with its output.
        var tile = window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible);
        tile.Command!.Execute(tile.CommandParameter);
        await UiText.SettleUntilAsync(window, () => Drawn(window).Contains("Enemy.cs\nsent by", StringComparison.Ordinal), "the command's output");
    }

    private static RawInputModifiers Primary => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    /// <summary>Privacy mode on until it's disposed.</summary>
    private static Hidden Hiding(Window window) => new(window);

    private sealed class Hidden : IDisposable
    {
        private readonly Window _window;

        public Hidden(Window window)
        {
            _window = window;
            PrivacyText.Show(Someone);
            UiText.Settle(window);
        }

        public void Dispose()
        {
            PrivacyText.Show(null);
            UiText.Settle(_window);
        }
    }

    /// <summary>The words as they're drawn under <paramref name="root"/>, a line for each text, read from what was laid out.</summary>
    private static string Drawn(Visual root)
    {
        var all = new StringBuilder();
        foreach (var visual in root.GetSelfAndVisualDescendants().Where(v => v.IsEffectivelyVisible))
        {
            var lines = visual switch
            {
                TextBlock block => block.TextLayout.TextLines,
                TextPresenter presenter => presenter.TextLayout.TextLines,
                TextView { VisualLinesValid: true } editor => editor.VisualLines.SelectMany(l => l.TextLines),
                _ => null,
            };
            if (lines is null)
            {
                continue;
            }
            all.Append(all.Length > 0 ? "\n" : "");
            foreach (var line in lines)
            {
                foreach (var run in line.TextRuns.Where(r => r is not TextEndOfLine))
                {
                    all.Append(run.Text.Span);
                }
                all.Append(visual is TextView ? "\n" : "");
            }
        }
        return all.Replace("\u2060", "").ToString();
    }
}
