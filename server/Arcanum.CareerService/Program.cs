// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Arcanum.CareerService;
using Arcanum.Data.Career;
using Microsoft.AspNetCore.RateLimiting;

// The career service: signs career profiles and keeps the secrets the game can't hold (see docs/career-mode.md).
// It listens on the loopback address only; the web server in front of it (deploy/Caddyfile) adds HTTPS.
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(builder.Configuration["Urls"] ?? "http://127.0.0.1:5080");
builder.Services.Configure<DiscordOptions>(builder.Configuration.GetSection("Discord"));
builder.Services.AddHttpClient<DiscordAuth>(c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<GoogleOptions>(builder.Configuration.GetSection("Google"));
builder.Services.AddHttpClient<GoogleAuth>(c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<SignInLinks>();
builder.Services.Configure<SiteOptions>(builder.Configuration.GetSection("Site"));
builder.Services.Configure<EosOptions>(builder.Configuration.GetSection("Eos"));
builder.Services.AddHttpClient<EosIdentity>(c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<CareerStore>();
// The operator's dashboard (/admin/metrics): aggregate counts only, behind Admin__Token (see AdminPages).
builder.Services.AddSingleton<ServiceMetrics>();
builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection("Admin"));
// No Admin__Token given: where the careers are kept (Career__DataDir or systemd's StateDirectory, as CareerStore) the
// service makes its own, in the file admin-token readable only by the service's user. Without either (a developer's
// machine), the admin pages stay off.
var adminTokenFolder = builder.Configuration["Career:DataDir"] is { Length: > 0 } dataFolder ? dataFolder
    : Environment.GetEnvironmentVariable("STATE_DIRECTORY") is { Length: > 0 } stateFolder ? stateFolder : null;
if (string.IsNullOrEmpty(builder.Configuration["Admin:Token"]) && adminTokenFolder is not null)
{
    var madeToken = AdminTokenFile.LoadOrCreate(adminTokenFolder);
    builder.Services.PostConfigure<AdminOptions>(o => o.Token = madeToken);
}
builder.Services.AddSingleton<AdminAccess>();
builder.Services.AddSingleton<CareerWorlds>();
builder.Services.AddSingleton<EventDesk>();
builder.Services.AddSingleton(builder.Configuration.GetSection("Lobbies").Get<LobbyRelayOptions>() ?? new LobbyRelayOptions());
builder.Services.AddSingleton<LobbyRelay>();
builder.Services.AddSingleton(services =>
{
    // The sealing key never leaves this machine (deploy/setup.sh makes it); the game has its public key (CareerSeals.PublicKeys).
    var config = builder.Configuration;
    var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(config["Career:SealKeyFile"]
        ?? Path.Combine(Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY") ?? "/etc/arcanum-career", "seal-key.pem")));
    var worlds = services.GetRequiredService<CareerWorlds>();
    return new CareerChecker(worlds.For, config["Career:Game"] ?? throw new InvalidOperationException("Career:Game (the game version) isn't set."),
        DateTime.Parse(config["Career:ImportBefore"] ?? "2026-11-01T00:00:00Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal),
        key, config["Career:SealKeyId"] ?? "k1", onlineResult: services.GetRequiredService<EventDesk>().Check,
        // Since when this version is checked (deploy.sh writes it when the version changes).
        switchedAt: config["Career:Since"] is { } since ? DateTime.Parse(since, null, System.Globalization.DateTimeStyles.AdjustToUniversal) : default);
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Per address (the web server in front passes it on): sign-ins are rare, so a few a minute is plenty.
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Request.Headers["X-Forwarded-For"].FirstOrDefault() ?? context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    // Careers sync a few seconds after each change: generous, but not a flood.
    options.AddPolicy("career", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Request.Headers["X-Forwarded-For"].FirstOrDefault() ?? context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    // The lobby browser refreshes every few seconds while it's open.
    options.AddPolicy("lobbies", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Request.Headers["X-Forwarded-For"].FirstOrDefault() ?? context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
    // A device asks for its link every few seconds while the player signs in on another one.
    options.AddPolicy("link-poll", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Request.Headers["X-Forwarded-For"].FirstOrDefault() ?? context.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
// Routing first, so each request is counted under its route's pattern (never the values in it), rate limited ones too.
app.UseRouting();
var metrics = app.Services.GetRequiredService<ServiceMetrics>();
app.Use((http, next) => metrics.CountRequest(http, () => next(http)));
app.UseRateLimiter();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });

// The counts go to the database every minute, and when the service stops.
var flush = new Timer(_ =>
{
    try { metrics.Flush(); }
    catch (Exception e) { app.Logger.LogWarning("Metrics couldn't be written: {Message}", e.Message); }
}, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
app.Lifetime.ApplicationStopping.Register(() =>
{
    flush.Dispose();
    try { metrics.Flush(); }
    catch (Exception e) { app.Logger.LogWarning("Metrics couldn't be written: {Message}", e.Message); }
});

// The operator's dashboard: 404 unless there is an admin token (Admin__Token, 16 characters at least, or the made one).
if (string.IsNullOrEmpty(app.Configuration["Admin:Token"]) && adminTokenFolder is not null)
    app.Logger.LogInformation("Admin pages: the token is in {Path}.", Path.Combine(adminTokenFolder, AdminTokenFile.FileName));
if (app.Configuration["Admin:Token"] is { Length: > 0 and < AdminAccess.MinimumLength })
    app.Logger.LogWarning("Admin:Token is shorter than {Length} characters: the admin pages stay off.", AdminAccess.MinimumLength);
app.MapAdmin(http =>
{
    var (lobbies, listed, guests, byVersion) = http.RequestServices.GetRequiredService<LobbyRelay>().Live();
    return new MetricsLive(lobbies, listed, guests, http.RequestServices.GetRequiredService<SignInLinks>().Waiting,
        (long)(DateTimeOffset.UtcNow - metrics.Started).TotalSeconds, byVersion);
}, "auth");

// The site's own pages: what this server is, and the privacy policy (Google's sign-in needs both on this domain).
app.MapGet("/", (Microsoft.Extensions.Options.IOptions<SiteOptions> site) =>
    Results.Content(SitePages.Home(site.Value.GoogleVerification), "text/html; charset=utf-8"));
app.MapGet("/privacy", () => Results.Content(SitePages.Privacy(), "text/html; charset=utf-8"));

// Alive, and the service's clock (dailies and event windows use it when the game is online).
app.MapGet("/health", () => Results.Ok(new { status = "ok", time = DateTimeOffset.UtcNow }));

// Discord sign-in: the game sends the authorization code it got on its loopback address; the service exchanges it
// with the client secret and returns Discord's tokens to the game.
app.MapPost("/auth/discord", async (DiscordCodeRequest request, DiscordAuth discord, CancellationToken cancel) =>
        Counted(await discord.Exchange(request, cancel), "signin.discord"))
    .RequireRateLimiting("auth");

// A new access token from the refresh token, so the game signs in again without asking the player.
app.MapPost("/auth/discord/refresh", async (DiscordRefreshRequest request, DiscordAuth discord, CancellationToken cancel) =>
        Counted(await discord.Refresh(request, cancel), "refresh.discord"))
    .RequireRateLimiting("auth");

// A new Google ID token from the refresh token (Google signs in through the link pages below, on every device).
app.MapPost("/auth/google/refresh", async (GoogleRefreshRequest request, GoogleAuth google, CancellationToken cancel) =>
        Counted(await google.Refresh(request, cancel), "refresh.google"))
    .RequireRateLimiting("auth");

// Signing in through the link pages (SignInLinks): the device starts a link (?provider=google, Discord without it) and
// shows its code, or opens the page with the code filled in where it has a browser; the player signs in there, and the
// device collects the tokens.
app.MapPost("/auth/link", (string? provider, SignInLinks links, GoogleAuth google) =>
        provider switch
        {
            null or "" or "discord" => Results.Ok(links.Start(SignInProvider.Discord)),
            "google" when google.Configured => Results.Ok(links.Start(SignInProvider.Google)),
            "google" => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            _ => Results.BadRequest(new { error = "unknown_provider" }),
        })
    .RequireRateLimiting("auth");
app.MapPost("/auth/link/poll", (LinkPoll request, SignInLinks links) => links.Poll(request)).RequireRateLimiting("link-poll");
app.MapGet("/link", (string? code) => Results.Content(SignInLinks.Page(code: code), "text/html; charset=utf-8"));
app.MapGet("/link/go", (string? code, SignInLinks links) => links.AuthorizeUrl(code) is { } url
        ? Results.Redirect(url)
        : Results.Content(SignInLinks.Page("That code isn't waiting for a sign-in. Check it, or start again in the game.", error: true),
            "text/html; charset=utf-8", statusCode: StatusCodes.Status404NotFound))
    .RequireRateLimiting("auth");
app.MapGet("/link/callback", (string? code, string? state, string? error, SignInLinks links, CancellationToken cancel) =>
        LinkAnswer(links, SignInProvider.Discord, state, code, error, cancel))
    .RequireRateLimiting("auth");
app.MapGet("/link/google/callback", (string? code, string? state, string? error, SignInLinks links, CancellationToken cancel) =>
        LinkAnswer(links, SignInProvider.Google, state, code, error, cancel))
    .RequireRateLimiting("auth");

// The career world takes a while to build on a small machine: built at start and kept current in the background.
var warm = new Timer(_ => app.Services.GetRequiredService<CareerWorlds>().Warm(), null, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(5));
app.Lifetime.ApplicationStopping.Register(() => warm.Dispose());

// The most bytes a relayed sync may have (a relay carries far less).
const int RelayLimit = 1 << 20;

// One sync at a time per player, so two devices can't both build on the same seal.
var syncing = new ConcurrentDictionary<string, SemaphoreSlim>();

// A career's new actions, checked with the rules and sealed (see CareerChecker).
async Task<CareerSyncResponse> Sync(string player, CareerSyncRequest request, CareerStore store, CareerChecker checker, ILogger log, CancellationToken cancel)
{
    var gate = syncing.GetOrAdd(player, _ => new SemaphoreSlim(1, 1));
    await gate.WaitAsync(cancel);
    try
    {
        using var db = store.Open();
        var (response, next) = checker.Check(player, store.Career(db, player), request);
        metrics.Count($"career.sync.{response.Status.ToString().ToLowerInvariant()}");
        metrics.CountLabel("client.game", request.Game);
        metrics.CountLabel("client.content", request.Content);
        if (next is not null) store.Save(db, player, next);
        if (response.Status == CareerSyncStatus.Rejected)
        {
            store.Refused(db, player, response.Reason ?? "");
            log.LogInformation("Career sync of {Player} refused: {Reason}", player, response.Reason);
        }
        return response;
    }
    finally
    {
        gate.Release();
    }
}

app.MapPost("/career/sync", async (HttpRequest http, CareerSyncRequest request, EosIdentity eos, CareerStore store, CareerChecker checker, ILogger<CareerStore> log, CancellationToken cancel) =>
    {
        if (!eos.Configured) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (await eos.PlayerAsync(http, cancel) is not { } player) return Results.Unauthorized();
        return Results.Ok(await Sync(player, request, store, checker, log, cancel));
    })
    .RequireRateLimiting("career");

// A relay key for checking the career without the internet (CareerRelay): the device keeps it, and signs with it the
// syncs a relay (a mesh radio, say) carries here.
app.MapPost("/career/relay-key", async (HttpRequest http, EosIdentity eos, CareerStore store, CancellationToken cancel) =>
    {
        if (!eos.Configured) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (await eos.PlayerAsync(http, cancel) is not { } player) return Results.Unauthorized();
        using var db = store.Open();
        return Results.Ok(store.NewRelayKey(db, player));
    })
    .RequireRateLimiting("auth");

// A sync or a pull a relay carried (CareerRelay): signed with the player's relay key instead of a sign-in; the answer is
// signed too. A pull answers from the player's cloud copy of the career (CareerPull) with what the device lacks.
app.MapPost("/career/relay", async (HttpRequest http, CareerStore store, CareerChecker checker, ILogger<CareerStore> log, CancellationToken cancel) =>
    {
        if (http.ContentLength is null or > RelayLimit) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var read = new MemoryStream();
        await http.Body.CopyToAsync(read, cancel);
        if (read.Length > RelayLimit) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        var bytes = read.ToArray();
        if (CareerRelay.KeyIdOf(bytes) is not { } keyId) return Results.BadRequest("Not a relayed career sync.");
        (string Player, byte[] Key)? found;
        using (var db = store.Open()) found = store.RelayKeyOf(db, keyId);
        if (found is not { } relay) return Results.Unauthorized();
        if (CareerRelay.OpOf(bytes) == CareerRelay.PullOp)
        {
            CareerPullRequest? pull;
            try { pull = CareerRelay.OpenPull(relay.Key, bytes); }
            catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException) { return Results.BadRequest("The pull can't be read."); }
            if (pull is null) return Results.Unauthorized();
            byte[]? cloud;
            using (var db = store.Open())
            {
                cloud = store.CloudFile(db, relay.Player, CareerStore.CareerCloudName);
                store.RelayKeyUsed(db, keyId);
            }
            CareerBundle? bundle = null;
            try { if (cloud is not null) bundle = CareerBundle.Unpack(cloud); }
            catch (InvalidDataException) { }
            var answer = CareerPull.Answer(bundle, pull, CareerSave.DefaultKey);
            metrics.Count("career.relay.pull");
            log.LogInformation("Relayed pull for {Player}: {Status} from {From}, {Actions} actions{State}", relay.Player, answer.Status, answer.From,
                answer.Actions?.Count ?? 0, answer.State is null ? "" : " and the state");
            return Results.Bytes(CareerRelay.Answer(relay.Key, bytes, answer), "application/octet-stream");
        }
        CareerSyncRequest? request;
        try { request = CareerRelay.Open(relay.Key, bytes); }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException) { return Results.BadRequest("The sync can't be read."); }
        if (request is null) return Results.Unauthorized();
        metrics.Count("career.relay.sync");
        var response = await Sync(relay.Player, request, store, checker, log, cancel);
        using (var db = store.Open()) store.RelayKeyUsed(db, keyId);
        return Results.Bytes(CareerRelay.Answer(relay.Key, bytes, response), "application/octet-stream");
    })
    .RequireRateLimiting("career");

// The career as the service checked it: a new device, or a career that went apart from the checked one, starts from it.
// The player's cloud files (the career and its decks, career.zip): kept here for every device, whatever it can run.
app.MapGet("/cloud/{name}", async (HttpRequest http, string name, EosIdentity eos, CareerStore store, CancellationToken cancel) =>
    {
        if (!eos.Configured) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (await eos.PlayerAsync(http, cancel) is not { } player) return Results.Unauthorized();
        if (!CareerStore.CloudName(name)) return Results.BadRequest(new { error = "invalid_name" });
        using var db = store.Open();
        return store.CloudFile(db, player, name) is { } data ? Results.Bytes(data, "application/octet-stream") : Results.NotFound();
    })
    .RequireRateLimiting("career");

app.MapPut("/cloud/{name}", async (HttpRequest http, string name, EosIdentity eos, CareerStore store, CancellationToken cancel) =>
    {
        if (!eos.Configured) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (await eos.PlayerAsync(http, cancel) is not { } player) return Results.Unauthorized();
        if (!CareerStore.CloudName(name)) return Results.BadRequest(new { error = "invalid_name" });
        if (http.ContentLength is > CareerStore.CloudFileLimit) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var body = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await http.Body.ReadAsync(buffer, cancel)) > 0)
        {
            body.Write(buffer, 0, read);
            if (body.Length > CareerStore.CloudFileLimit) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        using var db = store.Open();
        metrics.Count("cloud.put.bytes", body.Length);
        return store.SaveCloudFile(db, player, name, body.ToArray())
            ? Results.NoContent()
            : Results.Json(new { error = "too_many_files" }, statusCode: StatusCodes.Status409Conflict);
    })
    .RequireRateLimiting("career");

app.MapGet("/career/profile", async (HttpRequest http, EosIdentity eos, CareerStore store, CancellationToken cancel) =>
    {
        if (!eos.Configured) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (await eos.PlayerAsync(http, cancel) is not { } player) return Results.Unauthorized();
        using var db = store.Open();
        return store.Career(db, player) is { } career ? Results.Ok(new CareerProfile(career.Seal, career.Journal, career.State)) : Results.NotFound();
    })
    .RequireRateLimiting("career");

// Online events: check in for a start, find the table, the host's lobby code, the results, the leaderboards.
async Task<string?> PlayerOf(HttpRequest http, EosIdentity eos, CancellationToken cancel) => eos.Configured ? await eos.PlayerAsync(http, cancel) : null;

app.MapPost("/events/checkin", async (HttpRequest http, CheckInRequest request, EosIdentity eos, EventDesk desk, CancellationToken cancel) =>
        await PlayerOf(http, eos, cancel) is { } player ? desk.CheckIn(player, request, DateTime.UtcNow) : Results.Unauthorized())
    .RequireRateLimiting("career");
app.MapGet("/events/table", async (HttpRequest http, string content, string @event, DateOnly day, DateTime start, EosIdentity eos, EventDesk desk, CancellationToken cancel) =>
        await PlayerOf(http, eos, cancel) is { } player ? desk.Table(player, content, @event, day, start, DateTime.UtcNow) : Results.Unauthorized())
    .RequireRateLimiting("career");
app.MapGet("/events/tables/{id}", async (HttpRequest http, string id, EosIdentity eos, EventDesk desk, CancellationToken cancel) =>
        await PlayerOf(http, eos, cancel) is { } player ? desk.TableById(player, id, DateTime.UtcNow) : Results.Unauthorized())
    .RequireRateLimiting("career");
app.MapPost("/events/tables/{id}/code", async (HttpRequest http, string id, CodeRequest request, EosIdentity eos, EventDesk desk, CancellationToken cancel) =>
        await PlayerOf(http, eos, cancel) is { } player ? desk.Code(player, id, request.Code, DateTime.UtcNow) : Results.Unauthorized())
    .RequireRateLimiting("career");
app.MapPost("/events/tables/{id}/day", async (HttpRequest http, string id, DaySave request, EosIdentity eos, EventDesk desk, CancellationToken cancel) =>
        await PlayerOf(http, eos, cancel) is { } player ? desk.SaveDay(player, id, request.Save) : Results.Unauthorized())
    .RequireRateLimiting("career");
app.MapPost("/events/tables/{id}/report", async (HttpRequest http, string id, TableReport report, EosIdentity eos, EventDesk desk, CancellationToken cancel) =>
        await PlayerOf(http, eos, cancel) is { } player ? desk.Report(player, id, report) : Results.Unauthorized())
    .RequireRateLimiting("career");
app.MapPost("/events/tables/{id}/result", async (HttpRequest http, string id, OwnResult result, EosIdentity eos, EventDesk desk, CancellationToken cancel) =>
        await PlayerOf(http, eos, cancel) is { } player ? desk.Result(player, id, result) : Results.Unauthorized())
    .RequireRateLimiting("career");
app.MapGet("/leaderboard/{board}", async (HttpRequest http, string board, EosIdentity eos, EventDesk desk, CancellationToken cancel) =>
        board is "rank" or "month" && await PlayerOf(http, eos, cancel) is { } player ? Results.Ok(desk.Leaderboard(player, board, DateTime.UtcNow)) : Results.Unauthorized())
    .RequireRateLimiting("career");

// Internet lobbies and their relay, for players without another lobby service (see LobbyRelay).
// Lobbies:TrustPlayerHeader=true takes the player's name from an X-Player header instead of a token: only for a service
// run locally to test the game (never on the public one).
bool trustPlayerHeader = app.Configuration.GetValue<bool>("Lobbies:TrustPlayerHeader");
if (trustPlayerHeader) app.Logger.LogWarning("Lobbies:TrustPlayerHeader is on: anyone can name themselves. Local testing only.");
app.MapLobbyRelay(http => trustPlayerHeader && http.Request.Headers["X-Player"].FirstOrDefault() is { Length: > 0 } tester
    ? Task.FromResult<string?>(tester)
    : http.RequestServices.GetRequiredService<EosIdentity>().PlayerAsync(http.Request, http.RequestAborted), "lobbies");

app.Run();

// A sign-in that went through, counted for the dashboard.
IResult Counted(IResult result, string name)
{
    if (result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status200OK }) metrics.Count(name);
    return result;
}

// The provider's answer to a link sign-in, and the page the player sees after it.
static async Task<IResult> LinkAnswer(SignInLinks links, SignInProvider provider, string? state, string? code, string? error, CancellationToken cancel)
{
    if (!await links.Complete(provider, state, code, error, cancel))
        return Results.Content(SignInLinks.Page("This sign-in has expired. Start again in the game.", error: true), "text/html; charset=utf-8",
            statusCode: StatusCodes.Status404NotFound);
    bool refused = error is not null || string.IsNullOrEmpty(code);
    return Results.Content(SignInLinks.Page(refused
        ? "Signing in was cancelled. You can go back to the game."
        : "You can go back to the game.", error: refused), "text/html; charset=utf-8");
}
