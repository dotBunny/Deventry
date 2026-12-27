using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;

namespace Deventry.App.UiTests;

/// <summary>
/// Fluent shrinks a pressed button to 98% of its size. A row as wide as the conversation would draw in ten pixels at each
/// end, from under a pointer near them, and a button only clicks if the pointer is still on it when it's let go.
/// </summary>
public class ButtonPressUiTests
{
    [AvaloniaTheory]
    [InlineData(typeof(Button), "flat row", 2)]
    [InlineData(typeof(Button), "flat row", 998)]
    [InlineData(typeof(Button), "tab", 2)]
    [InlineData(typeof(Button), "", 998)]
    [InlineData(typeof(ToggleButton), "", 2)]
    [InlineData(typeof(ToggleButton), "", 998)]
    public void A_wide_button_held_near_its_edge_still_clicks(Type kind, string classes, double x)
    {
        var button = (Button)Activator.CreateInstance(kind)!;
        button.Classes.AddRange(Classes.Parse(classes));
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Content = "A row";
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        var window = UiText.Show(button, 1000, 100);
        var edge = button.TranslatePoint(new Point(x, button.Bounds.Height / 2), window)!.Value;

        // Fluent eases the shrink in and out over 75 ms. Here it's whole as soon as the button is pressed, as it is for a
        // person's click, and hasn't begun to ease out when the button is let go.
        button.Transitions = null;
        UiText.HitTest(window, edge);
        window.MouseMove(edge);
        window.MouseDown(edge, MouseButton.Left);
        Assert.True(button.IsPressed);
        UiText.HitTest(window, edge);
        button.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromHours(1) }];
        window.MouseUp(edge, MouseButton.Left);

        Assert.Equal(1, clicks);
        window.Close();
    }
}
