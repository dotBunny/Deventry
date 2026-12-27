using System.Text.Json.Nodes;
using Deventry.Core.Sessions;
using Deventry.Core.Settings;

namespace Deventry.Agents.Copilot;

/// <summary>
/// The demo's GitHub Copilot tab (DESIGN.md §18, "GitHub Copilot CLI, a third agent"; §11, "Demo mode"): its conversation
/// as ACP replays it, which the stand-in (<see cref="StandInCopilot"/>) sends back when the tab loads its session; its
/// session's folder, for History; and the premium requests its account has used, for the header.
/// </summary>
public static class DemoCopilot
{
    /// <summary>
    /// In a session's folder: its conversation as <c>session/update</c>'s updates, one a line, which the stand-in replays
    /// for <c>session/load</c> and keeps adding to. Copilot itself rebuilds it from <c>events.jsonl</c>.
    /// </summary>
    public const string UpdatesFileName = "deventry-updates.jsonl";

    /// <summary>The demo tab's session.</summary>
    public const string Session = "7f3a9c52-1e8b-4d06-b5a7-90c4e2d1f638";

    public const string TabId = "tab-copilot";

    public const string Name = "Slow motion on near misses";

    /// <summary>The model the demo's tab is on: Auto (Fusion), at <see cref="Tier"/>.</summary>
    public const string Model = "auto";

    public const string Tier = "high";

    /// <summary>The GitHub login the demo's Copilot says it's signed in as.</summary>
    public const string Login = "orbit-studio";

    /// <summary>The demo account's premium requests: a month's, and what it has used of them.</summary>
    public const int PremiumRequests = 300;

    public const int PremiumRequestsUsed = 87;

    /// <summary>
    /// The models the demo's Copilot offers besides Auto, as its headless endpoint's <c>models.list</c> has them: another
    /// maker's each, as Copilot's plans have.
    /// </summary>
    internal static JsonArray Models() =>
    [
        new JsonObject { ["id"] = Model, ["name"] = "Auto", ["description"] = CopilotModels.AutoDescription },
        Offer("gpt-5.5", "GPT-5.5", "medium"),
        Offer("claude-opus-5.5", "Claude Opus 5.5", "high"),
        Offer("claude-sonnet-5.5", "Claude Sonnet 5.5", "medium"),
    ];

    /// <summary>What the demo's state remembers Copilot offered, so the tab's row names its model before the tab starts.</summary>
    public static IReadOnlyList<ModelInfo> Offered { get; } = [.. CopilotModels.FromList(Models()).Select(m => m with { IsDefault = m.Value == Model })];

    /// <summary>A session's folder, in Copilot's own.</summary>
    public static string SessionFolder(string copilotHome, string session) => Path.Combine(copilotHome, "session-state", session);

    /// <summary>The file a session's updates are kept in.</summary>
    public static string UpdatesFile(string copilotHome, string session) => Path.Combine(SessionFolder(copilotHome, session), UpdatesFileName);

    /// <summary>
    /// Writes the tab's conversation and its session's folder into <paramref name="copilotHome"/>, an hour or two before
    /// <paramref name="now"/>, about the project in <paramref name="folder"/>; returns the tab.
    /// </summary>
    public static TabState Write(string copilotHome, string folder, DateTimeOffset now)
    {
        var ended = now.AddMinutes(-95);
        var nearMiss = Path.Combine(folder, "scripts", "near_miss.gd");
        const string Ask = "When the ship just misses an asteroid, I'd like a moment of slow motion. How would you add it?";
        const string Go = "Go with that, a quarter of a second long.";
        const string Plan = """
            Nothing changes `Engine.time_scale` yet, so there's nothing to clash with. I'd add it in one new script:

            - **An `Area2D` ring around the ship.** An asteroid that enters the ring and leaves it again, without hitting the ship, was a near miss.
            - **`Engine.time_scale` for the moment itself.** The ship, the asteroids and the particles all slow together.
            - **A timer that ignores the time scale.** Otherwise a quarter of a second of slow motion would last most of a second.

            How long should the moment be?
            """;
        const string Done = """
            Near misses slow the game for a quarter of a second now. `NearMiss` goes on an `Area2D` around the ship, a little wider than its hull.

            - The ship calls `hit()` when an asteroid hits it, so a hit is never taken for a miss.
            - Two misses at once share one moment rather than stacking.

            The new test passes. To try it, add the area to `ship.tscn` and give it a circle of about 64 px.
            """;
        JsonObject[] updates =
        [
            Message("user_message_chunk", "u-ask", Ask),
            Message("agent_thought_chunk", "t-ask", "A near miss is an asteroid that comes close and leaves again. First, whether anything here already changes the time scale."),
            Call("c-scale", "Searching for time_scale", "read", new JsonObject { ["pattern"] = "time_scale", ["path"] = "scripts" }),
            Result("c-scale", "No matches found."),
            Call("c-effects", "Viewing scripts/effects.gd", "read", new JsonObject { ["path"] = Path.Combine(folder, "scripts", "effects.gd") }),
            Result("c-effects", Effects),
            Message("agent_message_chunk", "a-ask", Plan),
            Message("user_message_chunk", "u-go", Go),
            Call("c-create", "Creating scripts/near_miss.gd", "edit", new JsonObject { ["path"] = nearMiss, ["file_text"] = NearMiss.ReplaceLineEndings("\n") }),
            Result("c-create", $"Created file {nearMiss} with {NearMiss.Split('\n').Length - 1} lines"),
            Call("c-test", "Run the tests", "execute", new JsonObject { ["command"] = "godot --headless --path . --script res://tests/run.gd", ["description"] = "Run the tests" }),
            Result("c-test", "near_miss: a pass slows time, and lets go · ok\nnear_miss: a hit doesn't · ok\n14 tests, 14 passed\n"),
            Message("agent_message_chunk", "a-go", Done),
        ];
        CopilotDemo.WriteSession(copilotHome, Session, folder, "main", Name, ended, [(Ask, Plan), (Go, Done)]);
        File.WriteAllLines(UpdatesFile(copilotHome, Session), updates.Select(u => u.ToJsonString()));

        return new TabState
        {
            Id = TabId,
            Folder = folder,
            Agent = CopilotAgent.KindName,
            SessionId = Session,
            UserName = Name,
            Overrides = new TabOverrides { Model = Model, Effort = Tier },
            SessionStartedAt = ended.AddMinutes(-8),
        };
    }

