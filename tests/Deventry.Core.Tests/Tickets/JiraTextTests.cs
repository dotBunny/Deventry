using System.Text.Json.Nodes;
using Deventry.Core.Tickets.Jira;

namespace Deventry.Core.Tests.Tickets;

/// <summary>
/// Jira's text (DESIGN.md §18, "Tickets"): Jira Cloud's Atlassian Document Format and Jira Data Center's wiki markup as
/// Markdown for the Tickets tab, and a comment written in Markdown as each.
/// </summary>
public sealed class JiraTextTests
{
    private static JsonObject Doc(params JsonNode[] content) => new() { ["type"] = "doc", ["version"] = 1, ["content"] = new JsonArray(content) };

    private static JsonObject Node(string type, params JsonNode[] content) => new() { ["type"] = type, ["content"] = new JsonArray(content) };

    private static JsonObject Text(string text, params string[] marks)
    {
        var node = new JsonObject { ["type"] = "text", ["text"] = text };
        if (marks.Length > 0)
        {
            node["marks"] = new JsonArray([.. marks.Select(m => (JsonNode)new JsonObject { ["type"] = m })]);
        }
        return node;
    }

    private static JsonObject Linked(string text, string href) => new()
    {
        ["type"] = "text",
        ["text"] = text,
        ["marks"] = new JsonArray(new JsonObject { ["type"] = "link", ["attrs"] = new JsonObject { ["href"] = href } }),
    };

    private static JsonObject With(JsonObject node, JsonObject attrs)
    {
        node["attrs"] = attrs;
        return node;
    }

    private static string Lines(params string[] lines) => string.Join('\n', lines);

    // ---- Atlassian Document Format to Markdown --------------------------------------------------------------------------

    [Fact]
    public void A_documents_marks_links_and_breaks_are_Markdowns()
    {
        var doc = Doc(Node("paragraph",
            Text("The rope "), Text("drops", "strong"), Text(" the "), Text("player", "em"), Text(" in "), Text("PIE", "code"), Text(", "),
            Text("not", "strike"), Text(" always. See "), Linked("the log", "https://logs.example/1"), new JsonObject { ["type"] = "hardBreak" }, Text("Thanks.")));

        Assert.Equal(Lines("The rope **drops** the *player* in `PIE`, ~~not~~ always. See [the log](https://logs.example/1)  ", "Thanks."),
            JiraDocument.ToMarkdown(doc));
    }

    [Fact]
    public void Headings_lists_code_quotes_and_rules_are_Markdowns_blocks()
    {
        var doc = Doc(
            With(Node("heading", Text("Steps")), new JsonObject { ["level"] = 2 }),
            Node("orderedList",
                Node("listItem", Node("paragraph", Text("Open Test_Slopes.")),
                    Node("bulletList", Node("listItem", Node("paragraph", Text("The ramp at the back."))))),
                Node("listItem", Node("paragraph", Text("Fire the hook.")))),
            With(Node("codeBlock", Text("LogTemp: Rope detached\nLogTemp: Player fell")), new JsonObject { ["language"] = "log" }),
            Node("blockquote", Node("paragraph", Text("Not on 5.3."))),
            new JsonObject { ["type"] = "rule" });

        Assert.Equal(Lines(
            "## Steps",
            "",
            "1. Open Test_Slopes.",
            "   - The ramp at the back.",
            "2. Fire the hook.",
            "",
            "```log",
            "LogTemp: Rope detached",
            "LogTemp: Player fell",
            "```",
            "",
            "> Not on 5.3.",
            "",
            "---"), JiraDocument.ToMarkdown(doc));
    }

    [Fact]
    public void Mentions_emoji_cards_statuses_dates_and_tasks_are_said_in_words()
    {
        var doc = Doc(
            Node("paragraph",
                With(new JsonObject { ["type"] = "mention" }, new JsonObject { ["id"] = "5b10", ["text"] = "@Kim Lee" }), Text(" "),
                With(new JsonObject { ["type"] = "emoji" }, new JsonObject { ["shortName"] = ":tada:", ["text"] = "🎉" }), Text(" "),
                With(new JsonObject { ["type"] = "status" }, new JsonObject { ["text"] = "BLOCKED", ["color"] = "red" }), Text(" since "),
                With(new JsonObject { ["type"] = "date" }, new JsonObject { ["timestamp"] = "1794787200000" }), Text(": "),
                With(new JsonObject { ["type"] = "inlineCard" }, new JsonObject { ["url"] = "https://studio.atlassian.net/browse/SF-1" })),
            Node("taskList",
                With(Node("taskItem", Text("Repro")), new JsonObject { ["state"] = "DONE" }),
                With(Node("taskItem", Text("Fix")), new JsonObject { ["state"] = "TODO" })));

        Assert.Equal(Lines(
            "@Kim Lee 🎉 **BLOCKED** since 2026-11-16: [https://studio.atlassian.net/browse/SF-1](https://studio.atlassian.net/browse/SF-1)",
            "",
            "- [x] Repro",
            "- [ ] Fix"), JiraDocument.ToMarkdown(doc));
    }

