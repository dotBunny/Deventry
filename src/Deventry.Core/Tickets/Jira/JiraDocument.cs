using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Deventry.Core.Tickets.Jira;

/// <summary>
/// Atlassian Document Format, Jira Cloud's text (DESIGN.md §18, "Tickets"): a description or comment as Markdown, for the
/// Tickets tab and for Claude, and a comment written in Markdown as a document for Jira. What Markdown can't say (a
/// panel's color, a status lozenge, an attachment behind the sign-in) is said in words. A node it doesn't know gives its
/// text, and nothing it's given makes it throw.
/// </summary>
public static partial class JiraDocument
{
    // ---- To Markdown -------------------------------------------------------------------------------------------------

    /// <summary>A document as Markdown; empty for none.</summary>
    public static string ToMarkdown(JsonNode? document) => string.Join('\n', Blocks(Obj(document, "content"), tight: false)).Trim('\n');

    /// <param name="tight">A list item's: no blank line before a list in it, so it stays the item's.</param>
    private static List<string> Blocks(JsonNode? content, bool tight)
    {
        var lines = new List<string>();
        foreach (var node in Children(content))
        {
            var block = Block(node);
            if (block.All(line => line.Trim().Length == 0))
            {
                continue;
            }
            if (lines.Count > 0 && !(tight && Type(node) is "bulletList" or "orderedList" or "taskList"))
            {
                lines.Add("");
            }
            lines.AddRange(block);
        }
        return lines;
    }

    private static List<string> Block(JsonObject node)
    {
        var content = Obj(node, "content");
        var attrs = Obj(node, "attrs");
        switch (Type(node))
        {
            case "paragraph":
                return EscapeLineStarts(Lines(Inline(content)));
            case "heading":
                var heading = Inline(content).Replace("  \n", " ", StringComparison.Ordinal).Replace('\n', ' ').Trim();
                return heading.Length == 0 ? [] : [$"{new string('#', (int)Math.Clamp(Number(Obj(attrs, "level")) ?? 1, 1, 6))} {heading}"];
            case "bulletList":
                return [.. Children(content).SelectMany(item => UnderMarker("- ", Blocks(Obj(item, "content"), tight: true)))];
            case "orderedList":
                var number = Number(Obj(attrs, "order")) ?? 1;
                return [.. Children(content).SelectMany(item => UnderMarker($"{number++}. ", Blocks(Obj(item, "content"), tight: true)))];
            case "taskList":
                // A task's content is its text, not blocks.
                return [.. Children(content).SelectMany(item => UnderMarker(Str(Obj(item, "attrs"), "state") == "DONE" ? "- [x] " : "- [ ] ", Lines(Inline(Obj(item, "content")))))];
            case "decisionList":
                return [.. Children(content).SelectMany(item => UnderMarker("- ", Lines(Inline(Obj(item, "content")))))];
            case "blockquote":
                return Quoted(Blocks(content, tight: false));
            case "panel":
                var panel = Blocks(content, tight: false);
                if (PanelWord(Str(attrs, "panelType")) is { } word)
                {
                    panel.Insert(0, $"**{word}**");
                }
                return Quoted(panel);
            case "codeBlock":
                return Fenced(string.Concat(Children(content).Select(t => Str(t, "text"))), Str(attrs, "language"));
            case "rule":
                return ["---"];
            case "table":
                return Table(node);
            case "mediaSingle":
            case "mediaGroup":
                // Each on a paragraph of its own.
                return [.. Children(content)
                    .Select(child => Type(child) == "caption" ? EscapeLineStarts(Lines(Inline(Obj(child, "content")))).FirstOrDefault() ?? "" : Media(child))
                    .Where(line => line.Length > 0)
                    .SelectMany((line, index) => index == 0 ? [line] : new[] { "", line })];
            case "expand":
            case "nestedExpand":
                var expand = Blocks(content, tight: false);
                if (Str(attrs, "title") is { Length: > 0 } title)
                {
                    expand.InsertRange(0, [$"**{Escape(title)}**", ""]);
                }
                return expand;
            case "blockCard":
            case "embedCard":
                return Str(attrs, "url") is { Length: > 0 } url ? [Link(url, url)] : [];
            default:
                if (IsInline(node))
                {
                    var text = new StringBuilder();
                    InlineNode(node, text);
                    return EscapeLineStarts(Lines(text.ToString()));
                }
                return Children(content).Any(IsInline) ? EscapeLineStarts(Lines(Inline(content))) : Blocks(content, tight: false);
        }
    }

