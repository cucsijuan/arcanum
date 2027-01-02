// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Bots.Simulation;
using Arcanum.Engine;
using Arcanum.Engine.Core;
using Arcanum.Engine.Players;

namespace Arcanum.Games.Classic;

/// <summary>A match of the classic game: the engine's <see cref="Engine.Game"/>, with its computer seats.</summary>
public sealed class ClassicMatch : IMatch
{
    internal ClassicMatch(ClassicGame game, ClassicSetup setup)
    {
        if (setup.Decks.Count != setup.Seats.Count)
            throw new ArgumentException($"{setup.Seats.Count} seats but {setup.Decks.Count} decks.", nameof(setup));
        Definition = game;
        var config = setup.Config;
        var bots = new List<BotController>();
        IReadOnlyList<PlayerSetup> setups = setup.Seats.Select((seat, i) =>
        {
            var deck = setup.Decks[i];
            if (seat.Kind == SeatKind.Computer)
            {
                var bot = new BotController(new PlayerId(i)) { Pace = setup.ComputerPace, AlwaysKeep = setup.ComputerAlwaysKeeps, Level = seat.ComputerLevel };
                bot.SeedSlips(config.Seed);
                bots.Add(bot);
                bot.KnowDeck(deck.Cards, deck.Commanders);
                return new PlayerSetup(seat.Name, bot, deck.Cards, deck.Commanders, deck.Sideboard);
            }
            if (seat.Input is not IPlayerController person)
                throw new ArgumentException($"Seat {i} ({seat.Name}) is played by a person: its input must be an {nameof(IPlayerController)}.", nameof(setup));
            return new PlayerSetup(seat.Name, person, deck.Cards, deck.Commanders, deck.Sideboard);
        }).ToList();
        // A record given back first, innermost: the computer's search and any outer recorder see those answers as given.
        if (setup.Replay is { Count: > 0 } replay)
        {
            var answers = new Queue<Arcanum.Games.Online.RecordedAnswer>(replay);
            setups = setups.Select((s, i) => s with { Controller = new Online.AnswerReplayer(s.Controller, i, answers) }).ToList();
            _replaying = () => { lock (answers) return answers.Count > 0; };
        }
        Bots = bots;
        // Bots that think ahead copy or rebuild this game from every seat's recorded answers to try their options.
        var search = setup.Search;
        Searches = search is not null && bots.Any(b => BotLevel.Searches(b.Level));
        GameRecording? recording = null;
        if (Searches)
        {
            var (made, recorded) = GameRecording.Record(config, setups, setup.Prepare, search!.Candidates);
            recording = made;
            setups = recorded;
            // Only the levels that think ahead do; the lower of them for part of the time and games.
            foreach (var bot in bots.Where(b => BotLevel.Searches(b.Level)))
            {
                double share = BotLevel.SearchShare(bot.Level);
                bot.Search = new Simulator(made, bot.Player)
                {
                    Budget = search.Budget * share, Rollouts = Math.Max(1, (int)Math.Round(search.Rollouts * share)), Horizon = search.Horizon,
                };
            }
        }
        if (setup.WrapController is { } wrap)
            setups = setups.Select((s, i) => s with { Controller = wrap(i, s.Controller) }).ToList();
        Game = new Game(config, setups) { TokenPicture = setup.TokenPicture };
        if (recording is not null) recording.Live = () => Game; // copied at the bots' decisions where it can be
        // Bots read printed rules only for cards they can see (the controller enforces that).
        foreach (var bot in bots) bot.UseCardRules(id => Game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        setup.Prepare?.Invoke(Game);
    }

    public IGameDefinition Definition { get; }

    /// <summary>The engine's game, for this game's own board.</summary>
    public Game Game { get; }

    /// <summary>The computer seats.</summary>
    public IReadOnlyList<BotController> Bots { get; }

    /// <summary>Answers of <see cref="ClassicSetup.Replay"/> are still being given back.</summary>
    public bool IsReplaying => _replaying();

    private readonly Func<bool> _replaying = () => false;

    /// <summary>Some computer seat thinks ahead.</summary>
    public bool Searches { get; }

    public int PlayerCount => Game.State.Players.Count;

    public Task RunAsync(CancellationToken ct = default) => Game.RunAsync(ct);

    public MatchResult? Result => ResultOf(Game);

    internal static MatchResult? ResultOf(Game game) => game.State.IsGameOver
        ? new MatchResult(game.State.Winner is { } winner ? new[] { winner.Value } : Array.Empty<int>())
        : null;
}
