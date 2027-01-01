using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;
using Deventry.Platform.Shell.Windows;

namespace Deventry.App.Services;

/// <summary>
/// With <c>DEVENTRY_UNFOCUSED=1</c>, Deventry's windows never take the focus (DESIGN.md §9, "Taking screenshots
/// without the focus"): the screenshot scripts in <c>tools/Deventry.Demo</c> set it, so a run doesn't take the focus
/// from whatever the user is doing meanwhile. Every window opens without activating, nothing brings one forward, and
/// on Windows every window and popup stays behind the user's windows, as it opens and after. It also draws the same on
/// every display ("Pictures the same on every display"): text smoothed in gray, and on Windows laid out at 100%.
/// </summary>
public static class UnfocusedWindows
{
    public const string Variable = "DEVENTRY_UNFOCUSED";

    private static readonly ConditionalWeakTable<TopLevel, object> Hooked = [];

    public static bool IsOn { get; } = Environment.GetEnvironmentVariable(Variable) == "1";

    /// <summary>Opens every window without activating it, and on Windows behind the rest, when it's on. Call before the main window is shown.</summary>
    public static void Use(Application app)
    {
        if (!IsOn)
        {
            return;
        }
        app.Styles.Add(new Style(x => x.Is<Window>()) { Setters = { new Setter(Window.ShowActivatedProperty, false) } });
        // On Windows: a window's template is applied in its first layout, before it's shown, so its first place in the
        // z-order is already the bottom. Popups too: menus, tips and flyouts are windows of their own.
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<TopLevel>((topLevel, _) =>
        {
            // ClearType colors a letter's edges for this display's own subpixels: fringes on any other.
            TextOptions.SetTextRenderingMode(topLevel, TextRenderingMode.Antialias);
            if (OperatingSystem.IsWindows())
            {
                KeepBehind(topLevel);
            }
        });
        // A popup's window is shown before its first layout, so it's sent behind the rest as it opens, and kept there.
        Popup.IsOpenProperty.Changed.AddClassHandler<Popup>((popup, e) =>
        {
            if (OperatingSystem.IsWindows() && e.NewValue is true && popup.Child is { } child && TopLevel.GetTopLevel(child) is { } root)
            {
                KeepBehind(root);
                if (root.TryGetPlatformHandle()?.Handle is { } handle)
                {
                    WindowsBehind.SendToBack(handle);
                }
            }
        });
    }

    /// <summary>
    /// When it's on, has Windows lay every window out at 100%, whatever its display's scale: a window's rows and borders
    /// land on whole pixels of its display, so another scale moves them. Call before Avalonia starts.
    /// </summary>
    public static AppBuilder WithoutDisplayScale(this AppBuilder builder) =>
        IsOn ? builder.With(new Win32PlatformOptions { DpiAwareness = Win32DpiAwareness.Unaware }) : builder;

    /// <summary>Brings <paramref name="window"/> to the front with the focus, unless it's on.</summary>
    public static void Activate(Window window)
    {
        if (!IsOn)
        {
            window.Activate();
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void KeepBehind(TopLevel topLevel)
    {
        if (Hooked.TryGetValue(topLevel, out _))
        {
            return;
        }
        Hooked.Add(topLevel, topLevel);
        Win32Properties.AddWndProcHookCallback(topLevel, (IntPtr _, uint message, IntPtr _, IntPtr lParam, ref bool _) =>
        {
            if (message == WindowsBehind.WindowPosChanging)
            {
                WindowsBehind.KeepBehind(lParam);
            }
            return IntPtr.Zero;
        });
    }
}