    private static string? PanelWord(string? type) => type switch
    {
        "info" => "Info",
        "note" => "Note",
        "warning" => "Warning",
        "error" => "Error",
        "success" => "Success",
        "tip" => "Tip",
        _ => null,
    };

    /// <summary>Lines under a list's marker: the first after it, the rest indented to its text.</summary>
    private static IEnumerable<string> UnderMarker(string marker, List<string> body)
    {
        if (body.Count == 0)
        {
            yield return marker.TrimEnd();
            yield break;
        }
        var indent = new string(' ', marker.Length);
        for (var i = 0; i < body.Count; i++)
        {
            yield return i == 0 ? marker + body[i] : body[i].Length == 0 ? "" : indent + body[i];
        }
    }

    private static List<string> Quoted(List<string> lines) => [.. lines.Select(l => l.Length == 0 ? ">" : "> " + l)];

    /// <summary>A fenced code block: three backticks, or tildes when the code has backticks.</summary>
    internal static List<string> Fenced(string code, string? language)
    {
        var fence = code.Contains("```", StringComparison.Ordinal) ? "~~~" : "```";
        return [fence + (language ?? "").Trim(), .. code.Trim('\n').Split('\n'), fence];
    }

    private static List<string> Table(JsonObject table)
    {
        var rows = Children(Obj(table, "content"))
            .Select(row => Children(Obj(row, "content")).Select(cell => Cell(Obj(cell, "content"))).ToList())
            .Where(row => row.Count > 0)
            .ToList();
        if (rows.Count == 0)
        {
            return [];
        }
        var width = rows.Max(r => r.Count);
        // Markdown's table needs a header: the first row is it.
        var lines = new List<string> { Row(rows[0]), "|" + string.Concat(Enumerable.Repeat(" --- |", width)) };
        lines.AddRange(rows.Skip(1).Select(Row));
        return lines;

        string Row(List<string> cells) => "| " + string.Join(" | ", cells.Concat(Enumerable.Repeat("", width - cells.Count))) + " |";
    }

    /// <summary>A table cell's blocks on one line.</summary>
    private static string Cell(JsonNode? content) =>
        string.Join(" ", Blocks(content, tight: false).Select(l => l.Trim()).Where(l => l.Length > 0)).Replace("|", "\\|", StringComparison.Ordinal);

    /// <summary>
    /// An image or file: one on the web as an image, which waits for <b>Load image</b>; one attached in Jira, which only
    /// the signed-in account can read, by its name.
    /// </summary>
    private static string Media(JsonObject media)
    {
        var attrs = Obj(media, "attrs");
        var name = Str(attrs, "alt") is { Length: > 0 } alt ? alt : Str(attrs, "name");
        if (Str(attrs, "type") == "external" && Str(attrs, "url") is { Length: > 0 } url)
        {
            return $"![{Escape(name ?? "")}]({Destination(url)})";
        }
        return name is { Length: > 0 } ? $"*(attachment: {Escape(name)})*" : "*(an attachment)*";
    }

    private static string Inline(JsonNode? content)
    {
        var text = new StringBuilder();
        foreach (var node in Children(content))
        {
            InlineNode(node, text);
        }
        return text.ToString();
    }