    [Fact]
    public void An_attachment_is_named_and_an_image_on_the_web_waits_to_be_loaded()
    {
        var doc = Doc(
            Node("mediaSingle", With(new JsonObject { ["type"] = "media" }, new JsonObject { ["type"] = "file", ["id"] = "abc", ["alt"] = "slope.png" })),
            Node("mediaGroup",
                With(new JsonObject { ["type"] = "media" }, new JsonObject { ["type"] = "file", ["id"] = "def" }),
                With(new JsonObject { ["type"] = "media" }, new JsonObject { ["type"] = "external", ["url"] = "https://img.example/a b.png" })));

        Assert.Equal(Lines("*(attachment: slope.png)*", "", "*(an attachment)*", "", "![](<https://img.example/a b.png>)"), JiraDocument.ToMarkdown(doc));
    }

    [Fact]
    public void A_table_and_a_panel_are_Markdowns_table_and_a_quote()
    {
        var doc = Doc(
            Node("table",
                Node("tableRow", Node("tableHeader", Node("paragraph", Text("Build"))), Node("tableHeader", Node("paragraph", Text("Result")))),
                Node("tableRow", Node("tableCell", Node("paragraph", Text("5.4.2"))), Node("tableCell", Node("paragraph", Text("a|b"))))),
            With(Node("panel", Node("paragraph", Text("Back up your saves."))), new JsonObject { ["panelType"] = "warning" }));

        Assert.Equal(Lines(
            "| Build | Result |",
            "| --- | --- |",
            "| 5.4.2 | a\\|b |",
            "",
            "> **Warning**",
            "> Back up your saves."), JiraDocument.ToMarkdown(doc));
    }

    [Fact]
    public void Text_that_Markdown_would_read_as_its_own_is_escaped_but_a_snake_case_name_isnt()
    {
        var doc = Doc(Node("paragraph", Text("1. Use *args and [brackets] in snake_case_name, or _this_ and <tags>.")),
            Node("paragraph", Text("# not a heading")));

        Assert.Equal(Lines(@"1\. Use \*args and \[brackets\] in snake_case_name, or \_this\_ and \<tags>.", "", @"\# not a heading"),
            JiraDocument.ToMarkdown(doc));
    }

    [Fact]
    public void What_it_doesnt_know_gives_its_text_and_nothing_throws()
    {
        var doc = Doc(Node("someNewBlock", Node("paragraph", Text("Kept."))), Node("weirdInline", Text("Also kept.")),
            new JsonObject { ["type"] = "paragraph", ["content"] = "not a list" }, Text("A text at the top."));

        Assert.Equal(Lines("Kept.", "", "Also kept.", "", "A text at the top."), JiraDocument.ToMarkdown(doc));
        Assert.Equal("", JiraDocument.ToMarkdown(null));
        Assert.Equal("", JiraDocument.ToMarkdown(JsonValue.Create("text")));
    }

    // ---- Markdown to Atlassian Document Format --------------------------------------------------------------------------

    [Fact]
    public void A_comments_Markdown_is_a_document_with_its_marks()
    {
        var doc = JiraDocument.FromMarkdown("**Fixed** in `main`, see [the PR](https://git.example/pr/1) or https://git.example/2.\nThanks _kim_ ~~maybe~~ snake_case");

        var paragraph = Assert.Single(doc["content"]!.AsArray())!;
        Assert.Equal("doc", (string)doc["type"]!);
        Assert.Equal(1, (int)doc["version"]!);
        Assert.Equal("paragraph", (string)paragraph["type"]!);
        var nodes = paragraph["content"]!.AsArray().Select(n => (Type: (string)n!["type"]!, Text: (string?)n["text"],
            Marks: string.Join(",", (n["marks"]?.AsArray() ?? []).Select(m => (string)m!["type"]! + (m["attrs"]?["href"] is { } href ? "=" + href : ""))))).ToList();
        Assert.Equal([
            ("text", "Fixed", "strong"),
            ("text", " in ", ""),
            ("text", "main", "code"),
            ("text", ", see ", ""),
            ("text", "the PR", "link=https://git.example/pr/1"),
            ("text", " or ", ""),
            ("text", "https://git.example/2", "link=https://git.example/2"),
            ("text", ".", ""),
            ("hardBreak", null, ""),
            ("text", "Thanks ", ""),
            ("text", "kim", "em"),
            ("text", " ", ""),
            ("text", "maybe", "strike"),
            ("text", " snake_case", ""),
        ], nodes);
    }

