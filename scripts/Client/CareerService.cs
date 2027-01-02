// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.CardData;
using Arcanum.Data.Career;
using Arcanum.Data.Decks;
using Arcanum.Data.Limited;
using Arcanum.Data.Modules;
using Godot;

namespace Arcanum.Client;

/// <summary>
/// The career on this device: its world (the content module's career settings), the saved career (journal and state
/// in user://career/career.sav) and the career's own decks (user://career/decks, built from the collection).
/// Every change goes through <see cref="Do"/>, which checks it with <see cref="CareerRules"/> and saves.
/// </summary>
public sealed partial class CareerService
{
    /// <summary>
    /// Where the career lives: user://career (a development build's own copy: <see cref="Channel.CareerFolder"/>), or
    /// ARCANUM_CAREER_DIR (test runs that must not touch the player's career).
    /// </summary>
    private static readonly string Folder = OS.GetEnvironment("ARCANUM_CAREER_DIR") is { Length: > 0 } dir ? dir : Channel.CareerFolder();

    /// <summary>
    /// A development build plays a copy of the career: it takes the cloud's when it has none, and never sends anything to
    /// the cloud or the career service.
    /// </summary>
    private static bool IsCopy => Channel.IsDevelopmentBuild;

    public static string CopyStatus => Loc.T("Development version: this is a copy of your career. It isn't saved to the cloud.");

    private static string SavePath => ProjectSettings.GlobalizePath(Folder + "/career.sav");

    public const string TableImage = "res://ui-art/kit/career/table.jpg";

    /// <summary>The store's tables (the art that's there): a career match is played at one of them, an event at the day's.</summary>
    private static readonly string[] Tables = { TableImage, "res://ui-art/kit/career/table2.jpg" };

    /// <summary>Testing: ARCANUM_CAREER_TABLE=&lt;n&gt; plays every match at the store's n-th table (from 1).</summary>
    private static string? TestTable => int.TryParse(OS.GetEnvironment("ARCANUM_CAREER_TABLE"), out int n) && n >= 1 && n <= Tables.Length ? Tables[n - 1] : null;

    public static string? AnyTable(Random random) => TestTable ?? (Tables.Where(t => ResourceLoader.Exists(t)).ToList() is { Count: > 0 } tables ? tables[random.Next(tables.Count)] : null);

    /// <summary>The table the store's events are played at on a day.</summary>
    public static string? TableFor(DateOnly day) => TestTable ?? (Tables.Where(t => ResourceLoader.Exists(t)).ToList() is { Count: > 0 } tables ? tables[day.DayNumber % tables.Count] : null);
    public const string StoreImage = "res://ui-art/kit/career/store.jpg";

    private CareerSave? _save;
    private string _contentId = "";
    private ContentModule? _module;

    /// <summary>The content module's folder (its own pictures: the drop shop's logo and pack), or null before one is loaded.</summary>
    public string? ModuleDirectory => _module?.Directory;
    private CardDatabase? _cards;
    private TimeSpan _clockOffset;

