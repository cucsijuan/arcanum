// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.CardData;
using Arcanum.Data.Formats;
using Arcanum.Data.Modules;
using Arcanum.Data.Play;
using Arcanum.Games.Classic;
using Arcanum.Games.Example;
using Godot;

namespace Arcanum.Client;

/// <summary>A match chosen on the play screen, picked up by the game board.</summary>
/// <param name="Seats">Seat 0 is the person in front of the screen; later seats are opponents (people or the computer).</param>
public sealed record MatchSetup(IReadOnlyList<GameSession.Seat> Seats, int StartingLife, bool Commander = false, bool Sandbox = false)
{
    /// <summary>A game that is part of an event: who won is reported back, and the game ends with a way back to it.</summary>
    public EventHook? Event { get; init; }

    /// <summary>The format played, whose rules the game follows (its commander rules, its free mulligan); null: only what the setup itself says.</summary>
    public Arcanum.Data.Formats.FormatRules? Format { get; init; }

    /// <summary>The game mode (a plugin) whose rules the game adds; null for none.</summary>
    public Arcanum.Data.GameModes.GameModeScript? Mode { get; init; }

    /// <summary>What the player's Discord activity calls this game ("Modern match", an event's name); null: the event hook's title.</summary>
    public string? Label { get; init; }

    /// <summary>The set of a draft or sealed game (the computer guesses its opponent's cards from it); null otherwise.</summary>
    public string? LimitedSet { get; init; }

    /// <summary>A picture of a table both players share (its top half behind the opponent, its bottom half behind this player), instead of the playmats.</summary>
    public string? Table { get; init; }

    /// <summary>
    /// At a <see cref="Table"/>, the playmat each seat puts on it (a built-in playmat id, or null for none). Where the mats
    /// lie comes from the JSON file next to the table's picture ("matTop", "matBottom").
    /// </summary>
    public IReadOnlyList<string?>? TableMats { get; init; }

    /// <summary>At a <see cref="Table"/>, a big tournament's mat for both players with this event's name on its crest, instead of <see cref="TableMats"/>.</summary>
    public string? TournamentMat { get; init; }

    /// <summary>
    /// A file the game is kept in while it's played (see <see cref="GameSession.CreateMatch"/>): if the game closes, the
    /// same match started again goes on from where it stopped. Null: not kept.
    /// </summary>
    public string? KeepIn { get; init; }

    /// <summary>A tournament's broadcast overlay on the board: the round's clock and the players' plates.</summary>
    public RoundBroadcast? Broadcast { get; init; }
}

/// <summary>A player's plate on a tournament's overlay: name, record in the event before this match, games won in it.</summary>
public sealed record BroadcastPlate(string Name, string Record, int Games);

/// <param name="Event">The event's name.</param>
/// <param name="Round">"Round 3", "Quarterfinals"…</param>
/// <param name="Deadline">When the round's time is up (UTC); null: untimed.</param>
/// <param name="Plates">One per seat, in seat order.</param>
/// <param name="BestOf">Games in the match (the plates show the wins it takes).</param>
public sealed record RoundBroadcast(string Event, string Round, DateTime? Deadline, IReadOnlyList<BroadcastPlate> Plates, int BestOf);

/// <param name="RecordWinner">Called once when the game ends, with the winning seat index (null for a draw).</param>
/// <param name="ReturnScene">Where "Back to event" goes.</param>
public sealed record EventHook(Action<int?> RecordWinner, string ReturnScene, string Title)
{
    /// <summary>The game over screen's button back to <see cref="ReturnScene"/>.</summary>
    public string ReturnText { get; init; } = Loc.T("Back to event");
}

