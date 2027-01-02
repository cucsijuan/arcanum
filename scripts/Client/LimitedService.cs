// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Data.Decks;
using Arcanum.Data.Formats;
using Arcanum.Data.Limited;
using Arcanum.Data.Play;
using Arcanum.Games.Cards;
using Godot;

namespace Arcanum.Client;

/// <summary>Something limited events can be played with: a set with boosters, or a cube list.</summary>
public sealed record LimitedSource(string Id, string Name, bool IsCube, int BoostersPerPlayer, int SealedBoosters, int CubeBoosterSize = 15)
{
    /// <summary>The set the boosters are of; null for a cube.</summary>
    public SetDefinition? Set { get; init; }

    /// <summary>The boosters each player of a table opens.</summary>
    public int Boosters(LimitedMode mode, int players) => mode == LimitedMode.Sealed ? SealedBoosters : Set?.DraftBoosters(players) ?? BoostersPerPlayer;
}

/// <summary>
/// Runs the current draft or sealed event for the client: creates it, makes the computer players pick and build
/// decks, pairs the rounds, plays out the matches between computer players and saves everything under
/// user://limited so the event can be resumed.
/// </summary>
public sealed class LimitedService : ILimitedSession
{
    /// <summary>The Play screen's event, kept with the other things of the game being played.</summary>
    private const string CurrentEvent = "limited/current.json";

    private readonly string _savePath, _returnScene;
    private readonly Func<string?> _table;
    private readonly Func<string?> _tournamentMat;
    private readonly Func<string?> _broadcast;
    private readonly Func<string?> _eventName;
    private readonly Func<string, bool, string?>? _tableMat;

    /// <param name="savePath">Where the event is saved, in the folder of the game being played unless it says one (the career keeps its events apart from the Play screen's).</param>
    /// <param name="returnScene">Where a game of the event goes back to.</param>
    /// <param name="table">A table picture for the event's games (see <see cref="MatchSetup.Table"/>), asked for each game.</param>
    /// <param name="broadcast">The event's name when its games show a tournament's broadcast overlay (see <see cref="MatchSetup.Broadcast"/>), asked for each game.</param>
    /// <param name="tournamentMat">The event's name when its games are played on a big tournament's mat (see <see cref="MatchSetup.TournamentMat"/>), asked for each game.</param>
    /// <param name="eventName">The event's name, for the player's Discord activity; null: "Draft match" or "Sealed match".</param>
    /// <param name="ratingsForPlayer">Whether the player may use the set's draft statistics (shown as grades, and in "Build for me").</param>
    /// <param name="tableMat">The playmat a player puts on the table, by their name and whether they are the person here (see <see cref="MatchSetup.TableMats"/>).</param>
    public LimitedService(string savePath = CurrentEvent, string returnScene = App.LimitedScene, Func<string?>? table = null, bool ratingsForPlayer = false,
        Func<string, bool, string?>? tableMat = null, Func<string?>? tournamentMat = null, Func<string?>? broadcast = null, Func<string?>? eventName = null)
    {
        _eventName = eventName ?? (() => null);
        _broadcast = broadcast ?? (() => null);
        _tableMat = tableMat;
        _savePath = savePath;
        _returnScene = returnScene;
        _table = table ?? (() => null);
        _tournamentMat = tournamentMat ?? (() => null);
        RatingsForPlayer = ratingsForPlayer;
    }

    /// <summary>Whether the player may use the set's draft statistics; the computer players always do.</summary>
    public bool RatingsForPlayer { get; }

    /// <summary>The draft statistics of the current event's set, when the module has them.</summary>
    public DraftRatings? Ratings => RatingsFor(Current?.Source);

    private static readonly Dictionary<string, DraftRatings?> RatingsCache = new();

    /// <summary>The draft statistics of an event source's set (a cube has none), read once.</summary>
    public static DraftRatings? RatingsFor(string? source)
    {
        if (source is null || !source.StartsWith("set:") || App.Instance.Module is not { } module) return null;
        string set = source[4..];
        if (!RatingsCache.TryGetValue(set, out var ratings)) RatingsCache[set] = ratings = module.LoadDraftRatings(set);
        return ratings;
    }

    private string SavePath => ProjectSettings.GlobalizePath(_savePath.Contains("://") ? _savePath : App.GameFolder + _savePath);
    private static string UserCubes => ProjectSettings.GlobalizePath(App.GameFolder + "cubes");

    private DraftSession? _draft;
    private Random _random = new();

