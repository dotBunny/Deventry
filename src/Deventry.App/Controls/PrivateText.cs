using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Media;
using Deventry.App.Services;

namespace Deventry.App.Controls;

/// <summary>
/// Text with something private in it, such as a path that has the user's name in it. It's text like any other until
/// Privacy mode is on (DESIGN.md §3, "Privacy mode"), when it shows as bullets until its <b>Show</b> is pressed, so a
/// shared screen doesn't give it away (DESIGN.md §14, "Private text"). It's a
/// <see cref="TextBlock"/> and takes its style as any text does: <c>Classes="muted small"</c> is muted and small,
/// <c>Classes="mono"</c> is monospace. <b>Show</b> follows the text, blue, in the look of the <b>More</b> link, and is
/// <b>Hide</b> once the text shows. Nothing is kept: the text is hidden each time it's drawn, and again when it leaves
/// the window. Its words are <see cref="Prefix"/>, which always shows, and <see cref="Value"/>, which is the private part;
/// with no value there's nothing to show, and no <b>Show</b> either.
/// </summary>
public sealed class PrivateText : TextBlock
{
    /// <summary>What shows in place of the value: a fixed length, so the length of the path isn't given away either.</summary>
    public const string Mask = "••••••••";

    public static readonly StyledProperty<string?> PrefixProperty = AvaloniaProperty.Register<PrivateText, string?>(nameof(Prefix));

    public static readonly StyledProperty<string?> ValueProperty = AvaloniaProperty.Register<PrivateText, string?>(nameof(Value));

    public static readonly StyledProperty<bool> IsRevealedProperty = AvaloniaProperty.Register<PrivateText, bool>(nameof(IsRevealed), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> SubjectProperty = AvaloniaProperty.Register<PrivateText, string?>(nameof(Subject));

    private readonly ToggleButton _toggle = new() { Classes = { "showlink" } };
    private readonly InlineUIContainer _button;
    private bool _written;
    private bool _hasShow;
    private IDisposable? _revealing;

    public PrivateText()
    {
        _toggle[!ToggleButton.IsCheckedProperty] = new Binding(nameof(IsRevealed)) { Source = this, Mode = BindingMode.TwoWay };
        _button = new InlineUIContainer(_toggle) { BaselineAlignment = BaselineAlignment.TextBottom };
        NameToggle();
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    /// <summary>The words before the value, which are shown whether it is or not, such as <c>Found at </c>.</summary>
    public string? Prefix
    {
        get => GetValue(PrefixProperty);
        set => SetValue(PrefixProperty, value);
    }

    /// <summary>The private part, such as a path. Empty shows nothing.</summary>
    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>The value shows. False when it's drawn, and again when it leaves the window.</summary>
    public bool IsRevealed
    {
        get => GetValue(IsRevealedProperty);
        set => SetValue(IsRevealedProperty, value);
    }

    /// <summary>What the value is, for the name of <b>Show</b> to a screen reader: <c>Show where Copilot was found</c>.</summary>
    public string? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PrefixProperty || change.Property == ValueProperty || change.Property == IsRevealedProperty)
        {
            Write();
        }
        else if (change.Property == SubjectProperty)
        {
            NameToggle();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        PrivacyText.Changed += OnPrivacyChanged;
        Write();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        PrivacyText.Changed -= OnPrivacyChanged;
        IsRevealed = false;
        Reveal(null);
    }

    /// <summary>Turned off and on again, Privacy mode hides what was shown before.</summary>
    private void OnPrivacyChanged()
    {
        if (!PrivacyText.IsOn)
        {
            IsRevealed = false;
        }
        Write();
    }

    /// <summary>Has Privacy mode leave <paramref name="value"/> as it is wherever it's drawn, or nothing when it's null.</summary>
    private void Reveal(string? value)
    {
        _revealing?.Dispose();
        _revealing = value is null ? null : PrivacyText.Reveal(value);
    }

    /// <summary>
    /// The text, then <b>Show</b> after it, where its last word ends however the text wraps. Showing or hiding changes
    /// the text's own run only: <b>Show</b> stays where it is, as it's the control being pressed.
    /// </summary>
    private void Write()
    {
        if (string.IsNullOrEmpty(Value))
        {
            if (_written)
            {
                Inlines?.Clear();
                _written = false;
            }
            Reveal(null);
            return;
        }
        var hides = PrivacyText.IsOn;
        Reveal(hides && IsRevealed ? Value : null);
        var text = new Run(Prefix + (!hides || IsRevealed ? Value : Mask));
        if (_written && _hasShow == hides)
        {
            Inlines![0] = text;
        }
        else
        {
            Inlines ??= [];
            Inlines.Clear();
            Inlines.Add(text);
            if (hides)
            {
                Inlines.Add(new Run("  "));
                Inlines.Add(_button);
            }
            (_written, _hasShow) = (true, hides);
        }
        NameToggle();
    }

    private void NameToggle()
    {
        var verb = IsRevealed ? "Hide" : "Show";
        AutomationProperties.SetName(_toggle, string.IsNullOrEmpty(Subject) ? verb : $"{verb} {Subject}");
    }
}
