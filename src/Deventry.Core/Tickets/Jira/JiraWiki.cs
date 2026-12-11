using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Deventry.Core.Tickets.Jira;

/// <summary>
/// Jira's wiki markup, Jira Data Center's text (DESIGN.md §18, "Tickets"): a description or comment as Markdown, for the
/// Tickets tab and for Claude, and a comment's document (<see cref="JiraDocument.FromMarkdown"/>) as wiki markup for
/// Jira. Headings, lists, tables, quotes, panels, code, links, images and the common marks; what Markdown can't say (an
/// attachment behind the sign-in, a color) is said in words or left out. Nothing it's given makes it throw.
/// </summary>
public static partial class JiraWiki
{
    // ---- To Markdown -------------------------------------------------------------------------------------------------

    /// <summary>Wiki markup as Markdown; empty for none.</summary>
    public static string ToMarkdown(string wiki) => string.Join('\n', new Reader().Convert(wiki)).Trim('\n');

    /// <summary>
    /// One conversion: code, quotes and panels are taken out first, each a line of its own that stands for its Markdown,
    /// so what's in a code block isn't read as markup and a quote's text is converted as text is.
    /// </summary>
    private sealed class Reader
    {
        private readonly List<List<string>> _blocks = [];

        public List<string> Convert(string wiki)
        {
            var text = wiki.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            text = CodeMacro().Replace(text, m => Keep(JiraDocument.Fenced(m.Groups["body"].Value, CodeLanguage(m.Groups["params"].Value))));
            text = NoFormatMacro().Replace(text, m => Keep(JiraDocument.Fenced(m.Groups["body"].Value, null)));
            text = QuoteMacro().Replace(text, m => Keep(Quoted(Convert(m.Groups["body"].Value))));
            text = PanelMacro().Replace(text, m => Keep(Panel(m.Groups["name"].Value, m.Groups["params"].Value, Convert(m.Groups["body"].Value))));
            return Lines(text);
        }

        private string Keep(List<string> markdown)
        {
            _blocks.Add(markdown);
            return $"\n\u0001{_blocks.Count - 1}\u0001\n";
        }

        private List<string> Lines(string text)
        {
            var output = new List<string>();
            var last = Kind.None;
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].TrimEnd();
                if (KeptBlock().Match(line) is { Success: true } kept)
                {
                    Gap();
                    output.AddRange(_blocks[int.Parse(kept.Groups[1].Value, CultureInfo.InvariantCulture)]);
                    last = Kind.Block;
                    continue;
                }
                if (line.Trim().Length == 0)
                {
                    last = last == Kind.None ? Kind.None : Kind.Blank;
                    continue;
                }
                if (WikiHeading().Match(line) is { Success: true } heading)
                {
                    Gap();
                    output.Add($"{new string('#', heading.Groups[1].Value[0] - '0')} {Inline(heading.Groups[2].Value.Trim())}");
                    last = Kind.Block;
                    continue;
                }
                if (BlockQuote().Match(line) is { Success: true } quote)
                {
                    Gap();
                    output.Add("> " + Inline(quote.Groups[1].Value.Trim()));
                    last = Kind.Block;
                    continue;
                }
                if (WikiRule().IsMatch(line))
                {
                    Gap();
                    output.Add("---");
                    last = Kind.Block;
                    continue;
                }
                if (WikiListItem().Match(line) is { Success: true } item)
                {
                    if (last != Kind.List)
                    {
                        Gap();
                    }
                    output.Add(ListLine(item.Groups[1].Value, Inline(item.Groups[2].Value.Trim())));
                    last = Kind.List;
                    continue;
                }
                if (line.TrimStart().StartsWith('|'))
                {
                    var rows = new List<string>();
                    for (; i < lines.Length && lines[i].TrimStart().StartsWith('|'); i++)
                    {
                        rows.Add(lines[i].Trim());
                    }
                    i--;
                    Gap();
                    output.AddRange(Table(rows));
                    last = Kind.Block;
                    continue;
                }
                // Text: a line of its own in wiki markup is a line break in its paragraph.
                if (last == Kind.Text)
                {
                    output[^1] += "  ";
                }
                else
                {
                    Gap();
                }
                output.AddRange(JiraDocument.EscapeLineStarts([Inline(line.Trim())]));
                last = Kind.Text;
            }
            return output;

