using System.Text.Json.Nodes;
using Deventry.Core.Sessions;

namespace Deventry.Core.Copilot;

/// <summary>Copilot's account usage checkpoint. Counts are cumulative; quota remaining isn't reported by ACP.</summary>
public sealed record CopilotUsageReported(long? TotalNanoAiu, long? TotalPremiumRequests, JsonObject Raw) : SessionEvent;