    [Fact]
    public void Markdowns_blocks_go_there_and_back()
    {
        var markdown = Lines(
            "## Steps",
            "",
            "1. Open Test_Slopes.",
            "   - The ramp at the back.",
            "2. Fire the hook.",
            "",
            "```log",
            "LogTemp: Rope *detached*",
            "```",
            "",
            "> Not on 5.3.",
            "",
            "---",
            "",
            "Done \\*really\\*.");

        Assert.Equal(markdown, JiraDocument.ToMarkdown(JiraDocument.FromMarkdown(markdown)));
    }

    [Fact]
    public void A_list_numbered_from_elsewhere_keeps_its_start_and_a_loose_list_stays_one()
    {
        var doc = JiraDocument.FromMarkdown(Lines("3. Three", "", "4. Four", "", "After"));

        var list = doc["content"]![0]!;
        Assert.Equal("orderedList", (string)list["type"]!);
        Assert.Equal(3, (int)list["attrs"]!["order"]!);
        Assert.Equal(2, list["content"]!.AsArray().Count);
        Assert.Equal("paragraph", (string)doc["content"]![1]!["type"]!);
    }

    // ---- Wiki markup to Markdown ----------------------------------------------------------------------------------------

    [Fact]
    public void Wiki_marks_links_and_mentions_are_Markdowns()
    {
        Assert.Equal(
            "**Fixed** in `main` by @kim, *see* [the PR](https://git.example/pr/1) and ~~not~~ [https://x.example](https://x.example), " +
            "*(attachment: log.txt)*, snake_case and well-known 2026-11-12",
            JiraWiki.ToMarkdown("*Fixed* in {{main}} by [~kim], _see_ [the PR|https://git.example/pr/1] and -not- [https://x.example], " +
                "[^log.txt], snake_case and well-known 2026-11-12"));
    }

    [Fact]
    public void Wiki_blocks_are_Markdowns()
    {
        var wiki = Lines(
            "h2. Steps",
            "# Open Test_Slopes.",
            "#* The ramp at the back.",
            "# Fire the hook.",
            "",
            "{code:java}",
            "rope.detach(*all*);",
            "{code}",
            "{noformat}raw [text]{noformat}",
            "bq. Not on 5.3.",
            "{quote}",
            "Quoted *bold*",
            "{quote}",
            "{panel:title=Note|borderStyle=solid}",
            "Back up your saves.",
            "{panel}",
            "----",
            "||Build||Result||",
            "|5.4.2|[log|https://l.example/1]|",
            "First line",
            "second line {color:red}red{color}",
            "",
            "1. not a list",
            "!screenshot.png|thumbnail! and !https://img.example/a.png!");

        Assert.Equal(Lines(
            "## Steps",
            "",
            "1. Open Test_Slopes.",
            "   - The ramp at the back.",
            "1. Fire the hook.",
            "",
            "```java",
            "rope.detach(*all*);",
            "```",
            "",
            "```",
            "raw [text]",
            "```",
            "",
            "> Not on 5.3.",
            "",
            "> Quoted **bold**",
            "",
            "> **Note**",
            ">",
            "> Back up your saves.",
            "",
            "---",
            "",
            "| Build | Result |",
            "| --- | --- |",
            "| 5.4.2 | [log](https://l.example/1) |",
            "",
            "First line  ",
            "second line red",
            "",
            @"1\. not a list  ",
            "*(attachment: screenshot.png)* and ![](https://img.example/a.png)"), JiraWiki.ToMarkdown(wiki));
    }

    [Fact]
    public void Wiki_escapes_and_Markdowns_own_characters_show_as_written()
    {
        Assert.Equal(@"a \* b, \[not a link\], \<b>, 2 \* 3", JiraWiki.ToMarkdown(@"a \* b, [not a link], <b>, 2 * 3"));
        Assert.Equal("", JiraWiki.ToMarkdown(""));
    }

    // ---- A document as wiki markup --------------------------------------------------------------------------------------

    [Fact]
    public void A_comment_written_in_Markdown_is_wiki_markup_for_Data_Center()
    {
        var doc = JiraDocument.FromMarkdown(Lines(
            "## Done",
            "**Fixed** in `main`, see [the PR](https://git.example/pr/1).",
            "Line two with a * star and snake_case.",
            "",
            "- one",
            "  - two",
            "1. three",
            "",
            "```cs",
            "var x = 1;",
            "```",
            "",
            "> quoted",
            "",
            "- starts with a dash"));

        Assert.Equal(Lines(
            "h2. Done",
            "",
            "*Fixed* in {{main}}, see [the PR|https://git.example/pr/1].",
            @"Line two with a \* star and snake\_case.",
            "",
            "* one",
            "** two",
            "",
            "# three",
            "",
            "{code:cs}",
            "var x = 1;",
            "{code}",
            "",
            "{quote}",
            "quoted",
            "{quote}",
            "",
            "* starts with a dash"), JiraWiki.FromDocument(doc));
    }
}
