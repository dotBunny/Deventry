using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Agents.Grok;

/// <summary>
/// Grok's models as Deventry lists them: a session's <c>models.availableModels</c>, whose ids are what <c>model</c>, the
/// config option, takes. Which levels of reasoning a model takes is only said for the model the session is on, as its
/// <c>reasoning_effort</c> option's values, so the session fills those in as it learns them.
/// </summary>
internal static class GrokModels
{
    /// <summary>ACP's <c>availableModels</c>, each model once. <paramref name="defaultModel"/> is the one a new session starts on.</summary>
    public static IReadOnlyList<ModelInfo> FromSession(JsonObject? models, string? defaultModel) =>
        [.. (models?.GetArray("availableModels")?.OfType<JsonObject>() ?? [])
            .Select(model =>
            {
                var id = model.GetString("modelId") ?? model.GetString("id") ?? "";
                return new ModelInfo(id, null, model.GetString("name") is { Length: > 0 } name ? name : id, model.GetString("description"), false, [])
                {
                    IsDefault = id == defaultModel,
                };
            })
            .Where(model => model.Value.Length > 0)
            .DistinctBy(model => model.Value, StringComparer.Ordinal)];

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