    /// <summary>Testing: ARCANUM_CLOCK=&lt;UTC time, e.g. 2026-12-16T18:05&gt; runs the career's clock from that time (offline careers only).</summary>
    private static readonly TimeSpan TestClockShift =
        OS.GetEnvironment("ARCANUM_CLOCK") is { Length: > 0 } clock && OS.GetEnvironment("ARCANUM_CAREER_OFFLINE") == "1"
        && DateTime.TryParse(clock, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
            ? at - DateTime.UtcNow : TimeSpan.Zero;

    public CareerWorld? World { get; private set; }

    /// <summary>A new season arrived: the calendar and prices may have changed.</summary>
    public event Action? SeasonChanged;

    /// <summary>The career was replaced by the cloud's, or the cloud's state changed (<see cref="CloudStatus"/>).</summary>
    public event Action? CloudChanged;

    /// <summary>What the career is doing with the cloud changed (<see cref="CloudActivity"/>).</summary>
    public event Action? CloudActivityChanged;

    /// <summary>The career's decks: only cards of the collection, no starter decks.</summary>
    public DeckStore Decks { get; } = new(Folder + "/decks", starters: false);

    /// <summary>Why the content has no career, or why the saved career couldn't be read.</summary>
    public string? Problem { get; private set; }

    public bool HasCareer => _save is not null;

    public CareerState State => _save?.State ?? throw new InvalidOperationException(Loc.T("No career."));

    /// <summary>
    /// Reads the content's career and builds its world on a worker thread (seconds on slow devices), then loads the
    /// player's career here.
    /// </summary>
    public async Task InitAsync(ContentModule module, CardDatabase cards)
    {
        var errors = new List<string>();
        _module = module;
        _cards = cards;
        var seasonPath = SeasonPath;
        var (content, world) = await Task.Run(() =>
        {
            var content = module.LoadCareer(errors);
            return content is null ? (null, null) : (content, MakeWorld(content, ReadSeason(seasonPath) ?? module.LoadSeason(errors)));
        });
        foreach (var error in errors) GD.PushWarning($"Career: {error}");
        if (content is null)
        {
            _module = null;
            _cards = null;
            Problem = errors.Count > 0 ? Loc.T("The content's career settings couldn't be read.") : Loc.T("The installed content has no career.");
            return;
        }
        World = world;
        _contentId = $"{module.Manifest.Id} {module.Manifest.Version}";
        App.Instance.Online.EventFinished += OnOnlineEventFinished;
        App.Instance.Online.EventDayOver += OnOnlineDayOver;
        Load();
        PrepareTrading();
        UpdateSeason();
    }

    private CancellationTokenSource? _preparing;

    /// <summary>
    /// Works out ahead, on a thread of the lowest priority, what the career's screens need of the sets
    /// (<see cref="CareerWorld.PrepareTrading"/>) and of the cards owned, so opening the forum or the collection doesn't
    /// wait for it.
    /// </summary>
    private void PrepareTrading()
    {
        _preparing?.Cancel();
        if (World is not { } world || _cards is not { } cards) return;
        var cancel = (_preparing = new CancellationTokenSource()).Token;
        var owned = _save is { } save ? save.State.Cards.Select(c => c.Card.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();
        var career = _save?.State;
        var (seed, started, day, today) = (career?.Seed, career?.StartedUtc, career?.Day, CareerRules.DayOf(Now));
        var thread = new Thread(() =>
        {
            try
            {
                world.PrepareTrading(cancel);
                if (seed is not null) CareerMarket.Prepare(seed.Value, started!.Value, day!.Value, world, today);
                foreach (var name in owned)
                {
                    if (cancel.IsCancellationRequested) return;
                    _ = cards.Find(name)?.Definition;
                }
            }
            catch (Exception e) { GD.PushWarning($"Career: {e}"); } // worked out when it's needed then (and its problem shown)
        }) { IsBackground = true, Name = Loc.T("Career") };
        try { thread.Priority = ThreadPriority.Lowest; }
        catch (Exception e) when (e is PlatformNotSupportedException or ThreadStateException) { }
        thread.Start();
    }

    /// <summary>Builds the career world; safe on a worker thread (it only reads the module and the cards).</summary>
    private CareerWorld MakeWorld(CareerContent content, CareerSeason? season)
    {
        var module = _module!;
        return new CareerWorld(content, _cards!, module.LoadSets(), name => module.HasDeck(name) ? module.ReadDeck(name) : null, module.LoadFormats(), season) { Mart = module.LoadMart(), Drops = module.LoadDrops() };
    }

    // ---------------------------------------------------------------- the season and the clock

    /// <summary>The season last downloaded for this content (the module's own is used until there is one).</summary>
    private string SeasonPath => ProjectSettings.GlobalizePath($"{Folder}/season.{_module!.Manifest.Id}.json");

    private static CareerSeason? ReadSeason(string path)
    {
        try { return File.Exists(path) ? CareerSeason.Parse(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is FormatException or System.Text.Json.JsonException or IOException) { return null; }
    }

    /// <summary>
    /// Downloads the current season from the career service when it changed (and learns the service's clock from the
    /// answer); offline, the last one downloaded stays. ARCANUM_CAREER_OFFLINE=1 skips it (test runs).
    /// </summary>
    private async void UpdateSeason()
    {
        if (OS.GetEnvironment("ARCANUM_CAREER_OFFLINE") == "1") return;
        try
        {
            // The request and the new world are made on a worker thread: setting up the connection and building the
            // world take long enough on slow devices to stall the screen.
            var seasonPath = SeasonPath;
            var times = Times;
            var world = await Task.Run(async () =>
            {
                using var http = new System.Net.Http.HttpClient { BaseAddress = Account.ServiceUrl, Timeout = TimeSpan.FromSeconds(15) };
                using var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, $"career/season/{_module!.Manifest.Id}.json");
                if (File.Exists(seasonPath)) request.Headers.IfModifiedSince = times.GetUtc(seasonPath);
                using var response = await http.SendAsync(request);
                if (response.Headers.Date is { } serverNow) _clockOffset = serverNow.UtcDateTime - DateTime.UtcNow;
                if (response.StatusCode != System.Net.HttpStatusCode.OK) return null; // not changed, or no season for this content
                var text = await response.Content.ReadAsStringAsync();
                var season = CareerSeason.Parse(text); // a newer layout than this game understands throws: keep the old one
                Directory.CreateDirectory(Path.GetDirectoryName(seasonPath)!); // a first run has no career folder yet
                File.WriteAllText(seasonPath, text);
                if (response.Content.Headers.LastModified is { } modified) times.SetUtc(seasonPath, modified.UtcDateTime);
                return _module!.LoadCareer() is { } content ? MakeWorld(content, season) : null;
            });
            if (world is not null)
            {
                World = world;
                PrepareTrading();
                SeasonChanged?.Invoke();
            }
        }
        catch (Exception e) { GD.Print($"Career: the season couldn't be updated ({e.GetBaseException().Message})."); }
    }

    private void Load()
    {
        Arcanum.Data.SafeFile.Recover(SavePath);
        if (!File.Exists(SavePath)) return;
        try
        {
            _save = CareerSave.Read(File.ReadAllBytes(SavePath), CareerSave.DefaultKey);
        }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or IOException)
        {
            Problem = e is InvalidDataException ? Loc.Said(e.Message) : Loc.T("The saved career couldn't be read.");
            GD.PushWarning($"Career: {e.Message}");
        }
    }

    /// <summary>
    /// Now, for the career: the career service's clock when it was reached (the device's otherwise), but never before
    /// the latest time the career has seen.
    /// </summary>
    public DateTime Now
    {
        get
        {
            var now = DateTime.UtcNow + _clockOffset + TestClockShift;
            return _save is { } save && save.State.LastUtc > now ? save.State.LastUtc : now;
        }
    }

    /// <summary>Checks and applies an action, adds it to the journal and saves; throws <see cref="CareerRuleException"/> when it isn't allowed.</summary>
    public CareerResult Do(CareerAction action)
    {
        var world = World ?? throw new CareerRuleException(Loc.T("The installed content has no career."));
        var save = _save ?? (action is StartCareer ? new CareerSave() : throw new CareerRuleException(Loc.T("No career.")));
        // A new game version or content from here on: the state as the earlier one left it is kept, for the career service.
        if (action is StartCareer) save.Versions.Clear();
        if (save.Versions.LastOrDefault() is not { } last || last.Game != OnlineService.Version || last.Content != _contentId)
            save.Versions.Add(new CareerVersion(save.Journal.Count, OnlineService.Version, _contentId, save.Journal.Count > 0 ? CareerChecker.Copy(save.State) : null));
        var result = CareerRules.Apply(save.State, action, world);
        save.Journal.Add(action);
        save.Content = _contentId;
        _save = save;
        try
        {
            Write();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not saved: the action didn't happen. The career goes back to what is on disk, so the player can try again.
            GD.PushError($"Career: saving failed: {e}");
            _save = null;
            Load();
            throw new CareerRuleException($"The career couldn't be saved: {e.Message}");
        }
        SyncSoon();
        // A deck a prize gave: its cards are in the collection; it joins the player's decks under its product's name.
        if (result.GiftDeck is { } gift)
        {
            var name = CareerRules.GiftDeckTitle(world, gift)["the ".Length..];
            var taken = Decks.List(null).Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for (int i = 2; taken.Contains(name); i++) name = $"{CareerRules.GiftDeckTitle(world, gift)["the ".Length..]} {i}";
            Decks.Save(name, "casual", world.Deck(gift));
        }
        return result;
    }

    /// <summary>Starts a new career with a starting deck, which also becomes the career's first deck.</summary>
    public void Start(string deck, string deckTitle)
    {
        Do(new StartCareer(Now, (ulong)Random.Shared.NextInt64(1, long.MaxValue), deck));
        Decks.Save(deckTitle, "casual", World!.Deck(deck));
    }

    /// <summary>Ends the career: the saved file is kept next to it as a backup, and the career's decks are removed.</summary>
    public void Abandon()
    {
        if (File.Exists(SavePath))
        {
            if (File.Exists(SavePath + ".old")) File.Delete(SavePath + ".old");
            File.Move(SavePath, SavePath + ".old");
        }
        foreach (var deck in Decks.List(null)) Decks.Delete(deck);
        ForgetMatch();
        GameSession.Forget(PodGamePath);
        File.WriteAllText(EndedPath, DateTime.UtcNow.ToString("O")); // the cloud's copy ends too
        _save = null;
        Problem = null;
        SyncSoon();
    }

    // ---------------------------------------------------------------- the cloud

    /// <summary>The career's file in the cloud (ARCANUM_CAREER_CLOUD changes it, for test runs that must not touch the player's).</summary>
    private static string CloudFile => OS.GetEnvironment("ARCANUM_CAREER_CLOUD") is { Length: > 0 } name ? name : "career.zip";
    private string FolderPath => ProjectSettings.GlobalizePath(Folder);
    private string EndedPath => Path.Combine(FolderPath, "ended");

    /// <summary>The times this folder's files were given (downloaded files are dated as the cloud's copies).</summary>
    private FileTimes Times => new(Path.Combine(FolderPath, "file-times.json"));

    /// <summary>Where the career stands with the cloud, for the player.</summary>
    public string CloudStatus { get; private set; } = "";

    /// <summary>
    /// Asked when the career here and the cloud's went on separately: true keeps this device's, false takes the cloud's,
    /// null decides later. The screens set it.
    /// </summary>
    public Func<CareerSave, CareerSave, Task<bool?>>? AskConflict { get; set; }

    /// <summary>What the career is doing with the cloud right now, for the player ("" when nothing).</summary>
    public string CloudActivity { get; private set; } = "";

    /// <summary>
    /// The career is to be brought together with the cloud's before it is played: when the game starts, and each time
    /// the player comes back to it from the menu (another device may have played it meanwhile).
    /// </summary>
    public bool NeedsCloudCheck { get; set; } = true;

    /// <summary>A change waits to be sent to the cloud, or the cloud is being reached.</summary>
    public bool CloudPending => _syncSoonWaiting || _running is { IsCompleted: false };

    private bool _syncAgain, _syncSoonWaiting;
    private int _syncSoon;
    private Task? _running;

    /// <summary>Sends the career to the cloud a few seconds after it changes (changes close together go once).</summary>
    public async void SyncSoon()
    {
        int mine = ++_syncSoon;
        _syncSoonWaiting = true;
        await Task.Delay(TimeSpan.FromSeconds(4));
        if (mine != _syncSoon) return;
        _syncSoonWaiting = false;
        await SyncAsync();
    }

    /// <summary>Sends what waits to the cloud now (leaving the game), and waits for it.</summary>
    public Task FlushAsync()
    {
        if (!CloudPending) return Task.CompletedTask;
        ++_syncSoon; // the change waiting goes now
        _syncSoonWaiting = false;
        return SyncAsync();
    }

    /// <summary>
    /// Brings the career here and the cloud's together: the one ahead replaces the other (the replaced files are kept
    /// as a backup next to the career), and when both went on the player chooses. Without a sign-in (or with
    /// ARCANUM_CAREER_OFFLINE=1) the career stays on this device only.
    /// </summary>
    /// <remarks>While one runs, another call has it go once more and waits for it.</remarks>
    public Task SyncAsync()
    {
        if (_running is { IsCompleted: false })
        {
            _syncAgain = true;
            return _running;
        }
        if (OS.GetEnvironment("ARCANUM_CAREER_OFFLINE") == "1" || World is null) return Task.CompletedTask;
        if (IsCopy && HasCareer)
        {
            SetCloud(CopyStatus);
            return Task.CompletedTask;
        }
        return _running = RunSyncAsync();
    }

    private async Task RunSyncAsync()
    {
        try
        {
            do
            {
                _syncAgain = false;
                await SyncOnce();
            } while (_syncAgain);
        }
        catch (Exception e)
        {
            SetCloud(Loc.T($"Not saved to the cloud: {Loc.Said(e.GetBaseException().Message)}"));
            GD.Print($"Career: cloud sync failed: {e}");
        }
        finally { SetActivity(""); }
    }

    private async Task SyncOnce()
    {
        if (IsCopy && HasCareer) return; // (started here while the cloud was asked)
        SetActivity(Loc.T("Checking the cloud…"));
        if (await App.Instance.Online.CloudAsync() is not { } cloud)
        {
            SetCloud(Account.SignedIn ? Loc.T($"Not saved to the cloud. {App.Instance.Online.InternetStatus}") : Loc.T("Kept on this computer only: sign in (Settings, Account) to keep it in the cloud."));
            GD.Print($"Career: {CloudStatus}");
            return;
        }
        var remoteBytes = await cloud.ReadAsync(CloudFile);
        var local = LocalBundle();
        var key = CareerSave.DefaultKey;
        // The careers are unpacked, read and compared on a worker thread: a long one takes a second on slow devices. What
        // this device's was like then is checked again before the cloud's replaces it.
        var (remote, sync, mine, theirs) = await Task.Run(() =>
        {
            var remote = remoteBytes is null ? null : CareerBundle.Unpack(remoteBytes);
            var sync = CareerCloud.Compare(local, remote, key);
            bool read = sync is CloudSync.Conflict or CloudSync.Download;
            return (remote, sync, read && local is not null ? CareerCloud.Read(local, key) : null, read ? CareerCloud.Read(remote!, key) : null);
        });
        if (IsCopy)
        {
            // (one started here meanwhile stays)
            if (sync == CloudSync.Download && !HasCareer && SameFiles(local, LocalBundle())) TakeBundle(remote!, local);
            SetCloud(CopyStatus);
            return;
        }
        // What happened, for the player: the cloud had nothing newer, got this device's, or gave its own.
        var done = Loc.T("Saved to the cloud");
        switch (sync)
        {
            case CloudSync.Same:
                done = Loc.T("Up to date with the cloud");
                break;
            case CloudSync.Upload:
                SetActivity(Loc.T("Saving your career to the cloud…"));
                await cloud.WriteAsync(CloudFile, await Task.Run(local!.Pack));
                break;
            case CloudSync.Download:
                if (!SameFiles(local, LocalBundle()))
                {
                    _syncAgain = true;
                    return;
                }
                SetActivity(Loc.T("Getting your career from the cloud…"));
                TakeBundle(remote!, local);
                done = Brought(mine, theirs);
                break;
            case CloudSync.Conflict:
                SetActivity("");
                bool? keepMine = AskConflict is { } ask ? await ask(mine!, theirs!) : null;
                if (keepMine is null)
                {
                    SetCloud(Loc.T("Not saved to the cloud: this computer's career and the cloud's went on separately."));
                    return;
                }
                if (keepMine == true)
                {
                    SetActivity(Loc.T("Saving your career to the cloud…"));
                    Backup(remote!, "cloud");
                    await cloud.WriteAsync(CloudFile, await Task.Run(local!.Pack));
                }
                else
                {
                    if (!SameFiles(local, LocalBundle()))
                    {
                        _syncAgain = true;
                        return;
                    }
                    TakeBundle(remote!, local);
                    done = Brought(null, theirs);
                }
                break;
        }
        SetCloud($"{done} ({DateTime.Now:HH:mm}).", inStep: true);
        SetActivity("");
        // With the internet here, a device set to check its career over a mesh radio gets its relay key for later.
        if (Settings.Current.MeshRadio && !MeshRelay.HasKey && await MeshRelay.EnsureKeyAsync() is { } noKey) GD.Print($"Mesh radio: {noKey}");
        // The career service checks what's new; its seal then goes to the cloud too.
        try { if (await CheckOnce()) _syncAgain = true; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidDataException)
        {
            SetCheck(Loc.T($"Not checked by the career service: {Loc.Said(e.GetBaseException().Message)}"), differs: false);
        }
    }

    /// <summary>What the cloud's copy brought to this device's career (<paramref name="mine"/>, null when it is replaced).</summary>
    private static string Brought(CareerSave? mine, CareerSave? theirs)
    {
        int actions = (theirs?.Journal.Count ?? 0) - (mine?.Journal.Count ?? 0);
        if (mine is null || theirs is null || actions < 0) return Loc.T("Brought from the cloud");
        return actions == 0 ? Loc.T("Brought from the cloud: decks or event changed elsewhere")
            : Loc.N(actions, $"Brought from the cloud: {actions} action played elsewhere", $"Brought from the cloud: {actions} actions played elsewhere");
    }

    /// <summary>The career and the cloud's are the same now (<see cref="CloudStatus"/> says so in words).</summary>
    public bool InStep { get; private set; }

    private void SetActivity(string activity)
    {
        if (CloudActivity == activity) return;
        CloudActivity = activity;
        CloudActivityChanged?.Invoke();
    }

    private void SetCloud(string status, bool inStep = false)
    {
        InStep = inStep;
        CloudStatus = status;
        CloudChanged?.Invoke();
    }

    private static bool SameFiles(CareerBundle? a, CareerBundle? b) =>
        a is null || b is null ? a is null && b is null
            : a.Files.Count == b.Files.Count && a.Files.All(f => b.Files.TryGetValue(f.Key, out var other) && other.AsSpan().SequenceEqual(f.Value));

    /// <summary>The career's files here (null: there has never been a career on this device).</summary>
    private CareerBundle? LocalBundle()
    {
        var bundle = new CareerBundle();
        var times = new List<DateTime>();
        var fileTimes = Times.Snapshot();
        void Add(string path, string name)
        {
            if (!File.Exists(path)) return;
            bundle.Files[name] = File.ReadAllBytes(path);
            times.Add(fileTimes(path));
        }
        Add(SavePath, CareerBundle.SaveName);
        Add(Path.Combine(FolderPath, "event.json"), "event.json");
        var decks = Path.Combine(FolderPath, "decks");
        if (Directory.Exists(decks))
            foreach (var file in Directory.GetFiles(decks)) Add(file, "decks/" + Path.GetFileName(file));
        if (bundle.Save is null && File.Exists(EndedPath)) times.Add(fileTimes(EndedPath));
        if (times.Count == 0) return null;
        bundle.SavedUtc = times.Max();
        return bundle;
    }

    /// <summary>Replaces the career here with the cloud's (this device's files are kept in a backup zip).</summary>
    private void TakeBundle(CareerBundle remote, CareerBundle? local)
    {
        if (local is not null) Backup(local, "computer");
        Directory.CreateDirectory(FolderPath);
        if (File.Exists(SavePath)) File.Delete(SavePath);
        var decks = Path.Combine(FolderPath, "decks");
        if (Directory.Exists(decks)) foreach (var file in Directory.GetFiles(decks)) File.Delete(file);
        File.Delete(Path.Combine(FolderPath, "event.json"));
        foreach (var (name, data) in remote.Files)
        {
            var path = Path.Combine(FolderPath, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
            Times.SetUtc(path, remote.SavedUtc);
        }
        if (remote.Save is null)
        {
            File.WriteAllText(EndedPath, remote.SavedUtc.ToString("O"));
            Times.SetUtc(EndedPath, remote.SavedUtc);
        }
        else if (File.Exists(EndedPath)) File.Delete(EndedPath);
        Decks.Forget();
        _save = null;
        _events = null;
        Problem = null;
        Load();
        CloudChanged?.Invoke();
    }

    private void Backup(CareerBundle bundle, string from)
    {
        Directory.CreateDirectory(FolderPath);
        File.WriteAllBytes(Path.Combine(FolderPath, $"backup-{from}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip"), bundle.Pack());
    }

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SavePath)!);
        var temp = SavePath + ".tmp";
        File.WriteAllBytes(temp, _save!.Write(CareerSave.DefaultKey));
        Arcanum.Data.SafeFile.Replace(temp, SavePath);
    }

    /// <summary>A deck's cards the collection doesn't have enough of.</summary>
    public List<MissingCard> Missing(DeckList deck) => CareerRules.Missing(deck, State, World!);

    /// <summary>The match in progress as this device keeps it while it's played, to resume it if the game closes (see <see cref="MatchSetup.KeepIn"/>).</summary>
    private string MatchGamePath => Path.Combine(FolderPath, "match-game.json");

    /// <summary>The deck the match in progress is played with, and the website page to open after it, for resuming it.</summary>
    private string MatchDeckPath => Path.Combine(FolderPath, "match-deck.json");

    /// <summary>The pod's game in progress, kept the same way.</summary>
    private string PodGamePath => Path.Combine(FolderPath, "pod-game.json");

    private sealed record KeptMatch(string Deck, string? Back);

    /// <summary>
    /// The match in progress left unfinished on this device (the game closed while it was played), when it can go on from
    /// where it was left: the board for it, and the website page to open after it. Null: it can't.
    /// </summary>
    public (MatchSetup Setup, string? Back)? ResumableMatch(string playerName)
    {
        if (!HasCareer || State.Pending is null || !File.Exists(MatchDeckPath)) return null;
        try
        {
            var kept = System.Text.Json.JsonSerializer.Deserialize<KeptMatch>(File.ReadAllText(MatchDeckPath));
            if (kept is null) return null;
            var setup = Match(DeckList.Parse(kept.Deck), playerName, kept.Back);
            return GameSession.HasKept(setup.KeepIn!, setup.Seats) ? (setup, kept.Back) : null;
        }
        catch (Exception e)
        {
            GD.PushWarning($"The unfinished match can't be resumed: {e.Message}");
            return null;
        }
    }

    /// <summary>The files kept to resume the match in progress go (it ended).</summary>
    private void ForgetMatch()
    {
        GameSession.Forget(MatchGamePath);
        GameSession.Forget(MatchDeckPath);
    }

    /// <summary>
    /// The board for the match just started (daily, practice or ante), on the store's table. In an ante match each
    /// anted card is out of its deck for the game. The match is kept while it's played, so that it goes on from where it
    /// was left if the game closes (see <see cref="ResumableMatch"/>).
    /// </summary>
    /// <param name="back">The website page to open after the match (kept with it).</param>
    public MatchSetup Match(DeckList deck, string playerName, string? back = null)
    {
        var world = World!;
        var pending = State.Pending ?? throw new InvalidOperationException("No match started.");
        var opponent = world.Content.Opponents.First(o => o.Id == pending.OpponentId);
        var cards = App.Instance.Cards!;
        var (mine, _) = deck.Resolve(cards);
        var theirList = CareerRules.OpponentDeck(State, world, pending.OpponentId, pending.Deck);
        var (theirs, _) = theirList.Resolve(cards);
        if (pending.Kind == CareerRules.Ante)
        {
            // The player's stake is out of the collection now: out of the deck too when the deck needed that copy.
            var staked = CardKey.Parse(pending.PlayerAnte).Name;
            if (State.OwnedByName(staked) < deck.Main.Where(e => e.Name.Equals(staked, StringComparison.OrdinalIgnoreCase)).Sum(e => e.Count))
                RemoveOne(mine, staked);
            RemoveOne(theirs, CardKey.Parse(pending.OpponentAnte).Name);
        }
        var title = pending.Kind switch { CareerRules.Practice => Loc.T("Practice match"), CareerRules.Ante => Loc.T("Ante match"), _ => Loc.T("Daily match") };
        try
        {
            Directory.CreateDirectory(FolderPath);
            File.WriteAllText(MatchDeckPath, System.Text.Json.JsonSerializer.Serialize(new KeptMatch(deck.Export(), back)));
        }
        catch (Exception e)
        {
            GD.PushWarning($"The match's deck can't be kept for resuming: {e.Message}");
        }
        // Testing: ARCANUM_SANDBOX=1 starts the match from the sandbox board.
        return new MatchSetup(new[] { new GameSession.Seat(playerName, mine, Sideboard: deck.ResolveSideboard(cards)),
                new GameSession.Seat(opponent.Name, theirs, IsBot: true, Sideboard: theirList.ResolveSideboard(cards), Level: opponent.Level) }, 20,
            Sandbox: OS.GetEnvironment("ARCANUM_SANDBOX") == "1")
        {
            Event = new EventHook(winner => Finish(winner == 0), App.CareerScene, title) { ReturnText = Loc.T("Back home") },
            KeepIn = MatchGamePath,
            Table = AnyTable(Random.Shared),
            // Testing: ARCANUM_CAREER_MATS=<mine>,<theirs> shows those playmats instead ("none" for none).
            TableMats = OS.GetEnvironment("ARCANUM_CAREER_MATS").Split(',') is [var testMine, var testTheirs]
                ? new[] { testMine, testTheirs }.Select(id => id == "none" ? null : id).ToList()
                : new[] { PlayerMat, CareerRules.OpponentPlaymat(world, opponent.Name) },
        };
    }

    // ---------------------------------------------------------------- the calendar's events

    private LimitedService? _events;

    /// <summary>
    /// Whether career players see the set's draft statistics (grades on the draft table and the desk, and "Build for me"
    /// using them). Set to false to take them away from players; the computer players keep using them.
    /// </summary>
    public static readonly bool DraftRatingsForPlayers = true;

    /// <summary>The event entered, run like the Play screen's limited events but kept with the career and played on the store's table.</summary>
    public LimitedService Events => _events ??= new LimitedService(Folder + "/event.json", App.EventScene, () => EventTable(EnteredEvent), DraftRatingsForPlayers,
        (name, human) => human ? PlayerMat : CareerRules.OpponentPlaymat(World!, name),
        () => EnteredEvent is { TournamentMat: true } e ? e.Name : null,
        () => EnteredEvent is { RoundMinutes: > 0 } or { TournamentMat: true } ? EnteredEvent!.Name : null,
        () => EnteredEvent?.Name);

    /// <summary>The format of the constructed event entered, or null.</summary>
    public Arcanum.Data.Formats.FormatRules? ConstructedFormat => EnteredEvent is { Kind: CareerRules.Constructed } e ? World!.FormatOf(e) : null;

    /// <summary>The event entered, if any (without loading or setting up its running event).</summary>
    private EventSpec? EnteredEvent => HasCareer && State.Event is { } entry ? World!.Event(entry.Id, entry.Day) : null;

    /// <summary>The big tournaments' table, where events played on a tournament mat are played.</summary>
    public const string TournamentTable = "res://ui-art/kit/career/regional-table.jpg";

    /// <summary>The table an event is played at: the big tournaments' for one on a tournament mat, otherwise the day's.</summary>
    public string? EventTable(EventSpec? spec) =>
        spec is { TournamentMat: true } && TestTable is null && ResourceLoader.Exists(TournamentTable) ? TournamentTable : TableFor(CareerRules.DayOf(Now));

    /// <summary>The playmat the player puts on the table, or null for none.</summary>
    private string? PlayerMat => _save?.State.Playmat is { Length: > 0 } id ? id : null;

    /// <summary>The calendar event entered, if any, with its running event (rebuilt from its seed when its file is gone).</summary>
    /// <summary>The calendar event entered, if any: a draft or constructed one with its running event (rebuilt from its seed when its file is gone), a Commander one without (see <see cref="Pod"/>).</summary>
    public (EventSpec Spec, EventEntry Entry, LimitedEvent? Running)? CurrentEvent()
    {
        if (!HasCareer || State.Event is not { } entry || World!.Event(entry.Id, entry.Day) is not { } spec) return null;
        if (spec.Kind == CareerRules.Commander) return (spec, entry, null);
        if (entry.Online && Online is not null) return (spec, entry, null); // at a table online: no event runs here
        Events.Load();
        if (Events.Current is null) Begin(spec, entry);
        // An event of several days is over when its last day is: the rounds left unplayed are lost (the player is dropped).
        if (spec.Days > 1 && CareerRules.DayOf(Now) > CareerRules.LastDay(spec, entry.Start) && Events.Current!.Stage == EventStage.Playing)
            Events.DropOut();
        return (spec, entry, Events.Current!);
    }

    /// <summary>Enters today's event (paying as chosen) and sets it up: the seats, and the draft or the decks.</summary>
    public void Enter(EventSpec spec, string pay, DeckList? deck)
    {
        Events.Abandon(); // any leftover of an earlier event
        if (File.Exists(PodPath)) File.Delete(PodPath);
        _pod = null;
        Do(new EnterEvent(Now, spec.Id, pay, deck?.Export()));
        if (spec.Kind != CareerRules.Commander) Begin(spec, State.Event!);
    }

    /// <summary>How well visitors draft: casual players.</summary>
    private const double VisitorSkill = 0.25;

    /// <summary>How well a computer player of a level drafts (0.25 to 0.9).</summary>
    private static double DraftSkill(int level) => 0.25 + 0.65 * (Math.Clamp(level, 1, 5) - 1) / 4.0;

    /// <summary>How well a regular drafts: better the higher the reputation tier it takes to meet them (0.4 to 0.9), rivals a bit more.</summary>
    private double DraftSkill(OpponentSpec regular)
    {
        int tiers = World!.Content.Tiers.Count;
        double skill = 0.4 + 0.5 * regular.Tier / Math.Max(1, tiers - 1);
        return Math.Min(1, skill + (regular.Rival ? 0.1 : 0));
    }

    private void Begin(EventSpec spec, EventEntry entry)
    {
        var me = new EventSeat { Name = Settings.PlayerName, IsHuman = true, Deck = spec.Kind == CareerRules.Constructed ? DeckList.Parse(entry.Deck) : null };
        var (ev, random) = BuildEvent(spec, entry, new[] { me }, CareerRules.Attendance(spec, entry.Seed), entry.Seed, matched: true);
        Events.Begin(ev, random);
    }

    /// <summary>
    /// An event's seats and rounds: <paramref name="people"/> first, then the computer's players (the store's regulars,
    /// then visitors) up to <paramref name="players"/>; everything random comes from <paramref name="seed"/>.
    /// <paramref name="matched"/>: the career's own run, whose computer players are the event's field for this career
    /// (<see cref="CareerRules.Field"/>, when matchmaking applies); an online table seats the same players for everyone.
    /// </summary>
    private (LimitedEvent Event, Random Random) BuildEvent(EventSpec spec, EventEntry entry, IReadOnlyList<EventSeat> people, int players, ulong seed,
        bool matched = false)
    {
        var world = World!;
        var random = new Random((int)(seed & 0x7FFFFFFF));
        // The regulars come first (in a random order), then visitors.
        var regulars = world.Content.Opponents.OrderBy(_ => random.Next()).ToList();
        var visitors = world.Content.Visitors.OrderBy(_ => random.Next()).ToList();
        // A big event's crowd: more visitors, the first names of some with the family names of others.
        var names = world.Content.Visitors.Select(v => v.Split(' ', 2)).Where(p => p.Length == 2).ToList();
        visitors.AddRange(names.SelectMany(a => names.Where(b => b != a).Select(b => $"{a[0]} {b[1]}"))
            .Except(world.Content.Visitors).Distinct().OrderBy(_ => random.Next()).ToList());
        var seats = people.ToList();
        // The computer players bring decks legal in the event's format (any of theirs when none is).
        var format = spec.Kind == CareerRules.Constructed ? world.FormatOf(spec) : null;
        List<string> Legal(IReadOnlyList<string> names)
        {
            if (format is null || string.IsNullOrEmpty(spec.Format)) return names.ToList();
            var legal = names.Where(n => world.Deck(n) is { } d && CareerRules.LegalIn(d, format, world)).ToList();
            return legal.Count > 0 ? legal : names.ToList();
        }
        var field = matched ? CareerRules.Field(State, world, spec, entry, players - people.Count, visitors, Legal) : null;
        if (field is not null)
            foreach (var f in field)
            {
                var regular = world.Content.Opponents.FirstOrDefault(o => o.Id == f.Regular);
                DeckList? deck = null;
                if (f.Deck is { } name0)
                {
                    deck = f.Homebrew != 0 ? CareerRules.Homebrew(world, name0, f.Homebrew)
                        : regular is not null ? CareerRules.OpponentDeck(State, world, regular.Id, name0) : world.Deck(name0);
                    // A rival's improved deck must still be legal; otherwise the deck as it was.
                    if (format is not null && !string.IsNullOrEmpty(spec.Format) && !CareerRules.LegalIn(deck, format, world) && world.Deck(name0) is { } plain) deck = plain;
                }
                seats.Add(new EventSeat { Name = f.Name, Deck = deck, Skill = DraftSkill(f.Level), Level = f.Level, Regular = f.Regular, DeckName = f.Deck ?? "" });
            }
        // Visitors bring the event's decks, or the store's preconstructed decks when it lists none.
        var preconDecks = Legal(spec.Decks.Count > 0 ? spec.Decks.ToList() : world.Content.Precons.Select(p => p.Deck).ToList());
        for (int i = field is null ? people.Count : players; i < players; i++)
        {
            DeckList? deck = null;
            string name, deckName = "";
            double skill = VisitorSkill;
            int c = i - people.Count; // the computer's c-th player
            if (c < regulars.Count)
            {
                var regular = regulars[c];
                name = regular.Name;
                skill = DraftSkill(regular);
                if (spec.Kind == CareerRules.Constructed)
                {
                    var theirs = Legal(regular.Decks);
                    var name0 = theirs[random.Next(theirs.Count)];
                    deckName = name0;
                    deck = CareerRules.OpponentDeck(State, world, regular.Id, name0);
                    // A rival's improved deck must still be legal; otherwise the deck as it was.
                    if (format is not null && !string.IsNullOrEmpty(spec.Format) && !CareerRules.LegalIn(deck, format, world) && world.Deck(name0) is { } plain) deck = plain;
                }
            }
            else
            {
                int v = c - regulars.Count;
                name = v < visitors.Count ? visitors[v] : Loc.T($"Visitor {v + 1}");
                if (spec.Kind == CareerRules.Constructed && preconDecks.Count > 0)
                    deck = world.Deck(preconDecks[random.Next(preconDecks.Count)]);
            }
            seats.Add(new EventSeat { Name = name, Deck = deck, Skill = skill, Regular = c < regulars.Count ? regulars[c].Id : "", DeckName = deckName });
        }
        // A constructed event's decks are registered as brought: between games they change only with these cards.
        foreach (var seat in seats.Where(s => s.Deck is not null && spec.Kind == CareerRules.Constructed)) seat.Registered = DeckList.Parse(seat.Deck!.Export());
        var ev = new LimitedEvent
        {
            Mode = spec.Kind == CareerRules.Draft ? LimitedMode.Draft : LimitedMode.Sealed,
            Source = spec.Kind == CareerRules.Draft ? "set:" + entry.Set : "constructed:" + spec.Id,
            BestOf = spec.BestOf, Seed = (int)(seed & 0x7FFFFFFF), RoundsTotal = CareerRules.SwissRounds(spec, players), Seats = seats,
            TopCut = CareerRules.PlayoffRounds(spec, players) > 0 ? spec.TopCut : 0, CutAfter = spec.CutAfter, CutPoints = spec.CutPoints, RoundMinutes = spec.RoundMinutes,
            BoostersPerPlayer = spec.Kind == CareerRules.Draft ? world.Sets[entry.Set].BoostersPerPlayer : 0,
        };
        return (ev, random);
    }

    /// <summary>The store's regulars the person played in an event, with the deck each brought and who won (see <see cref="FinishEvent.Met"/>).</summary>
    private static List<string>? Met(LimitedEvent ev)
    {
        int me = ev.HumanSeat;
        var met = new List<string>();
        foreach (var m in ev.Rounds.SelectMany(r => r).Where(m => m.Done && m.Involves(me) && m.SeatB is not null))
        {
            int other = m.Opponent(me)!.Value;
            var them = ev.Seats[other];
            int mine = m.WinsOf(me), theirs = m.WinsOf(other);
            if (them.Regular.Length == 0 || mine == theirs) continue;
            met.Add($"{them.Regular}|{(them.DeckName.Length > 0 ? them.DeckName : "draft")}|{(mine > theirs ? 1 : 0)}");
        }
        return met.Count > 0 ? met : null;
    }

    /// <summary>The player's record in the running event: wins, losses, draws (byes are wins).</summary>
    public static (int Wins, int Losses, int Draws) Record(LimitedEvent ev) => Record(ev, ev.HumanSeat);

    /// <summary>A seat's record in an event: wins, losses, draws (byes are wins).</summary>
    public static (int Wins, int Losses, int Draws) Record(LimitedEvent ev, int me)
    {
        int wins = 0, losses = 0, draws = 0;
        foreach (var m in ev.Rounds.SelectMany(r => r).Where(m => m.Done && m.Involves(me)))
        {
            if (m.SeatB is null) { wins++; continue; }
            int mine = m.WinsOf(me), theirs = m.WinsOf(m.Opponent(me)!.Value);
            if (mine > theirs) wins++;
            else if (mine < theirs) losses++;
            else draws++;
        }
        return (wins, losses, draws);
    }

    /// <summary>
    /// Ends the event: its result (dropping out early ends it with the record so far, in last place), the drafted cards
    /// kept, the prizes; returns what the career's rules gave.
    /// </summary>
    public CareerResult FinishEvent(bool drop = false)
    {
        var (spec, _, running) = CurrentEvent() ?? throw new CareerRuleException(Loc.T("You aren't in an event."));
        if (running is not { } ev)
        {
            var pod = Pod()!;
            int mine = pod.Winners.Count(w => w == 0), even = pod.Winners.Count(w => w < 0);
            int podPlace = drop ? spec.Players : 1 + Enumerable.Range(1, pod.Names.Count - 1).Count(s => pod.Winners.Count(w => w == s) > mine);
            var podResult = Do(new FinishEvent(Now, mine, pod.Winners.Count - mine - even, even, podPlace));
            if (File.Exists(PodPath)) File.Delete(PodPath);
            GameSession.Forget(PodGamePath);
            _pod = null;
            return podResult;
        }
        // Dropping concedes the match in progress; the others play the event out and the player keeps their place.
        if (drop) Events.DropOut();
        var (wins, losses, draws) = Record(ev);
        int place = ev.Stage != EventStage.Finished ? ev.Seats.Count : ev.Standings().IndexOf(ev.HumanSeat) + 1;
        var pool = spec.Kind == CareerRules.Draft
            ? (ev.Stage == EventStage.Drafting ? Events.Draft?.Picks[ev.HumanSeat] ?? new List<Arcanum.Data.Limited.PoolCard>() : ev.Seats[ev.HumanSeat].Pool)
                .Select(c => CardKey.Of(c).ToString()).ToList()
            : null;
        var result = Do(new FinishEvent(Now, wins, losses, draws, place, pool, Met: Met(ev)));
        Events.Abandon();
        return result;
    }

    // ---------------------------------------------------------------- Commander pods

    /// <summary>A Commander event's pod: its players (the person first), the decks of the others, each game's winner (-1: a draw).</summary>
    public sealed class CommanderPod
    {
        public List<string> Names { get; set; } = new();
        public List<string> Decks { get; set; } = new();
        public List<int> Winners { get; set; } = new();

        /// <summary>How well each computer player plays (the person's first entry is unused); empty in older pods: the strongest.</summary>
        public List<int> Levels { get; set; } = new();
    }

    private CommanderPod? _pod;
    private static string PodPath => ProjectSettings.GlobalizePath(Folder + "/pod.json");

    /// <summary>The pod of the Commander event entered (made from the event's seed the first time).</summary>
    public CommanderPod? Pod()
    {
        if (CurrentEvent() is not { Running: null } current) return null;
        var (spec, entry) = (current.Spec, current.Entry);
        if (_pod is not null) return _pod;
        if (File.Exists(PodPath))
            try { return _pod = System.Text.Json.JsonSerializer.Deserialize<CommanderPod>(File.ReadAllText(PodPath)); }
            catch (System.Text.Json.JsonException) { }
        var random = new Random((int)(entry.Seed & 0x7FFFFFFF));
        var regulars = World!.Content.Opponents.OrderBy(_ => random.Next()).ToList();
        var decks = spec.Decks.OrderBy(_ => random.Next()).ToList();
        _pod = new CommanderPod();
        _pod.Names.Add(Settings.PlayerName);
        _pod.Decks.Add("");
        int players = CareerRules.Attendance(spec, entry.Seed);
        var field = CareerRules.Field(State, World!, spec, entry, players - 1, World!.Content.Visitors.OrderBy(_ => random.Next()).ToList(), names => names);
        _pod.Levels.Add(0);
        for (int i = 1; i < players; i++)
        {
            _pod.Names.Add(field is not null ? field[i - 1].Name : i - 1 < regulars.Count ? regulars[i - 1].Name : Loc.T($"Visitor {i}"));
            _pod.Decks.Add(decks.Count == 0 ? "" : decks[(i - 1) % decks.Count]);
            _pod.Levels.Add(field is not null ? field[i - 1].Level : Arcanum.Bots.BotLevel.Expert);
        }
        SavePod();
        return _pod;
    }

    private void SavePod()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PodPath)!);
        File.WriteAllText(PodPath, System.Text.Json.JsonSerializer.Serialize(_pod));
    }

    /// <summary>The pod's next game: everyone's Commander deck, the format's starting life; the winner is kept and the game goes back to the event.</summary>
    public MatchSetup PodGame()
    {
        var (spec, entry, _) = CurrentEvent()!.Value;
        var pod = Pod()!;
        var cards = App.Instance.Cards!;
        var seats = new List<GameSession.Seat>();
        for (int i = 0; i < pod.Names.Count; i++)
        {
            var deck = i == 0 ? DeckList.Parse(entry.Deck) : World!.Deck(pod.Decks[i]);
            var (main, _) = deck.Resolve(cards);
            seats.Add(new GameSession.Seat(pod.Names[i], main, IsBot: i > 0, deck.ResolveCommanders(cards), deck.ResolveCompanions(cards),
                Level: i < pod.Levels.Count && i > 0 ? pod.Levels[i] : Arcanum.Bots.BotLevel.Expert));
        }
        return new MatchSetup(seats, World!.CommanderFormat.StartingLife, Commander: true)
        {
            Label = Loc.T($"{Loc.Content(spec.Name)} · game {pod.Winners.Count + 1} of {spec.Rounds}"),
            Event = new EventHook(winner =>
            {
                pod.Winners.Add(winner ?? -1);
                SavePod();
            }, App.EventScene, Loc.T($"{Loc.Content(spec.Name)} · game {pod.Winners.Count + 1}")) { ReturnText = Loc.T("Back to the event") },
            KeepIn = PodGamePath,
        };
    }

    /// <summary>The card an ante match was just won or lost for, shown when the player is back home (then cleared).</summary>
    public (CardKey Card, bool Won, string Opponent)? AnteResult { get; set; }

    /// <summary>Ends the match in progress; an ante match leaves its result to show at home.</summary>
    public CareerResult Finish(bool won)
    {
        var pending = State.Pending;
        var result = Do(new FinishMatch(Now, won));
        ForgetMatch();
        if (pending is { Kind: CareerRules.Ante })
            AnteResult = (CardKey.Parse(won ? pending.OpponentAnte : pending.PlayerAnte), won, pending.OpponentId);
        return result;
    }

    private static void RemoveOne(List<Arcanum.Engine.Cards.CardDefinition> deck, string name)
    {
        int i = deck.FindIndex(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) deck.RemoveAt(i);
    }
}