    public LimitedEvent? Current { get; private set; }

    private static IGameContent Play => App.Instance.Play!;
    private static ICardCatalog Cards => Play.Cards;
    private static ILimitedGame Game => Play.Limited!;

    /// <summary>The draft in progress (restored from the saved event when needed).</summary>
    public DraftSession? Draft
    {
        get
        {
            if (Current is not { Stage: EventStage.Drafting, Draft: { } snapshot }) return null;
            return _draft ??= DraftSession.Restore(snapshot, SourceFor(Current, opened: snapshot), _random);
        }
    }

    // ---------------------------------------------------------------- the screen's view of the event

    public int Seat => Current?.HumanSeat ?? 0;

    public DraftView? DraftState => Draft is { } d && Current is { } ev
        ? new DraftView(d.Round, d.Rounds, d.PickInRound, d.PassesLeft, d.PackFor(ev.HumanSeat), d.Picks[ev.HumanSeat], false)
        : null;

    public bool IsOnline => false;
    public int SecondsLeft => -1;
    public string? Status => null;
    public bool GameInProgress => false;
    public bool WaitingForOpponent => false;

    public event Action? Changed { add { } remove { } }

    public void Pick(int index) => HumanPick(index);

    public void DeckEdited() => Save();

    public void FinishBuilding() => StartPlaying();

    public void PlayNext()
    {
        PrepareNextGame();
        App.Instance.GoTo(App.GameBoardScene);
    }

    public void ReturnToGame() { }

    // ---------------------------------------------------------------- sources

    /// <summary>Sets of the module whose boosters can be opened with the card data at hand, then cubes.</summary>
    public List<LimitedSource> Sources()
    {
        var list = new List<LimitedSource>();
        if (App.Instance.Play?.Limited is not { } game) return list;
        var module = App.Instance.Module;
        foreach (var set in (module?.LoadSets() ?? new List<SetDefinition>()).Where(s => s.Booster is not null))
        {
            var generator = GeneratorOf(set);
            if (generator.EmptySheets.Any()) continue; // the card data doesn't know this set's printings
            list.Add(new LimitedSource("set:" + set.Code, generator.Name, false, set.BoostersPerPlayer, set.SealedBoosters) { Set = set });
        }
        foreach (var cube in game.Cubes) list.Add(new LimitedSource("cube:game:" + cube.Id, Loc.T($"Cube: {cube.Name}"), true, cube.Boosters, cube.SealedBoosters, cube.BoosterSize));
        foreach (var name in module?.CubeNames() ?? Array.Empty<string>()) list.Add(new LimitedSource("cube:module:" + name, Loc.T($"Cube: {Pretty(name)}"), true, 3, 6));
        if (Directory.Exists(UserCubes))
            foreach (var file in Directory.EnumerateFiles(UserCubes, "*.txt").Order())
                list.Add(new LimitedSource("cube:user:" + System.IO.Path.GetFileNameWithoutExtension(file), Loc.T($"Cube: {Pretty(System.IO.Path.GetFileNameWithoutExtension(file))}"), true, 3, 6));
        return list;
    }

    /// <summary>Saves a pasted cube list under user://cubes.</summary>
    public string SaveUserCube(string name, string list)
    {
        Directory.CreateDirectory(UserCubes);
        var safe = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_')).Trim();
        if (safe.Length == 0) safe = "cube";
        File.WriteAllText(System.IO.Path.Combine(UserCubes, safe + ".txt"), list);
        return "cube:user:" + safe;
    }

    /// <summary>A set's boosters, put together once for the cards at hand (it goes through the whole set).</summary>
    private static BoosterGenerator GeneratorOf(SetDefinition set)
    {
        if (!ReferenceEquals(_generatorCards, Cards))
        {
            _generators.Clear();
            _generatorCards = Cards;
        }
        if (!_generators.TryGetValue(set, out var generator)) _generators[set] = generator = new BoosterGenerator(set, Cards);
        return generator;
    }

    private static readonly Dictionary<SetDefinition, BoosterGenerator> _generators = new(ReferenceEqualityComparer.Instance);
    private static ICardCatalog? _generatorCards;

    /// <summary>A source's name to show, without building its boosters as <see cref="Sources"/> does.</summary>
    public static string SourceName(string sourceId)
    {
        if (sourceId.StartsWith("set:") && App.Instance.Module?.LoadSets().FirstOrDefault(s => "set:" + s.Code == sourceId) is { } set) return set.Name;
        var parts = sourceId.Split(':', 3);
        if (parts is ["cube", "game", var own]) return Loc.T($"Cube: {App.Instance.Play?.Limited?.Cubes.FirstOrDefault(c => c.Id == own)?.Name ?? own}");
        return parts.Length == 3 && parts[0] == "cube" ? Loc.T($"Cube: {Pretty(parts[2])}") : sourceId;
    }

