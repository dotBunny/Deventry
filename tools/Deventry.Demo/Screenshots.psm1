<#
.SYNOPSIS
What screenshots.ps1 and guide-screenshots.ps1 share (Windows): building Deventry and the demo, starting Deventry on the
demo and closing it, finding its controls through UI Automation and driving them, and having it save pictures of its
windows.

.DESCRIPTION
A run leaves the focus, the keyboard and the pointer to the user (DESIGN.md §9, "Taking screenshots without the
focus"). Deventry runs with DEVENTRY_UNFOCUSED=1, so its windows never take the focus and stay behind the user's, and
with DEVENTRY_AUTOMATION_PIPE, so it takes commands on that pipe: click, right-click, toggle, set text, show, scroll,
show a tip, press keys, close a window and change the theme, each carried out by Deventry itself. Controls are found
and read through UI Automation, which only reads, and each command names the control as UI Automation saw it. Nothing
here sends the mouse's or the keyboard's input, or uses UI Automation's own actions, which Windows lets bring a window
to the front. The focus watch warns if Deventry came to the front anyway.

A picture is taken once its window has stopped changing (Wait-Settled), not after a fixed pause; and one whose path has
{theme} in it is taken in each theme Set-Themes names, Deventry's theme switched between them through the command
channel, so the steps to it run once. Deventry draws it itself (the command channel's capture), at twice the size it's laid
out at, which is 100% whatever the display's scale, with its text smoothed in gray: so nothing of the display, its scale,
size, HDR or subpixels, is in a picture, and any machine takes the same one. Each is checked before it takes the old one's
place (Picture.Problem).
#>
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
if (-not ('WindowShot' -as [type])) {
    # PowerShell 7.7 leaves collections and threading out of Add-Type's defaults once any assembly is named, and its
    # System.Drawing forwards to private assemblies, so each is named where this PowerShell has it.
    $references = 'System.Drawing', 'System.Drawing.Common', 'System.Drawing.Primitives', 'System.Private.Windows.Core',
        'System.Private.Windows.GdiPlus', 'System.Collections', 'System.Threading', 'System.Threading.Thread' |
        Where-Object { $_ -eq 'System.Drawing' -or (Test-Path (Join-Path $PSHOME "$_.dll")) }
    Add-Type -ReferencedAssemblies $references -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

public static class WindowShot
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl)] static extern int memcmp(byte[] a, byte[] b, UIntPtr count);

    /// <summary>The window's pixels as PrintWindow has them now, or null when it has no size.</summary>
    static byte[] Grab(IntPtr hwnd)
    {
        RECT outer;
        GetWindowRect(hwnd, out outer);
        int width = outer.Right - outer.Left, height = outer.Bottom - outer.Top;
        if (width <= 0 || height <= 0) { return null; }
        using (var full = new Bitmap(width, height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(full))
            {
                var hdc = g.GetHdc();
                PrintWindow(hwnd, hdc, 2 /* PW_RENDERFULLCONTENT */);
                g.ReleaseHdc(hdc);
            }
            var data = full.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var bytes = new byte[data.Stride * height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { full.UnlockBits(data); }
        }
    }

    /// <summary>
    /// Whether the frames differ only in a line no wider than a text box's caret, which blinks for as long as the box has
    /// the keyboard's focus, whether or not its window does; or by no more than rounding, as what's drawn again over
    /// itself can, and the info card's text does for as long as it shows.
    /// </summary>
    static bool OnlyCaretOrRounding(IntPtr hwnd, byte[] a, byte[] b)
    {
        RECT outer;
        GetWindowRect(hwnd, out outer);
        int stride = (outer.Right - outer.Left) * 4, left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1;
        if (stride <= 0) { return false; }
        for (int i = 0; i < a.Length; i += 4)
        {
            if (Math.Abs(a[i] - b[i]) > 2 || Math.Abs(a[i + 1] - b[i + 1]) > 2 || Math.Abs(a[i + 2] - b[i + 2]) > 2)
            {
                int x = (i % stride) / 4, y = i / stride;
                if (x < left) { left = x; }
                if (x > right) { right = x; }
                if (y < top) { top = y; }
                if (y > bottom) { bottom = y; }
                if (right - left > 4 || bottom - top > 64) { return false; }
            }
        }
        return true;
    }

    /// <summary>
    /// Waits until the window has drawn the same for <paramref name="quiet"/> milliseconds, looking every
    /// <paramref name="every"/>, for at most <paramref name="timeout"/>: how long it took, or -1 if it never settled.
    /// </summary>
    public static int Settle(IntPtr hwnd, int quiet, int every, int timeout)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var last = Grab(hwnd);
        var since = clock.ElapsedMilliseconds;
        while (clock.ElapsedMilliseconds < timeout)
        {
            Thread.Sleep(every);
            var now = Grab(hwnd);
            var same = now != null && last != null && now.Length == last.Length
                && (memcmp(now, last, new UIntPtr((uint) now.Length)) == 0 || OnlyCaretOrRounding(hwnd, now, last));
            if (!same) { since = clock.ElapsedMilliseconds; last = now; }
            else if (clock.ElapsedMilliseconds - since >= quiet) { return (int) clock.ElapsedMilliseconds; }
        }
        return -1;
    }

    /// <summary>
    /// Has this thread see windows as Windows gives them to a program that knows nothing of displays' scales: at 100%, as
    /// Deventry lays itself out for a run. Sizes and places are then device-independent pixels, here and in UI Automation.
    /// </summary>
    public static void IgnoreDisplayScale()
    {
        SetThreadDpiAwarenessContext(new IntPtr(-1) /* DPI_AWARENESS_CONTEXT_UNAWARE */);
    }

    /// <summary>The part of the screen the window draws in, without the borders Windows gives it.</summary>
    public static Rectangle Client(IntPtr hwnd)
    {
        RECT size;
        var corner = new POINT();
        GetClientRect(hwnd, out size);
        ClientToScreen(hwnd, ref corner);
        return new Rectangle(corner.X, corner.Y, size.Right, size.Bottom);
    }

    /// <summary>
    /// A visible top-level window of the process other than <paramref name="main"/>, or zero: a window, such as Settings,
    /// or a menu, which is a window of its own, but not a tip of a line or two that a stray pointer brought up. Sizes are
    /// in device-independent pixels, so a narrow menu, such as a folder group's, counts at any scale.
    /// </summary>
    public static IntPtr OtherWindow(int processId, IntPtr main)
    {
        var found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
        {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            RECT rect;
            GetWindowRect(hwnd, out rect);
            if (pid == processId && hwnd != main && IsWindowVisible(hwnd) && rect.Right - rect.Left >= 160 && rect.Bottom - rect.Top >= 100)
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Puts the window behind every other, without activating it: it draws there all the same.</summary>
    public static void ToBack(IntPtr hwnd)
    {
        SetWindowPos(hwnd, new IntPtr(1) /* HWND_BOTTOM */, 0, 0, 0, 0, 0x0001 /* NOSIZE */ | 0x0002 /* NOMOVE */ | 0x0010 /* NOACTIVATE */);
    }

    /// <summary>Whether the pointer is over a window of the same process as <paramref name="hwnd"/>.</summary>
    public static bool PointerOver(IntPtr hwnd)
    {
        POINT point;
        uint under, mine;
        GetCursorPos(out point);
        GetWindowThreadProcessId(WindowFromPoint(point), out under);
        GetWindowThreadProcessId(hwnd, out mine);
        return under == mine;
    }
}

/// <summary>
/// A picture Deventry drew of one of its windows, cut to the part of it that's wanted, and checked for what would make it
/// depend on the display it was taken on (DESIGN.md §9, "Pictures the same on every display").
/// </summary>
public sealed class Picture
{
    /// <summary>
    /// How many strokes may look smoothed in color: more than any picture with gray text has (icons and Joulene have a
    /// few), and far fewer than one with ClearType's, where it's about half or more.
    /// </summary>
    const double MostFringed = 0.05;

    /// <summary>The pixels, as 0xAARRGGBB, row by row.</summary>
    int[] pixels;

    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>The picture at <paramref name="path"/>, which has to be the size given: the window's, at the pictures' scale.</summary>
    public Picture(string path, int width, int height)
    {
        using (var bitmap = new Bitmap(path))
        {
            Width = bitmap.Width;
            Height = bitmap.Height;
            if (width != Width || height != Height)
            {
                throw new InvalidOperationException(String.Format("Deventry drew a window {0} by {1} rather than {2} by {3}.", Width, Height, width, height));
            }
            var data = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                pixels = new int[Width * Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            }
            finally { bitmap.UnlockBits(data); }
        }
    }

    /// <summary>Cuts it to a part of it, pixel for pixel.</summary>
    public void Crop(int left, int top, int width, int height)
    {
        if (left < 0 || top < 0 || width < 1 || height < 1 || left + width > Width || top + height > Height)
        {
            throw new ArgumentException(String.Format("{0},{1} {2} by {3} isn't within the picture, {4} by {5}.", left, top, width, height, Width, Height));
        }
        var part = new int[width * height];
        for (int y = 0; y < height; y++) { Array.Copy(pixels, (top + y) * Width + left, part, y * width, width); }
        pixels = part;
        Width = width;
        Height = height;
    }

    /// <summary>
    /// Saves it as a PNG marked as sRGB, without the alpha it has no use for unless part of it is see-through, as outside a
    /// menu's rounded corners.
    /// </summary>
    public void Save(string path)
    {
        var opaque = Array.TrueForAll(pixels, delegate(int pixel) { return (uint) pixel >> 24 == 255; });
        using (var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb))
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            bitmap.UnlockBits(data);
            if (!opaque)
            {
                bitmap.Save(path, ImageFormat.Png);
                return;
            }
            using (var plain = bitmap.Clone(new Rectangle(0, 0, Width, Height), PixelFormat.Format24bppRgb)) { plain.Save(path, ImageFormat.Png); }
        }
    }

    /// <summary>
    /// What's wrong with it, or null: none of its three commonest colors is one of <paramref name="themeColors"/>
    /// (RRGGBB), as when a display's color profile or HDR has been at it; it's light where <paramref name="theme"/> is dark,
    /// or dark where that's light; it has a black edge, as Windows' own captures leave around a window; or its text is
    /// smoothed in color.
    /// </summary>
    public string Problem(string theme, string[] themeColors)
    {
        var counts = new Dictionary<int, int>();
        foreach (var pixel in pixels)
        {
            if ((uint) pixel >> 24 < 255) { continue; }
            int count;
            counts.TryGetValue(pixel & 0xFFFFFF, out count);
            counts[pixel & 0xFFFFFF] = count + 1;
        }
        if (counts.Count == 0) { return "it's empty"; }
        var commonest = new List<int>(counts.Keys);
        commonest.Sort(delegate(int a, int b) { return counts[b].CompareTo(counts[a]); });
        var known = new HashSet<string>(themeColors, StringComparer.OrdinalIgnoreCase);
        var top = commonest.GetRange(0, Math.Min(3, commonest.Count)).ConvertAll(delegate(int color) { return color.ToString("X6"); });
        if (!top.Exists(known.Contains)) { return "its commonest colors, #" + String.Join(", #", top.ToArray()) + ", aren't the themes'"; }
        var light = Light(commonest[0]);
        if (theme == "dark" ? light > 110 : light < 145) { return "it isn't in the " + theme + " theme: most of it is #" + top[0]; }
        foreach (var edge in new[] { "top", "bottom", "left", "right" })
        {
            if (IsBlack(edge)) { return "its " + edge + " edge is black"; }
        }
        var fringed = Fringed();
        return fringed > MostFringed ? String.Format("its text is smoothed in color ({0:P1} of its strokes)", fringed) : null;
    }

    bool IsBlack(string edge)
    {
        int length = edge == "top" || edge == "bottom" ? Width : Height, black = 0;
        for (int i = 0; i < length; i++)
        {
            var at = edge == "top" ? i : edge == "bottom" ? (Height - 1) * Width + i : edge == "left" ? i * Width : i * Width + Width - 1;
            if (pixels[at] == unchecked((int) 0xFF000000)) { black++; }
        }
        return black > length / 2;
    }

    /// <summary>
    /// How many of the strokes on a gray or near-gray background are drawn as ClearType draws a letter's, from 0 to 1: warm
    /// at one side and cool at the other, within a few pixels. Colored text is one color at both sides.
    /// </summary>
    public double Fringed()
    {
        int strokes = 0, fringed = 0;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 1; x < Width; x++)
            {
                int before = pixels[y * Width + x - 1];
                if (Math.Abs(Warmth(before)) > 16 || Math.Abs(Light(before) - Light(pixels[y * Width + x])) < 24) { continue; }
                // A stroke starts here: at most 8 pixels, up to the next as light as what was before it.
                int warm = 0, cool = 0, end = x, last = Math.Min(Width, x + 8);
                for (; end < last; end++)
                {
                    var pixel = pixels[y * Width + end];
                    if (end > x && Math.Abs(Light(pixel) - Light(before)) < 8 && Math.Abs(Warmth(pixel)) <= 16) { break; }
                    if (Warmth(pixel) > 32) { warm++; }
                    if (Warmth(pixel) < -32) { cool++; }
                }
                if (end == last) { continue; }
                strokes++;
                if (warm > 0 && cool > 0) { fringed++; }
                x = end;
            }
        }
        return strokes < 50 ? 0 : (double) fringed / strokes;
    }

    /// <summary>How much more red than blue the pixel has.</summary>
    static int Warmth(int pixel) { return (pixel >> 16 & 255) - (pixel & 255); }

    static int Light(int pixel) { return ((pixel >> 16 & 255) * 299 + (pixel >> 8 & 255) * 587 + (pixel & 255) * 114) / 1000; }
}

