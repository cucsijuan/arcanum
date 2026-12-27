// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Cards;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;
using static Arcanum.Engine.Tests.Scenario;

namespace Arcanum.Engine.Tests;

/// <summary>"Repeat this process": however many rounds there are, and when nothing would ever end them.</summary>
public class RepeatedProcessTests
{
    private static readonly PlayerId P2 = new(2);

    private static CardDefinition Giant(int cost) => new()
    {
        Name = $"Giant {cost}", ManaCost = ManaCost.Parse($"{{{cost}}}"), Types = CardType.Creature, Power = cost, Toughness = cost,
    };

    /// <summary>Player 0 casts a spell with these effects, then "clash with an opponent. If you win, repeat this process"; each player has a deck of one card.</summary>
    private static async Task<Game> Cast(Effect[] first, Action<Game>? asItIsCast, params (CardDefinition Card, int Count)[] decks)
    {
        var players = decks.Select(_ => new TestController { Attack = (_, _, _) => Array.Empty<AttackDeclaration>(), Act = (_, _) => PassPriority.Instance }).ToArray();
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = P0 }, decks.Select((d, i) => new PlayerSetup($"Player {i}", players[i], Decks.Of((d.Card, d.Count)))).ToArray());
        game.SetupPermanent(P0, GenericCards.Mountain);
        game.SetupInHand(P0, new CardDefinition
        {
            Name = "Again", ManaCost = ManaCost.Parse("{R}"), Types = CardType.Sorcery,
            Spell = new SpellAbility { Effects = first.Append(new Clash(new Effect[] { new RepeatProcess() })).ToArray() },
        });
        game.SetupInHand(P0, Giant(9)); // for a test that wants another card in the library
        bool cast = false;
        players[0].Act = (_, legal) =>
        {
            if (cast || legal.OfType<CastSpell>().FirstOrDefault(c => game.State.GetCard(c.Card).Name == "Again") is not { } spell) return PassPriority.Instance;
            cast = true;
            asItIsCast?.Invoke(game);
            return spell;
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); }
        catch (OperationCanceledException) { }
        Assert.True(cast);
        return game;
    }

    private static void EmptyLibrary(Game game, PlayerId player)
    {
        foreach (var id in game.State.GetPlayer(player).Library)
        {
            game.State.GetCard(id).Zone = Zone.Exile;
            game.State.GetPlayer(player).Exile.Add(id);
        }
        game.State.GetPlayer(player).Library.Clear();
    }

    private static List<Clashed> Clashes(Game game) => game.Log.OfType<Clashed>().ToList();

    [Fact]
    public async Task HundredsOfRoundsFollowOneAnother()
    {
        // Each round draws a card and wins, until the library is empty.
        var game = await Cast(new Effect[] { new DrawCards(1, Subject.You) }, null, (Giant(6), 400), (GenericCards.Forest, 40));
        Assert.InRange(Clashes(game).Count, 390, 400);
        Assert.False(game.State.IsGameOver);
    }

    [Fact]
    public async Task ARoundThatNothingCanEndIsADraw()
    {
        // The only opponent has no cards to reveal: any card wins, whatever is chosen, and nothing is used up.
        var game = await Cast(new Effect[] { new LoseLife(2, Subject.You) }, g => EmptyLibrary(g, P1), (Giant(6), 40), (GenericCards.Forest, 40));
        Assert.True(game.State.IsGameOver);
        Assert.Null(game.State.Winner);
        Assert.Contains(game.Log, e => e is GameEnded { Winner: null });
    }

    [Fact]
    public async Task AnotherOpponentHasToBeChosenWhenItGoesAroundInCircles()
    {
        // Player 0 always says the first opponent, who has no cards; the other one's cards win.
        var game = await Cast(Array.Empty<Effect>(), g => EmptyLibrary(g, P1), (Giant(6), 40), (GenericCards.Forest, 40), (Giant(7), 40));
        Assert.False(game.State.IsGameOver);
        var clashes = Clashes(game);
        Assert.All(clashes.SkipLast(1), c => Assert.Equal(P1, c.Opponent));
        Assert.Equal(P2, clashes[^1].Opponent);
        Assert.Equal(P2, clashes[^1].Winner);
    }

    [Fact]
    public async Task ACardKeptOnTopForeverGoesToTheBottom()
    {
        // Both keep their card on top: the same clash again and again, until player 0's card has to go.
        var game = await Cast(Array.Empty<Effect>(), g =>
        {
            var giant = g.State.GetPlayer(P0).Hand.First(id => g.State.GetCard(id).Name == "Giant 9");
            g.State.GetPlayer(P0).Hand.Remove(giant);
            g.State.GetCard(giant).Zone = Zone.Library;
            g.State.GetPlayer(P0).Library.Insert(0, giant);
        }, (GenericCards.Forest, 40), (GenericCards.Forest, 40));
        Assert.False(game.State.IsGameOver);
        Assert.InRange(Clashes(game).Count, 20, 40);
        Assert.Null(Clashes(game)[^1].Winner);
    }
}