/// <summary>
/// Autoload that owns app-wide services: content (module, cards, formats), settings, saved decks and navigation
/// between screens. Content starts loading as soon as the app starts; screens await <see cref="ContentReady"/>.
/// </summary>
public partial class App : Node
{
    public const string MainMenuScene = "res://scenes/main_menu/MainMenu.tscn";
    public const string PlaySetupScene = "res://scenes/play_setup/PlaySetup.tscn";
    public const string DeckBuilderScene = "res://scenes/deck_builder/DeckBuilder.tscn";
    public const string SettingsScene = "res://scenes/settings/SettingsScreen.tscn";
    public const string ExtrasScene = "res://scenes/extras/Extras.tscn";
    public const string LimitedScene = "res://scenes/limited/Limited.tscn";
    public const string OnlineScene = "res://scenes/online/Online.tscn";
    public const string CareerScene = "res://scenes/career/Career.tscn";
    public const string DeckDeskScene = "res://scenes/career/DeckDesk.tscn";
    public const string EventScene = "res://scenes/career/Event.tscn";

    public const string SourceUrl = "https://github.com/cucsijuan/arcanum";

    public static App Instance { get; private set; } = null!;

    private TaskCompletionSource<bool> _contentReady = new();

    public ContentLoader Content { get; } = new();
    public DeckStore Decks => _loaded.Decks;
    public LimitedService Limited { get; } = new();
    public OnlineService Online { get; } = new();
    public CareerService Career { get; } = new();
    public List<FormatRules> Formats => _loaded.Formats;

    /// <summary>Latest content loading message, for screens that open while loading is still going on.</summary>
    public string ContentStatus { get; private set; } = "";

    public event Action<string>? ContentProgress;

    /// <summary>Completes with true when card data is loaded, false when no content module is available.</summary>
    public Task<bool> ContentReady => _contentReady.Task;

    /// <summary>
    /// Completes when the questions about content modules asked at start (a zip next to the game, no module) are
    /// answered: the menu's own questions wait for it, not to sit under them.
    /// </summary>
    public Task ModuleQuestionsAnswered => _moduleQuestions.Task;

    private readonly TaskCompletionSource _moduleQuestions = new();

    /// <summary>Whether a question about content modules is on screen at start (test scripts may answer it).</summary>
    public bool AskingAtStart { get; private set; }

    /// <summary>A game's content on this device, kept while others are played.</summary>
    /// <param name="Folder">Where the player's files of the game are (decks, interrupted games).</param>
    private sealed record LoadedGame(IPlayableGame Game, string Folder, DeckStore Decks)
    {
        public ContentModule? Module { get; set; }
        public IGameContent? Content { get; set; }
        public List<FormatRules> Formats { get; } = new();

        /// <summary>What <see cref="ContentStatus"/> said once it was loaded; null: not loaded yet.</summary>
        public string? Status { get; set; }
    }

    private readonly Dictionary<string, LoadedGame> _games = new();
    private LoadedGame _loaded = Unloaded(ClassicGame.Instance);

    private static LoadedGame Unloaded(IPlayableGame game)
    {
        // The game Arcanum started with keeps its files where they always were.
        string folder = game.Id == ClassicGame.GameId ? "user://" : $"user://games/{game.Id}/";
        return new(game, folder, new DeckStore(folder + "decks"));
    }

    public ContentModule? Module => _loaded.Module;

    /// <summary>The game being played and built for: its cards, formats and decks, and its matches, come from it.</summary>
    public static IPlayableGame Game => Instance?._loaded.Game ?? ClassicGame.Instance;

    /// <summary>The game being played is the one Arcanum started with (its career, its limited events, its sandbox).</summary>
    public static bool PlaysClassic => Game.Id == ClassicGame.GameId;

    /// <summary>The active game's content; null while it loads, or without the cards it needs.</summary>
    public IGameContent? Play => _loaded.Content;

    /// <summary>The folder ("user://…/") of the player's files of the active game.</summary>
    public static string GameFolder => Instance._loaded.Folder;

    /// <summary>The board of the game being played.</summary>
    public static string GameBoardScene => GameScreens.BoardOf(Game);

    /// <summary>The classic game's cards; null without them, and while another game is played.</summary>
    public CardDatabase? Cards => PlaysClassic ? Content.Cards : null;