/// <summary>Notes each step during which a window of Deventry's came to the front: a run leaves the focus to the user.</summary>
public static class FocusWatch
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    static Timer timer;
    static uint watched;
    static uint last;
    static readonly List<string> taken = new List<string>();

    /// <summary>What the script is doing, to say when Deventry came to the front.</summary>
    public static volatile string Step = "";

    public static void Start(int processId)
    {
        Stop();
        lock (taken) { taken.Clear(); }
        watched = (uint)processId;
        last = 0;
        Step = "starting Deventry";
        timer = new Timer(delegate { Check(); }, null, 0, 100);
    }

    /// <summary>Stops watching; the steps during which Deventry came to the front.</summary>
    public static string[] Stop()
    {
        if (timer != null) { timer.Dispose(); timer = null; }
        lock (taken) { return taken.ToArray(); }
    }

    static void Check()
    {
        uint now;
        GetWindowThreadProcessId(GetForegroundWindow(), out now);
        // Coming to the front counts, each time.
        if (now == watched && last != watched)
        {
            lock (taken) { if (!taken.Contains(Step)) { taken.Add(Step); } }
        }
        last = now;
    }
}
'@
}
[WindowShot]::IgnoreDisplayScale()

# Pictures are taken at this many pixels to a device-independent pixel, whatever the display's scale (GUIDE.md, "Pictures").
$pictureScale = 2
# The main window's size in them, in device-independent pixels, whatever the display's.
$mainSize = 1480, 920
# Every color Deventry's themes name, one of which every picture is mostly made of (Picture.Problem).
$themeColors = @(foreach ($file in 'App.axaml', 'Themes\ClaudeColors.axaml', 'Themes\CodexColors.axaml') {
        $text = Get-Content (Join-Path $PSScriptRoot "..\..\src\Deventry.App\$file") -Raw
        foreach ($match in [regex]::Matches($text, '#(?:[Ff]{2})?([0-9A-Fa-f]{6})\b')) { $match.Groups[1].Value }
    }) | Select-Object -Unique

