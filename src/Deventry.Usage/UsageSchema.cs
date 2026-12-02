using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Deventry.Usage;

/// <summary>
/// The usage history's SQLite file (DESIGN.md §6, "Usage history"): opening it, creating its tables or bringing an older
/// file's up to <see cref="Version"/>, and checking it isn't damaged.
/// </summary>
internal static class UsageSchema
{
    public const int Version = 10;

    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    /// <summary>The file is damaged, or isn't a database at all.</summary>
    public static bool IsCorrupt(SqliteException ex) => ex.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase;

    /// <summary>
    /// Opens the file at <paramref name="path"/>, creating it and its tables or upgrading them, and checks all of it. A
    /// damaged file throws a <see cref="SqliteException"/> that <see cref="IsCorrupt"/> recognizes.
    /// </summary>
    public static SqliteConnection Open(string path)
    {
        // No pooling: disposing the store closes the file, so it can be deleted or moved straight away.
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
            Migrate(connection);
            Check(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>Creates the tables of a new file, and adds what later versions added to an older one.</summary>
    private static void Migrate(SqliteConnection connection)
    {
        using var version = connection.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        if (Convert.ToInt64(version.ExecuteScalar(), CultureInfo.InvariantCulture) >= Version)
        {
            return;
        }
        using var transaction = connection.BeginTransaction();
        using var create = connection.CreateCommand();
        create.Transaction = transaction;
        create.CommandText = $"""
            CREATE TABLE IF NOT EXISTS samples (
                id INTEGER PRIMARY KEY,
                timestamp INTEGER NOT NULL,
                session_percent REAL,
                session_resets_at INTEGER,
                weekly_percent REAL,
                weekly_resets_at INTEGER,
                models TEXT
            );
            CREATE INDEX IF NOT EXISTS samples_by_time ON samples (timestamp);
            CREATE TABLE IF NOT EXISTS turns (
                id INTEGER PRIMARY KEY,
                timestamp INTEGER NOT NULL,
                tab_id TEXT NOT NULL,
                session_id TEXT,
                model TEXT NOT NULL,
                input INTEGER NOT NULL,
                output INTEGER NOT NULL,
                cache_write INTEGER NOT NULL,
                cache_read INTEGER NOT NULL,
                cost_usd REAL NOT NULL
            );
            CREATE INDEX IF NOT EXISTS turns_by_time ON turns (timestamp);
            CREATE INDEX IF NOT EXISTS turns_by_tab ON turns (tab_id, timestamp);
            CREATE TABLE IF NOT EXISTS tabs (
                tab_id TEXT PRIMARY KEY,
                name TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS imports (
                machine TEXT PRIMARY KEY,
                through INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS machines (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS calls (
                id INTEGER PRIMARY KEY,
                turn TEXT NOT NULL,
                tab_id TEXT NOT NULL,
                session_id TEXT,
                timestamp INTEGER NOT NULL,
                seq INTEGER NOT NULL,
                message_id TEXT,
                agent TEXT,
                agent_type TEXT,
                model TEXT NOT NULL,
                input INTEGER NOT NULL,
                output INTEGER NOT NULL,
                cache_read INTEGER NOT NULL,
                write_5m INTEGER NOT NULL,
                write_1h INTEGER NOT NULL,
                web_searches INTEGER NOT NULL,
                web_fetches INTEGER NOT NULL,
                kind INTEGER NOT NULL,
                cost_usd REAL NOT NULL,
                source INTEGER NOT NULL,
                machine TEXT
            );
            CREATE INDEX IF NOT EXISTS calls_by_turn ON calls (turn, seq);
            CREATE INDEX IF NOT EXISTS calls_by_tab ON calls (tab_id, timestamp);
            CREATE INDEX IF NOT EXISTS calls_by_time ON calls (timestamp);
            CREATE INDEX IF NOT EXISTS calls_by_session ON calls (session_id);
            CREATE TABLE IF NOT EXISTS steps (
                id INTEGER PRIMARY KEY,
                turn TEXT NOT NULL,
                call_seq INTEGER NOT NULL,
                agent TEXT,
                tool TEXT NOT NULL,
                tool_use TEXT,
                tokens INTEGER NOT NULL,
                is_error INTEGER NOT NULL,
                timestamp INTEGER NOT NULL,
                machine TEXT
            );
            CREATE INDEX IF NOT EXISTS steps_by_turn ON steps (turn, call_seq);
            CREATE INDEX IF NOT EXISTS steps_by_time ON steps (timestamp);
            CREATE TABLE IF NOT EXISTS events (
                id INTEGER PRIMARY KEY,
                tab_id TEXT NOT NULL,
                session_id TEXT,
                turn TEXT,
                timestamp INTEGER NOT NULL,
                kind INTEGER NOT NULL,
                value INTEGER,
                detail TEXT,
                machine TEXT
            );
            CREATE INDEX IF NOT EXISTS events_by_tab ON events (tab_id, timestamp);
            CREATE INDEX IF NOT EXISTS events_by_time ON events (timestamp);
            CREATE INDEX IF NOT EXISTS events_by_session ON events (session_id);
            """;
        create.ExecuteNonQuery();
        // Version 3: the machine a shared sample came from; null for this machine's own.
        if (!HasColumn(connection, transaction, "samples", "machine"))
        {
            create.CommandText = "ALTER TABLE samples ADD COLUMN machine TEXT";
            create.ExecuteNonQuery();
        }
        // Version 4: the tab's folder, for usage by project; null for turns recorded before.
        if (!HasColumn(connection, transaction, "turns", "project"))
        {
            create.CommandText = "ALTER TABLE turns ADD COLUMN project TEXT";
            create.ExecuteNonQuery();
        }
        // Version 5: the account the tab ran under (DESIGN.md §4, "Accounts"); null for the Default account, as every
        // turn recorded before was.
        if (!HasColumn(connection, transaction, "turns", "account"))
        {
            create.CommandText = "ALTER TABLE turns ADD COLUMN account TEXT";
            create.ExecuteNonQuery();
        }
        // Version 6: turns shared through synced sessions (DESIGN.md §6, "Sharing across machines"). Each turn's id across
        // machines (null for turns recorded before, which are never shared), the machine an imported one came from (null
        // for this machine's own), the project's key and folder name, an API-key account's name, and the plan account a
        // Default account's turn was signed in to.
        foreach (var column in (string[])["uid", "machine", "project_key", "project_name", "account_name", "plan"])
        {
            if (!HasColumn(connection, transaction, "turns", column))
            {
                create.CommandText = $"ALTER TABLE turns ADD COLUMN {column} TEXT";
                create.ExecuteNonQuery();
            }
        }
        // Version 7: each turn's id, which its records for each model share and its calls, steps and events (above) point
        // to, and how long the tab's main agent had made no call before it (DESIGN.md §18, "Token breakdown"). Null for
        // turns recorded before.
        if (!HasColumn(connection, transaction, "turns", "turn"))
        {
            create.CommandText = "ALTER TABLE turns ADD COLUMN turn TEXT";
            create.ExecuteNonQuery();
        }
        if (!HasColumn(connection, transaction, "turns", "idle_ms"))
        {
            create.CommandText = "ALTER TABLE turns ADD COLUMN idle_ms INTEGER";
            create.ExecuteNonQuery();
        }
        // Version 8: the turn's number in its tab, as its card says it (DESIGN.md §18, "A turn's card"). Null for turns
        // recorded before, which a breakdown numbers by their place.
        if (!HasColumn(connection, transaction, "turns", "turn_index"))
        {
            create.CommandText = "ALTER TABLE turns ADD COLUMN turn_index INTEGER";
            create.ExecuteNonQuery();
        }
        // Version 9: the agent that ran the turn, by its kind (DESIGN.md §6, "Each agent's usage"). Null for Claude Code,
        // as every turn recorded before was.
        if (!HasColumn(connection, transaction, "turns", "agent"))
        {
            create.CommandText = "ALTER TABLE turns ADD COLUMN agent TEXT";
            create.ExecuteNonQuery();
        }
        // Version 10: other agents' plan readings, one row for each limit of each reading (DESIGN.md §6, "Each agent's
        // usage"). Claude Code's stay in samples. The kind is its name, so a kind a later version adds is skipped.
        create.CommandText = """
            CREATE TABLE IF NOT EXISTS agent_samples (
                id INTEGER PRIMARY KEY,
                agent TEXT NOT NULL,
                timestamp INTEGER NOT NULL,
                kind TEXT NOT NULL,
                label TEXT NOT NULL,
                percent REAL NOT NULL,
                resets_at INTEGER
            );
            CREATE INDEX IF NOT EXISTS agent_samples_by_agent ON agent_samples (agent, timestamp);
            CREATE INDEX IF NOT EXISTS agent_samples_by_time ON agent_samples (timestamp);
            """;
        create.ExecuteNonQuery();
        create.CommandText = """
            CREATE INDEX IF NOT EXISTS turns_by_turn ON turns (turn) WHERE turn IS NOT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS turns_by_uid ON turns (uid) WHERE uid IS NOT NULL;
            CREATE INDEX IF NOT EXISTS turns_by_session ON turns (session_id);
            """;
        create.ExecuteNonQuery();
        create.CommandText = $"PRAGMA user_version = {Version}";
        create.ExecuteNonQuery();
        transaction.Commit();
    }

    /// <summary>
    /// Reads the whole file. Opening reads only the header: damage further in would fail every later write instead. The
    /// history is small (it's pruned), so checking all of it once is quick.
    /// </summary>
    private static void Check(SqliteConnection connection)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA quick_check";
        if (check.ExecuteScalar() is not "ok" and var result)
        {
            throw new SqliteException($"The usage history is damaged: {result}", SqliteCorrupt);
        }
    }

    private static bool HasColumn(SqliteConnection connection, SqliteTransaction transaction, string table, string column)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT 1 FROM pragma_table_info('{table}') WHERE name = $column";
        command.Parameters.AddWithValue("$column", column);
        return command.ExecuteScalar() is not null;
    }
}
