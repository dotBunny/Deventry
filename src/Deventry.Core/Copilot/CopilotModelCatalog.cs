using System.Globalization;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;
using Deventry.Core.Sessions;

namespace Deventry.Core.Copilot;

public static class CopilotModelCatalog
{
    public const string AutoName = "Auto (Fusion)";

    public static string DisplayName(string id, string? name) => id is "auto" or "fusion" ? AutoName : name ?? id;

    public const string AutoDescription = "Copilot Fusion chooses a model for each turn using your routing preference.";

    public static bool IsReasoningLevel(string? level) =>
        !string.IsNullOrWhiteSpace(level) && !level.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<ModelInfo> Read(JsonArray models, JsonArray? units)
    {
        var priceUnits = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var unit in units?.OfType<JsonObject>() ?? [])
        {
            if (unit.GetString("modelId") is { } id && unit.GetString("unit") is { } name)
            {
                priceUnits[id] = name;
            }
        }
        return [.. models.OfType<JsonObject>()
            .Where(m => m.GetString("id") is { Length: > 0 } && m.GetObject("policy")?.GetString("state") != "disabled")
            .Select(m =>
            {
                var id = m.GetString("id")!;
                var effort = m.GetStringList("supportedReasoningEfforts").Where(IsReasoningLevel).ToArray();
                var description = id == "auto" ? AutoDescription : m.GetString("description");
                if (string.IsNullOrWhiteSpace(description) && m.GetString("modelPickerCategory") is { Length: > 0 } category)
                {
                    description = $"Model category: {Formats.Capitalize(category)}";
                }
                return new ModelInfo(id, null, DisplayName(id, m.GetString("name")), description, effort.Length > 0, effort)
                {
                    DefaultEffort = m.GetString("defaultReasoningEffort") is { } level && IsReasoningLevel(level) ? level : null,
                    UsageDetails = Usage(m, priceUnits.GetValueOrDefault(id)),
                };
            }).DistinctBy(m => m.Value)];
    }

    private static string? Usage(JsonObject model, string? unit)
    {
        var lines = new List<string>();
        var limits = model.GetObject("capabilities")?.GetObject("limits");
        var billing = model.GetObject("billing");
        var prices = billing?.GetObject("tokenPrices");
        var extended = prices?.GetObject("longContext");
        if (limits?.GetLong("max_context_window_tokens") is > 0 and var context)
        {
            lines.Add($"Context window: {context:N0} tokens");
        }
        if (prices?.GetLong("maxPromptTokens") is > 0 and var prompt)
        {
            lines.Add(extended?.GetLong("maxPromptTokens") is > 0 and var longer && longer != prompt
                ? $"Prompt limit: {prompt:N0} tokens (standard), {longer:N0} (long context)"
                : $"Prompt limit: {prompt:N0} tokens");
        }
        if (billing?.GetDouble("multiplier") is >= 0 and var multiplier)
        {
            lines.Add($"Usage multiplier: {multiplier}×");
        }
        if (billing?.GetDouble("discountPercent") is > 0 and <= 100 and var discount)
        {
            lines.Add($"Usage discount: {discount}%");
        }
        if (prices?.GetLong("batchSize") is > 0 and var batch && unit is "ai_credits" or "nano_aiu")
        {
            var denominator = batch == 1_000_000 ? "1M" : batch.ToString("N0", CultureInfo.CurrentCulture);
            var heading = $"AI credits per {denominator} tokens";
            AddRates(lines, heading, prices, unit);
            if (extended is not null)
            {
                AddRates(lines, $"{heading} (long context)", extended, unit);
            }
        }
        return lines.Count > 0 ? string.Join(Environment.NewLine, lines) : null;
    }

    private static void AddRates(List<string> lines, string heading, JsonObject prices, string unit)
    {
        int start = lines.Count;
        Add("inputPrice", "Input");
        Add("cacheReadPrice", "Cached input");
        Add("outputPrice", "Output");
        if (lines.Count > start)
        {
            lines.Insert(start, heading);
        }

        void Add(string key, string label)
        {
            if (prices.GetDouble(key) is >= 0 and var rate)
            {
                var credits = unit == "nano_aiu" ? rate / 1_000_000_000 : rate;
                lines.Add($"{label}: {credits:#,##0.#########}");
            }
        }
    }
}