$ae = [System.Windows.Automation.AutomationElement]
$descendants = [System.Windows.Automation.TreeScope]::Descendants

# A window's handle or an element: where a search starts.
function Get-Root($from) {
    if ($from -is [IntPtr]) { $ae::FromHandle($from) } else { $from }
}

# The controls named $text. "Open diff#2" is the second one.
function Find-ByText($from, [string] $text, [switch] $Optional) {
    $index = 0
    if ($text -match '^(.*)#(\d+)$') { $text = $Matches[1]; $index = [int] $Matches[2] - 1 }
    $named = New-Object System.Windows.Automation.PropertyCondition($ae::NameProperty, $text)
    $all = (Get-Root $from).FindAll($descendants, $named)
    if ($all.Count -le $index) {
        if ($Optional) { return $null }
        throw "Found $($all.Count) controls named '$text'."
    }
    $all[$index]
}

# The lowest on screen of the controls named $text, such as the last of several tool tiles on one file, which is the one
# in view when the conversation is scrolled to its end; or null.
function Find-LowestByText($from, [string] $text) {
    $named = New-Object System.Windows.Automation.PropertyCondition($ae::NameProperty, $text)
    $lowest = $null
    foreach ($element in (Get-Root $from).FindAll($descendants, $named)) {
        $rect = $element.Current.BoundingRectangle
        if (-not $rect.IsEmpty -and (-not $lowest -or $rect.Top -gt $lowest.Current.BoundingRectangle.Top)) { $lowest = $element }
    }
    $lowest
}