    /// <summary>The games that can be chosen: those with what they need on this device, and the one being played.</summary>
    public static List<IPlayableGame> PlayableGames => Arcanum.Games.GameRegistry.All.OfType<IPlayableGame>()
        .Where(g => g == Game || g is not LanternGame && (g is not IContentGame { NeedsModule: true } || ContentLoader.HasModuleFor(g.Id)))
        .OrderBy(g => g is not ClassicGame).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); // the modules' folders come in any order

    /// <summary>Without cards for the classic game, the game there is a module for is played at the start; null: the one chosen is fine.</summary>
    private static IContentGame? OnlyGame() => !PlaysClassic || ContentLoader.HasModule ? null
        : Arcanum.Games.GameRegistry.All.OfType<IContentGame>().FirstOrDefault(g => g.NeedsModule && ContentLoader.HasModuleFor(g.Id));

    /// <summary>Plays another game from now on: the menu shows, and its content loads if it hasn't yet.</summary>
    public async Task ChooseGameAsync(IPlayableGame game)
    {
        await ContentReady;
        if (game.Id != Game.Id)
        {
            Online.Leave();
            PendingMatch = null;
            PendingSetup = null;
            PendingEvent = null;
            Limited.Forget();
            Settings.Current.Game = game.Id;
            Settings.Save();
            _contentReady = new TaskCompletionSource<bool>();
            _loaded = _games.TryGetValue(game.Id, out var known) ? known : _games[game.Id] = Unloaded(game);
        }
        GoTo(MainMenuScene);
        if (!ContentReady.IsCompleted) await LoadGameAsync();
    }

    /// <summary>
    /// The match another game's board should start (<see cref="PendingMatch"/> is the classic game's): its people have no
    /// <see cref="Arcanum.Games.MatchSeat.Input"/> yet, the board's session gives it.
    /// </summary>
    public Arcanum.Games.MatchSetup? PendingSetup { get; set; }

    /// <summary>The event <see cref="PendingSetup"/>'s match is part of; null: none.</summary>
    public EventHook? PendingEvent { get; set; }

    /// <summary>The match the game board should start; null starts the default demo.</summary>
    public MatchSetup? PendingMatch { get; set; }

    public override async void _Ready()
    {
        Instance = this;
        Arcanum.Games.GameRegistry.Register(ClassicGame.Instance);
        Arcanum.Games.GameRegistry.Register(LanternGame.Instance);
        GameScreens.RegisterBrought();
        GameCode.Load();
        GetTree().AutoAcceptQuit = false; // closing the window goes through QuitGame (the career's last change reaches the cloud)
        // The console's sockets refuse no-delay on accepted connections (and are then unusable).
        Arcanum.Net.Transport.TcpConnection.UseNoDelay = OS.GetName() != "Switch";
        AddSymbolFallbacks();
        Settings.Load();
        // The game played last (ARCANUM_GAME=<id> plays another, for testing); one that is gone gives way to the classic one.
        var chosen = OS.GetEnvironment("ARCANUM_GAME") is { Length: > 0 } asked ? asked : Settings.Current.Game;
        if (Arcanum.Games.GameRegistry.Find(chosen) is IPlayableGame game && (game is not IContentGame { NeedsModule: true } || ContentLoader.HasModuleFor(game.Id)))
            _loaded = Unloaded(game);
        if (OnlyGame() is { } only) _loaded = Unloaded(only);
        _games[Game.Id] = _loaded;
        Languages.Apply();
        ContentStatus = Loc.T("Starting…");
        Settings.Apply();
        // Kit scroll bars everywhere (screens set the rest of their look themselves).
        if (Arcanum.UI.UiArt.Theme() is { } theme) GetTree().Root.Theme = theme;
        ScenePictures.ReadAhead();
        AddChild(Content);
        AddChild(Online);
        // Controllers and touch screens: sliding a finger and the right stick scroll; the left stick moves a pointer.
        AddChild(new Arcanum.UI.ScrollGestures());
        // Every label's lines at a normal spacing (the symbol fonts' tall lines would spread them).
        AddChild(new Arcanum.UI.TextLines());
        // Controllers and keys: a panel of choices takes the focus on its answer (before the pointer, which gets the
        // buttons first while it shows).
        AddChild(new Arcanum.UI.PadFocus());
        AddChild(new Arcanum.UI.VirtualPointer());
        // ARCANUM_PAD_SOAK: games played with random controller presses (testing).
        if (Arcanum.UI.PadSoak.FromEnvironment() is { } soak) AddChild(soak);
        // ARCANUM_PAD_KEYS: the controller presses listed (testing).
        if (Arcanum.UI.PadScript.FromEnvironment() is { } presses) AddChild(presses);
        GetTree().SceneChanged += () => Presence.ShowScreen(GetTree().CurrentScene?.SceneFilePath ?? "");
        if (GetTree().CurrentScene is { } first) Presence.ShowScreen(first.SceneFilePath);
        // ARCANUM_SHOT=<file.png>[,seconds]: saves a picture of the screen after a while (default 8 s) and quits (screenshots).
        // ARCANUM_SHOT_POINTER=x,y moves the pointer there a moment before (to show what hovering does).
        if (OS.GetEnvironment("ARCANUM_SHOT") is { Length: > 0 } shot)
        {
            var parts = shot.Split(',');
            // With ARCANUM_SHOT_ON the board takes the picture when that announcement shows; this is only the fallback.
            double delay = parts.Length > 1 && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var s) ? s
                : OS.GetEnvironment("ARCANUM_SHOT_ON").Length > 0 ? 600 : 8;
            if (OS.GetEnvironment("ARCANUM_SHOT_POINTER").Split(',') is [var px, var py]
                && float.TryParse(px, System.Globalization.CultureInfo.InvariantCulture, out var x) && float.TryParse(py, System.Globalization.CultureInfo.InvariantCulture, out var y))
                GetTree().CreateTimer(Math.Max(0, delay - 1.5)).Timeout += () =>
                {
                    GetViewport().WarpMouse(new Vector2(x, y));
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(x, y), GlobalPosition = new Vector2(x, y), Relative = new Vector2(1, 1) });
                };
            GetTree().CreateTimer(delay).Timeout += () =>
            {
                GetViewport().GetTexture().GetImage().SavePng(parts[0]);
                GetTree().Quit();
            };
        }
        // ARCANUM_SHOTS=<folder>[,seconds]: saves a numbered picture of the screen every so often (default 20 s) while
        // playing on (long test runs).
        if (OS.GetEnvironment("ARCANUM_SHOTS") is { Length: > 0 } shots)
        {
            var parts = shots.Split(',');
            double every = parts.Length > 1 && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 20;
            System.IO.Directory.CreateDirectory(parts[0]);
            var timer = new Godot.Timer { WaitTime = every, Autostart = true };
            int taken = 0;
            timer.Timeout += async () =>
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(parts[0], $"{++taken:D4}.png"));
            };
            AddChild(timer);
        }
        Content.Progress += message =>
        {
            ContentStatus = message;
            ContentProgress?.Invoke(message);
        };
        await LoadGameAsync(starting: true);
    }

    /// <summary>Loads the active game's content (or takes it up again when it was loaded before) and completes <see cref="ContentReady"/>.</summary>
    /// <param name="starting">The app is starting: the questions about content modules come first.</param>
    private async Task LoadGameAsync(bool starting = false)
    {
        void Show(string status)
        {
            ContentStatus = status;
            ContentProgress?.Invoke(status);
        }
        try
        {
            if (starting)
            {
                await OfferModuleZipsAsync();
                bool added = GameCode.Load(); // what was just installed
                // A game this program has already may have got its module just now, without bringing any code.
                if (OnlyGame() is { } only && (added || only.Id != Game.Id))
                {
                    _loaded = _games[only.Id] = Unloaded(only);
                    added = true;
                }
                // The menu was already on screen: it shows what can be played now.
                if (added && GetTree().CurrentScene?.SceneFilePath == MainMenuScene) GoTo(MainMenuScene);
            }
            var loading = _loaded;
            if (PlaysClassic) await AskForModuleAsync();
            _moduleQuestions.TrySetResult();
            if (loading.Status is null)
            {
                if (loading.Game is IContentGame game) await LoadContentAsync(loading, game);
                else await LoadClassicAsync(loading);
            }
            if (loading.Module is { } module) CardImageCache.Configure(module);
            Languages.UseModule(loading.Module);
            UI.Board.BoardStyle.SetModuleCardBacks(loading.Module?.Sources.CardBacks ?? Array.Empty<CardBackSource>());
            Show(loading.Status!);
            _contentReady.TrySetResult(loading.Content is not null);
        }
        catch (Exception e)
        {
            GD.PushError($"Could not load content: {e}");
            if (Formats.Count == 0) Formats.Add(FormatRules.Casual);
            Show(Loc.T("Card data could not be loaded"));
            _contentReady.TrySetResult(false);
            _moduleQuestions.TrySetResult();
        }
    }

    private async Task LoadClassicAsync(LoadedGame loading)
    {
        bool loaded = await Content.LoadAsync();
        loading.Module = Content.Module;
        if (Module is not null)
        {
            var errors = new List<string>();
            Formats.AddRange(Module.LoadFormats(errors));
            foreach (var error in errors) GD.PushWarning($"Format: {error}");
        }
        if (Formats.Count == 0) Formats.Add(FormatRules.Casual);
        LoadGameModes();
        if (loaded)
        {
            // The computer seats this device hosts think ahead as offline.
            loading.Content = new ClassicContent(Cards!, Formats, () => GameSession.SearchSettings(() => null));
            await Career.InitAsync(Module!, Cards!);
            PrepareAhead(Module!, Cards!);
        }
        loading.Status = loaded ? Loc.T($"{Cards!.Count:N0} cards ready")
            : Module is not null ? Loc.T("The card data couldn't be downloaded (is the device online?): generic demo only")
            : Loc.T("No content module: generic demo only");
    }

    private async Task LoadContentAsync(LoadedGame loading, IContentGame game)
    {
        var folder = ContentLoader.ModuleFor(game.Id);
        IProgress<string> progress = new Progress<string>(message =>
        {
            if (loading.Status is not null) return; // told after the end
            ContentStatus = message;
            ContentProgress?.Invoke(message);
        });
        (loading.Module, loading.Content) = await Task.Run(() =>
        {
            var module = folder is null ? null : ContentModule.Load(folder);
            return (module, game.Load(module, progress.Report));
        });
        Formats.AddRange(loading.Content!.Formats);
        loading.Status = Loc.T($"{loading.Content.Cards.Count:N0} cards ready");
    }

    /// <summary>
    /// Module zips next to the game (see <see cref="ModuleZips"/>): each is offered on the first screen, and installed
    /// before the cards load when the player says yes.
    /// </summary>
    private async Task OfferModuleZipsAsync()
    {
        Arcanum.Data.Modules.ModuleInstaller.CleanUp(Channel.ModulesFolder);
        var offered = ModuleZips.Offered();
        if (offered.Count == 0) return;
        var (layer, screen) = QuestionLayer();
        foreach (var found in offered)
        {
            var name = $"{found.Manifest.Name} {found.Manifest.Version}";
            ContentStatus = Loc.T($"Found {name} next to the game");
            ContentProgress?.Invoke(ContentStatus);
            var answer = new TaskCompletionSource<bool>();
            Arcanum.UI.Menu.MenuKit.Modal(screen, Loc.T("Content module found"),
                Loc.T($"{name} is next to the game ({System.IO.Path.GetFileName(found.Path)}).") +
                (found.Installed is { } installed ? " " + Loc.T($"It replaces the installed {installed}.") : "") + "\n" + Loc.T("Install it?") +
                GameCode.Notice(found.Manifest) +
                (found.Manifest.Game != ModuleManifest.DefaultGame || ModuleInstaller.BringsCardData(found.Path) ? "" : "\n\n" + Loc.T("The first start with it downloads its card data, which takes a few minutes.")),
                null, (Loc.T("Don't install"), () => answer.TrySetResult(false)), (Loc.T("Install"), () => answer.TrySetResult(true)));
            if (!await answer.Task)
            {
                ModuleZips.Decline(found);
                continue;
            }
            await InstallZipAsync(screen, found.Path, name);
        }
        layer.QueueFree();
    }

    /// <summary>
    /// A layer of its own over every screen for questions asked while the cards load: going to another screen meanwhile
    /// doesn't take them away (the cards wait for their answers).
    /// </summary>
    private (CanvasLayer Layer, Control Screen) QuestionLayer()
    {
        var layer = new CanvasLayer { Layer = 100 };
        var screen = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        screen.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(screen);
        AddChild(layer);
        AskingAtStart = true;
        layer.TreeExiting += () => AskingAtStart = false;
        return (layer, screen);
    }

    /// <summary>Installs a module zip, its progress shown as the content status; false (after saying why) when it fails.</summary>
    private async Task<bool> InstallZipAsync(Control screen, string path, string name)
    {
        ContentStatus = Loc.T($"Installing {name}…");
        ContentProgress?.Invoke(ContentStatus);
        try
        {
            var started = DateTime.UtcNow;
            int shown = -1;
            IProgress<string> report = new Progress<string>(message =>
            {
                ContentStatus = message;
                ContentProgress?.Invoke(message);
            });
            await Task.Run(() => Arcanum.Data.Modules.ModuleInstaller.InstallFromZip(path, Channel.ModulesFolder,
                (done, total) =>
                {
                    int percent = total == 0 ? 100 : done * 100 / total;
                    if (Interlocked.Exchange(ref shown, percent) != percent) report.Report(Loc.T($"Installing {name}… {percent}%"));
                }, acceptCode: true)); // each way here has said so
            GD.Print($"Installed {name} in {(DateTime.UtcNow - started).TotalSeconds:F0} s.");
            return true;
        }
        catch (Exception e)
        {
            GD.PushWarning($"Module install failed: {e}");
            var closed = new TaskCompletionSource();
            Arcanum.UI.Menu.MenuKit.Modal(screen, Loc.T("Install failed"), Loc.T($"{name} couldn't be installed:\n{Loc.Said(e.Message)}"), null,
                ("OK", () => closed.TrySetResult()));
            await closed.Task;
            return false;
        }
    }

    /// <summary>
    /// With no module installed (and none taken from next to the game), says where the cards come from and offers to
    /// install a module from its zip before the cards load; the player may go on with the generic demo cards instead.
    /// The console build brings its own module, and has no file chooser.
    /// </summary>
    private async Task AskForModuleAsync()
    {
        if (ContentLoader.HasModule || OS.GetName() == "Switch") return;
        var (layer, screen) = QuestionLayer();
        while (!ContentLoader.HasModule)
        {
            ContentStatus = Loc.T("No content module installed");
            ContentProgress?.Invoke(ContentStatus);
            // The zip chosen; "" when the chooser was closed (asked again), null for the demo.
            var answer = new TaskCompletionSource<string?>();
            Arcanum.UI.Menu.MenuKit.Modal(screen, Loc.T("No content module"),
                Loc.T("Arcanum is a rules engine. All the content comes from a module, made and shared apart from the game." +
                "\n\nInstall a module from its zip file, or put the zip next to the game and start it again. Without one you can " +
                "try the game with a few generic demo cards."),
                null, (Loc.T("Play the demo"), () => answer.TrySetResult(null)), (Loc.T("Install from a zip…"), () => ChooseModuleZip(screen, answer)));
            var path = await answer.Task;
            if (path is null) break;
            if (path.Length == 0) continue;
            if (Arcanum.Data.Modules.ModuleInstaller.PeekManifest(path) is not { } manifest)
            {
                var closed = new TaskCompletionSource();
                Arcanum.UI.Menu.MenuKit.Modal(screen, Loc.T("Not a content module"),
                    Loc.T($"{System.IO.Path.GetFileName(path)} has no content module in it."), null, ("OK", () => closed.TrySetResult()));
                await closed.Task;
                continue;
            }
            if (manifest.Code is not null)
            {
                var trusted = new TaskCompletionSource<bool>();
                Arcanum.UI.Menu.MenuKit.Modal(screen, Loc.T("Install a content module"), $"{manifest.Name} {manifest.Version}" + GameCode.Notice(manifest), null,
                    (Loc.T("Don't install"), () => trusted.TrySetResult(false)), (Loc.T("Install"), () => trusted.TrySetResult(true)));
                if (!await trusted.Task) continue;
            }
            await InstallZipAsync(screen, path, $"{manifest.Name} {manifest.Version}");
        }
        layer.QueueFree();
    }

    /// <summary>The system's file chooser for a module zip: the path chosen, or "" when it is closed.</summary>
    private static void ChooseModuleZip(Control screen, TaskCompletionSource<string?> answer)
    {
        var dialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = new[] { "*.zip ; Content module" },
            Title = Loc.T("Install a content module"),
            UseNativeDialog = true,
            CurrentDir = OS.GetSystemDir(OS.SystemDir.Downloads),
        };
        dialog.FileSelected += path =>
        {
            dialog.QueueFree();
            answer.TrySetResult(path);
        };
        dialog.Canceled += () =>
        {
            dialog.QueueFree();
            answer.TrySetResult("");
        };
        screen.AddChild(dialog);
        dialog.PopupCentered(new Vector2I(900, 600));
    }

    /// <summary>
    /// Symbols the interface writes as text (≡, ↶, ⚔, ✕, ★...) come from bundled symbol fonts behind each of the game's
    /// fonts, so they show the same everywhere (some devices, such as consoles, have no system fonts to fall back on).
    /// A line is as tall as the tallest font behind its text, so the career's pixel font gets copies of them with its own
    /// line height (fonts/noto-symbols/compact): with the originals, its wrapped text would be spread far apart.
    /// </summary>
    private static void AddSymbolFallbacks()
    {
        var symbols = SymbolFonts("res://fonts/noto-symbols");
        var compact = SymbolFonts("res://fonts/noto-symbols/compact");
        if (symbols.Count == 0) return;
        foreach (var path in new[]
                 {
                     "res://fonts/alegreya-sans/AlegreyaSans-Medium.ttf", "res://fonts/bebas-neue/BebasNeue-Regular.ttf",
                     "res://fonts/lt-museum/LTMuseum-Bold.ttf", "res://fonts/ortica/Ortica-Bold.otf", "res://fonts/career-pixel/CareerPixel.ttf",
                 })
            if (ResourceLoader.Exists(path) && GD.Load<Font>(path) is { } font)
            {
                // The loaded font is shared by everything using it, as long as it stays loaded: a font only code
                // loads would come back without them.
                font.Fallbacks = path.Contains("career-pixel") && compact.Count > 0 ? compact : symbols;
                _symbolFonts.Add(font);
            }
        ThemeDB.FallbackFont.Fallbacks = symbols;
    }

    private static Godot.Collections.Array<Font> SymbolFonts(string folder)
    {
        var fonts = new Godot.Collections.Array<Font>();
        foreach (var file in new[] { "NotoSansMath-Regular.ttf", "NotoSansSymbols2-Regular.ttf", "NotoSansSymbols-Regular.ttf" })
            if (ResourceLoader.Exists($"{folder}/{file}")) fonts.Add(GD.Load<Font>($"{folder}/{file}"));
        return fonts;
    }

    private static readonly List<Font> _symbolFonts = new();

    /// <summary>
    /// Works out ahead, on a thread of the lowest priority, what the first game and the screens listing decks need of the
    /// cards and the module's decks, so they don't wait for it.
    /// </summary>
    private void PrepareAhead(Arcanum.Data.Modules.ContentModule module, CardDatabase cards)
    {
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                cards.PrepareLists();
                foreach (var name in module.DeckNames())
                {
                    var deck = module.SharedDeck(name);
                    foreach (var entry in deck.Main.Concat(deck.Commander).Concat(deck.Sideboard))
                    {
                        if (_closing) return;
                        _ = cards.Find(entry.Name)?.Definition;
                    }
                }
            }
            catch (Exception e) { GD.PushWarning($"Decks: {e}"); } // worked out when it's needed then (and its problem shown)
        }) { IsBackground = true, Name = "Decks" };
        try { thread.Priority = System.Threading.ThreadPriority.Lowest; }
        catch (Exception e) when (e is PlatformNotSupportedException or System.Threading.ThreadStateException) { }
        thread.Start();
    }

    private volatile bool _closing;

    public override void _ExitTree()
    {
        _closing = true;
        Settings.Flush();
        Presence.Stop();
    }

    public override void _Process(double delta) => Settings.CheckScreen(delta);

    /// <summary>Folder where players put game modes of their own (modes/*.lua).</summary>
    public static string UserModesDir => ProjectSettings.GlobalizePath("user://modes");

    /// <summary>
    /// Game modes (plugins) become formats: the game's own examples (res://modes), the content module's, then the
    /// player's (user://modes). A mode whose id is taken already is left out.
    /// </summary>
    private void LoadGameModes()
    {
        var errors = new List<string>();
        var sources = new List<(string File, string Source)>();
        if (DirAccess.Open("res://modes") is { } dir)
            foreach (var file in dir.GetFiles().Where(f => f.EndsWith(".lua")).Order())
                sources.Add(($"res://modes/{file}", Godot.FileAccess.GetFileAsString($"res://modes/{file}")));
        foreach (var folder in new[] { Module is null ? null : Path.Combine(Module.Directory, "modes"), UserModesDir })
            if (folder is not null && Directory.Exists(folder))
                foreach (var file in Directory.EnumerateFiles(folder, "*.lua").Order())
                    sources.Add((file, File.ReadAllText(file)));
        foreach (var (file, source) in sources)
        {
            try
            {
                var mode = Arcanum.Data.GameModes.GameModeScript.Parse(source, Formats);
                if (Formats.Any(f => f.Id == mode.Id)) errors.Add(Loc.T($"{file}: the id \"{mode.Id}\" is taken already"));
                else Formats.Add(mode.Format);
            }
            catch (FormatException e) { errors.Add($"{file}: {e.Message}"); }
        }
        foreach (var error in errors) GD.PushWarning($"Game mode: {error}");
    }

    public FormatRules FormatById(string id) => Formats.FirstOrDefault(f => f.Id == id) ?? Formats[0];

    public void GoTo(string scene) => GetTree().ChangeSceneToFile(scene);

    private bool _quitting;

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) QuitGame();
    }

    /// <summary>
    /// Closes the game. A career change not in the cloud yet is sent first (saying so on the screen), so the career
    /// played on another device next is this one; a cloud that doesn't answer holds the game up half a minute at most.
    /// </summary>
    public async void QuitGame()
    {
        if (_quitting) return;
        _quitting = true;
        if (Career.CloudPending)
        {
            var layer = new CanvasLayer { Layer = 128 };
            layer.AddChild(new ColorRect { Color = new Color(0, 0, 0, 0.75f), AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Stop });
            var label = new Label
            {
                Text = Loc.T("Saving your career to the cloud…"), AnchorRight = 1, AnchorBottom = 1,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            label.AddThemeFontSizeOverride("font_size", 28);
            layer.AddChild(label);
            GetTree().Root.AddChild(layer);
            await Task.WhenAny(Career.FlushAsync(), Task.Delay(TimeSpan.FromSeconds(30)));
        }
        GetTree().Quit();
    }
}
