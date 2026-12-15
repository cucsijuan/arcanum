// SPDX-License-Identifier: AGPL-3.0-or-later
// The season editor: a page on this computer (http://127.0.0.1:5099) to plan a content module's season on a calendar,
// check it as the game and the career service will, and publish it. It starts from the published season and keeps a
// draft on this computer; the module is only read (its season.json is copied in by hand when wanted).
//   dotnet run --project tools/SeasonEditor -- <module dir> [user@host]
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Arcanum.Data.Career;
using Arcanum.Data.Modules;

if (args.Length < 1)
{
    Console.Error.WriteLine("usage: SeasonEditor <module dir> [user@host]");
    return 2;
}
string moduleDir = Path.GetFullPath(args[0]);
string host = args.Length > 1 ? args[1] : "ubuntu@arcanum-career.duckdns.org";
var module = ContentModule.Load(moduleDir);
var content = module.LoadCareer() ?? throw new InvalidOperationException("The module has no career.");
var sets = module.LoadSets().ToDictionary(s => s.Code, StringComparer.OrdinalIgnoreCase);
var decks = module.DeckNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
// Formats a constructed event can be played in: those with a legality list (no format means casual; Commander and limited come with the kind).
var formats = module.LoadFormats().Where(f => !f.Commander && !f.Limited && f.Legality is not null).ToList();
var formatIds = module.LoadFormats().Select(f => f.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
string moduleSeasonFile = Path.Combine(moduleDir, "career", "season.json");
string draftFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "arcanum-season-editor", module.Manifest.Id + ".json");
string publishScript = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../server/Arcanum.CareerService/deploy/publish-season.sh"));
string seasonUrl = $"https://arcanum-career.duckdns.org/career/season/{module.Manifest.Id}.json";
var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);

// The published season (days already played can't change): read from the career service.
CareerSeason? published = null;
string publishedNote = "";
async Task ReadPublished()
{
    try
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var response = await http.GetAsync(seasonUrl);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { published = CareerSeason.None; publishedNote = "Nothing published yet."; return; }
        response.EnsureSuccessStatusCode();
        published = CareerSeason.Parse(await response.Content.ReadAsStringAsync());
        publishedNote = $"Published season: {published.Changes.Count} changes.";
    }
    catch (Exception e) { published = null; publishedNote = $"The published season couldn't be read ({e.GetBaseException().Message}): played days aren't checked."; }
}
await ReadPublished();

var soldSets = content.Sets.Where(s => sets.TryGetValue(s, out var d) && d.Booster is not null)
    .Select(s => new { code = s.ToLowerInvariant(), name = sets[s].Name }).ToList();
var kinds = content.BoosterPrices.Keys.ToList();
var drops = module.LoadDrops();
string DropName(string id) => drops.Find(id) is { } d ? string.Join(", ", d.Products.Select(p => p.Name)) : id;

DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow);

// Everything wrong with a season, as the publish check sees it.
List<string> Check(CareerSeason season)
{
    var problems = season.Problems(content, sets, decks, formatIds).ToList();
    foreach (var c in season.Changes.Where(c => !string.IsNullOrEmpty(c.Drop) && drops.Find(c.Drop!) is null))
        problems.Add($"The change from {c.From:yyyy-MM-dd} puts drop '{c.Drop}' on sale: the module has no such drop.");
    if (published?.ChangedPast(season, Today()) is { } past) problems.Add(past);
    return problems;
}

(CareerSeason? Season, string? Error) Read(JsonNode? node)
{
    try { return (CareerSeason.Parse(node?.ToJsonString() ?? "{}"), null); }
    catch (Exception e) when (e is FormatException or JsonException) { return (null, e.Message); }
}

string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = projectDir, WebRootPath = Path.Combine(projectDir, "wwwroot") });
builder.WebHost.UseUrls("http://127.0.0.1:5099");
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