# The first control whose name starts with $prefix, such as History's chip for a project, "starfall, 5 sessions"; or null.
function Find-ByPrefix($from, [string] $prefix) {
    $all = (Get-Root $from).FindAll($descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($element in $all) {
        if ($element.Current.Name.StartsWith($prefix, [StringComparison]::Ordinal)) { return $element }
    }
    $null
}

# The first control of a type, such as 'Tree' or 'Edit', named $text when that's given; or null.
function Find-ByType($from, [string] $type, [string] $text = '') {
    $found = New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::($type))
    $condition = $found
    if ($text) {
        $named = New-Object System.Windows.Automation.PropertyCondition($ae::NameProperty, $text)
        $condition = New-Object System.Windows.Automation.AndCondition($found, $named)
    }
    (Get-Root $from).FindFirst($descendants, $condition)
}

# The control whose x:Name is $id (UI Automation's AutomationId), such as the composer's text box; or null.
function Find-ById($from, [string] $id) {
    (Get-Root $from).FindFirst($descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::AutomationIdProperty, $id)))
}

# The control around $element.
function Get-Parent($element) {
    [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($element)
}

# The lowest text under $from, such as the last line of a page that doesn't fill its panel; or null.
function Find-Lowest($from) {
    $type = New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    $lowest = $null
    foreach ($text in (Get-Root $from).FindAll($descendants, $type)) {
        $rect = $text.Current.BoundingRectangle
        if (-not $rect.IsEmpty -and (-not $lowest -or $rect.Bottom -gt $lowest.Current.BoundingRectangle.Bottom)) { $lowest = $text }
    }
    $lowest
}

# Prints the controls under $from, one a line: type, name and id. For finding what to click.
function Show-Tree($from, [int] $depth = 12) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $walk = {
        param($element, $level)
        $type = $element.Current.ControlType.ProgrammaticName -replace '^ControlType\.', ''
        $rect = $element.Current.BoundingRectangle
        '{0}{1} "{2}" #{3} [{4:N0},{5:N0} {6:N0}x{7:N0}]' -f ('  ' * $level), $type, $element.Current.Name, $element.Current.AutomationId, $rect.X, $rect.Y, $rect.Width, $rect.Height
        if ($level -lt $depth) {
            for ($child = $walker.GetFirstChild($element); $child; $child = $walker.GetNextSibling($child)) { & $walk $child ($level + 1) }
        }
    }
    & $walk (Get-Root $from) 0
}

# ---- The command channel (DESIGN.md §9, "Taking screenshots without the focus") ----------------------------------------

# The pipe the Deventry Start-Deventry started takes its commands on.
$script:pipeName = $null

# Sends $command to Deventry, which carries it out itself and answers; throws with why if it couldn't.
function Send-Command([hashtable] $command) {
    if (-not $script:pipeName) { throw "Deventry wasn't started with its command channel (Start-Deventry)." }
    $client = New-Object System.IO.Pipes.NamedPipeClientStream('.', $script:pipeName, [System.IO.Pipes.PipeDirection]::InOut)
    try {
        $client.Connect(10000)
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        $writer = New-Object System.IO.StreamWriter($client, $utf8)
        $writer.AutoFlush = $true
        $reader = New-Object System.IO.StreamReader($client, $utf8)
        $writer.WriteLine(($command | ConvertTo-Json -Compress))
        $line = $reader.ReadLine()
    }
    finally {
        $client.Dispose()
    }
    if (-not $line) { throw "Deventry didn't answer '$($command.verb)'." }
    $answer = $line | ConvertFrom-Json
    if (-not $answer.ok) { throw "Deventry couldn't $($command.verb): $($answer.error)" }
    $answer
}

