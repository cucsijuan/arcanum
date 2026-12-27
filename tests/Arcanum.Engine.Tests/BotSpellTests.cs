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

/// <summary>The computer casts the spells that aren't removal, burn or card draw when they are worth it, and aims them well.</summary>
public class BotSpellTests
{
    private static readonly TargetSpec AnyCreature = new(TargetKind.Creature);

    private static CardDefinition Sorcery(TargetSpec[] targets, params Effect[] effects) => new()
    {
        Name = "Test Spell", Types = CardType.Sorcery, ManaCost = ManaCost.Parse("{R}"),
        Spell = new SpellAbility { Targets = targets, Effects = effects },
    };

    /// <summary>The bot's first turn with the spell in hand; its creatures may attack.</summary>
    private static async Task<(Game Game, CardId Spell, List<CardId> Mine, List<CardId> Theirs)> Run(CardDefinition spell, (int P, int T)[] mine, (int P, int T)[] theirs,
        int life = 20, Action<Game>? setup = null)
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
        game.State.GetPlayer(Scenario.P1).Life = life;
        setup?.Invoke(game);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        game.EventRaised += e => { if (e is TurnBegan { TurnNumber: 2 }) cts.Cancel(); };
        try { await game.RunAsync(cts.Token); } catch (OperationCanceledException) { }
        return (game, card, ours, foes);
    }

    private static readonly (int, int)[] None = Array.Empty<(int, int)>();

    [Fact]
    public async Task StopsALoopThatPaysForItself()
    {
        // "{0}: Create a 1/1 token": nothing ever stops it but its player, who chooses how many times (732.2a).
        var maker = Scenario.Creature("Endless Workshop", 1, 1) with
        {
            Abilities = new AbilityDefinition[]
            {
                new ActivatedAbility { Cost = new AbilityCost(ManaCost.Parse("{0}")), Text = "{0}: Create a 1/1 token.",
                    Effects = new Effect[] { new CreateTokens(Scenario.Creature("Trinket", 1, 1) with { IsToken = true }, 1, Subject.You) } },
            },
        };
        int activated = 0;
        var (game, _, _, _) = await Run(Sorcery(Array.Empty<TargetSpec>(), new GainLife(1, Subject.You)), None, None, setup: g =>
        {
            g.SetupPermanent(Scenario.P0, maker);
            g.SetupPermanent(Scenario.P0, maker); // another copy isn't another forty
            g.EventRaised += e => { if (e is AbilityActivated) activated++; };
        });
        Assert.Equal(2 + 40, activated); // two rounds, then the loop's shortcut (LoopShortcutTests)
        Assert.Equal(2, game.State.TurnNumber);
    }

    [Fact]
    public async Task MakesTheOpponentDiscard()
    {
        var (game, spell, _, _) = await Run(Sorcery(new[] { new TargetSpec(TargetKind.Player) }, new Discard(2, Subject.TargetAt(0))), None, None);
        Assert.Equal(Zone.Graveyard, game.State.GetCard(spell).Zone);
        Assert.Equal(5, game.State.GetPlayer(Scenario.P1).Hand.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // nothing to sacrifice: kept, and never aimed at itself
    public async Task MakesTheOpponentSacrifice(bool hasCreature)
    {
        var edict = Sorcery(new[] { new TargetSpec(TargetKind.Player) }, new Sacrifice(1, new ObjectFilter { Types = CardType.Creature }, Subject.TargetAt(0)));
        var (game, spell, mine, theirs) = await Run(edict, new[] { (2, 2) }, hasCreature ? new[] { (4, 4) } : None);
        Assert.Equal(hasCreature ? Zone.Graveyard : Zone.Hand, game.State.GetCard(spell).Zone);
        Assert.Equal(Zone.Battlefield, game.State.GetCard(mine[0]).Zone);
        if (hasCreature) Assert.Equal(Zone.Graveyard, game.State.GetCard(theirs[0]).Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // no creature of its own: the counters don't go on an opponent's
    public async Task PutsCountersOnItsOwnCreature(bool hasCreature)
    {
        var (game, spell, mine, theirs) = await Run(Sorcery(new[] { AnyCreature }, new AddCounters(2, Subject.TargetAt(0))), hasCreature ? new[] { (1, 1) } : None, new[] { (5, 5) });
        Assert.Equal(hasCreature ? Zone.Graveyard : Zone.Hand, game.State.GetCard(spell).Zone);
        Assert.Equal(5, game.State.GetCard(theirs[0]).Power);
        if (hasCreature) Assert.Equal(3, game.State.GetCard(mine[0]).Power);
    }

    [Fact]
    public async Task KeepsAnOpposingCreatureFromCombatWhenItDrawsToo()
    {
        var hold = Sorcery(new[] { AnyCreature }, new PumpUntilEndOfTurn(0, 0, Subject.TargetAt(0), new[] { Keyword.CantAttack, Keyword.CantBlock }), new DrawCards(1, Subject.You));
        CardId? held = null;
        var (game, spell, _, theirs) = await Run(hold, new[] { (6, 6) }, new[] { (3, 3) },
            setup: g => g.EventRaised += e => { if (e is StepBegan { Step: Step.End }) held = g.State.Battlefield.FirstOrDefault(c => g.State.GetCard(c).Has(Keyword.CantAttack)); });
        Assert.Equal(Zone.Graveyard, game.State.GetCard(spell).Zone);
        Assert.Equal(theirs[0], held);
    }

    [Theory]
    [InlineData(6, true)]   // three 1/1 creatures with +1/+0 do exactly the 6 that are left
    [InlineData(20, false)]
    public async Task PumpsTheTeamToWin(int life, bool casts)
    {
        var rally = Sorcery(Array.Empty<TargetSpec>(), new PumpUntilEndOfTurn(1, 0, Subject.Each(new ObjectFilter { Types = CardType.Creature, Controller = ControllerFilter.You })));
        var (game, spell, _, _) = await Run(rally, new[] { (1, 1), (1, 1), (1, 1) }, None, life);
        Assert.Equal(casts, game.State.GetPlayer(Scenario.P1).HasLost);
        Assert.Equal(casts ? Zone.Graveyard : Zone.Hand, game.State.GetCard(spell).Zone);
    }

    [Fact]
    public async Task CopiesTheBestCreatureWhoeverControlsIt()
    {
        var (game, _, _, _) = await Run(Sorcery(new[] { AnyCreature }, new CreateTokenCopy(Subject.TargetAt(0), 1)), new[] { (1, 1) }, new[] { (5, 5) });
        var token = Assert.Single(game.State.Battlefield.Select(game.State.GetCard), c => c.Definition.IsToken);
        Assert.Equal((5, Scenario.P0), (token.Power, token.Controller));
    }
}
