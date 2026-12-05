// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Bots;
using Arcanum.Cards;
using Arcanum.Engine.Abilities;
using Arcanum.Engine.Cards;
using Arcanum.Engine.Core;
using Arcanum.Engine.Events;
using Arcanum.Engine.Mana;
using Arcanum.Engine.Players;
using Arcanum.Engine.State;

namespace Arcanum.Engine.Tests;

/// <summary>The computer casts fight and "deals damage equal to its power" spells, removal that puts a creature into a library, and "target player draws".</summary>
public class BotFightTests
{
    private static readonly TargetSpec Ours = new(TargetKind.Creature, ControllerFilter.You);
    private static readonly TargetSpec Theirs = new(TargetKind.Creature, ControllerFilter.Opponent);

    private static readonly CardDefinition Brawl = new()
    {
        Name = "Test Brawl", Types = CardType.Sorcery, ManaCost = ManaCost.Parse("{R}"),
        Spell = new SpellAbility
        {
            Targets = new[] { Ours, Theirs },
            Effects = new Effect[] { new AddCounters(1, Subject.TargetAt(0)), new Fight(Subject.TargetAt(0), Subject.TargetAt(1)) },
        },
    };

    private static readonly CardDefinition TagTeam = new()
    {
        Name = "Test Tag Team", Types = CardType.Instant, ManaCost = ManaCost.Parse("{R}"),
        Spell = new SpellAbility
        {
            Targets = new[] { Ours, Ours with { Optional = true }, Theirs },
            Effects = new Effect[]
            {
                new PumpUntilEndOfTurn(1, 0, Subject.TargetAt(0)), new PumpUntilEndOfTurn(1, 0, Subject.TargetAt(1)),
                new DealsDamageEqualToPower(Subject.TargetAt(0), Subject.TargetAt(2)), new DealsDamageEqualToPower(Subject.TargetAt(1), Subject.TargetAt(2)),
            },
        },
    };

    private static readonly CardDefinition Shove = new()
    {
        Name = "Test Shove", Types = CardType.Instant, ManaCost = ManaCost.Parse("{R}"),
        Spell = new SpellAbility
        {
            Targets = new[] { new TargetSpec(TargetKind.Creature) },
            Effects = new Effect[] { new PutIntoLibrary(Subject.TargetAt(0), Bottom: true) },
        },
    };

    private static readonly CardDefinition Notes = new()
    {
        Name = "Test Notes", Types = CardType.Sorcery, ManaCost = ManaCost.Parse("{R}"),
        Spell = new SpellAbility { Targets = new[] { new TargetSpec(TargetKind.Player) }, Effects = new Effect[] { new DrawCards(2, Subject.TargetAt(0)) } },
    };

    /// <summary>Runs the bot's first turn with the spell in hand, our creatures and theirs on the battlefield.</summary>
    private static async Task<(Game Game, CardId Spell, List<CardId> Mine, List<CardId> Theirs)> Run(CardDefinition spell, (int P, int T)[] mine, (int P, int T)[] theirs)
    {
        var bot = new BotController(Scenario.P0) { AlwaysKeep = true };
        var passive = new TestController { Act = (_, _) => PassPriority.Instance, Attack = (_, _, _) => Array.Empty<AttackDeclaration>() };
        var game = new Game(new GameConfig { Seed = 1, StartingPlayer = Scenario.P0 }, new[]
        {
            new PlayerSetup("Bot", bot, Decks.Of((GenericCards.Mountain, 20))),
            new PlayerSetup("Defender", passive, Decks.Of((GenericCards.Forest, 20))),
        });
        bot.UseCardRules(id => game.State.Cards.TryGetValue(id, out var c) ? c.Definition : null);
        game.SetupPermanent(Scenario.P0, GenericCards.Mountain);
        var ours = mine.Select((s, i) => game.SetupPermanent(Scenario.P0, Scenario.Creature($"Ally {i}", s.P, s.T))).ToList();
        var foes = theirs.Select((s, i) => game.SetupPermanent(Scenario.P1, Scenario.Creature($"Foe {i}", s.P, s.T))).ToList();
        var card = game.SetupInHand(Scenario.P0, spell);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }
        return (game, card, ours, foes);
    }

    [Theory]
    [InlineData(3, 3, 3, 3, true)]   // 4/4 after its counter kills the 3/3 and survives
    [InlineData(2, 2, 5, 5, false)]  // 3/3 can't kill the 5/5: kept in hand
    public async Task BotCastsAFightSpellThatKills(int power, int toughness, int foePower, int foeToughness, bool casts)
    {
        var (game, spell, mine, theirs) = await Run(Brawl, new[] { (power, toughness) }, new[] { (foePower, foeToughness) });
        Assert.Equal(casts ? Zone.Graveyard : Zone.Hand, game.State.GetCard(spell).Zone);
        Assert.Equal(casts ? Zone.Graveyard : Zone.Battlefield, game.State.GetCard(theirs[0]).Zone);
        Assert.Equal(Zone.Battlefield, game.State.GetCard(mine[0]).Zone);
    }

    [Fact]
    public async Task BotUsesBothCreaturesWhenOneIsNotEnough()
    {
        // Each 2/2 deals 3 after its +1/+0: together 6 kill the 0/5, alone 3 would not.
        var (game, spell, _, theirs) = await Run(TagTeam, new[] { (2, 2), (2, 2) }, new[] { (0, 5) });
        Assert.Equal(Zone.Graveyard, game.State.GetCard(spell).Zone);
        Assert.Equal(Zone.Graveyard, game.State.GetCard(theirs[0]).Zone);
    }

    [Fact]
    public async Task BotPutsAnOpposingCreatureIntoItsLibrary()
    {
        var (game, spell, mine, theirs) = await Run(Shove, new[] { (1, 1) }, new[] { (4, 4) });
        Assert.Equal(Zone.Graveyard, game.State.GetCard(spell).Zone);
        Assert.Equal(Zone.Library, game.State.GetCard(theirs[0]).Zone);
        Assert.Equal(Zone.Battlefield, game.State.GetCard(mine[0]).Zone);
    }

    [Fact]
    public async Task BotMakesItselfDraw()
    {
        var (game, spell, _, _) = await Run(Notes, Array.Empty<(int, int)>(), Array.Empty<(int, int)>());
        Assert.Equal(Zone.Graveyard, game.State.GetCard(spell).Zone);
        Assert.Equal(20 - 7 - 2, game.State.GetPlayer(Scenario.P0).Library.Count);
        Assert.Equal(20 - 7, game.State.GetPlayer(Scenario.P1).Library.Count);
    }
}