# A command for $element: its window's handle, its name, id and type as UI Automation has them, and where its middle is,
# for when several match.
function Send-ElementCommand([string] $verb, $element, [hashtable] $more = @{}) {
    $current = $element.Current
    $command = @{
        verb = $verb
        window = [long] (Get-ElementWindow $element)
        name = $current.Name
        id = $current.AutomationId
        type = $current.ControlType.ProgrammaticName -replace '^ControlType\.', ''
    }
    $rect = $current.BoundingRectangle
    if (-not $rect.IsEmpty) {
        $command.x = $rect.Left + $rect.Width / 2
        $command.y = $rect.Top + $rect.Height / 2
    }
    foreach ($key in $more.Keys) { $command[$key] = $more[$key] }
    Send-Command $command
}

# Clicks the control named $text, or the nearest one around it that can be clicked.
function Invoke-ByText($from, [string] $text) {
    Invoke-Element (Find-ByText $from $text) $text
}

function Invoke-Element($element, [string] $what) {
    if (-not $element) { throw "Found nothing named '$what' to click." }
    Send-Click $element
}

# The window $element is drawn in: the one around it with a handle, such as Settings or a popup.
function Get-ElementWindow($element) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    while ($element -and $element.Current.NativeWindowHandle -eq 0) { $element = $walker.GetParent($element) }
    if (-not $element) { throw 'Found no window around the control.' }
    [IntPtr] $element.Current.NativeWindowHandle
}

# Clicks $element, as a click would: selects it, toggles it, invokes it or opens it, or the nearest control around it that can.
function Send-Click($element) {
    Send-ElementCommand 'click' $element | Out-Null
}

# Selects the item at $index (from 0) of the tree named $tree, such as a node of the agent map, by clicking its header:
# the item's middle can be one of its children's.
function Select-TreeItem([IntPtr] $hwnd, [string] $tree, [int] $index) {
    $found = Find-ByType $hwnd 'Tree' $tree
    if (-not $found) { throw "Found no tree named '$tree'." }
    $type = New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::TreeItem)
    $items = $found.FindAll($descendants, $type)
    if ($items.Count -le $index) { throw "The tree '$tree' has $($items.Count) items." }
    $header = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetFirstChild($items[$index])
    Send-Click $(if ($header) { $header } else { $items[$index] })
}

# Scrolls $element into view in the list or conversation that holds it, if that can. With the conversation's scroll pane
# as $scroller, it then scrolls back until the element is $gap device-independent pixels under the pane's top, so what sits
# above the element, such as a card's header, shows too.
function Show-Element([IntPtr] $hwnd, $element, $scroller = $null, [int] $gap = 0) {
    Send-ElementCommand 'show' $element | Out-Null
    if (-not $scroller) { return }
    for ($step = 0; $step -lt 20; $step++) {
        Start-Sleep -Milliseconds 200
        if ($element.Current.BoundingRectangle.Top - $scroller.Current.BoundingRectangle.Top -ge $gap) { break }
        Send-ElementCommand 'scroll' $scroller @{ lines = -1 } | Out-Null
    }
}

# Puts $text in the text box $element, as typing it would.
function Set-ElementText($element, [string] $text) {
    Send-ElementCommand 'settext' $element @{ text = $text } | Out-Null
}

# Sends $text from the selected tab's composer.
function Send-Message([IntPtr] $hwnd, [string] $text) {
    $box = Find-ById $hwnd 'Composer'
    if (-not $box) { throw 'Found no composer.' }
    Set-ElementText $box $text
    Start-Sleep -Milliseconds 300
    Invoke-ByText $hwnd 'Send'
}

# Shows the tip of $element, or of the nearest control around it that has one, as when the pointer rests on it.
function Show-Tip($element) {
    Send-ElementCommand 'hover' $element | Out-Null
}

# Hides it again, as when the pointer leaves.
function Hide-Tip($element) {
    Send-ElementCommand 'unhover' $element | Out-Null
}

# Presses keys together in the window, such as 'Ctrl+Shift+P', as the keyboard would: to its focused control, or itself.
function Send-Keys([IntPtr] $hwnd, [string] $chord) {
    Send-Command @{ verb = 'key'; window = [long] $hwnd; keys = $chord } | Out-Null
}

# Presses one key, such as 'Enter' or 'Esc', in the window.
function Send-WindowKey([IntPtr] $hwnd, [string] $key) {
    Send-Keys $hwnd $key
}

# What the script is doing, for Stop-Deventry to say if Deventry came to the front meanwhile.
function Set-Step([string] $name) {
    [FocusWatch]::Step = $name
}

# Gives a window a size in device-independent pixels, past the screen's if need be, and waits for it to take it.
function Set-WindowSize([IntPtr] $hwnd, [int] $width, [int] $height) {
    Send-Command @{ verb = 'resize'; window = [long] $hwnd; width = $width; height = $height } | Out-Null
    Wait-Until { $client = [WindowShot]::Client($hwnd); $client.Width -eq $width -and $client.Height -eq $height } "a window of $width by $height" 20
}

