// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using Microsoft.Data.Sqlite;

namespace Arcanum.CareerService;

/// <summary>One number of the dashboard's summary.</summary>
public sealed record MetricsFigure(string Id, string Label, long Value, string Unit = "", string Note = "");

/// <summary>A daily series: one value per day of <see cref="MetricsReport.Days"/> for each line.</summary>
public sealed record MetricsSeries(string Id, string Title, string Unit, IReadOnlyList<MetricsLine> Lines, string Note = "");

/// <summary>
/// A line of a series. Its total (shown in the legend) is the sum of its days, or for <see cref="Kind"/> "highest" (a
/// daily peak) its highest day, or for "average" (daily active players) the average day.
/// </summary>
public sealed record MetricsLine(string Label, IReadOnlyList<long> Values, string Kind = "sum")
{
    public long Total => Kind switch
    {
        "highest" => Values.DefaultIfEmpty(0).Max(),
        "average" => Values.Count == 0 ? 0 : (long)Math.Round(Values.Average()),
        _ => Values.Sum(),
    };
}

/// <summary>A route's requests over the report's days, by status class.</summary>
public sealed record MetricsRoute(string Route, long Requests, long Upgraded, long Ok, long Redirect, long ClientError, long Limited, long ServerError);

/// <summary>A label (a client version, a provider) and its count.</summary>
public sealed record MetricsLabel(string Group, string Label, long Count);

/// <summary>What is open right now (memory only).</summary>
public sealed record MetricsLive(int Lobbies, int ListedLobbies, int Guests, int SignInsWaiting, long UptimeSeconds, IReadOnlyList<MetricsLabel> LobbiesByVersion);