    private static string Pretty(string name) => string.Join(' ', name.Split('-', '_').Select(w => w.Length > 0 ? char.ToUpper(w[0]) + w[1..] : w));

    private static List<PoolCard> CubeCards(string sourceId, List<string>? unknown = null)
    {
        var parts = sourceId.Split(':', 3);
        string text = parts[1] == "game" ? Game.Cubes.First(c => c.Id == parts[2]).Cards
            : parts[1] == "module" ? App.Instance.Module!.ReadCube(parts[2])
            : File.ReadAllText(System.IO.Path.Combine(UserCubes, parts[2] + ".txt"));
        return CubeBoosters.CardsFrom(DeckList.Parse(text), Cards, unknown);
    }

    /// <summary>
    /// Starts an event made elsewhere (the career's calendar): a draft begins drafting, sealed opens the pools, and
    /// seats that all have their decks already (a constructed event) go straight to the first round.
    /// </summary>
    public void Begin(LimitedEvent ev, Random random)
    {
        _random = random;
        Current = ev;
        _draft = null;
        _strength.Clear();
        if (ev.Seats.All(s => s.Deck is not null)) StartPlaying();
        else if (ev.Mode == LimitedMode.Draft)
        {
            ev.Stage = EventStage.Drafting;
            _draft = new DraftSession(SourceFor(ev), ev.Seats.Count, ev.BoostersPerPlayer, _random);
            BotPicks();
        }
        else
        {
            var boosters = SourceFor(ev);
            foreach (var seat in ev.Seats)
                for (int i = 0; i < ev.BoostersPerPlayer; i++) seat.Pool.AddRange(boosters.Open(_random));
            FinishPools();
        }
        Save();
    }

    /// <summary>Opens boosters for an event; a cube leaves out the cards already opened (<paramref name="opened"/>).</summary>
    private IBoosterSource SourceFor(LimitedEvent ev, DraftSnapshot? opened = null) => BoosterSource(ev, opened, _random);

    /// <summary>Opens boosters for an event; a cube leaves out the cards already opened (<paramref name="opened"/>).</summary>
    public static IBoosterSource BoosterSource(LimitedEvent ev, DraftSnapshot? opened, Random random)
    {
        if (ev.Source.StartsWith("set:"))
        {
            var set = App.Instance.Module!.LoadSets().First(s => s.Code == ev.Source[4..]);
            return GeneratorOf(set);
        }
        var remaining = ev.CubeCards.ToList();
        if (opened is not null)
            foreach (var card in opened.Packs.Concat(opened.Picks).SelectMany(c => c))
                remaining.Remove(card);
        return new CubeBoosters(ev.Source, remaining, ev.CubeBoosterSize, random);
    }

    // ---------------------------------------------------------------- event lifecycle

    public void Load()
    {
        if (Current is not null || !File.Exists(SavePath)) return;
        try
        {
            Current = LimitedEvent.FromJson(File.ReadAllText(SavePath));
            _random = new Random(Current.Seed + Current.Rounds.Count * 7919 + (Current.Draft?.PickInRound ?? 0));
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            GD.PushWarning($"Could not read the saved event: {e.Message}");
        }
    }

