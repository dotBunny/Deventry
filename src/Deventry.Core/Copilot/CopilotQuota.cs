using System.Globalization;
using System.Text.Json.Nodes;
using Deventry.Core.Protocol;

namespace Deventry.Core.Copilot;

/// <summary>Account quotas from Copilot's SDK endpoint, not a conversation's cumulative usage.</summary>
public sealed record CopilotQuota(string Kind, bool Unlimited, double? Entitlement, double? Used, double? PercentUsed, DateTimeOffset? ResetsAt)
{
    public string Name => Kind switch
    {
        "premium_interactions" => "Premium requests",
        "chat" => "Chat",
        "completions" => "Completions",
        _ => Formats.Capitalize(Kind.Replace('_', ' ')),
    };

    internal static IReadOnlyList<CopilotQuota> Read(JsonObject result)
    {
        var snapshots = result.GetObject("quotaSnapshots") ?? throw new InvalidDataException("Copilot didn't return account quotas.");
        var quotas = new List<CopilotQuota>();
        foreach (var (kind, node) in snapshots)
        {
            if (node is not JsonObject snapshot)
            {
                continue;
            }
            var unlimited = snapshot.GetBool("isUnlimitedEntitlement") == true;
            var remaining = snapshot.GetDouble("remainingPercentage");
            if (!unlimited && remaining is not (>= 0 and <= 100))
            {
                continue;
            }
            quotas.Add(new(kind, unlimited,
                snapshot.GetDouble("entitlementRequests") is >= 0 and var entitlement ? entitlement : null,
                snapshot.GetDouble("usedRequests") is >= 0 and var used ? used : null,
                unlimited ? null : 100 - remaining,
                DateTimeOffset.TryParse(snapshot.GetString("resetDate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var resets) ? resets : null));
        }
        return [.. quotas.OrderBy(q => q.Kind == "premium_interactions" ? 0 : q.Unlimited ? 2 : 1).ThenBy(q => q.Kind, StringComparer.Ordinal)];
    }
}
