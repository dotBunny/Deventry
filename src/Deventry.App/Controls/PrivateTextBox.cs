using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;

namespace Deventry.App.Controls;

/// <summary>
/// A text box with something private in it, such as a path that has the user's name in it: its text shows as bullets
/// until its <b>Show</b>, at its right end, is pressed, so a shared screen doesn't give it away (DESIGN.md §14,
/// "Private text"). Hidden, it can't be copied from either. It looks and is styled as a <see cref="TextBox"/>
/// (<c>Classes="mono"</c> and the rest), and <b>Show</b> follows <see cref="PrivateText"/>'s. It shows only while there
/// is text. Nothing is kept: the text is hidden each time the box is drawn, and again when it leaves the window.
/// <b>Show</b> is named for the box: <c>Show Path to Copilot</c>, from its <see cref="AutomationProperties.NameProperty"/>.
/// </summary>
public sealed class PrivateTextBox : TextBox
{
    public static readonly StyledProperty<bool> IsRevealedProperty = AvaloniaProperty.Register<PrivateTextBox, bool>(nameof(IsRevealed), defaultBindingMode: BindingMode.TwoWay);

    private readonly ToggleButton _toggle = new() { Classes = { "showlink", "inbox" } };

    public PrivateTextBox()
    {
        _toggle[!ToggleButton.IsCheckedProperty] = new Binding(nameof(IsRevealed)) { Source = this, Mode = BindingMode.TwoWay };
        InnerRightContent = _toggle;
        Apply();
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    /// <summary>The text shows. False when the box is drawn, and again when it leaves the window.</summary>
    public bool IsRevealed
    {
        get => GetValue(IsRevealedProperty);
        set => SetValue(IsRevealedProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsRevealedProperty || change.Property == TextProperty || change.Property == AutomationProperties.NameProperty)
        {
            Apply();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        IsRevealed = false;
    }

    private void Apply()
    {
        PasswordChar = IsRevealed ? '\0' : PrivateText.Mask[0];
        _toggle.IsVisible = !string.IsNullOrEmpty(Text);
        var verb = IsRevealed ? "Hide" : "Show";
        AutomationProperties.SetName(_toggle, AutomationProperties.GetName(this) is { Length: > 0 } name ? $"{verb} {name}" : verb);
    }
}