# Waits for a window of Deventry's other than $main, such as Settings, and puts it behind the user's windows; at $size, its
# width and height, when it's given, as a screen smaller than the window would have cut it down.
function Get-OtherWindow($deventry, [IntPtr] $main, [string] $what, [int] $seconds = 20, [int[]] $size = @()) {
    Wait-Until { [WindowShot]::OtherWindow($deventry.Id, $main) -ne [IntPtr]::Zero } $what $seconds
    $other = [WindowShot]::OtherWindow($deventry.Id, $main)
    [WindowShot]::ToBack($other)
    if ($size) { Set-WindowSize $other $size[0] $size[1] }
    $other
}

# Hides the tool windows showing in the main window, by the Hide button in each one's header, so a picture has the
# window's whole width, as the Files tab's does.
function Hide-ToolWindows([IntPtr] $window) {
    foreach ($title in 'Changed files', 'Agents', 'Project', 'Tasks', 'MCP', 'Media', 'Scratch pad', 'Processes', 'Games', 'Find') {
        if ($hide = Find-ByText $window "Hide $title" -Optional) {
            Send-Click $hide
            Wait-Until { -not (Find-ByText $window "Hide $title" -Optional) } "$title to hide" 20
        }
    }
}

# Clicks $element to open its menu and returns where to find the menu's entries, once $entry is there: a window of its
# own, as a context menu has, or the window it was opened from, whose automation tree has the header's menu's entries
# (its button is in the title bar), which a click reaches as it does the others.
function Open-Menu($deventry, [IntPtr] $window, $element, [string] $entry) {
    Send-Click $element
    $script:menuRoot = $null
    Wait-Until {
        $other = [WindowShot]::OtherWindow($deventry.Id, $window)
        if ($other -ne [IntPtr]::Zero -and (Find-ByText $other $entry -Optional)) { $script:menuRoot = $other }
        elseif (Find-ByText $window $entry -Optional) { $script:menuRoot = $window }
        $null -ne $script:menuRoot
    } "the menu with $entry" 20
    $script:menuRoot
}

# Opens Settings from the header's menu (DESIGN.md §3). Get-OtherWindow finds its window.
function Open-SettingsWindow($deventry, [IntPtr] $window) {
    $entry = "Settings$([char] 0x2026)"
    $menu = Open-Menu $deventry $window (Find-ByText $window 'Menu') $entry
    Send-Click (Find-ByText $menu $entry)
    # A menu in a window of its own closes first, so it isn't taken for Settings.
    if ($menu -ne $window) { Wait-Until { [WindowShot]::OtherWindow($deventry.Id, $window) -ne $menu } 'the menu to close' 20 }
}

# Waits while the pointer is over Deventry, where a window of it shows past the user's: what's under it would show lit.
function Wait-PointerAway([IntPtr] $hwnd, [string] $path) {
    $deadline = (Get-Date).AddSeconds(5)
    while ([WindowShot]::PointerOver($hwnd)) {
        if ((Get-Date) -gt $deadline) {
            Write-Warning "The pointer is over Deventry, so what's under it may show lit in $(Split-Path $path -Leaf)."
            return
        }
        Start-Sleep -Milliseconds 250
    }
}

# Waits until $hwnd has drawn the same for $quiet milliseconds, for at most $seconds: what a fixed pause stood in for.
function Wait-Settled([IntPtr] $hwnd, [int] $quiet = 400, [int] $seconds = 10) {
    if ([WindowShot]::Settle($hwnd, $quiet, 100, $seconds * 1000) -lt 0) { Write-Warning "The window was still changing after $seconds s." }
}

# The themes a picture whose path has {theme} in it is taken in (Set-Themes), and the one Deventry shows now.
$script:themes = @()
$script:theme = $null

# Pictures with {theme} in their paths are taken in each of $themes, Deventry showing $current now.
function Set-Themes([string[]] $themes, [string] $current) {
    $script:themes = $themes
    $script:theme = $current
}

# Changes Settings → Appearance's theme, or style, as Settings would.
function Set-Appearance([string] $theme = $null, [string] $style = $null) {
    $command = @{ verb = 'appearance' }
    if ($theme) { $command.theme = $theme }
    if ($style) { $command.style = $style }
    Send-Command $command | Out-Null
}

# Runs $capture with the path for each theme, the one showing first, once $hwnd has settled in it; a path without
# {theme} once.
function Invoke-EachTheme([IntPtr] $hwnd, [string] $path, [scriptblock] $capture) {
    if (-not $path.Contains('{theme}') -or -not $script:themes) {
        Wait-Settled $hwnd
        & $capture $path
        return
    }
    foreach ($theme in @($script:theme) + @($script:themes | Where-Object { $_ -ne $script:theme })) {
        if ($theme -ne $script:theme) {
            Set-Appearance -theme $theme
            $script:theme = $theme
        }
        Wait-Settled $hwnd
        & $capture $path.Replace('{theme}', $theme)
    }
}

