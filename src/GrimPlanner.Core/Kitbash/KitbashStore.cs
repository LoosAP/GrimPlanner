using System.Globalization;
using GrimPlanner.Core.Army;
using GrimPlanner.Core.Collection;
using GrimPlanner.Core.Painting;
using Microsoft.Data.Sqlite;

namespace GrimPlanner.Core.Kitbash;

/// <summary>An army list as listed in the army tab, without loading its units.</summary>
public sealed record ArmySummary(Guid Id, string Name, string CatalogueName, DateTime ModifiedUtc, int UnitCount);

/// <summary>A build as listed in the builds panel, without loading its parts.</summary>
public sealed record BuildSummary(Guid Id, string Name, string? ModelId, bool IsPreset, DateTime ModifiedUtc, int PartCount);

/// <summary>
/// Sockets per part and saved builds, in an SQLite file in the app's data folder (never in the
/// library). Rows hold JSON, so new fields don't need schema migrations; the schema version is
/// kept in PRAGMA user_version for the day a real migration is needed.
/// </summary>
public sealed class KitbashStore : IDisposable
{
    private const int SchemaVersion = 4;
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
            CREATE TABLE IF NOT EXISTS part_regions (
                part_key  TEXT PRIMARY KEY,
                last_path TEXT NOT NULL,
                body      TEXT NOT NULL,
                modified  TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS paint_schemes (
                id       TEXT PRIMARY KEY,
                body     TEXT NOT NULL,
                modified TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS custom_paints (
                id       TEXT PRIMARY KEY,
                body     TEXT NOT NULL,
                modified TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS army_lists (
                id           TEXT PRIMARY KEY,
                name         TEXT NOT NULL,
                catalogue    TEXT NOT NULL,
                unit_count   INTEGER NOT NULL,
                modified     TEXT NOT NULL,
                body         TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS model_datasheets (
                model_id     TEXT NOT NULL,
                catalogue_id TEXT NOT NULL,
                datasheet_id TEXT NOT NULL,
                modified     TEXT NOT NULL,
                PRIMARY KEY (model_id, catalogue_id));
            CREATE INDEX IF NOT EXISTS model_datasheets_by_sheet ON model_datasheets(catalogue_id, datasheet_id);
            CREATE TABLE IF NOT EXISTS collection_status (
                model_id TEXT PRIMARY KEY,
                status   TEXT NOT NULL,
                modified TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS owned_paints (
                paint_id TEXT PRIMARY KEY,
                modified TEXT NOT NULL);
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

    /// <summary>Forgets a part's saved sockets: it gets proposals again.</summary>
    public bool DeleteSockets(string partKey)
    {
        lock (_lock)
        {
            using var command = Command("DELETE FROM part_sockets WHERE part_key = $key;", ("$key", partKey));
            return command.ExecuteNonQuery() > 0;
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

    /// <summary>Saved painting regions of a part, or null when it was never split (or the data is unreadable).</summary>
    public PartRegions? GetRegions(string partKey)
    {
        lock (_lock)
        {
            using var command = Command("SELECT body FROM part_regions WHERE part_key = $key;", ("$key", partKey));
            if (command.ExecuteScalar() is not string json)
            {
                return null;
            }
            try
            {
                var stored = KitbashJson.Read<StoredRegions>(json);
                if (stored.VertexRegion is null || stored.Regions is null)
                {
                    return null;
                }
                var bytes = Convert.FromBase64String(stored.VertexRegion);
                var regions = new PartRegions
                {
                    VertexCount = stored.VertexCount,
                    VertexRegion = new ushort[bytes.Length / 2],
                    Regions = stored.Regions,
                };
                Buffer.BlockCopy(bytes, 0, regions.VertexRegion, 0, bytes.Length / 2 * 2);
                regions.Validate();
                return regions;
            }
            catch (Exception e) when (e is FormatException or ArgumentException or System.Text.Json.JsonException)
            {
                return null; // found again from the mesh; roles fixed by hand are lost, which beats a crash
            }
        }
    }

    public void SaveRegions(string partKey, string lastPath, PartRegions regions)
    {
        var bytes = new byte[regions.VertexRegion.Length * 2];
        Buffer.BlockCopy(regions.VertexRegion, 0, bytes, 0, bytes.Length);
        var json = KitbashJson.Write(new StoredRegions(regions.VertexCount, Convert.ToBase64String(bytes), regions.Regions));
        lock (_lock)
        {
            using var command = Command("""
                INSERT INTO part_regions(part_key, last_path, body, modified) VALUES ($key, $path, $json, $at)
                ON CONFLICT(part_key) DO UPDATE SET last_path = excluded.last_path, body = excluded.body, modified = excluded.modified;
                """,
                ("$key", partKey), ("$path", lastPath), ("$json", json), ("$at", Now()));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Region indices as little-endian ushorts in base64: a fifth of the size of a JSON array.</summary>
    private sealed record StoredRegions(int VertexCount, string VertexRegion, List<PaintRegion> Regions);

    /// <summary>The user's own and changed paint schemes.</summary>
    public IReadOnlyList<ChapterScheme> ListSchemes() => ReadAll<ChapterScheme>("SELECT body FROM paint_schemes ORDER BY id;", s => s.Validate());

    public void SaveScheme(ChapterScheme scheme) =>
        Upsert("paint_schemes", scheme.Id, KitbashJson.Write(scheme));

    public bool DeleteScheme(string id) => Delete("paint_schemes", id);

    /// <summary>The bundled paints plus the user's own.</summary>
    public PaintCatalog LoadPaintCatalog() => PaintCatalog.WithBuiltIn(ListPaints());

    /// <summary>The built-in schemes plus the user's own.</summary>
    public IReadOnlyList<ChapterScheme> LoadSchemes() => SchemeLibrary.BuiltIn.Concat(ListSchemes()).ToList();

    /// <summary>Paints the user added to the catalogue.</summary>
    public IReadOnlyList<Paint> ListPaints() => ReadAll<Paint>("SELECT body FROM custom_paints ORDER BY id;", p =>
    {
        if (!Paint.IsValidCustom(p))
        {
            throw new FormatException("bad custom paint");
        }
    }).Select(p => p.Normalized()).ToList();

    public void SavePaint(Paint paint)
    {
        if (!paint.IsCustom)
        {
            throw new ArgumentException("only custom paints are stored", nameof(paint));
        }
        Upsert("custom_paints", paint.Id, KitbashJson.Write(paint));
    }

    public bool DeletePaint(string id) => Delete("custom_paints", id);

    public void SaveArmyList(ArmyList list)
    {
        lock (_lock)
        {
            using var command = Command("""
                INSERT INTO army_lists(id, name, catalogue, unit_count, modified, body) VALUES ($id, $name, $catalogue, $count, $at, $body)
                ON CONFLICT(id) DO UPDATE SET name = excluded.name, catalogue = excluded.catalogue, unit_count = excluded.unit_count,
                    modified = excluded.modified, body = excluded.body;
                """,
                ("$id", list.Id.ToString()), ("$name", list.Name), ("$catalogue", list.CatalogueName), ("$count", list.Units.Count),
                ("$at", list.ModifiedUtc.ToString("O", CultureInfo.InvariantCulture)), ("$body", KitbashJson.Write(list)));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>A saved list, or null when it is missing or its row can't be read.</summary>
    public ArmyList? GetArmyList(Guid id)
    {
        lock (_lock)
        {
            using var command = Command("SELECT body FROM army_lists WHERE id = $id;", ("$id", id.ToString()));
            if (command.ExecuteScalar() is not string json)
            {
                return null;
            }
            try
            {
                var read = KitbashJson.Read<ArmyList>(json);
                // the row's id wins, so saving again updates this row instead of adding one
                var list = new ArmyList
                {
                    Id = id,
                    Name = read.Name ?? string.Empty,
                    SystemId = read.SystemId ?? string.Empty,
                    SystemName = read.SystemName ?? string.Empty,
                    CatalogueId = read.CatalogueId ?? string.Empty,
                    CatalogueName = read.CatalogueName ?? string.Empty,
                    PointsLimit = read.PointsLimit,
                    ModifiedUtc = read.ModifiedUtc,
                };
                foreach (var unit in read.Units ?? new List<ListUnit>())
                {
                    if (string.IsNullOrEmpty(unit?.DatasheetId) || list.Units.Count >= ArmyList.MaxUnits)
                    {
                        continue;
                    }
                    unit.Wargear ??= new Dictionary<string, string>();
                    unit.Name ??= string.Empty;
                    if (unit.Status is { } status && !Enum.IsDefined(status))
                    {
                        unit.Status = null; // a number the app doesn't know
                    }
                    list.Units.Add(unit);
                }
                return list;
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }
    }

    public IReadOnlyList<ArmySummary> ListArmyLists()
    {
        lock (_lock)
        {
            using var command = Command("SELECT id, name, catalogue, modified, unit_count FROM army_lists ORDER BY modified DESC;");
            using var reader = command.ExecuteReader();
            var lists = new List<ArmySummary>();
            while (reader.Read())
            {
                if (!Guid.TryParse(reader.GetString(0), out var id))
                {
                    continue; // one broken row should not hide the others
                }
                var modified = DateTime.TryParse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : DateTime.MinValue;
                lists.Add(new ArmySummary(id, reader.GetString(1), reader.GetString(2), modified, reader.GetInt32(4)));
            }
            return lists;
        }
    }

    public bool DeleteArmyList(Guid id)
    {
        lock (_lock)
        {
            using var command = Command("DELETE FROM army_lists WHERE id = $id;", ("$id", id.ToString()));
            return command.ExecuteNonQuery() > 0;
        }
    }

    /// <summary>Sets a library model's collection status; null removes it.</summary>
    public void SetModelStatus(string modelId, CollectionStatus? status)
    {
        lock (_lock)
        {
            using var command = status is { } value
                ? Command("""
                    INSERT INTO collection_status(model_id, status, modified) VALUES ($model, $status, $at)
                    ON CONFLICT(model_id) DO UPDATE SET status = excluded.status, modified = excluded.modified;
                    """, ("$model", modelId), ("$status", value.ToString()), ("$at", Now()))
                : Command("DELETE FROM collection_status WHERE model_id = $model;", ("$model", modelId));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Every model with a collection status; unknown values in the table are skipped.</summary>
    public IReadOnlyDictionary<string, CollectionStatus> ModelStatuses()
    {
        lock (_lock)
        {
            using var command = Command("SELECT model_id, status FROM collection_status;");
            using var reader = command.ExecuteReader();
            var statuses = new Dictionary<string, CollectionStatus>(StringComparer.Ordinal);
            while (reader.Read())
            {
                if (Enum.TryParse<CollectionStatus>(reader.GetString(1), out var status) && Enum.IsDefined(status))
                {
                    statuses[reader.GetString(0)] = status;
                }
            }
            return statuses;
        }
    }

    /// <summary>Paint ids the user has on the shelf.</summary>
    public IReadOnlySet<string> OwnedPaints()
    {
        lock (_lock)
        {
            using var command = Command("SELECT paint_id FROM owned_paints;");
            using var reader = command.ExecuteReader();
            var owned = new HashSet<string>(StringComparer.Ordinal);
            while (reader.Read())
            {
                owned.Add(reader.GetString(0));
            }
            return owned;
        }
    }

    public void SetOwned(string paintId, bool owned)
    {
        lock (_lock)
        {
            using var command = owned
                ? Command("INSERT INTO owned_paints(paint_id, modified) VALUES ($id, $at) ON CONFLICT(paint_id) DO NOTHING;", ("$id", paintId), ("$at", Now()))
                : Command("DELETE FROM owned_paints WHERE paint_id = $id;", ("$id", paintId));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Remembers which datasheet a library model stands for (a named character as a Captain).</summary>
    public void LinkModel(string modelId, string catalogueId, string datasheetId)
    {
        lock (_lock)
        {
            using var command = Command("""
                INSERT INTO model_datasheets(model_id, catalogue_id, datasheet_id, modified) VALUES ($model, $catalogue, $sheet, $at)
                ON CONFLICT(model_id, catalogue_id) DO UPDATE SET datasheet_id = excluded.datasheet_id, modified = excluded.modified;
                """,
                ("$model", modelId), ("$catalogue", catalogueId), ("$sheet", datasheetId), ("$at", Now()));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>The datasheet a model was linked to in this catalogue, if any.</summary>
    public string? DatasheetForModel(string modelId, string catalogueId)
    {
        lock (_lock)
        {
            using var command = Command("SELECT datasheet_id FROM model_datasheets WHERE model_id = $model AND catalogue_id = $catalogue;",
                ("$model", modelId), ("$catalogue", catalogueId));
            return command.ExecuteScalar() as string;
        }
    }

    /// <summary>The model most recently linked to a datasheet, to suggest it when the datasheet is added.</summary>
    public string? ModelForDatasheet(string catalogueId, string datasheetId)
    {
        lock (_lock)
        {
            using var command = Command(
                "SELECT model_id FROM model_datasheets WHERE catalogue_id = $catalogue AND datasheet_id = $sheet ORDER BY modified DESC LIMIT 1;",
                ("$catalogue", catalogueId), ("$sheet", datasheetId));
            return command.ExecuteScalar() as string;
        }
    }

    private IReadOnlyList<T> ReadAll<T>(string sql, Action<T> check)
    {
        lock (_lock)
        {
            using var command = Command(sql);
            using var reader = command.ExecuteReader();
            var items = new List<T>();
            while (reader.Read())
            {
                try
                {
                    var item = KitbashJson.Read<T>(reader.GetString(0));
                    check(item);
                    items.Add(item);
                }
                catch (Exception e) when (e is FormatException or System.Text.Json.JsonException)
                {
                    // one broken row should not hide the others
                }
            }
            return items;
        }
    }

    private void Upsert(string table, string id, string json)
    {
        lock (_lock)
        {
            using var command = Command($"""
                INSERT INTO {table}(id, body, modified) VALUES ($id, $json, $at)
                ON CONFLICT(id) DO UPDATE SET body = excluded.body, modified = excluded.modified;
                """,
                ("$id", id), ("$json", json), ("$at", Now()));
            command.ExecuteNonQuery();
        }
    }

    private bool Delete(string table, string id)
    {
        lock (_lock)
        {
            using var command = Command($"DELETE FROM {table} WHERE id = $id;", ("$id", id));
            return command.ExecuteNonQuery() > 0;
        }
    }

    /// <summary>Every library model id something is saved under: builds, collection statuses, datasheet links, list units.</summary>
    public IReadOnlyList<string> SavedModelIds()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        lock (_lock)
        {
            foreach (var sql in new[]
            {
                "SELECT DISTINCT model_id FROM builds WHERE model_id IS NOT NULL;",
                "SELECT DISTINCT model_id FROM collection_status;",
                "SELECT DISTINCT model_id FROM model_datasheets;",
            })
            {
                using var command = Command(sql);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    ids.Add(reader.GetString(0));
                }
            }
        }
        foreach (var summary in ListArmyLists())
        {
            if (GetArmyList(summary.Id) is { } list)
            {
                foreach (var unit in list.Units.Where(u => u.ModelId is not null))
                {
                    ids.Add(unit.ModelId!);
                }
            }
        }
        return ids.ToList();
    }

    /// <summary>
    /// Moves everything saved under an old model id to its new id (see <see cref="Library.ModelMoves"/>).
    /// Where the new id already has its own status or datasheet link, that one is kept.
    /// Returns how many rows or list units changed.
    /// </summary>
    public int RemapModelIds(IReadOnlyDictionary<string, string> moves)
    {
        if (moves.Count == 0)
        {
            return 0;
        }
        var changed = 0;
        lock (_lock)
        {
            using var transaction = _connection.BeginTransaction();
            foreach (var (from, to) in moves)
            {
                foreach (var sql in new[]
                {
                    "UPDATE OR IGNORE collection_status SET model_id = $to WHERE model_id = $from;",
                    "DELETE FROM collection_status WHERE model_id = $from;",
                    "UPDATE OR IGNORE model_datasheets SET model_id = $to WHERE model_id = $from;",
                    "DELETE FROM model_datasheets WHERE model_id = $from;",
                    // a model keeps one preset: the one it already has under its new id wins
                    "UPDATE builds SET is_preset = 0, body = json_set(body, '$.isPreset', json('false')) WHERE model_id = $from AND is_preset = 1 AND EXISTS (SELECT 1 FROM builds WHERE model_id = $to AND is_preset = 1);",
                    "UPDATE builds SET model_id = $to, body = json_set(body, '$.modelId', $to) WHERE model_id = $from;",
                })
                {
                    using var command = Command(sql, ("$from", from), ("$to", to));
                    command.Transaction = transaction;
                    var rows = command.ExecuteNonQuery();
                    if (!sql.Contains("is_preset = 0", StringComparison.Ordinal))
                    {
                        changed += rows; // a leftover row deleted in favour of the new id's own counts too
                    }
                }
            }
            transaction.Commit();
        }
        // lists are rewritten one by one after the SQL part; if one fails, the next scan finds its old ids again and finishes
        foreach (var summary in ListArmyLists())
        {
            if (GetArmyList(summary.Id) is not { } list)
            {
                continue;
            }
            var units = list.Units.Where(u => u.ModelId is not null && moves.ContainsKey(u.ModelId)).ToList();
            foreach (var unit in units)
            {
                unit.ModelId = moves[unit.ModelId!];
            }
            if (units.Count > 0)
            {
                SaveArmyList(list);
                changed += units.Count;
            }
        }
        return changed;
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
