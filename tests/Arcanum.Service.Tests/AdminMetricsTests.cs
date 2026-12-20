// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Arcanum.CareerService;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Arcanum.Service.Tests;

/// <summary>A clock the test sets.</summary>
public sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>The admin pages on a loopback port, with their own database in a temporary folder.</summary>
public sealed class AdminServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    public readonly string Folder;

    private AdminServer(WebApplication app, string folder)
    {
        _app = app;
        Folder = folder;
        Client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };
    }

    public HttpClient Client { get; }
    public ServiceMetrics Metrics => _app.Services.GetRequiredService<ServiceMetrics>();

    public static async Task<AdminServer> StartAsync(string? token)
    {
        var folder = Directory.CreateTempSubdirectory("arcanum-admin-").FullName;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Career:DataDir"] = folder, ["Admin:Token"] = token });
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services.AddSingleton<CareerStore>();
        builder.Services.AddSingleton<ServiceMetrics>();
        builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection("Admin"));
        builder.Services.AddSingleton<AdminAccess>();
        var app = builder.Build();
        app.UseRouting();
        var metrics = app.Services.GetRequiredService<ServiceMetrics>();
        app.Use((http, next) => metrics.CountRequest(http, () => next(http)));
        app.MapAdmin(_ => new MetricsLive(2, 1, 3, 0, 60, [new("lobby.version", "1.0.0", 2)]));
        app.MapGet("/cloud/{name}", (string name) => Results.Ok());
        await app.StartAsync();
        return new AdminServer(app, folder);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, true); } catch (IOException) { }
    }
}

public class AdminMetricsTests
{
    private const string Token = "a-long-admin-token-for-tests";

