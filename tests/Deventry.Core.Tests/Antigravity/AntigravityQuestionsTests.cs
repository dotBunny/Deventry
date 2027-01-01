using System.Text.Json.Nodes;
using Deventry.Agents.Antigravity;
using Deventry.Core.Protocol;

namespace Deventry.Core.Tests.Antigravity;

/// <summary>Antigravity's questions, a form over ACP, as a question card's, and the card's answers as the form's.</summary>
public sealed class AntigravityQuestionsTests
{
    private const string Engine = "Which engine?", Platforms = "Which platforms?", Name = "What's it called?";

    /// <summary>A form as <c>agy</c> 1.6.7 asks its questions with: one choice, several, and one with no options.</summary>
    internal static JsonObject Form() => new()
    {
        ["toolCallId"] = "call-5",
        ["mode"] = "form",
        ["message"] = "Google Antigravity has questions",
        ["requestedSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["q1"] = new JsonObject { ["type"] = "string", ["title"] = Engine, ["oneOf"] = new JsonArray(Option("1", "Unreal"), Option("2", "Unity, or Godot")) },
                ["q1_other"] = new JsonObject { ["type"] = "string", ["title"] = "Other" },
                ["q2"] = new JsonObject { ["type"] = "array", ["title"] = Platforms, ["items"] = new JsonObject { ["anyOf"] = new JsonArray(Option("1", "Windows"), Option("2", "Linux, on a handheld"), Option("3", "macOS")) } },
                ["q2_other"] = new JsonObject { ["type"] = "string", ["title"] = "Other" },
                ["q3"] = new JsonObject { ["type"] = "string", ["title"] = Name },
            },
        },
    };

    private static JsonObject Option(string value, string title) => new() { ["const"] = value, ["title"] = title };

    [Fact]
    public void Its_fields_are_the_cards_questions()
    {
        var questions = AntigravityQuestions.From(Form())!;

        Assert.Equal("call-5", questions.ToolCallId);
        Assert.Equal([(Engine, false, "Unreal|Unity, or Godot"), (Platforms, true, "Windows|Linux, on a handheld|macOS"), (Name, false, "")],
            questions.ForCard().Select(q => (q.GetString("question"), q.GetBool("multiSelect") == true, string.Join('|', q.GetArray("options")!.Select(o => o!["label"]!.GetValue<string>())))));
    }

    [Theory]
    [InlineData(Engine, "Unity, or Godot", """{"q1":"2"}""")]
    [InlineData(Engine, "My own", """{"q1_other":"My own"}""")]
    [InlineData(Platforms, "Windows, Linux, on a handheld", """{"q2":["1","2"]}""")]
    [InlineData(Platforms, "Linux, on a handheld, macOS, and a console", """{"q2":["2","3"],"q2_other":"and a console"}""")]
    [InlineData(Platforms, "A console", """{"q2_other":"A console"}""")]
    [InlineData(Name, "Starfall", """{"q3":"Starfall"}""")]
    [InlineData(Name, "", "{}")]
    [InlineData("Another question", "Unreal", "{}")]
    public void An_answer_is_its_options_then_the_users_own_words(string question, string answer, string expected) =>
        Assert.Equal(expected, AntigravityQuestions.From(Form())!.Answer(new JsonObject { [question] = answer }).ToJsonString());

    [Fact]
    public void A_form_that_isnt_its_questions_is_left_to_be_a_form()
    {
        var servers = Form();
        servers.Remove("toolCallId");
        Assert.Null(AntigravityQuestions.From(servers));

        var other = Form();
        other["requestedSchema"]!["properties"]!["token"] = new JsonObject { ["type"] = "string" };
        Assert.Null(AntigravityQuestions.From(other));

        Assert.Null(AntigravityQuestions.From(new JsonObject { ["toolCallId"] = "call-5", ["requestedSchema"] = new JsonObject() }));
    }
}