    public void Save()
    {
        if (Current is null) return;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SavePath)!);
        if (_draft is not null && Current.Stage == EventStage.Drafting) Current.Draft = _draft.Snapshot();
        File.WriteAllText(SavePath, Current.ToJson());
    }

    public void Abandon()
    {
        Forget();
        if (File.Exists(SavePath)) File.Delete(SavePath);
        GameSession.Forget(GamePath);
    }

    /// <summary>The person's game in progress, kept while it's played so that it goes on from where it was left if the game closes.</summary>
    private string GamePath => SavePath + ".game.json";

    /// <summary>A new event (not started) for these seats; null with <paramref name="error"/> if it can't be made.</summary>
    public static LimitedEvent? NewEvent(LimitedMode mode, LimitedSource source, IReadOnlyList<EventSeat> seats, int bestOf, int seed, out string? error)
    {
        error = null;
        var cube = new List<PoolCard>();
        if (source.IsCube)
        {
            var unknown = new List<string>();
            cube = CubeCards(source.Id, unknown);
            int needed = seats.Count * source.Boosters(mode, seats.Count) * source.CubeBoosterSize;
            if (cube.Count < needed)
            {
                error = mode == LimitedMode.Draft ? Loc.T($"This cube has {cube.Count} cards; a draft for {seats.Count} needs {needed}.") : Loc.T($"This cube has {cube.Count} cards; sealed for {seats.Count} needs {needed}.");
                return null;
            }
            if (unknown.Count > 0) GD.PushWarning($"Cube: unknown cards {string.Join(", ", unknown.Take(10))}");
        }
        return new LimitedEvent
        {
            Mode = mode, Source = source.Id, CubeCards = cube, CubeBoosterSize = source.CubeBoosterSize, BestOf = bestOf, Seed = seed,
            BoostersPerPlayer = source.Boosters(mode, seats.Count),
            RoundsTotal = Math.Min(3, seats.Count - 1),
            Seats = seats.ToList(),
        };
    }

    /// <summary>Starts a new event; returns an error message if it can't.</summary>
    public string? Start(LimitedMode mode, LimitedSource source, int seats, int bestOf, string playerName)
    {
        int seed = System.Environment.TickCount;
        _random = new Random(seed);
        var ev = NewEvent(mode, source,
            Enumerable.Range(0, seats).Select(i => new EventSeat { Name = i == 0 ? playerName : Loc.T($"Computer {i}"), IsHuman = i == 0 }).ToList(),
            bestOf, seed, out var error);
        if (ev is null) return error;
        Current = ev;
        _draft = null;
        var boosters = SourceFor(ev);
        if (mode == LimitedMode.Draft)
        {
            ev.Stage = EventStage.Drafting;
            _draft = new DraftSession(boosters, seats, ev.BoostersPerPlayer, _random);
            BotPicks();
        }
        else
        {
            foreach (var seat in ev.Seats)
                for (int i = 0; i < ev.BoostersPerPlayer; i++) seat.Pool.AddRange(boosters.Open(_random));
            FinishPools();
        }
        Save();
        return null;
    }

    /// <summary>The person takes a card; the computer players pick at the same time, then the boosters move on.</summary>
    public void HumanPick(int index)
    {
        var draft = Draft ?? throw new InvalidOperationException("No draft in progress.");
        int human = Current!.HumanSeat;
        draft.Pick(human, index);
        if (draft.IsComplete) FinishPools();
        else BotPicks();
        Save();
    }

    /// <summary>The card a computer player would take from the person's booster (automatic play).</summary>
    public int AutoPickIndex()
    {
        var draft = Draft!;
        int human = Current!.HumanSeat;
        return Game.Pick(draft.PackFor(human), draft.Picks[human], _random, EventSeat.DefaultSkill, Ratings);
    }

    private void BotPicks()
    {
        var draft = _draft!;
        // While the person's booster is empty (boosters may differ by a card), the others go on without them.
        do
            for (int seat = 0; seat < draft.Seats; seat++)
            {
                if (Current!.Seats[seat].IsHuman || draft.HasPicked(seat)) continue;
                draft.Pick(seat, Game.Pick(draft.PackFor(seat), draft.Picks[seat], _random, Current.Seats[seat].Skill, Ratings));
                if (draft.IsComplete) { FinishPools(); return; }
            }
        while (draft.HasPicked(Current!.HumanSeat));
    }

    /// <summary>Pools are complete: the computer players build their decks.</summary>
    private void FinishPools()
    {
        var ev = Current!;
        if (_draft is not null)
        {
            for (int s = 0; s < ev.Seats.Count; s++)
            {
                ev.Seats[s].Pool.Clear();
                ev.Seats[s].Pool.AddRange(_draft.Picks[s]);
            }
            _draft = null;
            ev.Draft = null;
        }
        foreach (var seat in ev.Seats.Where(s => !s.IsHuman)) seat.Deck = AutoBuild(seat.Pool, ev.Source, seat.Skill);
        ev.Stage = EventStage.Building;
    }

    // ---------------------------------------------------------------- decks

    /// <summary>The rules of the game's limited decks.</summary>
    public static FormatRules Format => Game.Format;

    /// <summary>The player's deck built from their pool ("Build for me"): with the set's statistics only when the player may use them.</summary>
    public DeckList AutoBuild(IReadOnlyList<PoolCard> pool) => AutoBuild(pool, Current?.Source, RatingsForPlayer ? 1 : 0);

    /// <summary>A deck built from a pool by a builder of this skill, as the game's computer players build theirs.</summary>
    /// <param name="source">Where the boosters came from (<see cref="LimitedEvent.Source"/>).</param>
    public static DeckList AutoBuild(IReadOnlyList<PoolCard> pool, string? source, double skill = EventSeat.DefaultSkill) =>
        Game.Build(pool, SetOf(source), skill, RatingsFor(source));

    /// <summary>The set an event's boosters are of (null: a cube's).</summary>
    public static string? SetOf(string? source) => source?.StartsWith("set:") == true ? source[4..] : null;

    public List<DeckIssue> Validate(EventSeat seat) => ValidateSeat(seat);

    public static List<DeckIssue> ValidateSeat(EventSeat seat) =>
        seat.Deck is null ? new List<DeckIssue> { new(IssueSeverity.Error, Loc.T("No deck yet.")) }
            : Game.Check(seat.Deck, seat.Pool).ToList();

    // ---------------------------------------------------------------- rounds

    /// <summary>The person's deck is ready: the first round is paired.</summary>
    public void StartPlaying()
    {
        var ev = Current!;
        ev.Stage = EventStage.Playing;
        NextRound();
        Save();
    }

    private void NextRound()
    {
        var ev = Current!;
        if (ev.Complete)
        {
            ev.Stage = EventStage.Finished;
            return;
        }
        var round = ev.PairNextRound(_random);
        // Matches between computer players are played out from their decks' strength.
        foreach (var match in round.Where(m => m.SeatB is not null && !m.Involves(ev.HumanSeat)))
            while (!match.Done)
            {
                double a = DeckStrength(ev.Seats[match.SeatA]), b = DeckStrength(ev.Seats[match.SeatB!.Value]);
                ev.RecordGame(match, _random.NextDouble() < a / (a + b) ? match.SeatA : match.SeatB);
            }
        // The person got a bye: on to the next round.
        if (ev.CurrentMatch is null) NextRound();
    }

    /// <summary>
    /// The person leaves the event (drops, or its days are over): their match in progress is conceded and the others
    /// play the event out without them. They keep their place in the final standings.
    /// </summary>
    public void DropOut()
    {
        var ev = Current!;
        if (ev.Stage != EventStage.Playing) return;
        ev.Drop(ev.HumanSeat);
        GameSession.Forget(GamePath);
        if (ev.Rounds.LastOrDefault()?.All(m => m.Done) ?? true) NextRound();
        Save();
    }

    private readonly Dictionary<EventSeat, double> _strength = new();

    private double DeckStrength(EventSeat seat) => _strength.TryGetValue(seat, out var s) ? s : _strength[seat] = DeckStrength(seat.Deck);

    /// <summary>How strong a deck is (to settle matches between computer players without playing them).</summary>
    public static double DeckStrength(DeckList? deck) => deck is null ? 1 : Game.Strength(deck);

    /// <summary>The next game of the person's match is what the game's board starts when it opens.</summary>
    public void PrepareNextGame()
    {
        if (App.PlaysClassic)
        {
            App.Instance.PendingMatch = NextGame();
            return;
        }
        if (Current is not { CurrentMatch: { } match } ev) return;
        var order = new[] { ev.HumanSeat, match.Opponent(ev.HumanSeat)!.Value };
        match.Started ??= DateTime.UtcNow;
        Save();
        App.Instance.PendingSetup = Play.Setup(new MatchOrder(Format, (ulong)Random.Shared.NextInt64(),
            order.Select(s => new Arcanum.Games.MatchSeat(ev.Seats[s].Name, ev.Seats[s].IsHuman ? Arcanum.Games.SeatKind.Person : Arcanum.Games.SeatKind.Computer,
                ComputerLevel: ev.Seats[s].IsHuman ? 0 : ev.Seats[s].Level)).ToList(),
            order.Select(s => ev.Seats[s].PlayedDeck()).ToList()));
        App.Instance.PendingEvent = Hook(match, order[0], order[1]);
    }

    private EventHook Hook(EventMatch match, int human, int opponent) =>
        new(winner => RecordGame(match, winner is null ? null : winner == 0 ? human : opponent),
            _returnScene, Loc.T($"Round {Current!.Rounds.Count} · game {match.WinsA + match.WinsB + match.Draws + 1}"));

    /// <summary>Forgets the event in memory: another game is chosen, whose own is read when it is asked for.</summary>
    public void Forget()
    {
        _strength.Clear();
        Current = null;
        _draft = null;
    }

    /// <summary>The next game of the person's current match, ready for the game board.</summary>
    public MatchSetup? NextGame()
    {
        var ev = Current;
        if (ev?.CurrentMatch is not { } match) return null;
        int human = ev.HumanSeat, opponent = match.Opponent(human)!.Value;
        var seats = new[] { human, opponent }.Select(s =>
        {
            var (deck, unknown) = ev.Seats[s].Deck!.Resolve(App.Instance.Cards!);
            if (unknown.Count > 0) GD.PushWarning($"{ev.Seats[s].Name}'s deck: unknown cards {string.Join(", ", unknown)}");
            var (sideboard, _) = ev.Seats[s].SideboardFromPool().Resolve(App.Instance.Cards!);
            return new GameSession.Seat(ev.Seats[s].Name, deck, IsBot: !ev.Seats[s].IsHuman, Sideboard: sideboard, Level: ev.Seats[s].Level);
        }).ToList();
        // The round's clock runs from the match's first game.
        if (match.Started is null)
        {
            match.Started = DateTime.UtcNow;
            Save();
        }
        int round = ev.Rounds.FindIndex(r => r.Contains(match));
        BroadcastPlate Plate(int seat)
        {
            var (w, l, d) = RecordBefore(ev, seat, match);
            return new BroadcastPlate(ev.Seats[seat].Name, d > 0 ? $"{w}-{l}-{d}" : $"{w}-{l}", match.WinsOf(seat));
        }
        return new MatchSetup(seats, 20)
        {
            LimitedSet = ev.Source is { } source && source.StartsWith("set:") ? source[4..] : null,
            Label = $"{_eventName() ?? (ev.Mode == LimitedMode.Draft ? Loc.T("Draft match") : Loc.T("Sealed match"))} · {RoundName(ev, round)}",
            Event = Hook(match, human, opponent),
            KeepIn = GamePath,
            Table = _table(),
            TableMats = _tableMat is null ? null : new[] { human, opponent }.Select(s => _tableMat(ev.Seats[s].Name, ev.Seats[s].IsHuman)).ToList(),
            TournamentMat = _tournamentMat(),
            Broadcast = _broadcast() is { } name
                ? new RoundBroadcast(name, RoundName(ev, round), ev.Deadline(match), new[] { Plate(human), Plate(opponent) }, ev.BestOf)
                : null,
        };
    }

    /// <summary>A round's name: "Round 3", or the playoff's quarterfinals, semifinals and final.</summary>
    public static string RoundName(LimitedEvent ev, int round)
    {
        if (!ev.IsPlayoff(round)) return Loc.T($"Round {round + 1}");
        return (ev.PlayoffRounds - (round - ev.RoundsTotal)) switch
        {
            1 => Loc.T("Final"), 2 => Loc.T("Semifinals"), 3 => Loc.T("Quarterfinals"), var n => Loc.T($"Top {1 << n}"),
        };
    }

    /// <summary>A seat's record in the matches before <paramref name="current"/> (byes are wins).</summary>
    private static (int Wins, int Losses, int Draws) RecordBefore(LimitedEvent ev, int seat, EventMatch current)
    {
        int wins = 0, losses = 0, draws = 0;
        foreach (var m in ev.Rounds.SelectMany(r => r).Where(m => m != current && m.Done && m.Involves(seat)))
        {
            if (m.SeatB is null) { wins++; continue; }
            int mine = m.WinsOf(seat), theirs = m.WinsOf(m.Opponent(seat)!.Value);
            if (mine > theirs) wins++;
            else if (mine < theirs) losses++;
            else draws++;
        }
        return (wins, losses, draws);
    }

    /// <summary>
    /// The person's match whose time ran out between games: no new game begins and it ends with the games played (then
    /// the event goes on). Returns whether it did.
    /// </summary>
    public bool EndIfTimeUp()
    {
        if (Current is not { Stage: EventStage.Playing } ev || ev.CurrentMatch is not { } match || !ev.TimeUp(match, DateTime.UtcNow)) return false;
        ev.EndOnTime(match);
        if (ev.Rounds[^1].All(m => m.Done)) NextRound();
        Save();
        return true;
    }

    private void RecordGame(EventMatch match, int? winnerSeat)
    {
        var ev = Current!;
        ev.RecordGame(match, winnerSeat, ev.TimeUp(match, DateTime.UtcNow));
        if (match.Done) NextRound();
        Save();
    }
}
