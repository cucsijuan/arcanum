// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Arcanum.CareerService;

/// <summary>
/// The service's own counts, for the operator's dashboard (<see cref="AdminPages"/>). Only aggregates are kept, in the
/// service's database:
/// <list type="bullet">
/// <item><c>metrics_counts</c>: per UTC day, a count per name (requests per route and status class, sign-ins per
/// provider, syncs, lobbies, relayed bytes, client versions) and the day's peaks of open lobbies and connections.</item>
/// <item><c>metrics_active</c>: per UTC day, a keyed hash of each signed-in player and the provider of their sign-in,
/// kept <see cref="ActiveDays"/> days, so active and returning players can be counted without their ids.</item>
/// <item><c>metrics_seen</c>: the same hash and the day it was first seen, for new players per day.</item>
/// </list>
/// The hash key is random, made once and kept in <c>metrics_meta</c>. No addresses, names or ids are kept. Counts gather in
/// memory and go to the database every minute (<see cref="Flush"/>).
/// </summary>
public sealed partial class ServiceMetrics
{
    /// <summary>How many days the daily player hashes are kept.</summary>
    public const int ActiveDays = 90;

    /// <summary>Most different labels (client versions) counted under one prefix a day; the rest count as "other".</summary>
    public const int LabelsPerDay = 40;

    private readonly CareerStore _store;
    private readonly TimeProvider _clock;
    private readonly byte[] _key;
    private readonly object _flushing = new();
    private readonly ConcurrentDictionary<(string Day, string Name), long> _counts = new();
    private readonly ConcurrentDictionary<(string Day, string Name), long> _peaks = new();
    private readonly ConcurrentDictionary<(string Day, string Who, string Via), byte> _active = new();
    private readonly ConcurrentDictionary<(string Day, string Who, string Via), byte> _activeKept = new();
    private readonly ConcurrentDictionary<(string Day, string Prefix), ConcurrentDictionary<string, byte>> _labels = new();
    private string _pruned = "";

    public ServiceMetrics(CareerStore store, TimeProvider clock)
    {
        _store = store;
        _clock = clock;
        Started = clock.GetUtcNow();
        using var db = store.Open();
        CareerStore.Execute(db, """
            CREATE TABLE IF NOT EXISTS metrics_counts (day TEXT NOT NULL, name TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, name));
            CREATE TABLE IF NOT EXISTS metrics_active (day TEXT NOT NULL, who TEXT NOT NULL, via TEXT NOT NULL, PRIMARY KEY (day, who, via));
            CREATE TABLE IF NOT EXISTS metrics_seen (who TEXT PRIMARY KEY, day TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS metrics_meta (name TEXT PRIMARY KEY, value BLOB NOT NULL);
            """);
        CareerStore.Execute(db, "INSERT OR IGNORE INTO metrics_meta (name, value) VALUES ('key', $k)", ("$k", RandomNumberGenerator.GetBytes(32)));
        CareerStore.Execute(db, "INSERT OR IGNORE INTO metrics_meta (name, value) VALUES ('since', $s)", ("$s", Encoding.UTF8.GetBytes(Day(clock.GetUtcNow()))));
        using var read = CareerStore.Command(db, "SELECT value FROM metrics_meta WHERE name = 'key'");
        _key = (byte[])read.ExecuteScalar()!;
    }

    public CareerStore Store => _store;
    public TimeProvider Clock => _clock;

    /// <summary>When this process started (shown as the uptime).</summary>
    public DateTimeOffset Started { get; }

