using System.Text;
using System.Text.RegularExpressions;

namespace Deventry.Core.Privacy;

/// <summary>A part of a text that's private: where it starts, and how long it is.</summary>
public readonly record struct PrivateSpan(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>
/// Finds what Privacy mode hides in a text (DESIGN.md §3, "Privacy mode"): the folders of a path, leaving its last name
/// (<c>C:\Users\sam\Game\Player.cs</c> is <c>•••••\Player.cs</c>), email addresses, and the names the user is known by
/// here, such as the one they sign in to the computer with. It reads the text as it stands, whoever wrote it: a reply, a
/// command's output, a tooltip. Where it can't tell, it hides. Safe to use from any thread.
/// </summary>
public sealed partial class PrivacyFilter
{
    /// <summary>What shows in place of something private: always as long, so its length isn't given away either.</summary>
    public const string Mask = "•••••";

    /// <summary>A folder's name with more words than this, unquoted, is taken for a sentence with a path in it.</summary>
    private const int MaxSpacesInName = 3;

    private const int MaxNameLength = 255;

    /// <summary>Names too common to hide wherever they're written: only in a path, or an email address.</summary>
    private static readonly HashSet<string> CommonNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin", "administrator", "app", "debian", "default", "dev", "developer", "docker", "guest", "home", "me", "node", "owner",
        "pc", "public", "root", "runner", "test", "ubuntu", "user", "users", "vagrant", "workspace",
    };

    private readonly Regex? _folders;
    private readonly Regex? _home;
    private readonly Regex? _names;

    /// <param name="homeFolder">The user's home folder: hidden whole, as its own name is the user's.</param>
    /// <param name="names">What the user is known by: their name on this computer, its own name, their accounts' logins.</param>
    /// <param name="folders">Folders Deventry knows, such as the open projects': found even where their path isn't plainly one.</param>
    public PrivacyFilter(string? homeFolder = null, IEnumerable<string?>? names = null, IEnumerable<string>? folders = null)
    {
        var home = Segments(homeFolder);
        _home = home is { Length: > 1 } || home is [var root] && !IsDrive(root) ? Pattern($"{FoldersPattern([home])}(?![\\w.\\\\/-])") : null;

        // A folder whole first, which its name's spaces can't cut short, then the folder it's in, for its neighbors.
        var known = (folders ?? []).Prepend(homeFolder).Select(Segments).OfType<string[]>().Where(s => s.Length > 1 || !IsDrive(s[0])).ToList();
        known.AddRange(known.Where(s => s.Length > (IsDrive(s[0]) ? 2 : 1)).Select(s => s[..^1]).ToList());
        _folders = known.Count > 0 ? Pattern($"{FoldersPattern(known)}[\\\\/]+") : null;

        var words = (names ?? []).Append(home?[^1]).OfType<string>().Select(n => n.Trim())
            .Where(n => n.Length > 2 && !CommonNames.Contains(n) && !IsDrive(n)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(n => n.Length).Select(Regex.Escape).ToList();
        _names = words.Count > 0 ? Pattern($"(?<![\\p{{L}}\\p{{Nd}}])(?:{string.Join('|', words)})(?![\\p{{L}}\\p{{Nd}}])") : null;
    }

    /// <summary>What's private in <paramref name="text"/>, in order, none touching another. Empty when nothing is.</summary>
    public IReadOnlyList<PrivateSpan> Find(ReadOnlySpan<char> text)
    {
        List<PrivateSpan>? found = null;
        if (text.IndexOfAny('\\', '/') >= 0)
        {
            AddPaths(DrivePath(), text, ref found);
            AddPaths(SharePath(), text, ref found);
            AddPaths(RootedPath(), text, ref found);
            if (_folders is not null)
            {
                AddPaths(_folders, text, ref found);
            }
            if (_home is not null)
            {
                Add(_home, text, ref found);
            }
        }
        if (text.Contains('@'))
        {
            Add(Email(), text, ref found);
        }
        if (_names is not null)
        {
            Add(_names, text, ref found);
        }
        return found is null ? [] : Merged(found);
    }

    /// <summary><paramref name="text"/> with a <see cref="Mask"/> for each private part, for what Deventry doesn't draw itself.</summary>
    public string Hide(string text)
    {
        var spans = Find(text);
        if (spans.Count == 0)
        {
            return text;
        }
        var hidden = new StringBuilder(text.Length);
        var at = 0;
        foreach (var span in spans)
        {
            hidden.Append(text, at, span.Start - at).Append(Mask);
            at = span.End;
        }
        return hidden.Append(text, at, text.Length - at).ToString();
    }

    private static void Add(Regex pattern, ReadOnlySpan<char> text, ref List<PrivateSpan>? found)
    {
        foreach (var match in pattern.EnumerateMatches(text))
        {
            (found ??= []).Add(new PrivateSpan(match.Index, match.Length));
        }
    }

    /// <summary>Each match is how a path begins: what's private is that and the folders after it, up to the last name's separator.</summary>
    private static void AddPaths(Regex start, ReadOnlySpan<char> text, ref List<PrivateSpan>? found)
    {
        foreach (var match in start.EnumerateMatches(text))
        {
            var name = match.Index + match.Length;
            // In quotes, the path runs to the closing one, spaces and all.
            var quote = match.Index > 0 && text[match.Index - 1] is '"' or '\'' or '`' ? text[match.Index - 1] : '\0';
            while (AfterFolder(text, name, quote) is { } next)
            {
                name = next;
            }
            var end = name;
            // The separator before the last name stays, so what's left still reads as a path.
            if (name < text.Length && !char.IsWhiteSpace(text[name]))
            {
                while (end > match.Index && text[end - 1] is '\\' or '/')
                {
                    end--;
                }
            }
            if (end > match.Index)
            {
                (found ??= []).Add(new PrivateSpan(match.Index, end - match.Index));
            }
        }
    }

    /// <summary>Where the name after the folder at <paramref name="at"/> starts; null when what's there is the path's last name.</summary>
    /// <param name="quote">The quote the path is in, or <c>\0</c>.</param>
    private static int? AfterFolder(ReadOnlySpan<char> text, int at, char quote)
    {
        var quoted = quote != '\0';
        var spaces = 0;
        for (var i = at; i < text.Length && i - at <= MaxNameLength; i++)
        {
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            switch (text[i])
            {
                // A space escaped for a shell is part of the name.
                case '\\' when next == ' ':
                    i++;
                    break;
                // Words before a slash are more often prose than a folder's name; before a backslash, the other way round.
                case '/' when spaces > 0 && !quoted && !ReadsAsFolder(text[at..i]):
                    return null;
                case '\\' or '/':
                    var end = i + 1;
                    while (end < text.Length && text[end] is '\\' or '/')
                    {
                        end++;
                    }
                    return end;
                case ' ' when ++spaces > MaxSpacesInName && !quoted:
                    return null;
                case '\'' when quote == '\'':
                    return null;
                case ',' or ';' or '.' or '\'' or ')' when next == ' ' && !quoted && !IsOpen(text[at..i], text[i]):
                    return null;
                case ':' or '*' or '?' or '"' or '<' or '>' or '|' or '`' or (< ' '):
                    return null;
            }
        }
        return null;
    }

    /// <summary>
    /// A name with spaces in it reads as a folder's, as <i>Program Files (x86)</i> and <i>Application Support</i> do, rather
    /// than as a file and the words after it (<c>a.cs and/or</c>): each word after the first starts as a title's do, and none
    /// before the last ends as a file's name does.
    /// </summary>
    private static bool ReadsAsFolder(ReadOnlySpan<char> name)
    {
        while (name.IndexOf(' ') is >= 0 and var space)
        {
            var word = name[..space];
            name = name[(space + 1)..];
            if (name.IsEmpty || !(char.IsUpper(name[0]) || char.IsDigit(name[0]) || name[0] is '(' or '&' or '-')
                || (word.LastIndexOf('.') is >= 0 and var dot && dot + 1 < word.Length && char.IsAsciiLetter(word[dot + 1])))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>)</c> closes a bracket the name opened, as <i>Games (old) 2</i>'s does.</summary>
    private static bool IsOpen(ReadOnlySpan<char> name, char close) => close == ')' && name.Contains('(');

    private static List<PrivateSpan> Merged(List<PrivateSpan> spans)
    {
        spans.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.Length.CompareTo(a.Length));
        var merged = new List<PrivateSpan> { spans[0] };
        foreach (var span in spans)
        {
            var last = merged[^1];
            if (span.Start > last.End)
            {
                merged.Add(span);
            }
            else if (span.End > last.End)
            {
                merged[^1] = new PrivateSpan(last.Start, span.End - last.Start);
            }
        }
        return merged;
    }

    private static bool IsDrive(string segment) => segment.Length == 2 && segment[1] == ':' && char.IsAsciiLetter(segment[0]);

    /// <summary>A folder's names, its drive first: <c>D:</c>, <c>Games</c>. Null for none.</summary>
    private static string[]? Segments(string? folder) =>
        folder?.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } segments ? segments : null;

    /// <summary>
    /// Any of <paramref name="folders"/>, the longest that fits, as any program may write it: either separator, doubled in
    /// JSON, and its drive as Git Bash and WSL have it. Those on one drive or under one root share their start, and a run of
    /// slashes is one start, so a long output with many slashes isn't tried against every folder at each.
    /// </summary>
    private static string FoldersPattern(IEnumerable<string[]> folders)
    {
        var roots = folders.GroupBy(s => s[0], StringComparer.OrdinalIgnoreCase).Select(root =>
        {
            var start = IsDrive(root.Key) ? $"(?:(?<![\\w.]){root.Key}|(?<![\\w.\\\\/])/(?:mnt/)?{root.Key[0]})" : $"(?<![\\w.\\\\/])[\\\\/]+{Regex.Escape(root.Key)}";
            var rest = root.OrderByDescending(s => s.Length).Select(s => string.Concat(s.Skip(1).Select(n => $"[\\\\/]+{Regex.Escape(n)}")))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            return $"{start}(?:{string.Join('|', rest)})";
        });
        return $"(?:{string.Join('|', roots)})";
    }

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary><c>C:\</c>, <c>C:/</c> and JSON's <c>C:\\</c>; not the end of a word, as <c>https://</c> has.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Za-z]:[\\/]+(?=[^\s\\/])")]
    private static partial Regex DrivePath();

    /// <summary><c>\\server\share</c>.</summary>
    [GeneratedRegex(@"(?<![\\/\w:])\\\\(?=[\w$-]{2})[\w.$-]+\\+(?=[^\s\\/])")]
    private static partial Regex SharePath();

    /// <summary>
    /// A path from the root on macOS, Linux, Git Bash (<c>/c/Users</c>) or WSL, by the folders people's own are in, so a
    /// route such as <c>/api/users</c> or a command such as <c>/review</c> isn't one; and one from <c>~/</c>.
    /// </summary>
    [GeneratedRegex(@"(?:(?<=file://)|(?<![\w.~/\\*)\]}-]))(?:/(?:Users|home|root|Volumes|mnt|media|private|opt|srv|var|tmp|workspaces?|[A-Za-z](?=/[\w.]))/+|~/+)(?=[^\s/])")]
    private static partial Regex RootedPath();

    /// <summary>An email address; not a version (<c>pkg@1.2.3</c>) nor a git remote (<c>git@github.com</c>).</summary>
    [GeneratedRegex(@"(?<![\w.+-])(?!git@)[\w.+-]+@(?!\d+\.\d)[\w-]+(?:\.[\w-]+)*\.[A-Za-z]{2,}")]
    private static partial Regex Email();
}
