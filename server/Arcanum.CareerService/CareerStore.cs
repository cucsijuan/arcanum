// SPDX-License-Identifier: AGPL-3.0-or-later
using System.IO.Compression;
using Arcanum.Data.Career;
using Microsoft.Data.Sqlite;

namespace Arcanum.CareerService;

/// <summary>
/// The service's database (SQLite, in the service's state folder): each player's checked career, and the syncs it
/// refused (kept for review). One connection per call; SQLite serializes the writes.
/// </summary>
public sealed class CareerStore
{
    private readonly string _connection;

    public CareerStore(IConfiguration configuration)
    {
        var folder = configuration["Career:DataDir"] ?? Environment.GetEnvironmentVariable("STATE_DIRECTORY") ?? "data";
        Directory.CreateDirectory(folder);
        _connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, "career.db"), Pooling = false }.ToString();
        using var db = Open();
        Execute(db, """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS careers (player TEXT PRIMARY KEY, data BLOB NOT NULL, updated TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS refused (id INTEGER PRIMARY KEY, player TEXT NOT NULL, at TEXT NOT NULL, reason TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS cloud (player TEXT NOT NULL, name TEXT NOT NULL, data BLOB NOT NULL, updated TEXT NOT NULL,
                                              PRIMARY KEY (player, name));
            CREATE TABLE IF NOT EXISTS relay_keys (id TEXT PRIMARY KEY, player TEXT NOT NULL, key BLOB NOT NULL, created TEXT NOT NULL, used TEXT);
            """);
    }

    public SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    public static void Execute(SqliteConnection db, string sql, params (string Name, object? Value)[] values)
    {
        using var command = Command(db, sql, values);
        command.ExecuteNonQuery();
    }

    public static SqliteCommand Command(SqliteConnection db, string sql, params (string Name, object? Value)[] values)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public CheckedCareer? Career(SqliteConnection db, string player)
    {
        using var command = Command(db, "SELECT data FROM careers WHERE player = $p", ("$p", player));
        return command.ExecuteScalar() is byte[] data ? CareerChecker.Read(Unzip(data)) : null;
    }

    public void Save(SqliteConnection db, string player, CheckedCareer career) =>
        Execute(db, "INSERT INTO careers (player, data, updated) VALUES ($p, $d, $u) ON CONFLICT(player) DO UPDATE SET data = $d, updated = $u",
            ("$p", player), ("$d", Zip(CareerChecker.Write(career))), ("$u", DateTime.UtcNow.ToString("O")));

    public void Refused(SqliteConnection db, string player, string reason) =>
        Execute(db, "INSERT INTO refused (player, at, reason) VALUES ($p, $a, $r)", ("$p", player), ("$a", DateTime.UtcNow.ToString("O")), ("$r", reason));

    // ------------------------------------------------------------------ relay keys (CareerRelay)

    /// <summary>The most relay keys a player keeps (one for each device that checks its career through a relay).</summary>
    public const int RelayKeysPerPlayer = 4;

    /// <summary>Gives the player a new relay key; their oldest go past <see cref="RelayKeysPerPlayer"/>.</summary>
    public RelayKey NewRelayKey(SqliteConnection db, string player)
    {
        var key = CareerRelay.NewKey();
        Execute(db, "INSERT INTO relay_keys (id, player, key, created) VALUES ($i, $p, $k, $c)",
            ("$i", key.Id), ("$p", player), ("$k", key.KeyBytes()), ("$c", DateTime.UtcNow.ToString("O")));
        Execute(db, "DELETE FROM relay_keys WHERE player = $p AND id NOT IN (SELECT id FROM relay_keys WHERE player = $p ORDER BY created DESC LIMIT $n)",
            ("$p", player), ("$n", RelayKeysPerPlayer));
        return key;
    }

    /// <summary>The player and secret of a relay key, or null when there is no such key.</summary>
    public (string Player, byte[] Key)? RelayKeyOf(SqliteConnection db, string id)
    {
        using var command = Command(db, "SELECT player, key FROM relay_keys WHERE id = $i", ("$i", id));
        using var row = command.ExecuteReader();
        return row.Read() ? (row.GetString(0), (byte[])row[1]) : null;
    }

    /// <summary>Notes when a relay key was last used.</summary>
    public void RelayKeyUsed(SqliteConnection db, string id) =>
        Execute(db, "UPDATE relay_keys SET used = $u WHERE id = $i", ("$i", id), ("$u", DateTime.UtcNow.ToString("O")));

    // ------------------------------------------------------------------ the players' cloud files

    /// <summary>Largest cloud file, and how many a player may keep (a career with all its decks is tens of kilobytes).</summary>
    public const int CloudFileLimit = 1 << 20, CloudFilesPerPlayer = 8;

    /// <summary>The cloud file the game keeps the career in (its save and the career's other files, a <c>CareerBundle</c>).</summary>
    public const string CareerCloudName = "career.zip";

    /// <summary>A cloud file's name: lower case letters, digits, dots, dashes and underscores (career.zip).</summary>
    public static bool CloudName(string name) => System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z0-9][a-z0-9._-]{0,63}$");

    public byte[]? CloudFile(SqliteConnection db, string player, string name)
    {
        using var command = Command(db, "SELECT data FROM cloud WHERE player = $p AND name = $n", ("$p", player), ("$n", name));
        return command.ExecuteScalar() as byte[];
    }

    /// <summary>Keeps the file; false when the player already keeps as many other files as allowed.</summary>
    public bool SaveCloudFile(SqliteConnection db, string player, string name, byte[] data)
    {
        using var transaction = db.BeginTransaction();
        using (var count = Command(db, "SELECT COUNT(*) FROM cloud WHERE player = $p AND name <> $n", ("$p", player), ("$n", name)))
        {
            count.Transaction = transaction;
            if (Convert.ToInt32(count.ExecuteScalar()) >= CloudFilesPerPlayer) return false;
        }
        using (var save = Command(db, "INSERT INTO cloud (player, name, data, updated) VALUES ($p, $n, $d, $u) " +
                   "ON CONFLICT(player, name) DO UPDATE SET data = $d, updated = $u",
                   ("$p", player), ("$n", name), ("$d", data), ("$u", DateTime.UtcNow.ToString("O"))))
        {
            save.Transaction = transaction;
            save.ExecuteNonQuery();
        }
        transaction.Commit();
        return true;
    }

    private static byte[] Zip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal)) gzip.Write(data);
        return output.ToArray();
    }

    private static byte[] Unzip(byte[] data)
    {
        using var gzip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }
}