    private static HttpRequestMessage Get(string path, string? bearer = null, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        return request;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short")]
    public async Task Without_an_admin_token_the_admin_pages_dont_exist(string? token)
    {
        await using var server = await AdminServer.StartAsync(token);
        Assert.Equal(HttpStatusCode.NotFound, (await server.Client.SendAsync(Get("/admin/metrics"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await server.Client.SendAsync(Get("/admin/metrics.json", bearer: "too-short"))).StatusCode);
        var login = await server.Client.PostAsync("/admin/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token ?? "" }));
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
    }

    [Fact]
    public async Task Without_the_token_the_page_asks_for_it_and_the_data_is_refused()
    {
        await using var server = await AdminServer.StartAsync(Token);
        var page = await server.Client.SendAsync(Get("/admin/metrics"));
        Assert.Equal(HttpStatusCode.Unauthorized, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("<form class=\"login\" action=\"/admin/login\" method=\"post\">", html);
        Assert.Contains("noindex", html);
        Assert.Equal("noindex, nofollow", page.Headers.GetValues("X-Robots-Tag").Single());
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.Client.SendAsync(Get("/admin/metrics.json"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.Client.SendAsync(Get("/admin/metrics.json", bearer: Token + "x"))).StatusCode);
        // Never in the address.
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.Client.SendAsync(Get($"/admin/metrics.json?token={Token}"))).StatusCode);
    }

    [Fact]
    public async Task With_the_token_the_dashboard_and_its_data_are_shown()
    {
        await using var server = await AdminServer.StartAsync(Token);
        var page = await server.Client.SendAsync(Get("/admin/metrics?days=7", bearer: Token));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("SERVICE METRICS", html);
        Assert.Contains("<svg viewBox=", html);
        Assert.DoesNotContain("<script", html);
        Assert.Equal("no-store", page.Headers.CacheControl!.ToString());

        var json = await server.Client.SendAsync(Get("/admin/metrics.json?days=7", bearer: Token));
        Assert.Equal(HttpStatusCode.OK, json.StatusCode);
        using var report = JsonDocument.Parse(await json.Content.ReadAsStringAsync());
        Assert.Equal(7, report.RootElement.GetProperty("days").GetArrayLength());
        Assert.Equal(3, report.RootElement.GetProperty("live").GetProperty("guests").GetInt32());
        // The requests before this one are counted under their routes.
        var routes = report.RootElement.GetProperty("routes").EnumerateArray().ToDictionary(r => r.GetProperty("route").GetString()!);
        Assert.Equal(1, routes["GET /admin/metrics"].GetProperty("ok").GetInt64());
    }

    [Fact]
    public async Task The_login_form_sets_an_http_only_cookie_that_isnt_the_token()
    {
        await using var server = await AdminServer.StartAsync(Token);
        var wrong = await server.Client.PostAsync("/admin/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = "nope" }));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.False(wrong.Headers.Contains("Set-Cookie"));

        var right = await server.Client.PostAsync("/admin/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = Token }));
        Assert.Equal(HttpStatusCode.Redirect, right.StatusCode);
        var setCookie = right.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Token, setCookie);
        var cookie = setCookie.Split(';')[0];
        Assert.Equal(HttpStatusCode.OK, (await server.Client.SendAsync(Get("/admin/metrics.json", cookie: cookie))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.Client.SendAsync(Get("/admin/metrics.json", cookie: $"{AdminAccess.CookieName}=made-up"))).StatusCode);
    }

    // ------------------------------------------------------------------ the counts

    private static (ServiceMetrics Metrics, TestClock Clock, string Folder) Metrics(DateTimeOffset now)
    {
        var folder = Directory.CreateTempSubdirectory("arcanum-metrics-").FullName;
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Career:DataDir"] = folder }).Build();
        var clock = new TestClock(now);
        return (new ServiceMetrics(new CareerStore(config), clock), clock, folder);
    }

    private static MetricsLive Live => new(0, 0, 0, 0, 0, []);

    private static long Figure(MetricsReport report, string id) => report.Summary.Single(f => f.Id == id).Value;

    private static MetricsLine Line(MetricsReport report, string series, string label) =>
        report.Series.Single(s => s.Id == series).Lines.Single(l => l.Label == label);

    [Fact]
    public void Active_and_new_players_are_counted_once_a_day_by_a_hash_never_by_their_id()
    {
        var day1 = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        var (metrics, clock, folder) = Metrics(day1);
        metrics.Active("player-a", "discord");
        metrics.Active("player-a", "discord");
        metrics.Active("player-b", "google");
        metrics.Flush();
        clock.Now = day1.AddDays(1);
        metrics.Active("player-a", "google");
        clock.Now = day1.AddDays(5);
        metrics.Active("player-c", "discord");

        var report = MetricsReport.Build(metrics, 7, Live);
        Assert.Equal(1, Figure(report, "active1"));
        Assert.Equal(3, Figure(report, "active7"));
        Assert.Equal(3, Figure(report, "seen"));
        var active = Line(report, "players", "Active").Values;
        Assert.Equal([0, 2, 1, 0, 0, 0, 1], active);
        Assert.Equal([0, 2, 0, 0, 0, 0, 1], Line(report, "players", "New").Values);
        var providers = report.Providers.ToDictionary(p => p.Label, p => p.Count);
        Assert.Equal(2, providers["discord"]);
        Assert.Equal(2, providers["google"]);
        Assert.Equal(1, providers["more than one"]);

        // Nothing in the database names a player.
        SqliteConnection.ClearAllPools();
        var bytes = File.ReadAllBytes(Path.Combine(folder, "career.db"));
        var wal = Path.Combine(folder, "career.db-wal");
        if (File.Exists(wal)) bytes = [.. bytes, .. File.ReadAllBytes(wal)];
        Assert.DoesNotContain("player-a", System.Text.Encoding.UTF8.GetString(bytes));
        Assert.NotEqual(metrics.Hash("player-a"), metrics.Hash("player-b"));
    }

    [Fact]
    public void Player_hashes_go_after_the_kept_days()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var (metrics, clock, _) = Metrics(start);
        metrics.Active("old", "discord");
        metrics.Flush();
        clock.Now = start.AddDays(ServiceMetrics.ActiveDays + 2);
        metrics.Flush();
        using var db = metrics.Store.Open();
        using var count = CareerStore.Command(db, "SELECT COUNT(*) FROM metrics_active");
        Assert.Equal(0L, count.ExecuteScalar());
    }

    [Fact]
    public void Counts_add_up_peaks_keep_the_highest_and_odd_labels_count_as_other()
    {
        var now = new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
        var (metrics, _, _) = Metrics(now);
        metrics.Count("signin.discord");
        metrics.Count("signin.discord", 2);
        metrics.Peak("peak.lobbies", 4);
        metrics.Flush();
        metrics.Count("signin.discord");
        metrics.Peak("peak.lobbies", 2);
        metrics.Peak("peak.lobbies", 3);
        metrics.CountLabel("client.game", "0.69.0");
        metrics.CountLabel("client.game", "0.69.0");
        metrics.CountLabel("client.game", "<script>");
        for (int i = 0; i < ServiceMetrics.LabelsPerDay + 5; i++) metrics.CountLabel("lobby.version", $"1.0.{i}");
        metrics.Count("http|GET /cloud/{name}|2xx", 5);
        metrics.Count("http|GET /cloud/{name}|429", 2);
        metrics.Count("http|POST /career/sync|5xx");

        var report = MetricsReport.Build(metrics, 30, Live);
        Assert.Equal(4, Line(report, "signins", "Discord").Values[^1]);
        Assert.Equal(4, Line(report, "lobbies", "Peak open").Total);
        var versions = report.Versions.Where(v => v.Group.StartsWith("Game version (career")).ToDictionary(v => v.Label, v => v.Count);
        Assert.Equal(2, versions["0.69.0"]);
        Assert.Equal(1, versions["other"]);
        var lobbyVersions = report.Versions.Where(v => v.Group.StartsWith("Game version (lobbies")).ToList();
        Assert.Equal(ServiceMetrics.LabelsPerDay + 1, lobbyVersions.Count);
        Assert.Equal(5, lobbyVersions.Single(v => v.Label == "other").Count);
        var cloud = report.Routes.Single(r => r.Route == "GET /cloud/{name}");
        Assert.Equal((7L, 5L, 2L), (cloud.Requests, cloud.Ok, cloud.Limited));
        Assert.Equal(1, report.Routes.Single(r => r.Route == "POST /career/sync").ServerError);
        Assert.Equal(1, Line(report, "requests", "5xx").Total);
    }

    [Fact]
    public void The_stored_data_gives_players_careers_cloud_files_and_refused_syncs()
    {
        var now = new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
        var (metrics, _, _) = Metrics(now);
        using (var db = metrics.Store.Open())
        {
            string recent = now.UtcDateTime.AddDays(-2).ToString("O"), old = now.UtcDateTime.AddDays(-20).ToString("O");
            CareerStore.Execute(db, "INSERT INTO careers (player, data, updated) VALUES ('a', x'00', $u), ('b', x'00', $o)", ("$u", recent), ("$o", old));
            CareerStore.Execute(db, "INSERT INTO cloud (player, name, data, updated) VALUES ('a', 'career.zip', x'000102', $u), ('c', 'career.zip', x'00', $u)", ("$u", recent));
            CareerStore.Execute(db, "INSERT INTO refused (player, at, reason) VALUES ('a', $u, 'x'), ('a', $u, 'y')", ("$u", recent));
        }
        var report = MetricsReport.Build(metrics, 7, Live);
        Assert.Equal(3, Figure(report, "players"));
        Assert.Equal(2, Figure(report, "careers"));
        Assert.Equal(1, Figure(report, "careers7"));
        Assert.Equal(2, Figure(report, "careers30"));
        Assert.Equal(2, Figure(report, "cloudFiles"));
        Assert.Equal(4, Figure(report, "cloudBytes"));
        Assert.Equal(2, Line(report, "careers", "Refused").Values[^3]);
        Assert.DoesNotContain(report.Series, s => s.Id == "events");
    }

    [Theory]
    [InlineData("discord", "discord")]
    [InlineData("google", "google")]
    [InlineData("openid", "google")]
    [InlineData("deviceid_access_token", "device")]
    [InlineData(null, "unknown")]
    [InlineData("steam", "other")]
    public void The_provider_comes_from_the_tokens_external_account_type(string? type, string provider) =>
        Assert.Equal(provider, ServiceMetrics.ProviderOf(type));

    [Fact]
    public void The_dashboard_shows_only_the_report_encoded()
    {
        var days = new[] { "2026-12-18", "2026-12-19" };
        var report = new MetricsReport(DateTimeOffset.UnixEpoch, "2026-12-18", days, [new("x", "<b>", 1)],
            [new("s", "Series", "bytes", [new("<i>", [1, 2048])])], [], [new("Game version (career syncs)", "0.69.0", 1)], [], new(0, 0, 0, 0, 0, []));
        var html = AdminPages.Dashboard(report);
        Assert.Contains("&lt;b&gt;", html);
        Assert.DoesNotContain("<b><", html);
        Assert.Contains("2 KB", html);
        Assert.Contains("<polyline", html);
    }

    [Fact]
    public void A_made_admin_token_is_kept_in_a_file_only_its_owner_reads_and_reused()
    {
        var folder = Directory.CreateTempSubdirectory("arcanum-token-").FullName;
        try
        {
            var made = AdminTokenFile.LoadOrCreate(folder);
            Assert.True(made.Length >= AdminAccess.MinimumLength);
            Assert.Equal(made, AdminTokenFile.LoadOrCreate(folder)); // the same one on the next start
            var path = Path.Combine(folder, AdminTokenFile.FileName);
            Assert.Equal(made, File.ReadAllText(path).Trim());
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            Assert.NotEqual(made, AdminTokenFile.LoadOrCreate(Directory.CreateTempSubdirectory("arcanum-token-").FullName)); // random each time
        }
        finally { Directory.Delete(folder, true); }
    }
}
