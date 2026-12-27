using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Banguela.Api.Data;

public sealed class SqliteConversationStore : IConversationStore, IDisposable
{
    private readonly object _sync = new();
    private readonly SqliteConnection _connection;

    public SqliteConversationStore(IConfiguration configuration)
    {
        var databasePath = configuration["BANGUELA_DB_PATH"] ?? configuration["Banguela:DatabasePath"];
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            databasePath = Path.Combine(AppContext.BaseDirectory, "data", "banguela.db");
        }

        if (databasePath != ":memory:")
        {
            var fullPath = Path.GetFullPath(databasePath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            databasePath = fullPath;
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        };
        _connection = new SqliteConnection(connectionString.ToString());
        _connection.Open();

        Execute("PRAGMA foreign_keys = ON;");
        Execute("PRAGMA busy_timeout = 5000;");
        if (databasePath != ":memory:")
        {
            Execute("PRAGMA journal_mode = WAL;");
        }

        InitializeSchema();
    }

    public SessionSnapshot? LoadSession(string sessionHash)
    {
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT created_at, last_activity, last_topic, last_project_id, seen_projects
                FROM sessions
                WHERE session_hash = $session_hash;
                """;
            command.Parameters.AddWithValue("$session_hash", sessionHash);

            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            string[] seenProjects = reader.IsDBNull(4)
                ? []
                : System.Text.Json.JsonSerializer.Deserialize<string[]>(reader.GetString(4)) ?? [];
            return new SessionSnapshot(
                ParseDate(reader.GetString(0)),
                ParseDate(reader.GetString(1)),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                seenProjects);
        }
    }

    public IReadOnlyDictionary<string, int> LoadGameScores(string sessionHash)
    {
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT game_id, score
                FROM game_scores
                WHERE session_hash = $session_hash;
                """;
            command.Parameters.AddWithValue("$session_hash", sessionHash);

            using var reader = command.ExecuteReader();
            var scores = new Dictionary<string, int>(StringComparer.Ordinal);
            while (reader.Read())
            {
                scores.Add(reader.GetString(0), reader.GetInt32(1));
            }

            return scores;
        }
    }

    public StoredGameState? LoadActiveGame(string sessionHash)
    {
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT game_id, round, prompt, accepted_answers, attempts_remaining, secret, score
                FROM game_states
                WHERE session_hash = $session_hash;
                """;
            command.Parameters.AddWithValue("$session_hash", sessionHash);

            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            return new StoredGameState(
                reader.GetString(0),
                reader.GetInt32(1),
                reader.GetString(2),
                System.Text.Json.JsonSerializer.Deserialize<string[]>(reader.GetString(3)) ?? [],
                reader.GetInt32(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetInt32(6));
        }
    }

    public void SaveSessionState(
        string sessionHash,
        SessionSnapshot session,
        IReadOnlyDictionary<string, int> scores,
        StoredGameState? activeGame)
    {
        lock (_sync)
        {
            using var transaction = _connection.BeginTransaction();
            using (var command = _connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO sessions (
                        session_hash, created_at, last_activity, last_topic, last_project_id, seen_projects
                    )
                    VALUES (
                        $session_hash, $created_at, $last_activity, $last_topic, $last_project_id, $seen_projects
                    )
                    ON CONFLICT(session_hash) DO UPDATE SET
                        created_at = excluded.created_at,
                        last_activity = excluded.last_activity,
                        last_topic = excluded.last_topic,
                        last_project_id = excluded.last_project_id,
                        seen_projects = excluded.seen_projects;
                    """;
                command.Parameters.AddWithValue("$session_hash", sessionHash);
                command.Parameters.AddWithValue("$created_at", FormatDate(session.CreatedAt));
                command.Parameters.AddWithValue("$last_activity", FormatDate(session.LastActivity));
                command.Parameters.AddWithValue("$last_topic", (object?)session.LastTopic ?? DBNull.Value);
                command.Parameters.AddWithValue("$last_project_id", (object?)session.LastProjectId ?? DBNull.Value);
                command.Parameters.AddWithValue(
                    "$seen_projects",
                    System.Text.Json.JsonSerializer.Serialize(session.SeenProjects));
                command.ExecuteNonQuery();
            }

            using (var delete = _connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText = "DELETE FROM game_scores WHERE session_hash = $session_hash;";
                delete.Parameters.AddWithValue("$session_hash", sessionHash);
                delete.ExecuteNonQuery();
            }

            foreach (var (gameId, score) in scores)
            {
                using var insert = _connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO game_scores (session_hash, game_id, score, updated_at)
                    VALUES ($session_hash, $game_id, $score, $updated_at);
                    """;
                insert.Parameters.AddWithValue("$session_hash", sessionHash);
                insert.Parameters.AddWithValue("$game_id", gameId);
                insert.Parameters.AddWithValue("$score", score);
                insert.Parameters.AddWithValue("$updated_at", FormatDate(session.LastActivity));
                insert.ExecuteNonQuery();
            }

            using (var gameCommand = _connection.CreateCommand())
            {
                gameCommand.Transaction = transaction;
                if (activeGame is null)
                {
                    gameCommand.CommandText = "DELETE FROM game_states WHERE session_hash = $session_hash;";
                    gameCommand.Parameters.AddWithValue("$session_hash", sessionHash);
                }
                else
                {
                    gameCommand.CommandText = """
                        INSERT INTO game_states (
                            session_hash, game_id, round, prompt, accepted_answers,
                            attempts_remaining, secret, score, updated_at
                        )
                        VALUES (
                            $session_hash, $game_id, $round, $prompt, $accepted_answers,
                            $attempts_remaining, $secret, $score, $updated_at
                        )
                        ON CONFLICT(session_hash) DO UPDATE SET
                            game_id = excluded.game_id,
                            round = excluded.round,
                            prompt = excluded.prompt,
                            accepted_answers = excluded.accepted_answers,
                            attempts_remaining = excluded.attempts_remaining,
                            secret = excluded.secret,
                            score = excluded.score,
                            updated_at = excluded.updated_at;
                        """;
                    gameCommand.Parameters.AddWithValue("$session_hash", sessionHash);
                    gameCommand.Parameters.AddWithValue("$game_id", activeGame.Id);
                    gameCommand.Parameters.AddWithValue("$round", activeGame.Round);
                    gameCommand.Parameters.AddWithValue("$prompt", activeGame.Prompt);
                    gameCommand.Parameters.AddWithValue(
                        "$accepted_answers",
                        System.Text.Json.JsonSerializer.Serialize(activeGame.AcceptedAnswers));
                    gameCommand.Parameters.AddWithValue("$attempts_remaining", activeGame.AttemptsRemaining);
                    gameCommand.Parameters.AddWithValue("$secret", (object?)activeGame.Secret ?? DBNull.Value);
                    gameCommand.Parameters.AddWithValue("$score", activeGame.Score);
                    gameCommand.Parameters.AddWithValue("$updated_at", FormatDate(session.LastActivity));
                }

                gameCommand.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    public void RecordChatEvent(
        string sessionHash,
        string intent,
        string? projectId,
        bool blockedAsInjection,
        DateTimeOffset createdAt)
    {
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO chat_events (session_hash, created_at, intent, project_id, blocked_as_injection)
                VALUES ($session_hash, $created_at, $intent, $project_id, $blocked_as_injection);
                """;
            command.Parameters.AddWithValue("$session_hash", sessionHash);
            command.Parameters.AddWithValue("$created_at", FormatDate(createdAt));
            command.Parameters.AddWithValue("$intent", intent);
            command.Parameters.AddWithValue("$project_id", (object?)projectId ?? DBNull.Value);
            command.Parameters.AddWithValue("$blocked_as_injection", blockedAsInjection ? 1 : 0);
            command.ExecuteNonQuery();
        }
    }

    public ContactIntentReceipt CreateContactIntent(
        string sessionHash,
        string category,
        bool notifierConfigured,
        DateTimeOffset createdAt)
    {
        lock (_sync)
        {
            using (var existing = _connection.CreateCommand())
            {
                existing.CommandText = """
                    SELECT id, delivery_status, created_at
                    FROM contact_intents
                    WHERE session_hash = $session_hash
                        AND category = $category
                        AND delivery_status IN ('pending', 'pending_configuration', 'sent')
                        AND created_at >= $deduplication_cutoff
                    ORDER BY id DESC
                    LIMIT 1;
                    """;
                existing.Parameters.AddWithValue("$session_hash", sessionHash);
                existing.Parameters.AddWithValue("$category", category);
                existing.Parameters.AddWithValue(
                    "$deduplication_cutoff",
                    FormatDate(createdAt.AddMinutes(-30)));
                using var reader = existing.ExecuteReader();
                if (reader.Read())
                {
                    return new ContactIntentReceipt(
                        reader.GetInt64(0),
                        reader.GetString(1),
                        ParseDate(reader.GetString(2)));
                }
            }

            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO contact_intents (
                    session_hash, category, created_at, delivery_status, next_attempt_at
                )
                VALUES (
                    $session_hash, $category, $created_at, $delivery_status, $next_attempt_at
                );
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$session_hash", sessionHash);
            command.Parameters.AddWithValue("$category", category);
            command.Parameters.AddWithValue("$created_at", FormatDate(createdAt));
            command.Parameters.AddWithValue(
                "$delivery_status",
                notifierConfigured ? "pending" : "pending_configuration");
            command.Parameters.AddWithValue("$next_attempt_at", FormatDate(createdAt));
            return new ContactIntentReceipt(
                (long)command.ExecuteScalar()!,
                notifierConfigured ? "pending" : "pending_configuration",
                createdAt);
        }
    }

    public IReadOnlyList<PendingContactIntent> GetPendingContactIntents(int limit, DateTimeOffset now)
    {
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT id, category, created_at, attempt_count
                FROM contact_intents
                WHERE delivery_status = 'pending'
                    AND next_attempt_at <= $now
                    AND created_at >= $retention_cutoff
                ORDER BY id
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$now", FormatDate(now));
            command.Parameters.AddWithValue("$retention_cutoff", FormatDate(now.AddDays(-30)));
            command.Parameters.AddWithValue("$limit", limit);

            using var reader = command.ExecuteReader();
            var intents = new List<PendingContactIntent>();
            while (reader.Read())
            {
                intents.Add(new PendingContactIntent(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    ParseDate(reader.GetString(2)),
                    reader.GetInt32(3)));
            }

            return intents;
        }
    }

    public void MarkContactIntentSent(long id, DateTimeOffset sentAt)
    {
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                UPDATE contact_intents
                SET delivery_status = 'sent', notified_at = $sent_at, last_attempt_at = $sent_at
                WHERE id = $id;
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$sent_at", FormatDate(sentAt));
            command.ExecuteNonQuery();
        }
    }

    public void MarkContactIntentFailed(long id, DateTimeOffset retryAt, DateTimeOffset attemptedAt)
    {
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                UPDATE contact_intents
                SET attempt_count = attempt_count + 1,
                    last_attempt_at = $attempted_at,
                    next_attempt_at = $retry_at,
                    delivery_status = CASE WHEN attempt_count + 1 >= 8 THEN 'failed' ELSE 'pending' END
                WHERE id = $id;
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$attempted_at", FormatDate(attemptedAt));
            command.Parameters.AddWithValue("$retry_at", FormatDate(retryAt));
            command.ExecuteNonQuery();
        }
    }

    public void ActivatePendingContactIntents()
    {
        lock (_sync)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                UPDATE contact_intents
                SET delivery_status = 'pending'
                WHERE delivery_status = 'pending_configuration';
                """;
            command.ExecuteNonQuery();
        }
    }

    public void DeleteExpiredData(DateTimeOffset eventCutoff, DateTimeOffset sessionCutoff)
    {
        lock (_sync)
        {
            using var transaction = _connection.BeginTransaction();
            foreach (var table in new[] { "chat_events", "contact_intents" })
            {
                using var command = _connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"DELETE FROM {table} WHERE created_at < $event_cutoff;";
                command.Parameters.AddWithValue("$event_cutoff", FormatDate(eventCutoff));
                command.ExecuteNonQuery();
            }

            using var sessions = _connection.CreateCommand();
            sessions.Transaction = transaction;
            sessions.CommandText = "DELETE FROM sessions WHERE last_activity < $cutoff;";
            sessions.Parameters.AddWithValue("$cutoff", FormatDate(sessionCutoff));
            sessions.ExecuteNonQuery();
            transaction.Commit();
        }
    }

    public void Dispose() => _connection.Dispose();

    private void InitializeSchema()
    {
        Execute("""
            CREATE TABLE IF NOT EXISTS sessions (
                session_hash TEXT PRIMARY KEY,
                created_at TEXT NOT NULL,
                last_activity TEXT NOT NULL,
                last_topic TEXT,
                last_project_id TEXT,
                seen_projects TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS game_scores (
                session_hash TEXT NOT NULL REFERENCES sessions(session_hash) ON DELETE CASCADE,
                game_id TEXT NOT NULL,
                score INTEGER NOT NULL CHECK (score >= 0),
                updated_at TEXT NOT NULL,
                PRIMARY KEY (session_hash, game_id)
            );

            CREATE TABLE IF NOT EXISTS game_states (
                session_hash TEXT PRIMARY KEY REFERENCES sessions(session_hash) ON DELETE CASCADE,
                game_id TEXT NOT NULL,
                round INTEGER NOT NULL CHECK (round > 0),
                prompt TEXT NOT NULL,
                accepted_answers TEXT NOT NULL,
                attempts_remaining INTEGER NOT NULL CHECK (attempts_remaining >= 0),
                secret TEXT,
                score INTEGER NOT NULL CHECK (score >= 0),
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS chat_events (
                id INTEGER PRIMARY KEY,
                session_hash TEXT NOT NULL,
                created_at TEXT NOT NULL,
                intent TEXT NOT NULL,
                project_id TEXT,
                blocked_as_injection INTEGER NOT NULL CHECK (blocked_as_injection IN (0, 1))
            );

            CREATE TABLE IF NOT EXISTS contact_intents (
                id INTEGER PRIMARY KEY,
                session_hash TEXT NOT NULL,
                category TEXT NOT NULL,
                created_at TEXT NOT NULL,
                delivery_status TEXT NOT NULL,
                attempt_count INTEGER NOT NULL DEFAULT 0,
                next_attempt_at TEXT NOT NULL,
                last_attempt_at TEXT,
                notified_at TEXT
            );

            CREATE INDEX IF NOT EXISTS ix_chat_events_created_at ON chat_events(created_at);
            CREATE INDEX IF NOT EXISTS ix_contact_intents_pending
                ON contact_intents(delivery_status, next_attempt_at);
            CREATE INDEX IF NOT EXISTS ix_sessions_last_activity ON sessions(last_activity);
            """);
    }

    private void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string FormatDate(DateTimeOffset value) =>
        value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
