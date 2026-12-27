using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Settings;

namespace Deventry.Agents.Copilot;

/// <summary>
/// GitHub Copilot in the demo (DESIGN.md §11, "Demo mode"): its own folder, as <c>COPILOT_HOME</c>, so History never
/// lists the user's own sessions, with one tab's conversation in orbit-game (<see cref="DemoCopilot"/>), two past sessions
/// for History, and the models it offers.
/// </summary>
public sealed class CopilotDemo : IAgentDemo
{
    public static CopilotDemo Instance { get; } = new();

    private CopilotDemo()
    {
    }

    public IAgentType Type => CopilotAgent.Instance;

    public string? HomeVariable => "COPILOT_HOME";

    public string StandInVariable => StandInCopilot.Variable;

    public AgentDemoPart Write(string home, IReadOnlyList<TabState> tabs, DateTimeOffset now)
    {
        var tidepool = tabs.Single(t => t.Id == "tab-inventory").Folder;
        var orbit = tabs.Single(t => t.Id == "tab-pool").Folder;
        WriteSession(home, "5b0c2f1e-7d4a-4c1b-9a63-2f8e1d0c4b71", tidepool, "main", "Why saves drop the last pickup", now.AddHours(-9),
        [
            ("Saving and loading drops the last item picked up. Find out why before we change the save format.",
                "The pickup's event fires after the save has been written: `InventorySave.Write` runs in the same frame as `Pickup.Collect`, before the item is added."),
            ("Can the save wait for a pickup in flight to finish?",
                "Yes. `InventorySave` can wait for `Pickup.Pending` to empty before it writes. That keeps the file whole without changing its format."),
            ("Do that, and add a test that saves right after a pickup.",
                "Saving now waits for a pickup in flight to finish, so the last item is in the file. `InventorySaveTests.SavesAfterPickup` covers it and passes."),
        ]);
        WriteSession(home, "e41a9d7c-3b25-4f08-8c1e-6a2d9b5f0e33", orbit, "main", "Orbit camera jitters at high speed", now.AddDays(-2),
        [
            ("The orbit camera jitters once the ship goes fast. Find where it comes from.",
                "The camera follows in `_process` while the ship moves in `_physics_process`, so at speed they're a frame apart. Following in `_physics_process` keeps them in step."),
        ]);
        return new AgentDemoPart([(DemoCopilot.Write(home, orbit, now), null)], DemoCopilot.Offered);
    }

    /// <summary>A past session as Copilot keeps one: its events, and its name, folder and branch in <c>workspace.yaml</c>.</summary>
    internal static void WriteSession(string home, string id, string folder, string branch, string name, DateTimeOffset at,
        IReadOnlyList<(string Prompt, string Reply)> turns)
    {
        var session = Path.Combine(home, "session-state", id);
        Directory.CreateDirectory(session);
        var events = new StringBuilder();
        var time = at.AddMinutes(-4 * turns.Count);
        Append("session.start", new JsonObject { ["sessionId"] = id, ["context"] = new JsonObject { ["cwd"] = folder, ["branch"] = branch } });
        foreach (var (prompt, reply) in turns)
        {
            Append("user.message", new JsonObject { ["content"] = prompt });
            time = time.AddMinutes(3);
            Append("assistant.message", new JsonObject { ["content"] = reply });
            time = time.AddMinutes(1);
        }
        var file = Path.Combine(session, "events.jsonl");
        File.WriteAllText(file, events.ToString());
        File.WriteAllText(Path.Combine(session, "workspace.yaml"),
            $"id: {id}\ncwd: {Quoted(folder)}\nbranch: {branch}\nname: {Quoted(name)}\n");
        File.SetLastWriteTimeUtc(file, at.UtcDateTime);

        void Append(string type, JsonObject data) => events.Append(new JsonObject
        {
            ["type"] = type,
            ["data"] = data,
            ["id"] = Guid.NewGuid().ToString(),
            ["timestamp"] = time.UtcDateTime.ToString("o", CultureInfo.InvariantCulture),
        }.ToJsonString()).Append('\n');
    }

    private static string Quoted(string value) => JsonValue.Create(value).ToJsonString();
}