/// <summary>
/// The operator's dashboard data: aggregates only, never a row about one player. Computed from the service's own tables
/// (careers, cloud, relay keys, refused syncs, events) and the counts <see cref="ServiceMetrics"/> keeps.
/// </summary>
public sealed record MetricsReport(DateTimeOffset Generated, string CountingSince, IReadOnlyList<string> Days, IReadOnlyList<MetricsFigure> Summary,
    IReadOnlyList<MetricsSeries> Series, IReadOnlyList<MetricsLabel> Providers, IReadOnlyList<MetricsLabel> Versions, IReadOnlyList<MetricsRoute> Routes,
    MetricsLive Live)
{
    /// <summary>The day windows the dashboard offers.</summary>
    public static readonly int[] Windows = [7, 30, 90];

    public static MetricsReport Build(ServiceMetrics metrics, int days, MetricsLive live)
    {
        metrics.Flush();
        days = Math.Clamp(days, 1, ServiceMetrics.ActiveDays);
        var now = metrics.Clock.GetUtcNow();
        var dayList = Enumerable.Range(0, days).Select(i => ServiceMetrics.Day(now.AddDays(i - days + 1))).ToList();
        var from = dayList[0];
        string Ago(int d) => now.UtcDateTime.AddDays(-d).ToString("O");
        string AgoDay(int d) => ServiceMetrics.Day(now.AddDays(1 - d));

        using var db = metrics.Store.Open();
        bool events = HasTable(db, "checkins") && HasTable(db, "tables");

        // ---- the counts, by day and name
        var counts = new Dictionary<string, Dictionary<string, long>>();
        using (var read = CareerStore.Command(db, "SELECT day, name, n FROM metrics_counts WHERE day >= $f", ("$f", from)))
        using (var row = read.ExecuteReader())
            while (row.Read())
            {
                if (!counts.TryGetValue(row.GetString(1), out var byDay)) counts[row.GetString(1)] = byDay = new();
                byDay[row.GetString(0)] = row.GetInt64(2);
            }
        long[] Counted(params string[] names) => dayList.Select(d => names.Sum(n => counts.GetValueOrDefault(n)?.GetValueOrDefault(d) ?? 0)).ToArray();
        long[] CountedWhere(Func<string, bool> match)
        {
            var names = counts.Keys.Where(match).ToArray();
            return Counted(names);
        }
        long[] Daily(string sql) => Grouped(db, sql, from, dayList);

        // ---- the summary
        string players = "SELECT player FROM careers UNION SELECT player FROM cloud UNION SELECT player FROM relay_keys"
                         + (events ? " UNION SELECT player FROM checkins" : "");
        var summary = new List<MetricsFigure>
        {
            new("players", "Players with data", Scalar(db, $"SELECT COUNT(*) FROM ({players})"), Note: "careers, cloud files, relay keys or check-ins"),
            new("active1", "Active today", Scalar(db, "SELECT COUNT(DISTINCT who) FROM metrics_active WHERE day >= $d", ("$d", AgoDay(1))), Note: "signed-in requests"),
            new("active7", "Active · 7 days", Scalar(db, "SELECT COUNT(DISTINCT who) FROM metrics_active WHERE day >= $d", ("$d", AgoDay(7)))),
            new("active30", "Active · 30 days", Scalar(db, "SELECT COUNT(DISTINCT who) FROM metrics_active WHERE day >= $d", ("$d", AgoDay(30)))),
            new("seen", "Players seen", Scalar(db, "SELECT COUNT(*) FROM metrics_seen"), Note: "since counting began"),
            new("careers", "Checked careers", Scalar(db, "SELECT COUNT(*) FROM careers")),
            new("careers7", "Careers synced · 7 days", Scalar(db, "SELECT COUNT(*) FROM careers WHERE updated >= $t", ("$t", Ago(7)))),
            new("careers30", "Careers synced · 30 days", Scalar(db, "SELECT COUNT(*) FROM careers WHERE updated >= $t", ("$t", Ago(30)))),
            new("cloudFiles", "Cloud files", Scalar(db, "SELECT COUNT(*) FROM cloud")),
            new("cloudBytes", "Cloud storage", Scalar(db, "SELECT COALESCE(SUM(length(data)), 0) FROM cloud"), "bytes"),
            new("relayKeys", "Relay keys in use · 30 days", Scalar(db, "SELECT COUNT(*) FROM relay_keys WHERE used >= $t", ("$t", Ago(30)))),
            new("connections", "Connected now", live.Lobbies + live.Guests, Note: $"{live.Lobbies} hosting · {live.Guests} joined"),
        };

        // ---- the daily series
        var series = new List<MetricsSeries>
        {
            new("players", "Players", "", [
                new("Active", Daily("SELECT day, COUNT(DISTINCT who) FROM metrics_active WHERE day >= $f GROUP BY day"), Kind: "average"),
                new("New", Daily("SELECT day, COUNT(*) FROM metrics_seen WHERE day >= $f GROUP BY day")),
            ], "Active: players signed in that day (the legend: the average day). New: first seen signed in since counting began."),
            new("signins", "Sign-ins", "", [
                new("Discord", Counted("signin.discord")),
                new("Google", Counted("signin.google")),
                new("Renewed", Counted("refresh.discord", "refresh.google")),
            ], "Sign-ins exchanged here; renewed: a device signing in again with its saved sign-in."),
            new("careers", "Career syncs", "", [
                new("Accepted", Counted("career.sync.ok")),
                new("Conflict", Counted("career.sync.conflict")),
                new("Unsupported", Counted("career.sync.unsupported")),
                new("Refused", Daily("SELECT substr(at, 1, 10) AS day, COUNT(*) FROM refused WHERE at >= $f GROUP BY day")),
            ]),
            new("cloud", "Cloud files and relays", "", [
                new("Uploads", Counted("http|PUT /cloud/{name}|2xx")),
                new("Downloads", Counted("http|GET /cloud/{name}|2xx")),
                new("Relayed syncs", Counted("career.relay.sync", "career.relay.pull")),
            ]),
            new("lobbies", "Internet lobbies", "", [
                new("Hosted", Counted("lobby.hosted")),
                new("Joins", Counted("lobby.joined")),
                new("Peak open", Counted("peak.lobbies"), Kind: "highest"),
                new("Peak connected", Counted("peak.connections"), Kind: "highest"),
            ], "Peaks: the most open at once that day."),
            new("relay", "Relayed game traffic", "bytes", [new("Relayed", Counted("relay.bytes"))]),
        };
        if (events)
            series.Add(new("events", "Online events", "", [
                new("Check-ins", Daily("SELECT substr(at, 1, 10) AS day, COUNT(*) FROM checkins WHERE at >= $f GROUP BY day")),
                new("Tables", Daily("SELECT substr(start, 1, 10) AS day, COUNT(*) FROM tables WHERE start >= $f GROUP BY day")),
                new("Reported", Daily("SELECT substr(start, 1, 10) AS day, COUNT(*) FROM tables WHERE start >= $f AND report IS NOT NULL GROUP BY day")),
            ]));
        series.Add(new("requests", "Requests", "", [
            new("All", CountedWhere(n => n.StartsWith("http|", StringComparison.Ordinal))),
            new("4xx", CountedWhere(n => n.StartsWith("http|", StringComparison.Ordinal) && n.EndsWith("|4xx", StringComparison.Ordinal))),
            new("Rate limited", CountedWhere(n => n.StartsWith("http|", StringComparison.Ordinal) && n.EndsWith("|429", StringComparison.Ordinal))),
            new("5xx", CountedWhere(n => n.StartsWith("http|", StringComparison.Ordinal) && n.EndsWith("|5xx", StringComparison.Ordinal))),
        ]));

        // ---- providers (players by the provider of their sign-in, over the window) and client versions
        var providers = new List<MetricsLabel>();
        using (var read = CareerStore.Command(db, "SELECT via, COUNT(DISTINCT who) FROM metrics_active WHERE day >= $f GROUP BY via ORDER BY 2 DESC", ("$f", from)))
        using (var row = read.ExecuteReader())
            while (row.Read()) providers.Add(new("provider", row.GetString(0), row.GetInt64(1)));
        providers.Add(new("provider", "more than one", Scalar(db,
            "SELECT COUNT(*) FROM (SELECT who FROM metrics_active WHERE day >= $f GROUP BY who HAVING COUNT(DISTINCT via) > 1)", ("$f", from))));

        var groups = new Dictionary<string, string>
        {
            ["client.game"] = "Game version (career syncs)", ["client.content"] = "Content (career syncs)",
            ["lobby.version"] = "Game version (lobbies hosted)", ["lobby.content"] = "Content (lobbies hosted)",
        };
        var versions = counts
            .Select(c => (Parts: c.Key.Split('|', 2), Total: c.Value.Values.Sum()))
            .Where(c => c.Parts.Length == 2 && groups.ContainsKey(c.Parts[0]))
            .Select(c => new MetricsLabel(groups[c.Parts[0]], c.Parts[1], c.Total))
            .OrderBy(l => l.Group).ThenByDescending(l => l.Count).ThenBy(l => l.Label, StringComparer.Ordinal)
            .ToList();

        // ---- routes
        var routes = counts
            .Select(c => (Parts: c.Key.Split('|'), Total: c.Value.Values.Sum()))
            .Where(c => c.Parts.Length == 3 && c.Parts[0] == "http")
            .GroupBy(c => c.Parts[1])
            .Select(g =>
            {
                long Of(string status) => g.Where(c => c.Parts[2] == status).Sum(c => c.Total);
                return new MetricsRoute(g.Key, g.Sum(c => c.Total), Of("1xx"), Of("2xx"), Of("3xx"), Of("4xx"), Of("429"), Of("5xx"));
            })
            .OrderByDescending(r => r.Requests).ThenBy(r => r.Route, StringComparer.Ordinal)
            .ToList();

        using var since = CareerStore.Command(db, "SELECT value FROM metrics_meta WHERE name = 'since'");
        string countingSince = since.ExecuteScalar() is byte[] s ? Encoding.UTF8.GetString(s) : from;
        return new MetricsReport(now, countingSince, dayList, summary, series, providers, versions, routes, live);
    }

    private static bool HasTable(SqliteConnection db, string name) =>
        Scalar(db, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $n", ("$n", name)) > 0;

    private static long Scalar(SqliteConnection db, string sql, params (string, object?)[] values)
    {
        using var command = CareerStore.Command(db, sql, values);
        return command.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt64(v) : 0;
    }

    /// <summary>A query's (day, count) rows, as one value for each day of the list (0 where it has none).</summary>
    private static long[] Grouped(SqliteConnection db, string sql, string from, List<string> days)
    {
        var found = new Dictionary<string, long>();
        using var command = CareerStore.Command(db, sql, ("$f", from));
        using var row = command.ExecuteReader();
        while (row.Read()) found[row.GetString(0)] = row.GetInt64(1);
        return days.Select(d => found.GetValueOrDefault(d)).ToArray();
    }
}
