// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Cards;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Players;
using Arcanum.Games;
using Arcanum.Games.Classic;

namespace Arcanum.Engine.Tests;

/// <summary>The classic game played through the game contract is the same game the engine plays on its own.</summary>
public class GameContractTests
{
    private static readonly IReadOnlyList<CardDefinition> Green = Decks.Of((GenericCards.Forest, 17), (GenericCards.GladeCub, 23));
    private static readonly IReadOnlyList<CardDefinition> Red = Decks.Of((GenericCards.Mountain, 17), (GenericCards.OgreBrute, 23));

    private static MatchSeat Computer(string name) => new(name, SeatKind.Computer, ComputerLevel: BotLevel.Expert);

    private static ClassicSetup Setup(ulong seed, params MatchSeat[] seats) =>
        new(new GameConfig { Seed = seed }, seats, new[] { new ClassicDeck(Green), new ClassicDeck(Red) });

    private static ClassicMatch Match(ulong seed) =>
        Assert.IsType<ClassicMatch>(ClassicGame.Instance.CreateMatch(Setup(seed, Computer("One"), Computer("Two"))));

    private static List<string> Watch(Game game)
    {
        var events = new List<string>();
        game.EventRaised += e => events.Add(e.GetType().Name);
        return events;
    }

    [Fact]
    public void RegistryFindsGamesById()
    {
        GameRegistry.Register(ClassicGame.Instance);
        GameRegistry.Register(ClassicGame.Instance);
        Assert.Same(ClassicGame.Instance, GameRegistry.Find("classic"));
        Assert.Single(GameRegistry.All, g => g.Id == "classic");
        Assert.Null(GameRegistry.Find("no-such-game"));
    }

    [Fact]
    public async Task ComputerMatchPlaysToItsResult()
    {
        IMatch match = Match(7);
        Assert.Equal(2, match.PlayerCount);
        Assert.Null(match.Result);
        await match.RunAsync();
        var state = ((ClassicMatch)match).Game.State;
        Assert.True(state.IsGameOver);
        Assert.NotNull(match.Result);
        Assert.Equal(state.Winner is { } w ? new[] { w.Value } : Array.Empty<int>(), match.Result!.Winners);
    }

    [Fact]
    public async Task SameSeedPlaysTheSameGameAsTheEngineAlone()
    {
        var match = Match(11);
        var through = Watch(match.Game);

        var decks = new[] { Green, Red };
        var bots = decks.Select((deck, i) =>
        {
            var bot = new BotController(new PlayerId(i)) { Level = BotLevel.Expert };
            bot.SeedSlips(11);
            bot.KnowDeck(deck);
            return bot;
        }).ToList();
        var game = new Game(new GameConfig { Seed = 11 },
            new[] { new PlayerSetup("One", bots[0], Green), new PlayerSetup("Two", bots[1], Red) });
        foreach (var bot in bots) bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        var alone = Watch(game);

        await match.RunAsync();
        await game.RunAsync();

        Assert.True(alone.Count > 50);
        Assert.Equal(alone, through);
        Assert.Equal(game.State.Winner, match.Game.State.Winner);
        Assert.Equal(game.State.TurnNumber, match.Game.State.TurnNumber);
        Assert.Equal(game.State.Players.Select(p => p.Life), match.Game.State.Players.Select(p => p.Life));
    }

    [Fact]
    public void WrappersCoverEverySeatAndPreparationRunsOnce()
    {
        var wrapped = new List<int>();
        int prepared = 0;
        var setup = Setup(3, Computer("One"), Computer("Two")) with
        {
            WrapController = (seat, controller) => { wrapped.Add(seat); return controller; },
            Prepare = _ => prepared++,
        };
        ClassicGame.Instance.CreateMatch(setup);
        Assert.Equal(new[] { 0, 1 }, wrapped);
        Assert.Equal(1, prepared);
    }

