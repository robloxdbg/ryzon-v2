using Npgsql;
using NpgsqlTypes;

namespace Rbx.Api.Infrastructure;

public sealed class EngineDataStores(IConfiguration config, ILogger<EngineDataStores> log)
{
    public const int Standard = 0, Ordered = 1;
    public sealed record Entry(string Key, string Value, string? UserIds, string? Metadata, DateTime Created, DateTime Updated);
    public sealed record Store(int Kind, string Name, string Scope, long Bytes, DateTime Modified);

    NpgsqlDataSource? _source;
    readonly object _gate = new();
    readonly HashSet<long> _imported = [];
    DateTime _importedLoaded;
    int _schema;

    NpgsqlDataSource Source
    {
        get
        {
            lock (_gate)
                return _source ??= NpgsqlDataSource.Create(config.GetConnectionString("Default")
                    ?? throw new InvalidOperationException("ConnectionStrings__Default is not set."));
        }
    }

    async Task<NpgsqlConnection> Open()
    {
        var connection = await Source.OpenConnectionAsync();
        if (Volatile.Read(ref _schema) == 0)
        {
            await using var create = new NpgsqlCommand("""
                CREATE TABLE IF NOT EXISTS engine_datastore (
                    "UniverseId" bigint NOT NULL, "Kind" smallint NOT NULL, "Name" text NOT NULL, "Scope" text NOT NULL, "Key" text NOT NULL,
                    "Value" text NOT NULL, "NumberValue" double precision NULL, "UserIds" text NULL, "Metadata" text NULL,
                    "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(), "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
                    PRIMARY KEY ("UniverseId", "Kind", "Name", "Scope", "Key"));
                CREATE INDEX IF NOT EXISTS "IX_engine_datastore_sorted" ON engine_datastore ("UniverseId", "Name", "Scope", "NumberValue") WHERE "Kind" = 1;
                CREATE TABLE IF NOT EXISTS engine_datastore_imports (
                    "UniverseId" bigint PRIMARY KEY, "ImportedAt" timestamp with time zone NOT NULL DEFAULT now(),
                    "Stores" integer NOT NULL, "Keys" integer NOT NULL, "HadGlobalStore" boolean NOT NULL DEFAULT false);
                """, connection);
            await create.ExecuteNonQueryAsync();
            Volatile.Write(ref _schema, 1);
        }
        return connection;
    }