# Has Deventry draw the window, and saves $part of it, a rectangle on the screen, as $path, once it's checked: a picture with
# something wrong (Picture.Problem) is thrown away, and the one that was there stays.
function Save-Part([IntPtr] $hwnd, [string] $path, [System.Drawing.Rectangle] $part) {
    $client = [WindowShot]::Client($hwnd)
    $part = [System.Drawing.Rectangle]::Intersect($part, $client)
    if ($part.Width -lt 1 -or $part.Height -lt 1) { throw "Nothing to capture for $path." }
    $taken = Join-Path ([IO.Path]::GetTempPath()) "deventry-picture-$PID.png"
    try {
        Send-Command @{ verb = 'capture'; window = [long] $hwnd; path = $taken; scale = $pictureScale } | Out-Null
        $picture = New-Object Picture $taken, ($client.Width * $pictureScale), ($client.Height * $pictureScale)
        $picture.Crop(($part.X - $client.X) * $pictureScale, ($part.Y - $client.Y) * $pictureScale, $part.Width * $pictureScale, $part.Height * $pictureScale)
        $theme = if ($path -match '-dark\.png$') { 'dark' } else { 'light' }
        $problem = $picture.Problem($theme, $themeColors)
        if ($problem) { throw "$(Split-Path $path -Leaf) isn't right: $problem." }
        $picture.Save($path)
    }
    finally {
        Remove-Item $taken -ErrorAction SilentlyContinue
    }
}

# The window as $path, down to $bottom on the screen when that isn't zero.
function Save-Window([IntPtr] $hwnd, [string] $path, [int] $bottom = 0) {
    Wait-PointerAway $hwnd $path
    Invoke-EachTheme $hwnd $path {
        param($to)
        $part = [WindowShot]::Client($hwnd)
        if ($bottom) { $part.Height = $bottom - $part.Top }
        Save-Part $hwnd $to $part
    }
}

# The part of the screen the controls cover.
function Get-Bounds($elements) {
    $union = [System.Windows.Rect]::Empty
    foreach ($element in $elements) { $union = [System.Windows.Rect]::Union($union, $element.Current.BoundingRectangle) }
    $union
}

# $rect of the window, with $margin device-independent pixels around it, as $path. $margin is one number, or the left, top,
# right and bottom's, for a card that UI Automation doesn't show the edges of.
function Save-Rect([IntPtr] $hwnd, [string] $path, [System.Windows.Rect] $rect, [double[]] $margin = @(8)) {
    if ($rect.IsEmpty -or $rect.Width -lt 1) { throw "Nothing to capture for $path." }
    if ($margin.Count -eq 1) { $margin = $margin * 4 }
    Wait-PointerAway $hwnd $path
    $part = [System.Drawing.Rectangle]::FromLTRB([int] ($rect.Left - $margin[0]), [int] ($rect.Top - $margin[1]),
        [int] ($rect.Right + $margin[2]), [int] ($rect.Bottom + $margin[3]))
    Invoke-EachTheme $hwnd $path { param($to) Save-Part $hwnd $to $part }
}

# The part of the window the controls cover, with $margin around it (Save-Rect).
function Save-Elements([IntPtr] $hwnd, [string] $path, $elements, [double[]] $margin = @(8)) {
    Save-Rect $hwnd $path (Get-Bounds $elements) $margin
}

function Save-Element([IntPtr] $hwnd, [string] $path, $element, [double[]] $margin = @(8)) {
    Save-Rect $hwnd $path $element.Current.BoundingRectangle $margin
}

# Closes a window of Deventry's, such as Settings, as its close button does.
function Close-Window([IntPtr] $hwnd) {
    Send-Command @{ verb = 'close'; window = [long] $hwnd } | Out-Null
}

# Opens the context menu of $element, or of the nearest control around it that has one, as a right-click would.
function Send-RightClick($element) {
    Send-ElementCommand 'rightclick' $element | Out-Null
}

# Turns the switch or check box named $text on or off: the control itself, not a title beside it named the same.
function Set-Toggle($from, [string] $text, [bool] $on) {
    $named = New-Object System.Windows.Automation.PropertyCondition($ae::NameProperty, $text)
    $togglable = New-Object System.Windows.Automation.PropertyCondition($ae::IsTogglePatternAvailableProperty, $true)
    $box = (Get-Root $from).FindFirst($descendants, (New-Object System.Windows.Automation.AndCondition($named, $togglable)))
    if (-not $box) { throw "Found no switch named '$text'." }
    $toggle = $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if (($toggle.Current.ToggleState -eq 'On') -ne $on) {
        Send-ElementCommand 'toggle' $box @{ on = $on } | Out-Null
        Wait-Until { ($toggle.Current.ToggleState -eq 'On') -eq $on } "'$text' to change" 10
    }
}

# Selects the list item named $text, such as one of Settings' pages or a search result.
function Select-ListItem($from, [string] $text) {
    $item = Find-ByType $from 'ListItem' $text
    if (-not $item) { throw "Found no list item named '$text'." }
    Send-Click $item
}

# A page in the Settings window's sidebar. A click is lost when the list it's in is still scrolling, so it's clicked again
# until the page is the selected one.
function Select-Page([IntPtr] $settings, [string] $title) {
    $deadline = (Get-Date).AddSeconds(10)
    do {
        if ((Get-Date) -gt $deadline) { throw "Settings didn't change to its page '$title'." }
        Select-ListItem $settings $title
        Wait-Settled $settings
        $item = Find-ByType $settings 'ListItem' $title
        $pattern = $null
        $selected = $item -and $item.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $pattern) -and $pattern.Current.IsSelected
    } until ($selected)
}

function Wait-Until([scriptblock] $condition, [string] $what, [int] $seconds = 60) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while (-not (& $condition)) {
        if ((Get-Date) -gt $deadline) { throw "Timed out waiting for $what." }
        Start-Sleep -Milliseconds 250
    }
}