    public static string Day(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd");

    private string Today => Day(_clock.GetUtcNow());

    /// <summary>Adds to today's count of <paramref name="name"/>.</summary>
    public void Count(string name, long n = 1) => _counts.AddOrUpdate((Today, name), n, (_, old) => old + n);

    /// <summary>Today's count of a label under a prefix (a client version, say): odd text or too many labels count as "other".</summary>
    public void CountLabel(string prefix, string? label)
    {
        var day = Today;
        var shown = label is { Length: > 0 and <= 48 } && LabelText().IsMatch(label) ? label : "other";
        var seen = _labels.GetOrAdd((day, prefix), _ => new ConcurrentDictionary<string, byte>());
        if (!seen.ContainsKey(shown))
        {
            if (seen.Count >= LabelsPerDay) shown = "other";
            else seen.TryAdd(shown, 0);
        }
        Count($"{prefix}|{shown}");
    }

    /// <summary>Keeps the highest value of <paramref name="name"/> seen today (open lobbies, say).</summary>
    public void Peak(string name, long value) => _peaks.AddOrUpdate((Today, name), value, (_, old) => Math.Max(old, value));

    /// <summary>A signed-in player was seen today, through <paramref name="via"/> (discord, google, device or unknown).</summary>
    public void Active(string player, string via)
    {
        var entry = (Today, Hash(player), via);
        if (_activeKept.ContainsKey(entry)) return;
        _active.TryAdd(entry, 0);
    }

    /// <summary>The keyed hash a player is counted by: the same player gives the same hash, which can't be turned back into the id.</summary>
    public string Hash(string player) => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(player)), 0, 16).ToLowerInvariant();

    /// <summary>Writes what gathered in memory to the database, and drops player hashes past <see cref="ActiveDays"/> once a day.</summary>
    public void Flush()
    {
        lock (_flushing)
        {
            using var db = _store.Open();
            using var transaction = db.BeginTransaction();
            foreach (var key in _counts.Keys)
            {
                if (!_counts.TryRemove(key, out var n) || n == 0) continue;
                Run(db, transaction, "INSERT INTO metrics_counts (day, name, n) VALUES ($d, $n, $v) ON CONFLICT(day, name) DO UPDATE SET n = n + $v",
                    ("$d", key.Day), ("$n", key.Name), ("$v", n));
            }
            foreach (var key in _peaks.Keys)
            {
                if (!_peaks.TryRemove(key, out var n)) continue;
                Run(db, transaction, "INSERT INTO metrics_counts (day, name, n) VALUES ($d, $n, $v) ON CONFLICT(day, name) DO UPDATE SET n = MAX(n, $v)",
                    ("$d", key.Day), ("$n", key.Name), ("$v", n));
            }
            foreach (var key in _active.Keys)
            {
                if (!_active.TryRemove(key, out _)) continue;
                Run(db, transaction, "INSERT OR IGNORE INTO metrics_active (day, who, via) VALUES ($d, $w, $v)", ("$d", key.Day), ("$w", key.Who), ("$v", key.Via));
                Run(db, transaction, "INSERT OR IGNORE INTO metrics_seen (who, day) VALUES ($w, $d)", ("$w", key.Who), ("$d", key.Day));
                _activeKept.TryAdd(key, 0);
            }
            var today = Today;
            if (_pruned != today)
            {
                var oldest = Day(_clock.GetUtcNow().AddDays(-ActiveDays));
                Run(db, transaction, "DELETE FROM metrics_active WHERE day < $d", ("$d", oldest));
                foreach (var key in _activeKept.Keys.Where(k => k.Day != today)) _activeKept.TryRemove(key, out _);
                foreach (var key in _labels.Keys.Where(k => k.Day != today)) _labels.TryRemove(key, out _);
                _pruned = today;
            }
            transaction.Commit();
        }
    }

    private static void Run(SqliteConnection db, SqliteTransaction transaction, string sql, params (string, object?)[] values)
    {
        using var command = CareerStore.Command(db, sql, values);
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }

    /// <summary>The route a request matched (its pattern, never the values in it), for the per-route counts.</summary>
    public static string RouteOf(HttpContext http) =>
        http.GetEndpoint() is RouteEndpoint route ? $"{http.Request.Method} {route.RoutePattern.RawText}" : "(no route)";

    /// <summary>The status class a route's count goes under: 1xx (WebSockets), 2xx, 3xx, 4xx, 429 (rate limited) or 5xx.</summary>
    public static string StatusClass(int status) => status == 429 ? "429" : $"{Math.Clamp(status / 100, 1, 5)}xx";

    /// <summary>Counts each request under its route and status class (<c>http|GET /cloud/{name}|2xx</c>).</summary>
    public async Task CountRequest(HttpContext http, Func<Task> next)
    {
        try
        {
            await next();
        }
        catch
        {
            Count($"http|{RouteOf(http)}|5xx");
            throw;
        }
        // A WebSocket's request ends when the socket closes; 101 is what it was answered.
        int status = http.WebSockets.IsWebSocketRequest && http.Response.StatusCode == 200 ? 101 : http.Response.StatusCode;
        Count($"http|{RouteOf(http)}|{StatusClass(status)}");
    }

    /// <summary>What the provider of an online-services ID token is, from its external account claim (<c>act.eat</c>).</summary>
    public static string ProviderOf(string? externalAccountType) => (externalAccountType ?? "").ToLowerInvariant() switch
    {
        "" => "unknown",
        var t when t.Contains("discord") => "discord",
        var t when t.Contains("google") || t == "openid" => "google",
        var t when t.Contains("device") => "device",
        _ => "other",
    };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._+@:-]*$")] private static partial Regex LabelText();
}