    private static void InlineNode(JsonObject node, StringBuilder text)
    {
        var attrs = Obj(node, "attrs");
        switch (Type(node))
        {
            case "text":
                text.Append(Marked(Str(node, "text") ?? "", Obj(node, "marks")));
                break;
            case "hardBreak":
                text.Append("  \n");
                break;
            case "mention":
                var who = Str(attrs, "text") is { Length: > 0 } said ? said : "someone";
                text.Append(Escape(who.StartsWith('@') ? who : "@" + who));
                break;
            case "emoji":
                text.Append(Str(attrs, "text") is { Length: > 0 } emoji ? emoji : Str(attrs, "shortName") ?? "");
                break;
            case "inlineCard":
                if (Str(attrs, "url") is { Length: > 0 } url)
                {
                    text.Append(Link(url, url));
                }
                break;
            case "date":
                if (Number(Obj(attrs, "timestamp")) is { } ms)
                {
                    text.Append(DateTimeOffset.FromUnixTimeMilliseconds(ms).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                }
                break;
            case "status":
                if (Str(attrs, "text") is { Length: > 0 } status)
                {
                    text.Append($"**{Escape(status)}**");
                }
                break;
            case "mediaInline":
                text.Append(Media(node));
                break;
            case "placeholder":
                break;
            default:
                if (Obj(node, "content") is JsonArray content)
                {
                    text.Append(Inline(content));
                }
                else if (Str(node, "text") is { Length: > 0 } words)
                {
                    text.Append(Escape(words));
                }
                break;
        }
    }

    private static bool IsInline(JsonObject node) =>
        Type(node) is "text" or "hardBreak" or "mention" or "emoji" or "inlineCard" or "date" or "status" or "mediaInline" or "placeholder";

    /// <summary>A text node's text with its marks; the spaces at its ends outside them, where Markdown needs them.</summary>
    private static string Marked(string text, JsonNode? marks)
    {
        var core = text.Trim();
        if (core.Length == 0)
        {
            return text;
        }
        var lead = text[..(text.Length - text.TrimStart().Length)];
        var trail = text[text.TrimEnd().Length..];
        var types = Children(marks).Select(m => (Type: Type(m), Attrs: Obj(m, "attrs"))).ToList();
        core = types.Any(m => m.Type == "code") ? CodeSpan(core) : Escape(core);
        if (types.Any(m => m.Type == "strike"))
        {
            core = $"~~{core}~~";
        }
        if (types.Any(m => m.Type == "em"))
        {
            core = $"*{core}*";
        }
        if (types.Any(m => m.Type == "strong"))
        {
            core = $"**{core}**";
        }
        if (types.FirstOrDefault(m => m.Type == "link").Attrs is { } link && Str(link, "href") is { Length: > 0 } href)
        {
            core = $"[{core}]({Destination(href)})";
        }
        return lead + core + trail;
    }

    private static string Link(string text, string url) => $"[{Escape(text)}]({Destination(url)})";

    /// <summary>A link's address, in angle brackets when it has spaces or parentheses.</summary>
    private static string Destination(string url) =>
        url.Any(c => c is ' ' or '(' or ')') ? $"<{url.Replace(">", "%3E", StringComparison.Ordinal)}>" : url;

    /// <summary>Code in backticks, one more than its longest run of them.</summary>
    internal static string CodeSpan(string code)
    {
        var longest = 0;
        for (var i = 0; i < code.Length;)
        {
            var run = 0;
            while (i < code.Length && code[i] == '`')
            {
                run++;
                i++;
            }
            longest = Math.Max(longest, run);
            if (run == 0)
            {
                i++;
            }
        }
        var ticks = new string('`', longest + 1);
        var pad = code.StartsWith('`') || code.EndsWith('`') ? " " : "";
        return $"{ticks}{pad}{code}{pad}{ticks}";
    }

    /// <summary>
    /// Text as Markdown shows it as it is: the characters of its marks and links escaped, and <c>_</c> only where it
    /// could start or end emphasis, so <c>snake_case</c> stays as it's written.
    /// </summary>
    public static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var escape = c switch
            {
                '\\' or '`' or '*' or '[' or ']' or '<' or '~' => true,
                '_' => !(i > 0 && char.IsLetterOrDigit(text[i - 1]) && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1])),
                _ => false,
            };
            if (escape)
            {
                escaped.Append('\\');
            }
            escaped.Append(c);
        }
        return escaped.ToString();
    }

    /// <summary>A paragraph's lines, with what would start a heading, quote or list at the start of one escaped.</summary>
    internal static List<string> EscapeLineStarts(List<string> lines) =>
        [.. lines.Select(line => Underline().IsMatch(line) ? "\\" + line : OrderedStart().Replace(BlockStart().Replace(line, @"$1\$2"), @"$1$2\$3"))];

    private static List<string> Lines(string text) => [.. text.Split('\n')];

    // ---- From Markdown -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Markdown as a document: paragraphs, headings, lists, quotes, code blocks and rules, with bold, italics,
    /// strikethrough, code and links. A line break is kept as one, as a comment box's reader expects.
    /// </summary>
    public static JsonObject FromMarkdown(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        return new JsonObject { ["type"] = "doc", ["version"] = 1, ["content"] = ParseBlocks(lines, inQuote: false) };
    }

    private static JsonArray ParseBlocks(IReadOnlyList<string> lines, bool inQuote)
    {
        var blocks = new JsonArray();
        var i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (line.Trim().Length == 0)
            {
                i++;
                continue;
            }
            if (Fence().Match(line) is { Success: true } fence)
            {
                var marker = fence.Groups["fence"].Value;
                var code = new List<string>();
                for (i++; i < lines.Count && !lines[i].TrimStart().StartsWith(marker, StringComparison.Ordinal); i++)
                {
                    code.Add(lines[i]);
                }
                i++;
                blocks.Add(CodeBlock(string.Join('\n', code), fence.Groups["language"].Value));
                continue;
            }
            if (Heading().Match(line) is { Success: true } heading)
            {
                var text = ParseInline(heading.Groups["text"].Value.Trim());
                blocks.Add(inQuote
                    ? Node("paragraph", text)
                    : new JsonObject { ["type"] = "heading", ["attrs"] = new JsonObject { ["level"] = heading.Groups["marks"].Length }, ["content"] = text });
                i++;
                continue;
            }
            if (Rule().IsMatch(line))
            {
                blocks.Add(new JsonObject { ["type"] = "rule" });
                i++;
                continue;
            }
            if (line.TrimStart().StartsWith('>'))
            {
                var quoted = new List<string>();
                for (; i < lines.Count && lines[i].TrimStart().StartsWith('>'); i++)
                {
                    var rest = lines[i].TrimStart()[1..];
                    quoted.Add(rest.StartsWith(' ') ? rest[1..] : rest);
                }
                blocks.Add(Node("blockquote", ParseBlocks(quoted, inQuote: true)));
                continue;
            }
            if (ListItem().IsMatch(line))
            {
                blocks.Add(ParseList(lines, ref i));
                continue;
            }
            var paragraph = new List<string>();
            for (; i < lines.Count && lines[i].Trim().Length > 0 && (paragraph.Count == 0 || !StartsBlock(lines[i])); i++)
            {
                paragraph.Add(lines[i].Trim().TrimEnd('\\').TrimEnd());
            }
            blocks.Add(Paragraph(paragraph));
        }
        return blocks;
    }

    private static bool StartsBlock(string line) =>
        Fence().IsMatch(line) || Heading().IsMatch(line) || Rule().IsMatch(line) || line.TrimStart().StartsWith('>') || ListItem().IsMatch(line);

    /// <summary>A list from its first item: its items at the same indent, each with what's indented under it.</summary>
    private static JsonObject ParseList(IReadOnlyList<string> lines, ref int i)
    {
        var first = ListItem().Match(lines[i]);
        var indent = Indent(first.Groups["indent"].Value);
        var ordered = char.IsAsciiDigit(first.Groups["marker"].Value[0]);
        var list = new JsonObject { ["type"] = ordered ? "orderedList" : "bulletList" };
        if (ordered && int.TryParse(first.Groups["marker"].Value[..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var start) && start != 1)
        {
            list["attrs"] = new JsonObject { ["order"] = start };
        }
        var items = new JsonArray();
        while (i < lines.Count)
        {
            if (lines[i].Trim().Length == 0)
            {
                // A blank line between items keeps the list; one before anything else ends it.
                var next = i;
                while (next < lines.Count && lines[next].Trim().Length == 0)
                {
                    next++;
                }
                if (next < lines.Count && ListItem().Match(lines[next]) is { Success: true } after && Indent(after.Groups["indent"].Value) == indent)
                {
                    i = next;
                    continue;
                }
                break;
            }
            var item = ListItem().Match(lines[i]);
            if (!item.Success || Indent(item.Groups["indent"].Value) != indent || char.IsAsciiDigit(item.Groups["marker"].Value[0]) != ordered)
            {
                break;
            }
            var contentIndent = indent + item.Groups["marker"].Length + 1;
            var body = new List<string> { item.Groups["text"].Value };
            for (i++; i < lines.Count; i++)
            {
                var next = lines[i];
                if (next.Trim().Length == 0)
                {
                    if (i + 1 < lines.Count && lines[i + 1].Trim().Length > 0 && Indent(lines[i + 1]) > indent)
                    {
                        body.Add("");
                        continue;
                    }
                    break;
                }
                if (Indent(next) > indent)
                {
                    body.Add(Dedent(next, contentIndent));
                    continue;
                }
                if (StartsBlock(next))
                {
                    break;
                }
                // A lazy continuation of the item's paragraph.
                body.Add(next.Trim());
            }
            var content = ParseBlocks(body, inQuote: false);
            if (content.Count == 0 || content[0] is not JsonObject { } head || Type(head) != "paragraph")
            {
                content.Insert(0, Paragraph([]));
            }
            items.Add(Node("listItem", content));
        }
        list["content"] = items;
        return list;
    }

    private static int Indent(string line)
    {
        var width = 0;
        foreach (var c in line)
        {
            if (c == ' ')
            {
                width++;
            }
            else if (c == '\t')
            {
                width += 4;
            }
            else
            {
                break;
            }
        }
        return width;
    }

    private static string Dedent(string line, int width)
    {
        var i = 0;
        for (var removed = 0; i < line.Length && removed < width && line[i] is ' ' or '\t'; i++)
        {
            removed += line[i] == '\t' ? 4 : 1;
        }
        return line[i..];
    }

    private static JsonObject Paragraph(IReadOnlyList<string> lines)
    {
        var content = new JsonArray();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                content.Add(new JsonObject { ["type"] = "hardBreak" });
            }
            foreach (var node in ParseInline(lines[i]).ToArray())
            {
                content.Add(node!.DeepClone());
            }
        }
        return content.Count == 0 ? new JsonObject { ["type"] = "paragraph" } : Node("paragraph", content);
    }

    private static JsonObject CodeBlock(string code, string language)
    {
        var block = new JsonObject { ["type"] = "codeBlock" };
        if (language.Trim() is { Length: > 0 } named)
        {
            block["attrs"] = new JsonObject { ["language"] = named };
        }
        block["content"] = code.Length == 0 ? new JsonArray() : new JsonArray(new JsonObject { ["type"] = "text", ["text"] = code });
        return block;
    }

    private static JsonObject Node(string type, JsonArray content) => new() { ["type"] = type, ["content"] = content };

    /// <summary>The marks a text node has while it's being read.</summary>
    private readonly record struct Marks(bool Strong = false, bool Em = false, bool Strike = false, bool Code = false, string? Link = null);

    private static JsonArray ParseInline(string text)
    {
        var output = new JsonArray();
        ParseInline(text, default, output);
        return output;
    }

    private static void ParseInline(string text, Marks marks, JsonArray output)
    {
        var plain = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && text[i + 1] < 128 && (char.IsPunctuation(text[i + 1]) || char.IsSymbol(text[i + 1])))
            {
                plain.Append(text[i + 1]);
                i += 2;
                continue;
            }
            if (c == '`')
            {
                var run = 0;
                while (i + run < text.Length && text[i + run] == '`')
                {
                    run++;
                }
                var close = text.IndexOf(new string('`', run), i + run, StringComparison.Ordinal);
                if (close < 0)
                {
                    plain.Append(text, i, run);
                    i += run;
                    continue;
                }
                var code = text[(i + run)..close];
                Flush();
                Add(code.Length > 2 && code.StartsWith(' ') && code.EndsWith(' ') ? code[1..^1] : code, marks with { Code = true });
                i = close + run;
                continue;
            }
            if (c == '!' && i + 1 < text.Length && text[i + 1] == '[' && LinkAt(text, i + 1) is { } image)
            {
                Flush();
                Add(image.Text.Length > 0 ? image.Text : image.Url, marks with { Link = image.Url });
                i = image.End;
                continue;
            }
            if (c == '[' && LinkAt(text, i) is { } link)
            {
                Flush();
                ParseInline(link.Text, marks with { Link = link.Url }, output);
                i = link.End;
                continue;
            }
            if (c == '<' && Autolink().Match(text, i) is { Success: true } autolink && autolink.Index == i)
            {
                Flush();
                Add(autolink.Groups["url"].Value, marks with { Link = autolink.Groups["url"].Value });
                i += autolink.Length;
                continue;
            }
            if (c is 'h' or 'H' && marks.Link is null && (i == 0 || !char.IsLetterOrDigit(text[i - 1]))
                && BareUrl().Match(text, i) is { Success: true } bare && bare.Index == i)
            {
                var url = bare.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', '\'', '"');
                Flush();
                Add(url, marks with { Link = url });
                i += url.Length;
                continue;
            }
            if ((Delimited(text, i, "**") ?? Delimited(text, i, "__")) is { } strong)
            {
                Flush();
                ParseInline(strong.Inner, marks with { Strong = true }, output);
                i = strong.End;
                continue;
            }
            if (Delimited(text, i, "~~") is { } strike)
            {
                Flush();
                ParseInline(strike.Inner, marks with { Strike = true }, output);
                i = strike.End;
                continue;
            }
            if (c is '*' or '_' && Delimited(text, i, c.ToString()) is { } em)
            {
                Flush();
                ParseInline(em.Inner, marks with { Em = true }, output);
                i = em.End;
                continue;
            }
            plain.Append(c);
            i++;
        }
        Flush();

        void Flush()
        {
            if (plain.Length > 0)
            {
                Add(plain.ToString(), marks);
                plain.Clear();
            }
        }

        void Add(string words, Marks with)
        {
            if (words.Length > 0)
            {
                output.Add(TextNode(words, with));
            }
        }
    }

    /// <summary>
    /// Text between <paramref name="delimiter"/>s from <paramref name="i"/>: not starting or ending with a space, an
    /// underscore not inside a word, and a single one not taken from a double. Null when it isn't.
    /// </summary>
    private static (string Inner, int End)? Delimited(string text, int i, string delimiter)
    {
        var length = delimiter.Length;
        if (string.CompareOrdinal(text, i, delimiter, 0, length) != 0)
        {
            return null;
        }
        var start = i + length;
        if (start >= text.Length || char.IsWhiteSpace(text[start]) || (delimiter[0] == '_' && i > 0 && char.IsLetterOrDigit(text[i - 1])))
        {
            return null;
        }
        for (var j = start + 1; j <= text.Length - length; j++)
        {
            if (string.CompareOrdinal(text, j, delimiter, 0, length) != 0 || text[j - 1] == '\\' || char.IsWhiteSpace(text[j - 1]))
            {
                continue;
            }
            if (length == 1 && j + 1 < text.Length && text[j + 1] == delimiter[0])
            {
                j++;
                continue;
            }
            if (delimiter[0] == '_' && j + length < text.Length && char.IsLetterOrDigit(text[j + length]))
            {
                continue;
            }
            return (text[start..j], j + length);
        }
        return null;
    }

    /// <summary><c>[text](address)</c> from the bracket at <paramref name="i"/>; null when it isn't one.</summary>
    private static (string Text, string Url, int End)? LinkAt(string text, int i)
    {
        var close = Matching(text, i, '[', ']');
        if (close < 0 || close + 1 >= text.Length || text[close + 1] != '(')
        {
            return null;
        }
        var end = Matching(text, close + 1, '(', ')');
        if (end < 0)
        {
            return null;
        }
        var destination = text[(close + 2)..end].Trim();
        var url = destination.StartsWith('<') && destination.IndexOf('>') is var angle and > 0
            ? destination[1..angle]
            : destination.Split(' ', 2)[0];
        return url.Length == 0 ? null : (text[(i + 1)..close], url, end + 1);
    }

    /// <summary>Where the bracket opened at <paramref name="i"/> closes, past escaped and nested ones; -1 when it doesn't.</summary>
    private static int Matching(string text, int i, char open, char close)
    {
        var depth = 0;
        for (var j = i; j < text.Length; j++)
        {
            if (text[j] == '\\')
            {
                j++;
            }
            else if (text[j] == open)
            {
                depth++;
            }
            else if (text[j] == close && --depth == 0)
            {
                return j;
            }
        }
        return -1;
    }

    private static JsonObject TextNode(string text, Marks marks)
    {
        var node = new JsonObject { ["type"] = "text", ["text"] = text };
        var list = new JsonArray();
        // Code takes no other mark but a link.
        if (marks.Code)
        {
            list.Add(new JsonObject { ["type"] = "code" });
        }
        else
        {
            if (marks.Strong)
            {
                list.Add(new JsonObject { ["type"] = "strong" });
            }
            if (marks.Em)
            {
                list.Add(new JsonObject { ["type"] = "em" });
            }
            if (marks.Strike)
            {
                list.Add(new JsonObject { ["type"] = "strike" });
            }
        }
        if (marks.Link is { } href)
        {
            list.Add(new JsonObject { ["type"] = "link", ["attrs"] = new JsonObject { ["href"] = href } });
        }
        if (list.Count > 0)
        {
            node["marks"] = list;
        }
        return node;
    }

    // ---- Reading its nodes -------------------------------------------------------------------------------------------

    internal static IEnumerable<JsonObject> Children(JsonNode? content) => content is JsonArray items ? items.OfType<JsonObject>() : [];

    internal static string? Type(JsonNode? node) => Str(node, "type");

    internal static JsonNode? Obj(JsonNode? node, string name) => node is JsonObject obj ? obj[name] : null;

    internal static string? Str(JsonNode? node, string name) =>
        Obj(node, name) is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>
    /// A number, or a number written as a string (a date's timestamp): read as an <c>int</c> too, which a value made
    /// rather than parsed (as <see cref="FromMarkdown"/>'s heading levels are) is only read as.
    /// </summary>
    private static long? Number(JsonNode? node) => node is JsonValue value
        ? value.TryGetValue<long>(out var n) ? n
        : value.TryGetValue<int>(out var small) ? small
        : value.TryGetValue<string>(out var text) && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed
        : null
        : null;

    [GeneratedRegex(@"^(\s*)(#{1,6}|>|[-+])(?=\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex BlockStart();

    [GeneratedRegex(@"^(\s*)(\d{1,9})([.)])(?=\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex OrderedStart();

    /// <summary>A line of <c>=</c> or <c>-</c>, which would make the line before it a heading.</summary>
    [GeneratedRegex(@"^\s*(=+|-+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Underline();

    [GeneratedRegex(@"^\s{0,3}(?<fence>`{3,}|~{3,})\s*(?<language>[^`\s]*)", RegexOptions.CultureInvariant)]
    private static partial Regex Fence();

    [GeneratedRegex(@"^\s{0,3}(?<marks>#{1,6})(?:\s+(?<text>.*?))?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s{0,3}(?:(?:\*\s*){3,}|(?:-\s*){3,}|(?:_\s*){3,})$", RegexOptions.CultureInvariant)]
    private static partial Regex Rule();

    [GeneratedRegex(@"^(?<indent>[ \t]*)(?<marker>[-*+]|\d{1,9}[.)])(?:[ \t]+(?<text>.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex ListItem();

    [GeneratedRegex(@"\G<(?<url>(?:https?|mailto):[^\s<>]+)>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Autolink();

    [GeneratedRegex(@"\Ghttps?://[^\s<>]+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex BareUrl();
}