# Builds Deventry and the demo; returns where their programs are.
function Build-Deventry([string] $repo) {
    Write-Host 'Building Deventry and the demo...'
    & dotnet build (Join-Path $repo 'src\Deventry.App\Deventry.App.csproj') -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
    & dotnet build (Join-Path $repo 'tools\Deventry.Demo\Deventry.Demo.csproj') -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
    [pscustomobject] @{
        App = Join-Path $repo 'src\Deventry.App\bin\Debug\net10.0\Deventry.exe'
        Demo = Join-Path $repo 'tools\Deventry.Demo\bin\Debug\net10.0\deventry-demo.exe'
    }
}

# Makes the demo's content in $work afresh, for the style and theme: still, and without the OS's notifications, which
# Deventry would send from behind the user's windows.
function New-DemoContent([string] $demo, [string] $work, [string] $projects, [string] $style, [string] $theme) {
    & $demo $work --theme $theme --style $style --projects $projects --still --quiet | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'deventry-demo failed.' }
}

# Starts Deventry on the demo in $work (fake-claude as Claude Code, so no account and no tokens), once it has a window
# and takes commands, behind the user's windows and without the focus. $environment adds to what it starts with, such as
# FAKE_CLAUDE_LOGGED_IN = '0' for the sign-in screen.
function Start-Deventry([string] $app, [string] $work, [hashtable] $environment = @{}) {
    $start = New-Object System.Diagnostics.ProcessStartInfo $app
    $start.UseShellExecute = $false
    $start.EnvironmentVariables['DEVENTRY_HOME'] = Join-Path $work 'home'
    $start.EnvironmentVariables['CLAUDE_CONFIG_DIR'] = Join-Path $work 'claude-config'
    $start.EnvironmentVariables['FAKE_CLAUDE_USAGE'] = Join-Path $work 'usage.json'
    # The demo's own Codex folder, for its Codex tab, whose usage fake-codex reports.
    $start.EnvironmentVariables['CODEX_HOME'] = Join-Path $work 'codex-home'
    $start.EnvironmentVariables['FAKE_CODEX_USAGE'] = 'demo'
    # GitHub Copilot's tab and past sessions are the demo's too, never the user's own.
    $start.EnvironmentVariables['COPILOT_HOME'] = Join-Path $work 'copilot-home'
    # And Google Antigravity's, which agy itself has no variable for.
    $start.EnvironmentVariables['DEVENTRY_ANTIGRAVITY_HOME'] = Join-Path $work 'antigravity-home'
    $start.EnvironmentVariables['CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC'] = '1'
    # A source build otherwise copies itself to its data folder and runs from there.
    $start.EnvironmentVariables['DEVENTRY_RUN_IN_PLACE'] = '1'
    $start.EnvironmentVariables['DEVENTRY_UNFOCUSED'] = '1'
    # Its own pipe each time, so a Deventry left over from a run can't answer for this one.
    $script:pipeName = "deventry-automation-$([guid]::NewGuid().ToString('N'))"
    $start.EnvironmentVariables['DEVENTRY_AUTOMATION_PIPE'] = $script:pipeName
    foreach ($name in $environment.Keys) { $start.EnvironmentVariables[$name] = $environment[$name] }
    $deventry = [System.Diagnostics.Process]::Start($start)
    [FocusWatch]::Start($deventry.Id)
    Wait-Until { $deventry.Refresh(); $deventry.MainWindowHandle -ne [IntPtr]::Zero } 'the window'
    [WindowShot]::ToBack($deventry.MainWindowHandle)
    Wait-Until { try { Send-Command @{ verb = 'ping' } | Out-Null; $true } catch { $false } } 'the command channel' 30
    Set-WindowSize $deventry.MainWindowHandle $mainSize[0] $mainSize[1]
    $deventry
}

# Closed by its window, so it stops each tab's Claude Code as it would for a user. Says if it came to the front meanwhile.
function Stop-Deventry($deventry) {
    $taken = [FocusWatch]::Stop()
    if ($taken) { Write-Warning "Deventry came to the front: $($taken -join ', ')." }
    $deventry.CloseMainWindow() | Out-Null
    if (-not $deventry.WaitForExit(30000)) { Write-Warning "Deventry (pid $($deventry.Id)) didn't close." }
}

Export-ModuleMember -Function Get-Root, Get-Parent, Find-ByText, Find-ByPrefix, Find-ByType, Find-ById, Find-Lowest, Find-LowestByText, Show-Tree, Invoke-ByText, Invoke-Element,
    Select-TreeItem, Select-ListItem, Select-Page, Show-Element, Set-ElementText, Set-Toggle, Send-Click, Send-RightClick, Send-Message, Show-Tip, Hide-Tip, Send-Keys,
    Send-WindowKey, Send-Command, Send-ElementCommand, Set-Step, Get-OtherWindow, Set-WindowSize, Open-Menu, Open-SettingsWindow, Hide-ToolWindows, Wait-PointerAway, Wait-Settled,
    Set-Themes, Set-Appearance, Save-Window, Get-Bounds, Save-Rect, Save-Elements, Save-Element, Close-Window,
    Wait-Until, Build-Deventry, New-DemoContent, Start-Deventry, Stop-Deventry