    /// <summary>A computer match with every seat's answers recorded, as a game kept for resuming records them.</summary>
    private static async Task<(List<Games.Online.RecordedAnswer> Answers, List<string> Events, ClassicMatch Match)> Recorded(ulong seed)
    {
        var answers = new List<Games.Online.RecordedAnswer>();
        var match = Assert.IsType<ClassicMatch>(ClassicGame.Instance.CreateMatch(Setup(seed, Computer("One"), Computer("Two")) with
        {
            WrapController = (seat, controller) => new Games.Classic.Online.AnswerRecorder(controller, seat, answers),
        }));
        var events = Watch(match.Game);
        await match.RunAsync();
        return (answers, events, match);
    }

    /// <summary>People whose own choices would differ from the recorded ones (the weakest computer, another seed), so a game that matches was replayed.</summary>
    private static MatchSeat Other(string name, int seat)
    {
        var bot = new BotController(new PlayerId(seat)) { Level = BotLevel.Newcomer };
        bot.SeedSlips(999);
        bot.KnowDeck(seat == 0 ? Green : Red);
        return new MatchSeat(name, SeatKind.Person, bot);
    }

    [Fact]
    public async Task ARecordGivenBackPlaysTheSameGame()
    {
        var (answers, events, original) = await Recorded(13);
        Assert.True(answers.Count > 30);
        var resumed = Assert.IsType<ClassicMatch>(ClassicGame.Instance.CreateMatch(Setup(13, Other("One", 0), Other("Two", 1)) with { Replay = answers }));
        Assert.True(resumed.IsReplaying);
        var again = Watch(resumed.Game);
        await resumed.RunAsync();
        Assert.False(resumed.IsReplaying);
        Assert.Equal(events, again);
        Assert.Equal(original.Game.State.Winner, resumed.Game.State.Winner);
        Assert.Equal(original.Game.State.Players.Select(p => p.Life), resumed.Game.State.Players.Select(p => p.Life));
    }

    [Fact]
    public async Task AfterItsRecordAMatchGoesOnWithItsPlayers()
    {
        var (answers, _, _) = await Recorded(17);
        var half = answers.Take(answers.Count / 2).ToList();
        var now = new List<Games.Online.RecordedAnswer>();
        var resumed = Assert.IsType<ClassicMatch>(ClassicGame.Instance.CreateMatch(Setup(17, Other("One", 0), Other("Two", 1)) with
        {
            Replay = half,
            WrapController = (seat, controller) => new Games.Classic.Online.AnswerRecorder(controller, seat, now),
        }));
        await resumed.RunAsync();
        Assert.True(resumed.Game.State.IsGameOver);
        // The record given back is kept as given, and the game went on past it.
        Assert.True(now.Count > half.Count);
        Assert.Equal(half.Select(a => (a.Seat, a.Value.Json)), now.Take(half.Count).Select(a => (a.Seat, a.Value.Json)));
    }

    [Fact]
    public async Task ARecordOfAnotherMatchIsRefused()
    {
        var (answers, _, _) = await Recorded(19);
        // The other seat's first answer given first: the seat asked first finds the record out of order.
        var other = answers.First(x => x.Seat != answers[0].Seat);
        var shuffled = new[] { other }.Concat(answers.Where(x => x != other)).ToList();
        var match = ClassicGame.Instance.CreateMatch(Setup(19, Other("One", 0), Other("Two", 1)) with { Replay = shuffled });
        await Assert.ThrowsAsync<InvalidOperationException>(() => match.RunAsync());
    }

    [Fact]
    public void PersonWithoutAControllerIsRefused()
    {
        var person = new MatchSeat("One", SeatKind.Person, Input: "not a controller");
        var error = Assert.Throws<ArgumentException>(() => ClassicGame.Instance.CreateMatch(Setup(1, person, Computer("Two"))));
        Assert.Contains(nameof(IPlayerController), error.Message);
    }

    private sealed record OtherSetup() : MatchSetup(1, Array.Empty<MatchSeat>());

    [Fact]
    public void AnotherGamesSetupIsRefused() =>
        Assert.Throws<ArgumentException>(() => ClassicGame.Instance.CreateMatch(new OtherSetup()));
}