// What the page needs to know about the module.
app.MapGet("/api/content", () => Results.Json(new
{
    module = module.Manifest.Name,
    today = Today(),
    sets = soldSets,
    kinds,
    boosterPrice = content.BoosterPrice,
    boosterPrices = content.BoosterPrices,
    featured = content.Featured.Select(f => f.ToLowerInvariant()),
    events = content.Events,
    tiers = content.Tiers.Select(t => t.Name),
    decks = decks.OrderBy(d => d),
    formats = formats.Select(f => new { id = f.Id, name = f.Name }),
    drops = drops.Drops.Select(d => new { id = d.Id, name = DropName(d.Id) }),
    dropsSince = content.Drops.Since,
    publishedNote,
}, web));

// The season to edit (every field filled in): the draft, else the published season, else the module's.
app.MapGet("/api/season", () =>
{
    var season = File.Exists(draftFile) ? CareerSeason.Parse(File.ReadAllText(draftFile))
        : published ?? (File.Exists(moduleSeasonFile) ? CareerSeason.Parse(File.ReadAllText(moduleSeasonFile)) : CareerSeason.None);
    return Results.Content(season.ToJson(), "application/json");
});

// Where the season being edited came from.
app.MapGet("/api/source", () => Results.Json(new
{
    text = File.Exists(draftFile) ? $"Draft ({draftFile})" : published is not null ? "Published season" : "The module's season (the published one couldn't be read)",
}, web));

// The season as a file (to copy into the module's career/season.json).
app.MapPost("/api/export", (JsonObject body) =>
{
    var (season, error) = Read(body["season"]);
    return season is null ? Results.BadRequest(error) : Results.Content(season.ToJson() + "\n", "application/json");
});

// The calendar of a season from a day: each day's events, featured set, prices and news, and the season's problems.
app.MapPost("/api/calendar", (JsonObject body) =>
{
    var (season, error) = Read(body["season"]);
    if (season is null) return Results.Json(new { problems = new[] { error }, days = Array.Empty<object>() }, web);
    var from = DateOnly.Parse(body["from"]!.GetValue<string>());
    int count = body["days"]?.GetValue<int>() ?? 42;
    var today = Today();
    var days = Enumerable.Range(0, count).Select(i => from.AddDays(i)).Select(day =>
    {
        // The change in force that sets an event (or cancels it) on this day: its index in the season's changes.
        var inForce = season.Changes.Select((c, i) => (c, i)).Where(x => x.c.From <= day && (x.c.Until is not { } u || day <= u)).ToList();
        int? SetBy(string id) => inForce.LastOrDefault(x => x.c.Events.Any(e => e.Id == id)) is { c: not null } hit ? hit.i : null;
        int? CancelledBy(string id) => inForce.LastOrDefault(x => x.c.Cancel.Contains(id)) is { c: not null } hit ? hit.i : null;
        var events = season.Events(content, day).Where(e => CareerRules.Happens(e, day)).Select(e => new
        {
            e.Id,
            change = SetBy(e.Id),
            e.Format,
            e.Name,
            e.Kind,
            set = e.Kind == CareerRules.Draft ? (e.Set.Equals("featured", StringComparison.OrdinalIgnoreCase) ? season.FeaturedSet(content, day) : e.Set) : null,
            e.Entry,
            starts = e.Online?.Starts,
            pvpOnly = e.Online?.PvpOnly ?? false,
            source = content.Events.FirstOrDefault(m => m.Id == e.Id) is { } original ? (original == e ? "module" : "changed") : "season",
        });
        var cancelled = content.Events.Where(e => CareerRules.Happens(e, day) && season.Events(content, day).All(x => x.Id != e.Id))
            .Select(e => new { e.Id, e.Name, change = CancelledBy(e.Id) });
        var featured = season.FeaturedSet(content, day);
        // The drop shop's drop that day: the season's choice, else the schedule's ("" or none: no drop).
        string? chosenDrop = season.DropOn(day);
        string? drop = content.Drops.Since is { } since && day >= since ? chosenDrop ?? drops.Schedule.GetValueOrDefault(day) : null;
        return new
        {
            date = day,
            past = day <= today,
            events,
            cancelled,
            featured,
            featuredName = sets.TryGetValue(featured, out var s) ? s.Name : featured,
            featuredChanged = featured != season.RotationSet(content, day),
            prices = new[] { (string?)null }.Concat(kinds).ToDictionary(k => k ?? "play", k => season.BoosterPrice(content, k, day)),
            news = season.On(day).Select(c => c.News).OfType<string>(),
            drop = string.IsNullOrEmpty(drop) ? null : drop,
            dropName = string.IsNullOrEmpty(drop) ? null : DropName(drop),
            dropChanged = chosenDrop is not null,
            changes = inForce.Select(x => x.i),
        };
    });
    return Results.Json(new { problems = Check(season), days }, web);
});

