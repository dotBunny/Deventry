using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using AvaloniaEdit.Rendering;
using Deventry.Core.Privacy;

namespace Deventry.App.Services;

/// <summary>
/// Privacy mode on the screen (DESIGN.md §3, "Privacy mode"): while it's on, every text Deventry draws has its private
/// parts as dots, whoever wrote it, since all of it is laid out by the one <see cref="TextFormatter"/> this wraps. Only what's
/// drawn changes, character for character: the text itself, what's copied from it and what a screen reader reads stay as
/// they are, so a selection, a click and a file being edited still land where they should, and turning it off brings the
/// words back. Use on the UI thread.
/// </summary>
public static class PrivacyText
{
    /// <summary>Every window and popup that has been drawn: a popup isn't in the tree of the window it's over.</summary>
    private static readonly ConditionalWeakTable<TopLevel, object> Windows = [];

    /// <summary>
    /// What LiveMarkdown shapes inline code from, before it lays out the paragraph the code is in. It keeps the glyphs, so
    /// hiding anything in them would outlast Privacy mode: the paragraph hides them instead.
    /// </summary>
    internal const string InlineCodeSource = "CodeInlineTextSource";

    private static readonly List<string> Revealed = [];
    private static bool _watching;

    /// <summary>What's hidden, while Privacy mode is on; null while it's off.</summary>
    internal static PrivacyFilter? Filter { get; private set; }

    public static bool IsOn => Filter is not null;

    /// <summary>Privacy mode was turned on or off, or what it hides changed.</summary>
    public static event Action? Changed;

    /// <summary>Has every text Deventry draws laid out through Privacy mode. Call before Avalonia starts.</summary>
    public static AppBuilder WithPrivacy(this AppBuilder builder)
    {
        if (!_watching)
        {
            _watching = true;
            TemplatedControl.TemplateAppliedEvent.AddClassHandler<TopLevel>((topLevel, _) => Windows.AddOrUpdate(topLevel, topLevel));
        }
        // Asked for before any is set, Avalonia makes its own, which does the work.
        var avalonias = TextFormatter.Current;
        return builder.With<TextFormatter>(avalonias as Formatter ?? new Formatter(avalonias))
            // An app starting has none of the last one's windows, which a run of UI tests leaves: their fonts are gone.
            .AfterSetup(_ => Windows.Clear());
    }

    /// <summary>
    /// Follows <paramref name="privacy"/> in every window, and has its shortcut work in all of them, until the result is
    /// disposed.
    /// </summary>
    public static IDisposable Use(PrivacyService privacy)
    {
        var keys = InputElement.KeyDownEvent.AddClassHandler<Window>((_, e) =>
        {
            // After the window's own: a key being recorded in Settings → Keyboard, or one a window uses, isn't this.
            if (!e.Handled && privacy.IsShortcut(e.Key, e.KeyModifiers))
            {
                privacy.Toggle();
                e.Handled = true;
            }
        });
        void Follow() => Show(privacy.Filter);
        privacy.Changed += Follow;
        Follow();
        return new Undo(() =>
        {
            keys.Dispose();
            privacy.Changed -= Follow;
            Show(null);
        });
    }

    /// <summary>Hides what <paramref name="filter"/> finds in every open window from now on, or nothing when it's null.</summary>
    internal static void Show(PrivacyFilter? filter)
    {
        if (ReferenceEquals(filter, Filter))
        {
            return;
        }
        Filter = filter;
        Changed?.Invoke();
        foreach (var (window, _) in Windows)
        {
            LayOutAgain(window);
        }
    }

    /// <summary>Shows <paramref name="text"/>, which the user asked for with a <b>Show</b>, until the result is disposed.</summary>
    internal static IDisposable Reveal(string text)
    {
        Revealed.Add(text);
        return new Undo(() => Revealed.Remove(text));
    }

    private static void LayOutAgain(Visual root)
    {
        foreach (var visual in root.GetVisualDescendants())
        {
            switch (visual)
            {
                case TextBlock or TextPresenter:
                    ((Control)visual).InvalidateMeasure();
                    break;
                case TextView editor:
                    editor.Redraw();
                    break;
            }
        }
    }

    /// <summary>Undoes something once, when it's disposed.</summary>
    private sealed class Undo(Action undo) : IDisposable
    {
        private Action? _undo = undo;

        public void Dispose()
        {
            _undo?.Invoke();
            _undo = null;
        }
    }

    /// <summary>What's private in <paramref name="text"/>, but for what a <b>Show</b> shows.</summary>
    private static IReadOnlyList<PrivateSpan> Find(PrivacyFilter filter, ReadOnlySpan<char> text)
    {
        var spans = filter.Find(text);
        if (spans.Count == 0 || Revealed.Count == 0)
        {
            return spans;
        }
        var hidden = new List<PrivateSpan>();
        foreach (var span in spans)
        {
            if (!IsRevealed(text, span))
            {
                hidden.Add(span);
            }
        }
        return hidden;
    }

