using System.Globalization;
using Microsoft.Data.Sqlite;

namespace GrimPlanner.Core.Kitbash;

/// <summary>A build as listed in the builds panel, without loading its parts.</summary>
public sealed record BuildSummary(Guid Id, string Name, string? ModelId, bool IsPreset, DateTime ModifiedUtc, int PartCount);

/// <summary>
/// Sockets per part and saved builds, in an SQLite file in the app's data folder (never in the
/// library). Rows hold JSON, so new fields don't need schema migrations; the schema version is
/// kept in PRAGMA user_version for the day a real migration is needed.
/// </summary>
public sealed class KitbashStore : IDisposable
{
    private const int SchemaVersion = 1;
    private readonly SqliteConnection _connection;
    private readonly object _lock = new();

    public KitbashStore(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        _connection.Open();
        try
        {
            Prepare();
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    private void Prepare()
    {
        Execute("PRAGMA journal_mode = WAL;");
        var version = Convert.ToInt32(Scalar("PRAGMA user_version;"), CultureInfo.InvariantCulture);
        if (version > SchemaVersion)
        {
            throw new InvalidOperationException($"the kitbash database was made by a newer GrimPlanner (schema {version})");
        }
        Execute("""
            CREATE TABLE IF NOT EXISTS part_sockets (
                part_key  TEXT PRIMARY KEY,
                last_path TEXT NOT NULL,
                sockets   TEXT NOT NULL,
                modified  TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS builds (
                id         TEXT PRIMARY KEY,
                name       TEXT NOT NULL,
                model_id   TEXT,
                is_preset  INTEGER NOT NULL DEFAULT 0,
                part_count INTEGER NOT NULL,
                modified   TEXT NOT NULL,
                body       TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS builds_by_model ON builds(model_id, is_preset);
            """);
        Execute($"PRAGMA user_version = {SchemaVersion};");
    }

    /// <summary>Saved sockets of a part, or null when the part was never set up.</summary>
    public IReadOnlyList<Socket>? GetSockets(string partKey)
    {
        lock (_lock)
        {
            using var command = Command("SELECT sockets FROM part_sockets WHERE part_key = $key;", ("$key", partKey));
            return command.ExecuteScalar() is string json ? KitbashJson.Read<List<Socket>>(json) : null;
        }
    }

    public void SaveSockets(string partKey, string lastPath, IReadOnlyList<Socket> sockets)
    {
        lock (_lock)
        {
            using var command = Command("""
                INSERT INTO part_sockets(part_key, last_path, sockets, modified) VALUES ($key, $path, $json, $at)
                ON CONFLICT(part_key) DO UPDATE SET last_path = excluded.last_path, sockets = excluded.sockets, modified = excluded.modified;
                """,
                ("$key", partKey), ("$path", lastPath), ("$json", KitbashJson.Write(sockets.ToList())), ("$at", Now()));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Saves a build; saving a preset makes it the only preset of its model.</summary>
    public void SaveBuild(Build build)
    {
        lock (_lock)
        {
            using var transaction = _connection.BeginTransaction();
            if (build.IsPreset && build.ModelId is not null)
            {
                using var clear = Command("UPDATE builds SET is_preset = 0, body = json_set(body, '$.isPreset', json('false')) WHERE model_id = $model AND id <> $id AND is_preset = 1;",
                    ("$model", build.ModelId), ("$id", build.Id.ToString()));
                clear.Transaction = transaction;
                clear.ExecuteNonQuery();
            }
            using var save = Command("""
                INSERT INTO builds(id, name, model_id, is_preset, part_count, modified, body) VALUES ($id, $name, $model, $preset, $count, $at, $body)
                ON CONFLICT(id) DO UPDATE SET name = excluded.name, model_id = excluded.model_id, is_preset = excluded.is_preset,
                    part_count = excluded.part_count, modified = excluded.modified, body = excluded.body;
                """,
                ("$id", build.Id.ToString()), ("$name", build.Name), ("$model", (object?)build.ModelId ?? DBNull.Value),
                ("$preset", build.IsPreset ? 1 : 0), ("$count", build.Nodes.Count),
                ("$at", build.ModifiedUtc.ToString("O", CultureInfo.InvariantCulture)), ("$body", KitbashJson.Write(build)));
            save.Transaction = transaction;
            save.ExecuteNonQuery();
            transaction.Commit();
        }
    }

    public Build? GetBuild(Guid id) => ReadBuild("SELECT body FROM builds WHERE id = $id;", ("$id", id.ToString()));

    /// <summary>The preset of a library model (its default build), if one was saved.</summary>
    public Build? GetPreset(string modelId) =>
        ReadBuild("SELECT body FROM builds WHERE model_id = $model AND is_preset = 1 LIMIT 1;", ("$model", modelId));

    public IReadOnlyList<BuildSummary> ListBuilds()
    {
        lock (_lock)
        {
            using var command = Command("SELECT id, name, model_id, is_preset, modified, part_count FROM builds ORDER BY modified DESC;");
            using var reader = command.ExecuteReader();
            var builds = new List<BuildSummary>();
            while (reader.Read())
            {
                builds.Add(new BuildSummary(
                    Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetInt32(3) == 1, DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    reader.GetInt32(5)));
            }
            return builds;
        }
    }

    public bool DeleteBuild(Guid id)
    {
        lock (_lock)
        {
            using var command = Command("DELETE FROM builds WHERE id = $id;", ("$id", id.ToString()));
            return command.ExecuteNonQuery() > 0;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _connection.Dispose();
        }
        SqliteConnection.ClearAllPools();
    }

    private Build? ReadBuild(string sql, params (string Name, object Value)[] parameters)
    {
        lock (_lock)
        {
            using var command = Command(sql, parameters);
            return command.ExecuteScalar() is string json ? KitbashJson.Read<Build>(json) : null;
        }
    }

    private SqliteCommand Command(string sql, params (string Name, object Value)[] parameters)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        return command;
    }

    private void Execute(string sql)
    {
        using var command = Command(sql);
        command.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var command = Command(sql);
        return command.ExecuteScalar();
    }

    private static string Now() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
}