            void Gap()
            {
                if (output.Count > 0 && output[^1].Length > 0)
                {
                    output.Add("");
                }
            }
        }

        private enum Kind
        {
            None,
            Blank,
            Text,
            List,
            Block,
        }
    }

    /// <summary>
    /// A list item at its depth: <c>*</c>, <c>#</c> and <c>-</c> for each level, the last saying which kind; indented
    /// under its parents' markers.
    /// </summary>
    private static string ListLine(string markers, string text)
    {
        var indent = string.Concat(markers[..^1].Select(m => m == '#' ? "   " : "  "));
        return $"{indent}{(markers[^1] == '#' ? "1." : "-")} {text}";
    }

    private static List<string> Quoted(List<string> lines) => [.. lines.Select(l => l.Length == 0 ? ">" : "> " + l)];

    /// <summary>A panel (or note, info, tip, warning) as a quote, under its title or its kind.</summary>
    private static List<string> Panel(string name, string parameters, List<string> body)
    {
        var title = Parameters(parameters).FirstOrDefault(p => p.Key == "title").Value;
        title ??= name == "panel" ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name);
        return Quoted(title is { Length: > 0 } ? [$"**{JiraDocument.Escape(title)}**", .. body.Count > 0 ? new[] { "" } : [], .. body] : body);
    }

    /// <summary>A code block's language: <c>{code:java}</c>, or <c>{code:language=java|title=x}</c>.</summary>
    private static string? CodeLanguage(string parameters)
    {
        var all = Parameters(parameters);
        return all.FirstOrDefault(p => p.Key == "language").Value ?? all.FirstOrDefault(p => p.Value is null).Key;
    }

    /// <summary>A macro's parameters after its colon: <c>title=x|java</c>, each a key with its value, or a word alone.</summary>
    private static List<KeyValuePair<string, string?>> Parameters(string parameters) =>
        [.. parameters.TrimStart(':').Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2) is [var key, var value] ? new KeyValuePair<string, string?>(key.Trim(), value.Trim()) : new KeyValuePair<string, string?>(p, null))];

    /// <summary>Wiki rows (<c>||head||</c>, <c>|cell|</c>) as a Markdown table, whose first row is its header.</summary>
    private static List<string> Table(List<string> rows)
    {
        var cells = rows.Select(Cells).Where(r => r.Count > 0).ToList();
        if (cells.Count == 0)
        {
            return [];
        }
        var width = cells.Max(r => r.Count);
        var lines = new List<string> { Row(cells[0]), "|" + string.Concat(Enumerable.Repeat(" --- |", width)) };
        lines.AddRange(cells.Skip(1).Select(Row));
        return lines;

        string Row(List<string> row) => "| " + string.Join(" | ", row.Concat(Enumerable.Repeat("", width - row.Count))) + " |";
    }

    /// <summary>A row's cells, split at its bars but not those in a link (<c>[text|address]</c>) or code.</summary>
    private static List<string> Cells(string row)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var depth = 0;
        var started = false;
        for (var i = 0; i < row.Length; i++)
        {
            var c = row[i];
            if (c == '\\' && i + 1 < row.Length)
            {
                cell.Append(c).Append(row[++i]);
                continue;
            }
            if (c is '[' or '{')
            {
                depth++;
            }
            else if (c is ']' or '}' && depth > 0)
            {
                depth--;
            }
            if (c == '|' && depth == 0)
            {
                if (started)
                {
                    cells.Add(cell.ToString());
                }
                cell.Clear();
                started = true;
                while (i + 1 < row.Length && row[i + 1] == '|')
                {
                    i++;
                }
                continue;
            }
            cell.Append(c);
        }
        if (cell.ToString().Trim().Length > 0)
        {
            cells.Add(cell.ToString());
        }
        return [.. cells.Select(c => Inline(c.Trim()).Replace("\n", " ", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal))];
    }

    /// <summary>
    /// A line's marks as Markdown's. Code, links and images are kept aside first, as are the marks' own characters once
    /// they're found, so what's left can be escaped for Markdown and then given them back.
    /// </summary>
    private static string Inline(string text)
    {
        var kept = new List<string>();
        text = Monospace().Replace(text, m => Keep(JiraDocument.CodeSpan(m.Groups[1].Value)));
        text = WikiLink().Replace(text, m => Keep(Link(m.Groups[1].Value)));
        text = WikiImage().Replace(text, m => Keep(Image(m.Groups[1].Value)));
        text = Color().Replace(text, "");
        text = text.Replace(@"\\", Keep("  \n"), StringComparison.Ordinal);
        text = Bold().Replace(text, m => Keep("**") + m.Groups[1].Value + Keep("**"));
        text = Italic().Replace(text, m => Keep("*") + m.Groups[1].Value + Keep("*"));
        text = Strike().Replace(text, m => Keep("~~") + m.Groups[1].Value + Keep("~~"));
        text = Citation().Replace(text, m => Keep("*") + m.Groups[1].Value + Keep("*"));
        text = Underline().Replace(text, "$1");
        text = WikiEscape().Replace(text, "$1");
        text = JiraDocument.Escape(text);
        return KeptMark().Replace(text, m => kept[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)]);

        string Keep(string markdown)
        {
            kept.Add(markdown);
            return $"\u0002{kept.Count - 1}\u0002";
        }
    }

    /// <summary>
    /// <c>[text|address]</c>, <c>[address]</c>, a mention (<c>[~kim]</c>) or an attachment (<c>[^log.txt]</c>); text
    /// in brackets that isn't one stays as it's written.
    /// </summary>
    private static string Link(string body)
    {
        if (body.StartsWith('~'))
        {
            var who = body[1..];
            return JiraDocument.Escape("@" + (who.StartsWith("accountid:", StringComparison.OrdinalIgnoreCase) || who.Length == 0 ? "someone" : who));
        }
        if (body.StartsWith('^'))
        {
            return $"*(attachment: {JiraDocument.Escape(body[1..])})*";
        }
        var parts = body.Split('|');
        var url = (parts.Length > 1 ? parts[1] : parts[0]).Trim();
        if (!IsWebAddress(url))
        {
            return JiraDocument.Escape($"[{body}]");
        }
        var label = parts.Length > 1 && parts[0].Trim().Length > 0 ? Inline(parts[0].Trim()) : JiraDocument.Escape(url);
        return $"[{label}]({(url.Any(c => c is ' ' or '(' or ')') ? $"<{url}>" : url)})";
    }

    /// <summary>An image: one on the web, which waits for <b>Load image</b>, or one attached in Jira, by its name.</summary>
    private static string Image(string target) =>
        IsWebAddress(target) ? $"![]({target})" : $"*(attachment: {JiraDocument.Escape(target)})*";

    private static bool IsWebAddress(string text) =>
        text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);

    // ---- From a document ---------------------------------------------------------------------------------------------

    /// <summary>A document (as <see cref="JiraDocument.FromMarkdown"/> makes one) as wiki markup.</summary>
    public static string FromDocument(JsonNode? document) => string.Join('\n', WikiBlocks(JiraDocument.Obj(document, "content"))).Trim('\n');

    private static List<string> WikiBlocks(JsonNode? content)
    {
        var lines = new List<string>();
        foreach (var node in JiraDocument.Children(content))
        {
            var block = WikiBlock(node);
            if (block.Count == 0)
            {
                continue;
            }
            if (lines.Count > 0)
            {
                lines.Add("");
            }
            lines.AddRange(block);
        }
        return lines;
    }

    private static List<string> WikiBlock(JsonObject node)
    {
        var content = JiraDocument.Obj(node, "content");
        switch (JiraDocument.Type(node))
        {
            case "paragraph":
                return [.. WikiStartEscaped(WikiInline(content, inList: false)).Split('\n')];
            case "heading":
                var level = JiraDocument.Obj(JiraDocument.Obj(node, "attrs"), "level") is JsonValue value && value.TryGetValue<int>(out var n) ? Math.Clamp(n, 1, 6) : 1;
                return [$"h{level}. {WikiInline(content, inList: true)}"];
            case "bulletList":
            case "orderedList":
                return WikiList(node, "");
            case "codeBlock":
                var language = JiraDocument.Str(JiraDocument.Obj(node, "attrs"), "language");
                var code = string.Concat(JiraDocument.Children(content).Select(t => JiraDocument.Str(t, "text")));
                return [language is { Length: > 0 } ? $"{{code:{language}}}" : "{code}", .. code.Split('\n'), "{code}"];
            case "blockquote":
                return ["{quote}", .. WikiBlocks(content), "{quote}"];
            case "rule":
                return ["----"];
            default:
                return WikiBlocks(content);
        }
    }

    /// <summary>A list: each item's paragraphs on its marker's line, its lists under it a level deeper.</summary>
    private static List<string> WikiList(JsonObject list, string parents)
    {
        var markers = parents + (JiraDocument.Type(list) == "orderedList" ? "#" : "*");
        var lines = new List<string>();
        foreach (var item in JiraDocument.Children(JiraDocument.Obj(list, "content")))
        {
            var text = new List<string>();
            var nested = new List<string>();
            foreach (var child in JiraDocument.Children(JiraDocument.Obj(item, "content")))
            {
                switch (JiraDocument.Type(child))
                {
                    case "bulletList":
                    case "orderedList":
                        nested.AddRange(WikiList(child, markers));
                        break;
                    case "paragraph":
                        text.Add(WikiInline(JiraDocument.Obj(child, "content"), inList: true));
                        break;
                    default:
                        // A code block or quote in an item: after it, as the list can't hold it.
                        nested.AddRange(WikiBlock(child));
                        break;
                }
            }
            lines.Add($"{markers} {string.Join(@" \\ ", text.Where(t => t.Length > 0))}".TrimEnd());
            lines.AddRange(nested);
        }
        return lines;
    }

    /// <param name="inList">A line break is <c>\\</c>, as a new line would end the item.</param>
    private static string WikiInline(JsonNode? content, bool inList)
    {
        var text = new StringBuilder();
        foreach (var node in JiraDocument.Children(content))
        {
            switch (JiraDocument.Type(node))
            {
                case "text":
                    text.Append(WikiMarked(JiraDocument.Str(node, "text") ?? "", JiraDocument.Obj(node, "marks")));
                    break;
                case "hardBreak":
                    text.Append(inList ? @" \\ " : "\n");
                    break;
                default:
                    text.Append(WikiInline(JiraDocument.Obj(node, "content"), inList));
                    break;
            }
        }
        return text.ToString();
    }

    private static string WikiMarked(string text, JsonNode? marks)
    {
        var core = text.Trim();
        if (core.Length == 0)
        {
            return text;
        }
        var lead = text[..(text.Length - text.TrimStart().Length)];
        var trail = text[text.TrimEnd().Length..];
        var types = JiraDocument.Children(marks).Select(m => (Type: JiraDocument.Type(m), Attrs: JiraDocument.Obj(m, "attrs"))).ToList();
        core = WikiEscaped(core);
        if (types.Any(m => m.Type == "code"))
        {
            core = $"{{{{{core}}}}}";
        }
        if (types.Any(m => m.Type == "strike"))
        {
            core = $"-{core}-";
        }
        if (types.Any(m => m.Type == "em"))
        {
            core = $"_{core}_";
        }
        if (types.Any(m => m.Type == "strong"))
        {
            core = $"*{core}*";
        }
        if (types.FirstOrDefault(m => m.Type == "link").Attrs is { } link && JiraDocument.Str(link, "href") is { Length: > 0 } href)
        {
            core = core == WikiEscaped(href) ? $"[{href}]" : $"[{core}|{href}]";
        }
        return lead + core + trail;
    }

    /// <summary>
    /// Text as wiki markup shows it as it is: the characters of bold, italics, macros, links and tables escaped. The rarer
    /// marks (<c>-strike-</c>, <c>+underline+</c>) need a word wrapped in them, which prose seldom has, so they're left.
    /// </summary>
    private static string WikiEscaped(string text)
    {
        var escaped = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (c is '\\' or '*' or '_' or '{' or '}' or '[' or ']' or '|')
            {
                escaped.Append('\\');
            }
            escaped.Append(c);
        }
        return escaped.ToString();
    }

    /// <summary>A paragraph's lines, with what would start a heading, quote, list or rule at the start of one escaped.</summary>
    private static string WikiStartEscaped(string text) =>
        string.Join('\n', text.Split('\n').Select(line => WikiBlockStart().IsMatch(line) ? "\\" + line : line));

    [GeneratedRegex(@"\{code(?<params>:[^}]*)?\}(?<body>.*?)\{code\}", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex CodeMacro();

    [GeneratedRegex(@"\{noformat(?::[^}]*)?\}(?<body>.*?)\{noformat\}", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex NoFormatMacro();

    [GeneratedRegex(@"\{quote\}(?<body>.*?)\{quote\}", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex QuoteMacro();

    [GeneratedRegex(@"\{(?<name>panel|info|note|tip|warning)(?<params>:[^}]*)?\}(?<body>.*?)\{\k<name>\}", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex PanelMacro();

    [GeneratedRegex("^\u0001(\\d+)\u0001$", RegexOptions.CultureInvariant)]
    private static partial Regex KeptBlock();

    [GeneratedRegex("\u0002(\\d+)\u0002", RegexOptions.CultureInvariant)]
    private static partial Regex KeptMark();

    [GeneratedRegex(@"^\s*h([1-6])\.\s+(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex WikiHeading();

    [GeneratedRegex(@"^\s*bq\.\s+(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex BlockQuote();

    [GeneratedRegex(@"^\s*-{4,}\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex WikiRule();

    [GeneratedRegex(@"^\s*([*#]+|-)\s+(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex WikiListItem();

    [GeneratedRegex(@"^\s*(?:[*#-]+\s|h[1-6]\.\s|bq\.\s|-{4,}\s*$|\|)", RegexOptions.CultureInvariant)]
    private static partial Regex WikiBlockStart();

    [GeneratedRegex(@"\{\{(.+?)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Monospace();

    [GeneratedRegex(@"\[([^\[\]\n]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex WikiLink();

    [GeneratedRegex(@"!((?:https?://)?[^!\s|]+?\.[A-Za-z0-9]{2,5})(?:\|[^!\n]*)?!", RegexOptions.CultureInvariant)]
    private static partial Regex WikiImage();

    [GeneratedRegex(@"\{color(?::[^}]*)?\}", RegexOptions.CultureInvariant)]
    private static partial Regex Color();

    [GeneratedRegex(@"(?<![\w*\\])\*(?=\S)(.+?)(?<=\S)\*(?![\w*])", RegexOptions.CultureInvariant)]
    private static partial Regex Bold();

    [GeneratedRegex(@"(?<![\w_\\])_(?=\S)(.+?)(?<=\S)_(?![\w_])", RegexOptions.CultureInvariant)]
    private static partial Regex Italic();

    [GeneratedRegex(@"(?<![\w\-\\])-(?=[^\s\-])(.+?)(?<=[^\s\-])-(?![\w\-])", RegexOptions.CultureInvariant)]
    private static partial Regex Strike();

    [GeneratedRegex(@"\?\?(?=\S)(.+?)(?<=\S)\?\?", RegexOptions.CultureInvariant)]
    private static partial Regex Citation();

    [GeneratedRegex(@"(?<![\w+\\])\+(?=\S)(.+?)(?<=\S)\+(?![\w+])", RegexOptions.CultureInvariant)]
    private static partial Regex Underline();

    /// <summary>Wiki markup's own escapes: <c>\*</c> is a star.</summary>
    [GeneratedRegex(@"\\([*_\-+{}\[\]|!^~?#\\])", RegexOptions.CultureInvariant)]
    private static partial Regex WikiEscape();
}