    private static bool IsRevealed(ReadOnlySpan<char> text, PrivateSpan span)
    {
        foreach (var shown in Revealed)
        {
            for (var at = 0; text[at..].IndexOf(shown, StringComparison.Ordinal) is >= 0 and var found; at += found + shown.Length)
            {
                if (at + found <= span.Start && span.End <= at + found + shown.Length)
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Avalonia's own formatter, given a text with its private parts as dots while there's a <see cref="Filter"/>.</summary>
    private sealed class Formatter(TextFormatter inner) : TextFormatter
    {
        /// <summary>A zero-width joiner of words, which draws nothing and never breaks a line.</summary>
        private const char Nothing = '\u2060';

        private static readonly ConditionalWeakTable<ITextSource, HiddenText> Read = [];

        public override TextLine? FormatLine(ITextSource textSource, int firstTextSourceIndex, double paragraphWidth,
            TextParagraphProperties paragraphProperties, TextLineBreak? previousLineBreak = null) =>
            inner.FormatLine(Hide(textSource), firstTextSourceIndex, paragraphWidth, paragraphProperties, previousLineBreak);

        public override TextLine? FormatLine(ITextSource textSource, int firstTextSourceIndex, double paragraphWidth,
            TextParagraphProperties paragraphProperties, TextLineBreak? previousLineBreak, TextRunCache? textRunCache)
        {
            var source = Hide(textSource);
            // The cache keeps the real text's glyphs, which are right again once Privacy mode is off.
            return inner.FormatLine(source, firstTextSourceIndex, paragraphWidth, paragraphProperties, previousLineBreak,
                ReferenceEquals(source, textSource) && Filter is null ? textRunCache : null);
        }

        private static ITextSource Hide(ITextSource source)
        {
            if (Filter is not { } filter || source.GetType().Name == InlineCodeSource)
            {
                return source;
            }
            // Asked for once a line: the whole text is read the first time only.
            if (!Read.TryGetValue(source, out var hidden) || !ReferenceEquals(hidden.Filter, filter))
            {
                hidden = new HiddenText(filter, source);
                Read.AddOrUpdate(source, hidden);
            }
            return hidden.IsEmpty ? source : hidden;
        }

        /// <summary>A text source with its private parts as dots, as long as it was.</summary>
        private sealed class HiddenText : ITextSource
        {
            private readonly ITextSource _source;
            private readonly char[]? _text;

            public HiddenText(PrivacyFilter filter, ITextSource source)
            {
                (Filter, _source) = (filter, source);
                var runs = new List<TextRun>();
                var length = 0;
                while (source.GetTextRun(length) is { Length: > 0 } run and not TextEndOfParagraph)
                {
                    runs.Add(run);
                    length += run.Length;
                }
                // The whole paragraph at once: a path can be in several runs, colored as code or cut by a bold word.
                var text = new char[length];
                var at = 0;
                foreach (var run in runs)
                {
                    var part = text.AsSpan(at, run.Length);
                    if (run is TextCharacters or ShapedTextRun && run.Text.Length == run.Length)
                    {
                        run.Text.Span.CopyTo(part);
                    }
                    else
                    {
                        part.Fill('\uFFFC');
                    }
                    at += run.Length;
                }
                var spans = Find(filter, text);
                if (spans.Count == 0)
                {
                    return;
                }
                foreach (var span in spans)
                {
                    var hidden = text.AsSpan(span.Start, span.Length);
                    hidden.Fill(Nothing);
                    PrivacyFilter.Mask.AsSpan(0, Math.Min(PrivacyFilter.Mask.Length, hidden.Length)).CopyTo(hidden);
                }
                _text = text;
            }

            public PrivacyFilter Filter { get; }

            public bool IsEmpty => _text is null;

            public TextRun? GetTextRun(int textSourceIndex)
            {
                var run = _source.GetTextRun(textSourceIndex);
                if (run is null || _text is null || run.Text.Length != run.Length || textSourceIndex + run.Length > _text.Length)
                {
                    return run;
                }
                var text = _text.AsMemory(textSourceIndex, run.Length);
                return run switch
                {
                    TextCharacters characters => new TextCharacters(text, characters.Properties),
                    ShapedTextRun shaped when !text.Span.SequenceEqual(run.Text.Span) => Shape(shaped, text),
                    _ => run,
                };
            }

            /// <summary>
            /// A run LiveMarkdown shaped itself, as it does for inline code, shaped again with the hidden text. The room a
            /// code's pill has at its ends is in its first and last glyphs, which these take over.
            /// </summary>
            private static ShapedTextRun Shape(ShapedTextRun run, ReadOnlyMemory<char> text)
            {
                var was = run.ShapedBuffer;
                var now = TextShaper.Current.ShapeText(text, new TextShaperOptions(was.GlyphTypeface, was.FontRenderingEmSize, was.BidiLevel));
                if (was.Length > 0 && now.Length > 0 && was[0].GlyphOffset.X is > 0 and var room)
                {
                    now[0] = new GlyphInfo(now[0].GlyphIndex, now[0].GlyphCluster, now[0].GlyphAdvance + room, now[0].GlyphOffset + new Vector(room, 0));
                    now[^1] = new GlyphInfo(now[^1].GlyphIndex, now[^1].GlyphCluster, now[^1].GlyphAdvance + room, now[^1].GlyphOffset);
                }
                return new ShapedTextRun(now, run.Properties);
            }
        }
    }
}
