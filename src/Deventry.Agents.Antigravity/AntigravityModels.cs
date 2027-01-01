using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Antigravity's models as Deventry lists them. A session names them twice: its <c>model</c> option by their own ids
/// (<c>gemini-4-neon</c>), which is what setting one takes, and <c>availableModels</c> with a level at the end of each
/// (<c>gemini-4-neon-high</c>), which says what levels each has.
/// </summary>
internal static class AntigravityModels
{
    /// <summary>The levels <c>agy</c> has, lowest first, as they're listed.</summary>
    private static readonly string[] Levels = ["minimal", "low", "medium", "high", "xhigh", "max"];

    /// <summary>The session's <c>model</c> option, an ACP config option, or null without one.</summary>
    public static JsonObject? OptionIn(JsonObject started) => Option(started, "model");

    private static JsonObject? Option(JsonObject started, string id) =>
        started.GetArray("configOptions")?.OfType<JsonObject>().FirstOrDefault(o => o.GetString("id") == id);

    /// <param name="values">The <c>model</c> option's values.</param>
    /// <param name="defaultModel">The model a new session starts on; null for a loaded one, which doesn't say.</param>
    public static IReadOnlyList<ModelInfo> FromSession(JsonObject started, IEnumerable<JsonObject> values, string? defaultModel)
    {
        var levelled = (started.GetObject("models")?.GetArray("availableModels")?.OfType<JsonObject>() ?? [])
            .Select(m => m.GetString("modelId")).OfType<string>().ToArray();
        return [.. values
            .Where(v => v.GetString("value") is { Length: > 0 })
            .Select(v =>
            {
                var id = v.GetString("value")!;
                var efforts = Levels.Where(level => levelled.Contains($"{id}-{level}", StringComparer.Ordinal)).ToArray();
                return new ModelInfo(id, null, v.GetString("name") ?? id, v.GetString("description"), efforts.Length > 0, efforts) { IsDefault = id == defaultModel };
            })
            .DistinctBy(m => m.Value, StringComparer.Ordinal)];
    }

    /// <summary>What Settings keeps when Antigravity offers its models again: a loaded session doesn't say which one is the default.</summary>
    public static IReadOnlyList<ModelInfo> Merge(IReadOnlyList<ModelInfo> known, IReadOnlyList<ModelInfo> offered)
    {
        var before = offered.Any(m => m.IsDefault) ? null : known.FirstOrDefault(m => m.IsDefault)?.Value;
        return [.. offered.Select(model => model with
        {
            IsDefault = model.IsDefault || model.Value == before,
            DefaultEffort = model.DefaultEffort ?? known.FirstOrDefault(m => m.Value == model.Value)?.DefaultEffort,
        })];
    }
}