    public async Task<bool> Imported(long universe, bool fresh = false)
    {
        lock (_gate)
            if (!fresh && DateTime.UtcNow - _importedLoaded < TimeSpan.FromSeconds(30)) return _imported.Contains(universe);
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""SELECT "UniverseId" FROM engine_datastore_imports""", connection);
        var ids = new HashSet<long>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync()) ids.Add(reader.GetInt64(0));
        lock (_gate)
        {
            _imported.Clear();
            _imported.UnionWith(ids);
            _importedLoaded = DateTime.UtcNow;
            return _imported.Contains(universe);
        }
    }

    void Forget() { lock (_gate) _importedLoaded = default; }

    static double? NumberOf(int kind, string value) =>
        kind == Ordered && double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;

    public async Task<string?> Get(long universe, int kind, string name, string scope, string key)
    {
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""
            SELECT "Value" FROM engine_datastore WHERE "UniverseId" = $1 AND "Kind" = $2 AND "Name" = $3 AND "Scope" = $4 AND "Key" = $5
            """, connection) { Parameters = { new() { Value = universe }, new() { Value = (short)kind }, new() { Value = name }, new() { Value = scope }, new() { Value = key } } };
        return await command.ExecuteScalarAsync() as string;
    }

    public async Task Set(long universe, int kind, string name, string scope, string key, string value)
    {
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""
            INSERT INTO engine_datastore ("UniverseId", "Kind", "Name", "Scope", "Key", "Value", "NumberValue") VALUES ($1, $2, $3, $4, $5, $6, $7)
            ON CONFLICT ("UniverseId", "Kind", "Name", "Scope", "Key") DO UPDATE SET "Value" = EXCLUDED."Value", "NumberValue" = EXCLUDED."NumberValue", "UpdatedAt" = now()
            """, connection)
        {
            Parameters =
            {
                new() { Value = universe }, new() { Value = (short)kind }, new() { Value = name }, new() { Value = scope }, new() { Value = key },
                new() { Value = value }, new() { Value = (object?)NumberOf(kind, value) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Double },
            },
        };
        await command.ExecuteNonQueryAsync();
    }

    public async Task<long?> Increment(long universe, int kind, string name, string scope, string key, long delta)
    {
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""
            INSERT INTO engine_datastore ("UniverseId", "Kind", "Name", "Scope", "Key", "Value", "NumberValue") VALUES ($1, $2, $3, $4, $5, $6::text, CASE WHEN $2 = 1 THEN $6::double precision END)
            ON CONFLICT ("UniverseId", "Kind", "Name", "Scope", "Key") DO UPDATE
                SET "Value" = (engine_datastore."Value"::bigint + $6)::text,
                    "NumberValue" = CASE WHEN engine_datastore."Kind" = 1 THEN (engine_datastore."Value"::bigint + $6)::double precision END,
                    "UpdatedAt" = now()
            RETURNING "Value"
            """, connection)
        {
            Parameters = { new() { Value = universe }, new() { Value = (short)kind }, new() { Value = name }, new() { Value = scope }, new() { Value = key }, new() { Value = delta } },
        };
        try { return long.TryParse(await command.ExecuteScalarAsync() as string, out var result) ? result : null; }
        catch (PostgresException e) when (e.SqlState is "22P02" or "22003") { return null; }
    }

    public async Task<string?> Remove(long universe, int kind, string name, string scope, string key)
    {
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""
            DELETE FROM engine_datastore WHERE "UniverseId" = $1 AND "Kind" = $2 AND "Name" = $3 AND "Scope" = $4 AND "Key" = $5 RETURNING "Value"
            """, connection) { Parameters = { new() { Value = universe }, new() { Value = (short)kind }, new() { Value = name }, new() { Value = scope }, new() { Value = key } } };
        return await command.ExecuteScalarAsync() as string;
    }

    public async Task<List<(string Key, double Value)>> Sorted(long universe, string name, string scope, int pageSize, bool ascending, double? min, double? max)
    {
        await using var connection = await Open();
        var order = ascending ? "ASC" : "DESC";
        await using var command = new NpgsqlCommand($"""
            SELECT "Key", "NumberValue" FROM engine_datastore
            WHERE "UniverseId" = $1 AND "Kind" = 1 AND "Name" = $2 AND "Scope" = $3 AND "NumberValue" IS NOT NULL
              AND ($4::double precision IS NULL OR "NumberValue" >= $4) AND ($5::double precision IS NULL OR "NumberValue" <= $5)
            ORDER BY "NumberValue" {order}, "Key" {order} LIMIT $6
            """, connection)
        {
            Parameters =
            {
                new() { Value = universe }, new() { Value = name }, new() { Value = scope },
                new() { Value = (object?)min ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Double },
                new() { Value = (object?)max ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Double },
                new() { Value = Math.Clamp(pageSize, 1, 100) },
            },
        };
        var rows = new List<(string, double)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) rows.Add((reader.GetString(0), reader.GetDouble(1)));
        return rows;
    }

    public async Task<List<Store>> Stores(long universe)
    {
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""
            SELECT "Kind", "Name", "Scope", sum(length("Value"))::bigint, max("UpdatedAt") FROM engine_datastore WHERE "UniverseId" = $1
            GROUP BY "Kind", "Name", "Scope" ORDER BY "Name", "Scope"
            """, connection) { Parameters = { new() { Value = universe } } };
        var stores = new List<Store>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) stores.Add(new Store(reader.GetInt16(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3), reader.GetDateTime(4)));
        return stores;
    }

    public async Task<List<Entry>> Entries(long universe, int kind, string name, string scope)
    {
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""
            SELECT "Key", "Value", "UserIds", "Metadata", "CreatedAt", "UpdatedAt" FROM engine_datastore
            WHERE "UniverseId" = $1 AND "Kind" = $2 AND "Name" = $3 AND "Scope" = $4 ORDER BY "Key"
            """, connection) { Parameters = { new() { Value = universe }, new() { Value = (short)kind }, new() { Value = name }, new() { Value = scope } } };
        var entries = new List<Entry>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            entries.Add(new Entry(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetDateTime(4), reader.GetDateTime(5)));
        return entries;
    }

    public async Task Replace(long universe, int kind, string name, string scope, IReadOnlyList<Entry> wanted)
    {
        var current = (await Entries(universe, kind, name, scope)).ToDictionary(e => e.Key);
        var keys = wanted.Select(e => e.Key).ToHashSet();
        await using var connection = await Open();
        await using var transaction = await connection.BeginTransactionAsync();
        foreach (var gone in current.Keys.Where(k => !keys.Contains(k)))
        {
            await using var delete = new NpgsqlCommand("""
                DELETE FROM engine_datastore WHERE "UniverseId" = $1 AND "Kind" = $2 AND "Name" = $3 AND "Scope" = $4 AND "Key" = $5
                """, connection, transaction) { Parameters = { new() { Value = universe }, new() { Value = (short)kind }, new() { Value = name }, new() { Value = scope }, new() { Value = gone } } };
            await delete.ExecuteNonQueryAsync();
        }
        foreach (var entry in wanted)
        {
            if (current.TryGetValue(entry.Key, out var had) && had.Value == entry.Value && had.UserIds == entry.UserIds && had.Metadata == entry.Metadata) continue;
            await Upsert(connection, transaction, universe, kind, name, scope, entry);
        }
        await transaction.CommitAsync();
    }

    static async Task Upsert(NpgsqlConnection connection, NpgsqlTransaction transaction, long universe, int kind, string name, string scope, Entry entry)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO engine_datastore ("UniverseId", "Kind", "Name", "Scope", "Key", "Value", "NumberValue", "UserIds", "Metadata", "CreatedAt", "UpdatedAt")
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
            ON CONFLICT ("UniverseId", "Kind", "Name", "Scope", "Key") DO UPDATE SET "Value" = EXCLUDED."Value", "NumberValue" = EXCLUDED."NumberValue",
                "UserIds" = EXCLUDED."UserIds", "Metadata" = EXCLUDED."Metadata", "UpdatedAt" = EXCLUDED."UpdatedAt"
            """, connection, transaction)
        {
            Parameters =
            {
                new() { Value = universe }, new() { Value = (short)kind }, new() { Value = name }, new() { Value = scope }, new() { Value = entry.Key },
                new() { Value = entry.Value }, new() { Value = (object?)NumberOf(kind, entry.Value) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Double },
                new() { Value = (object?)entry.UserIds ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text },
                new() { Value = (object?)entry.Metadata ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text },
                new() { Value = entry.Created, NpgsqlDbType = NpgsqlDbType.TimestampTz }, new() { Value = entry.Updated, NpgsqlDbType = NpgsqlDbType.TimestampTz },
            },
        };
        await command.ExecuteNonQueryAsync();
    }

    public async Task DeleteStore(long universe, int kind, string name, string scope)
    {
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""
            DELETE FROM engine_datastore WHERE "UniverseId" = $1 AND "Kind" = $2 AND "Name" = $3 AND "Scope" = $4
            """, connection) { Parameters = { new() { Value = universe }, new() { Value = (short)kind }, new() { Value = name }, new() { Value = scope } } };
        await command.ExecuteNonQueryAsync();
    }

    public async Task Import(long universe, IReadOnlyList<(int Kind, string Name, string Scope, IReadOnlyList<Entry> Entries)> stores, bool hadGlobalStore)
    {
        await using var connection = await Open();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var clear = new NpgsqlCommand("""DELETE FROM engine_datastore WHERE "UniverseId" = $1""", connection, transaction) { Parameters = { new() { Value = universe } } })
            await clear.ExecuteNonQueryAsync();
        var keys = 0;
        foreach (var store in stores)
            foreach (var entry in store.Entries)
            {
                await Upsert(connection, transaction, universe, store.Kind, store.Name, store.Scope, entry);
                keys++;
            }
        await using (var mark = new NpgsqlCommand("""
            INSERT INTO engine_datastore_imports ("UniverseId", "Stores", "Keys", "HadGlobalStore") VALUES ($1, $2, $3, $4)
            ON CONFLICT ("UniverseId") DO UPDATE SET "ImportedAt" = now(), "Stores" = EXCLUDED."Stores", "Keys" = EXCLUDED."Keys", "HadGlobalStore" = EXCLUDED."HadGlobalStore"
            """, connection, transaction) { Parameters = { new() { Value = universe }, new() { Value = stores.Count }, new() { Value = keys }, new() { Value = hadGlobalStore } } })
            await mark.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        Forget();
        log.LogInformation("data stores of universe {Universe} moved to the database: {Stores} stores, {Keys} keys", universe, stores.Count, keys);
    }

    public async Task<bool> HadGlobalStore(long universe)
    {
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""SELECT "HadGlobalStore" FROM engine_datastore_imports WHERE "UniverseId" = $1""", connection) { Parameters = { new() { Value = universe } } };
        return await command.ExecuteScalarAsync() is true;
    }

    public async Task Release(long universe)
    {
        await using var connection = await Open();
        await using var command = new NpgsqlCommand("""DELETE FROM engine_datastore_imports WHERE "UniverseId" = $1""", connection) { Parameters = { new() { Value = universe } } };
        await command.ExecuteNonQueryAsync();
        Forget();
    }
}
