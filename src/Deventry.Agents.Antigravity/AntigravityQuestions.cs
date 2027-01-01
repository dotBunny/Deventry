using System.Text.Json.Nodes;
using Deventry.Core.Protocol;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Antigravity's questions (<c>ask_question</c>), which come as an ACP form (<c>elicitation/create</c>) about that call: a
/// field for each question, <c>q1</c> and on, with its text as the title and its options numbered, and one for an answer in
/// the user's own words, <c>q1_other</c>. A question card shows them, and answers by each question's text (DESIGN.md §18,
/// "Google Antigravity CLI, a fourth agent").
/// </summary>
internal sealed class AntigravityQuestions
{
    /// <param name="Options">Each option's value in the form, and what it says.</param>
    private sealed record Question(string Id, string Text, bool TakesSeveral, IReadOnlyList<(string Value, string Label)> Options);

    private const string OtherSuffix = "_other";

    private readonly IReadOnlyList<Question> _questions;

    private AntigravityQuestions(string toolCallId, IReadOnlyList<Question> questions)
    {
        ToolCallId = toolCallId;
        _questions = questions;
    }

    public string ToolCallId { get; }

    /// <summary>The questions in a form; null for one that isn't about a call of Antigravity's or has other fields, such as an MCP server's.</summary>
    public static AntigravityQuestions? From(JsonObject parameters)
    {
        if (parameters.GetString("toolCallId") is not { } callId || parameters.GetObject("requestedSchema")?.GetObject("properties") is not { Count: > 0 } fields)
        {
            return null;
        }
        var questions = new List<Question>();
        foreach (var (name, field) in fields)
        {
            var id = name.EndsWith(OtherSuffix, StringComparison.Ordinal) ? name[..^OtherSuffix.Length] : name;
            if (id.Length < 2 || id[0] != 'q' || id.AsSpan(1).ContainsAnyExceptInRange('0', '9') || field is not JsonObject definition)
            {
                return null;
            }
            if (id.Length != name.Length)
            {
                continue;
            }
            var several = definition.GetString("type") == "array";
            var options = several ? definition.GetObject("items")?.GetArray("anyOf") : definition.GetArray("oneOf");
            questions.Add(new Question(id, definition.GetString("title") ?? "", several,
                [.. (options?.OfType<JsonObject>() ?? []).Select(o => (o.GetString("const") ?? "", o.GetString("title") ?? o.GetString("const") ?? ""))]));
        }
        return questions.Count == 0 ? null : new AntigravityQuestions(callId, questions);
    }

    /// <summary>The questions as a question card reads them.</summary>
    public IEnumerable<JsonObject> ForCard() => _questions.Select(q => new JsonObject
    {
        ["id"] = q.Id,
        ["question"] = q.Text,
        ["multiSelect"] = q.TakesSeveral,
        ["options"] = new JsonArray([.. q.Options.Select(o => (JsonNode)new JsonObject { ["label"] = o.Label })]),
    });

    /// <summary>
    /// The card's answers as the form's. The card gives the options chosen in their order and then the user's own words, all
    /// joined with commas, which an option can have too: so each is taken from the front as it's found.
    /// </summary>
    public JsonObject Answer(JsonObject byText)
    {
        var content = new JsonObject();
        foreach (var question in _questions)
        {
            if (byText.GetString(question.Text) is not { Length: > 0 } rest)
            {
                continue;
            }
            var chosen = new List<string>();
            foreach (var (value, label) in question.Options)
            {
                if (rest == label)
                {
                    rest = "";
                }
                else if (question.TakesSeveral && rest.StartsWith(label + Separator, StringComparison.Ordinal))
                {
                    rest = rest[(label.Length + Separator.Length)..];
                }
                else
                {
                    continue;
                }
                chosen.Add(value);
            }
            if (question.TakesSeveral && chosen.Count > 0)
            {
                content[question.Id] = new JsonArray([.. chosen.Select(c => (JsonNode)c)]);
            }
            else if (chosen.Count > 0)
            {
                content[question.Id] = chosen[0];
            }
            if (rest.Length > 0)
            {
                // A question with no options has only its own field for words.
                content[question.Options.Count == 0 ? question.Id : question.Id + OtherSuffix] = rest;
            }
        }
        return content;
    }

    /// <summary>What the card puts between an answer's parts.</summary>
    private const string Separator = ", ";
}
