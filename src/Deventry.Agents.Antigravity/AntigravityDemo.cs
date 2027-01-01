using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Deventry.Core.Agents;
using Deventry.Core.Settings;
using Microsoft.Data.Sqlite;

namespace Deventry.Agents.Antigravity;

/// <summary>
/// Google Antigravity in the demo (DESIGN.md §11, "Demo mode"): a folder of its own, so History never lists the user's own
/// conversations, with one tab's conversation in starfall (<see cref="DemoAntigravity"/>), a past one for History, and the
/// models it offers.
/// </summary>
public sealed class AntigravityDemo : IAgentDemo
{
    /// <summary>
    /// Deventry's own variable for where Antigravity's folder is: <c>agy</c> has none, and always uses the one in the user's
    /// profile. Only the demo sets it, for its Deventry and the stand-in.
    /// </summary>
    public const string Home = "DEVENTRY_ANTIGRAVITY_HOME";

    public static AntigravityDemo Instance { get; } = new();

    private AntigravityDemo()
    {
    }

    public IAgentType Type => AntigravityAgent.Instance;

    public string? HomeVariable => Home;

    public string StandInVariable => StandInAntigravity.Variable;

    public AgentDemoPart Write(string home, IReadOnlyList<TabState> tabs, DateTimeOffset now)
    {
        var starfall = tabs.Single(t => t.Id == "tab-grapple").Folder;
        WriteSession(home, "1f6e0b93-4c27-4a5d-b8e2-d97a3c50f841", starfall, "Why the dash ignores slopes", now.AddDays(-3),
        [
            ("Dashing up a slope barely moves you, and dashing down one launches you. Why?",
                "`Dash` launches along the actor's forward vector, which is always level. Uphill the launch goes into the slope and the movement component throws most of it away; downhill it leaves the ground."),
            ("How would you fix it?",
                "Turn the launch to follow the floor: `FVector::VectorPlaneProject` with `GetCharacterMovement()->CurrentFloor.HitResult.ImpactNormal`, then scale it back to 1,200. In the air there's no floor, so keep the forward vector there."),
        ]);
        // After starfall's other tabs.
        return new AgentDemoPart([(DemoAntigravity.Write(home, starfall, now), "tab-inventory")], DemoAntigravity.Offered);
    }

    /// <summary>
    /// A conversation as <c>agy</c> keeps one, as far as Deventry reads it (<see cref="AntigravityHistory"/>): its database,
    /// its transcript, and its line in the list of them all.
    /// </summary>
    internal static void WriteSession(string home, string id, string folder, string title, DateTimeOffset at, IReadOnlyList<(string Prompt, string Reply)> turns)
    {
        Create(home, id);
        var transcript = new StringBuilder();
        var step = 0;
        var time = at.AddMinutes(-4 * turns.Count);
        foreach (var (prompt, reply) in turns)
        {
            Append("USER_EXPLICIT", "USER_INPUT", $"<USER_REQUEST>\n{prompt}\n</USER_REQUEST>");
            time = time.AddMinutes(4);
            Append("MODEL", "PLANNER_RESPONSE", reply.ReplaceLineEndings("\n"));
        }
        var file = AntigravityHistory.TranscriptOf(home, id);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, transcript.ToString());
        File.SetLastWriteTimeUtc(file, at.UtcDateTime);
        List(home, id, folder, title, turns[0].Prompt, at);

        void Append(string source, string type, string content) => transcript.Append(new JsonObject
        {
            ["step_index"] = step++,
            ["source"] = source,
            ["type"] = type,
            ["status"] = "DONE",
            ["created_at"] = Written(time),
            ["content"] = content,
        }.ToJsonString()).Append('\n');
    }

    /// <summary>A conversation's database, which a session is picked up again by: empty, as the stand-in keeps what it needs elsewhere.</summary>
    internal static void Create(string home, string id)
    {
        Directory.CreateDirectory(Path.Combine(home, "conversations"));
        Directory.CreateDirectory(Path.Combine(home, "brain", id));
        File.WriteAllBytes(AntigravityHistory.DatabaseOf(home, id), []);
    }

    private static void List(string home, string id, string folder, string title, string preview, DateTimeOffset at)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(home, "conversation_summaries.db"), Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS conversation_summaries (conversation_id TEXT PRIMARY KEY, title TEXT, preview TEXT, workspace_uris TEXT,
                last_modified_time TEXT, non_top_level INTEGER NOT NULL DEFAULT 0);
            INSERT OR REPLACE INTO conversation_summaries (conversation_id, title, preview, workspace_uris, last_modified_time) VALUES ($id, $title, $preview, $folders, $at);
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$preview", preview);
        command.Parameters.AddWithValue("$folders", new JsonArray(new Uri(folder).AbsoluteUri).ToJsonString());
        command.Parameters.AddWithValue("$at", Written(at));
        command.ExecuteNonQuery();
    }

    private static string Written(DateTimeOffset time) => time.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
}