    /// <summary>
    /// The demo account's quota as the stand-in reports it (<c>account.getQuota</c>), its month ending with the calendar's.
    /// </summary>
    public static JsonObject Quota(DateTimeOffset now)
    {
        var month = new DateTimeOffset(now.UtcDateTime.Year, now.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return new JsonObject
        {
            ["quotaSnapshots"] = new JsonObject
            {
                ["premium_interactions"] = new JsonObject
                {
                    ["isUnlimitedEntitlement"] = false,
                    ["entitlementRequests"] = PremiumRequests,
                    ["usedRequests"] = PremiumRequestsUsed,
                    ["remainingPercentage"] = 100.0 * (PremiumRequests - PremiumRequestsUsed) / PremiumRequests,
                    ["overage"] = 0,
                    ["resetDate"] = month.AddMonths(1).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
                },
            },
        };
    }

    /// <summary>A message's text as one chunk: <c>user_message_chunk</c>, <c>agent_message_chunk</c> or <c>agent_thought_chunk</c>.</summary>
    internal static JsonObject Message(string kind, string id, string text) => new()
    {
        ["sessionUpdate"] = kind,
        ["messageId"] = id,
        ["content"] = new JsonObject { ["type"] = "text", ["text"] = text.ReplaceLineEndings("\n") },
    };

    /// <summary>A tool call as ACP starts one: what it does in words, its coarse kind and the tool's own input.</summary>
    internal static JsonObject Call(string id, string title, string kind, JsonObject input) => new()
    {
        ["sessionUpdate"] = "tool_call",
        ["toolCallId"] = id,
        ["title"] = title,
        ["kind"] = kind,
        ["status"] = "in_progress",
        ["rawInput"] = input,
    };

    /// <summary>That call finished, with what it returned.</summary>
    internal static JsonObject Result(string id, string text) => new()
    {
        ["sessionUpdate"] = "tool_call_update",
        ["toolCallId"] = id,
        ["status"] = "completed",
        ["content"] = new JsonArray(new JsonObject { ["type"] = "content", ["content"] = new JsonObject { ["type"] = "text", ["text"] = text.ReplaceLineEndings("\n") } }),
    };

    private static JsonObject Offer(string id, string name, string effort) => new()
    {
        ["id"] = id,
        ["name"] = name,
        ["supportedReasoningEfforts"] = new JsonArray("low", "medium", "high"),
        ["defaultReasoningEffort"] = effort,
    };

    private const string Effects = "1. extends Node2D\n2. \n3. func spawn_burst(at: Vector2) -> void:\n4. \tvar emitter := _pool.take()\n5. \temitter.global_position = at\n";

    private const string NearMiss = """
        class_name NearMiss
        extends Area2D

        ## Slows time for a moment when an asteroid passes through this ring around the ship without hitting it.

        const SLOW := 0.35
        const SECONDS := 0.25

        var _passing := {}
        var _slowed := false


        func _ready() -> void:
        	body_entered.connect(func(body: Node2D) -> void: _passing[body] = true)
        	body_exited.connect(_on_body_exited)


        ## The ship calls this when an asteroid hits it, so a hit is never taken for a miss.
        func hit(body: Node2D) -> void:
        	_passing.erase(body)


        func _on_body_exited(body: Node2D) -> void:
        	if not _passing.erase(body) or _slowed:
        		return
        	_slowed = true
        	Engine.time_scale = SLOW
        	# Ignores the time scale, so the moment is as long however slow time runs.
        	await get_tree().create_timer(SECONDS, true, false, true).timeout
        	Engine.time_scale = 1.0
        	_slowed = false

        """;
}
