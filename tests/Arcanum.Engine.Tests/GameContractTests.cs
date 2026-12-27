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
