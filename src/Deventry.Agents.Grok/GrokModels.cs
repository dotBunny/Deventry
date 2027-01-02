using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Grok;

/// <summary>
/// Grok's models as Deventry lists them: a model state's <c>availableModels</c>, as a session answers with it and as
/// <c>_x.ai/models/list</c> does without one, whose ids are what <c>model</c>, the config option, takes. Each model's
/// <c>_meta</c> says whether it takes a level of reasoning and which (<c>supportsReasoningEffort</c>, <c>reasoningEfforts</c>),
/// and the session's own <c>reasoning_effort</c> option says them again for the model it's on.
/// </summary>
internal static class GrokModels
{
    /// <summary>The levels Grok's own menu has when a model takes an effort and lists none (its <c>legacy_session_effort_options</c>).</summary>
    private static readonly string[] BuiltInLevels = ["minimal", "low", "medium", "high", "xhigh"];

    /// <summary>ACP's <c>availableModels</c>, each model once. <paramref name="defaultModel"/> is the one a new session starts on.</summary>
    public static IReadOnlyList<ModelInfo> FromSession(JsonObject? models, string? defaultModel) =>
        [.. (models?.GetArray("availableModels")?.OfType<JsonObject>() ?? [])
            .Select(model => ModelFrom(model, defaultModel))
            .Where(model => model.Value.Length > 0)
            .DistinctBy(model => model.Value, StringComparer.Ordinal)];

    /// <summary>
    /// What <c>_x.ai/models/list</c> answers, as the JSON-RPC <c>result</c>: <c>{ "result": { "currentModelId", "availableModels" } }</c>,
    /// or an <c>error</c> in its place. Empty when it says none.
    /// </summary>
    public static IReadOnlyList<ModelInfo> FromList(JsonObject? answer)
    {
        var state = answer?.GetObject("result");
        return state is null ? [] : FromSession(state, state.GetString("currentModelId"));
    }

    private static ModelInfo ModelFrom(JsonObject model, string? defaultModel)
    {
        var id = model.GetString("modelId") ?? model.GetString("id") ?? "";
        var (takesEffort, levels, defaultEffort) = EffortsIn(model.GetObject("_meta"));
        return new ModelInfo(id, null, model.GetString("name") is { Length: > 0 } name ? name : id, model.GetString("description"), takesEffort, levels)
        {
            IsDefault = id == defaultModel,
            DefaultEffort = defaultEffort,
        };
    }

    /// <summary>
    /// A model's levels from its <c>_meta</c>: each one a bare string or an object with the <c>id</c> a session takes (its
    /// <c>value</c> when it has none), and the one it marks <c>default</c>.
    /// </summary>
    private static (bool TakesEffort, string[] Levels, string? Default) EffortsIn(JsonObject? meta)
    {
        if (meta?.GetBool("supportsReasoningEffort") != true)
        {
            return (false, [], null);
        }
        var offered = (meta.GetArray("reasoningEfforts")?.ToArray() ?? [])
            .Select(entry => entry switch
            {
                JsonValue value => (Level: value.TryGetValue<string>(out var level) ? level : null, IsDefault: false),
                JsonObject option => (Level: option.GetString("id") ?? option.GetString("value"), IsDefault: option.GetBool("default") == true),
                _ => (Level: (string?)null, IsDefault: false),
            })
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Level))
            .ToArray();
        var levels = offered.Select(entry => entry.Level!).Distinct(StringComparer.Ordinal).ToArray();
        return (true, levels.Length > 0 ? levels : BuiltInLevels, offered.FirstOrDefault(entry => entry.IsDefault).Level);
    }

    /// <summary>
    /// What Settings keeps when Grok offers its models again: a loaded session doesn't say which one is the default, and
    /// says the levels of the model it's on alone, so each keeps what an earlier offer said.
    /// </summary>
    public static IReadOnlyList<ModelInfo> Merge(IReadOnlyList<ModelInfo> known, IReadOnlyList<ModelInfo> offered)
    {
        var knownDefault = known.FirstOrDefault(m => m.IsDefault)?.Value;
        var offersDefault = offered.Any(m => m.IsDefault);
        return [.. offered.Select(model =>
        {
            var before = known.FirstOrDefault(m => m.Value == model.Value);
            if (before is null)
            {
                return model;
            }
            var keepsEfforts = model.SupportedEffortLevels.Count == 0 && before.SupportedEffortLevels.Count > 0;
            return model with
            {
                SupportsEffort = keepsEfforts || model.SupportsEffort,
                SupportedEffortLevels = keepsEfforts ? before.SupportedEffortLevels : model.SupportedEffortLevels,
                DefaultEffort = model.DefaultEffort ?? before.DefaultEffort,
                IsDefault = model.IsDefault || !offersDefault && model.Value == knownDefault,
            };
        })];
    }
}