// The featured set of each week from a Monday: the rotation's, what the week features (a change may feature another
// set on some of its days) and the change that features it on the Monday.
app.MapPost("/api/weeks", (JsonObject body) =>
{
    var (season, error) = Read(body["season"]);
    if (season is null) return Results.Json(new { problems = new[] { error }, weeks = Array.Empty<object>() }, web);
    var from = DateOnly.Parse(body["from"]!.GetValue<string>());
    int count = body["weeks"]?.GetValue<int>() ?? 16;
    var today = Today();
    string Name(string code) => sets.TryGetValue(code, out var s) ? s.Name : code;
    var weeks = Enumerable.Range(0, count).Select(i => from.AddDays(7 * i)).Select(monday =>
    {
        var days = Enumerable.Range(0, 7).Select(d => monday.AddDays(d)).ToList();
        var rotation = season.RotationOn(monday);
        var rotationSet = season.RotationSet(content, monday);
        return new
        {
            monday,
            started = monday <= today,
            rotationSet,
            rotationName = Name(rotationSet),
            rotationFrom = rotation?.From,
            featured = days.Select(d => season.FeaturedSet(content, d)).Distinct().Select(code => new { code, name = Name(code) }),
            pins = season.Changes.Select((c, n) => (c, n)).Where(x => x.c.Featured is { Length: > 0 } && days.Any(d => x.c.From <= d && (x.c.Until is not { } u || d <= u)))
                .Select(x => x.n),
        };
    });
    return Results.Json(new { weeks }, web);
});

void SaveDraft(CareerSeason season)
{
    Directory.CreateDirectory(Path.GetDirectoryName(draftFile)!);
    File.WriteAllText(draftFile, season.ToJson() + "\n");
}

// Saves the season as a draft on this computer (it must read; problems are allowed in a draft, not when publishing).
app.MapPost("/api/save", (JsonObject body) =>
{
    var (season, error) = Read(body["season"]);
    if (season is null) return Results.Json(new { ok = false, message = error }, web);
    SaveDraft(season);
    return Results.Json(new { ok = true, message = $"Saved the draft ({draftFile})." }, web);
});

// Throws the draft away: the published season is edited again.
app.MapPost("/api/discard", () =>
{
    File.Delete(draftFile);
    return Results.Json(new { ok = true, message = "Draft discarded." }, web);
});

// Checks and publishes with the deploy script; once published, the draft is no longer needed.
app.MapPost("/api/publish", async (JsonObject body) =>
{
    var (season, error) = Read(body["season"]);
    if (season is null) return Results.Json(new { ok = false, message = error }, web);
    await ReadPublished();
    if (Check(season) is { Count: > 0 } problems) return Results.Json(new { ok = false, message = string.Join("\n", problems) }, web);
    SaveDraft(season);
    var run = Process.Start(new ProcessStartInfo("sh", new[] { publishScript, moduleDir, host, draftFile }) { RedirectStandardOutput = true, RedirectStandardError = true })!;
    string output = await run.StandardOutput.ReadToEndAsync() + await run.StandardError.ReadToEndAsync();
    await run.WaitForExitAsync();
    await ReadPublished();
    if (run.ExitCode == 0) File.Delete(draftFile);
    return Results.Json(new { ok = run.ExitCode == 0, message = output.Trim() }, web);
});

Console.WriteLine($"Season editor for {module.Manifest.Name}: http://127.0.0.1:5099  (Ctrl+C to stop)");
if (Environment.GetEnvironmentVariable("SEASON_EDITOR_NO_BROWSER") != "1")
    try { Process.Start(new ProcessStartInfo("xdg-open", "http://127.0.0.1:5099") { UseShellExecute = false }); }
    catch (Exception) { /* no browser to open: the address is printed */ }
app.Run();
return 0;
